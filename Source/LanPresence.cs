using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace EldenRingLauncher;

internal readonly record struct LanPacket(byte Kind,Guid Sender,ulong Probe);
internal static class LanPacketCodec
{
    internal static byte[] Key(RoomCode room)=>HMACSHA256.HashData(room.ChatKey,"ER-LAN-v1"u8);
    internal static byte[] Write(byte[] key,LanPacket packet) {
        var b=new byte[45];
        "ERL1"u8.CopyTo(b);b[4]=packet.Kind;packet.Sender.TryWriteBytes(b.AsSpan(5,16));
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(21,8),packet.Probe);
        HMACSHA256.HashData(key,b.AsSpan(0,29)).AsSpan(0,16).CopyTo(b.AsSpan(29));
        return b;
    }
    internal static bool TryRead(byte[] key,byte[] b,out LanPacket p) {
        p=default;
        if(b.Length!=45||!b.AsSpan(0,4).SequenceEqual("ERL1"u8)||b[4] is not (1 or 2)||
            !CryptographicOperations.FixedTimeEquals(b.AsSpan(29),HMACSHA256.HashData(key,b.AsSpan(0,29)).AsSpan(0,16)))return false;
        p=new(b[4],new Guid(b.AsSpan(5,16)),BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(21,8)));
        return p.Probe!=0&&p.Sender!=Guid.Empty;
    }
}
internal sealed class LanPresence : IDisposable
{
    private static readonly IPAddress group=IPAddress.Parse("239.241.44.1");
    private const int Port=38841;
    private readonly byte[] key;
    private readonly Guid id=Guid.NewGuid();
    private readonly CancellationTokenSource stop=new();
    private readonly UdpClient udp=new(AddressFamily.InterNetwork);
    private readonly ConcurrentDictionary<ulong,long> probes=new();
    private readonly ConcurrentDictionary<Guid,(long Stamp,double Ms)> peers=new();
    private readonly ConcurrentDictionary<Guid,long> answered=new();
    private readonly (IPAddress Local,IPAddress Mask)[] links;
    private readonly Task tx,rx;
    private int closed;

    private LanPresence(RoomCode room) {
        key=LanPacketCodec.Key(room);
        try {
            links=Interfaces();
            if(links.Length==0)throw new IOException("Нет доступного физического IPv4-адаптера.");
            udp.Client.ExclusiveAddressUse=false;
            udp.Client.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any,Port));
            udp.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastTimeToLive,1);
            var active=new List<(IPAddress,IPAddress)>();
            foreach(var l in links)try{udp.JoinMulticastGroup(group,l.Local);active.Add(l);}catch(SocketException){}
            links=active.ToArray();
            if(links.Length==0)throw new IOException("LAN multicast недоступен.");
            tx=Announce(stop.Token);rx=Receive(stop.Token);
        }catch {
            udp.Dispose();stop.Dispose();CryptographicOperations.ZeroMemory(key);throw;
        }
    }
    internal static LanPresence? Start(RoomCode room) {
        try{return new(room);}catch(Exception e) when(e is IOException or SocketException or NetworkInformationException or UnauthorizedAccessException){return null;}
    }
    private static (IPAddress,IPAddress)[] Interfaces()=>NetworkInterface.GetAllNetworkInterfaces()
        .Where(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
            or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT&&
            !new[]{"virtual","wintun","easytier","eldr-","vpn","tunnel"}.Any(w=>(n.Name+" "+n.Description).Contains(w,StringComparison.OrdinalIgnoreCase)))
        .SelectMany(n=>n.GetIPProperties().UnicastAddresses)
        .Where(a=>a.Address.AddressFamily==AddressFamily.InterNetwork&&!IPAddress.IsLoopback(a.Address)&&
            !PeerJson.Inside(a.Address)&&a.IPv4Mask!=null&&!a.IPv4Mask.Equals(IPAddress.Any)).Select(a=>(a.Address,a.IPv4Mask))
        .Distinct().Take(5).ToArray();
    internal static bool OnLink(IPAddress address,IPAddress own,IPAddress mask) {
        var a=address.GetAddressBytes();var b=own.GetAddressBytes();var m=mask.GetAddressBytes();
        return a.Length==4&&b.Length==4&&m.Length==4&&a[0] is >0 and <224&&a[0]!=127&&
            Enumerable.Range(0,4).All(i=>(a[i]&m[i])==(b[i]&m[i]));
    }
    private async Task Announce(CancellationToken ct) {
        try {
            using var tick=new PeriodicTimer(TimeSpan.FromSeconds(2));
            do {
                long time=Stopwatch.GetTimestamp();
                foreach(var old in probes)if(Stopwatch.GetElapsedTime(old.Value,time).TotalSeconds>5)probes.TryRemove(old.Key,out _);
                foreach(var old in peers)if(Stopwatch.GetElapsedTime(old.Value.Stamp,time).TotalSeconds>7)peers.TryRemove(old.Key,out _);
                foreach(var old in answered)if(Stopwatch.GetElapsedTime(old.Value,time).TotalSeconds>7)answered.TryRemove(old.Key,out _);
                ulong probe=BinaryPrimitives.ReadUInt64LittleEndian(RandomNumberGenerator.GetBytes(8));if(probe==0)continue;
                probes[probe]=time;
                byte[] bytes=LanPacketCodec.Write(key,new(1,id,probe));
                foreach(var l in links)try {
                    udp.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastInterface,l.Local.GetAddressBytes());
                    await udp.SendAsync(bytes,new IPEndPoint(group,Port),ct);
                }catch(SocketException){}
            }while(await tick.WaitForNextTickAsync(ct));
        }catch(Exception e) when(e is SocketException or OperationCanceledException or ObjectDisposedException){}
    }
    private async Task Receive(CancellationToken ct) {
        try {
            while(!ct.IsCancellationRequested) {
                var response=await udp.ReceiveAsync(ct);
                if(response.RemoteEndPoint.Port!=Port||
                    !links.Any(l=>!l.Local.Equals(response.RemoteEndPoint.Address)&&OnLink(response.RemoteEndPoint.Address,l.Local,l.Mask))||
                    !LanPacketCodec.TryRead(key,response.Buffer,out var packet)||packet.Sender==id)continue;
                if(packet.Kind==1) {
                    var now=Stopwatch.GetTimestamp();
                    if(answered.Count>=128&&!answered.ContainsKey(packet.Sender))continue;
                    if(answered.TryGetValue(packet.Sender,out long prior)&&Stopwatch.GetElapsedTime(prior,now).TotalMilliseconds<850)continue;
                    answered[packet.Sender]=now;
                    await udp.SendAsync(LanPacketCodec.Write(key,new(2,id,packet.Probe)),response.RemoteEndPoint,ct);
                }else if(probes.TryGetValue(packet.Probe,out long start)&&(peers.Count<128||peers.ContainsKey(packet.Sender))) {
                    var ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    if(ms<=2500)peers[packet.Sender]=(Stopwatch.GetTimestamp(),ms);
                }
            }
        }catch(Exception e) when(e is SocketException or OperationCanceledException or ObjectDisposedException){}
    }
    internal (int Count,double? Ping) Snapshot() {
        var current=peers.Values.Where(p=>Stopwatch.GetElapsedTime(p.Stamp).TotalSeconds<=7).Select(p=>p.Ms).Order().ToArray();
        return(current.Length,current.Length==0?null:(current[(current.Length-1)/2]+current[current.Length/2])/2);
    }
    public void Dispose() {
        if(Interlocked.Exchange(ref closed,1)!=0)return;
        stop.Cancel();udp.Dispose();
        _=Task.WhenAll(tx,rx).ContinueWith(t=>{
            _=t.Exception;CryptographicOperations.ZeroMemory(key);stop.Dispose();
        },TaskScheduler.Default);
    }
}
