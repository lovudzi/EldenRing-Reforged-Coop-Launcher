using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace EldenRingLauncher;

/// <summary>Local IPv4 launcher presence only, never an in-game session or authentication.</summary>
internal sealed class AutoLanDiscovery : IDisposable {
    internal const int FirstPort=47585,LastPort=47595,RendezvousPort=47597;
    private static readonly IPAddress Group=IPAddress.Parse("239.241.44.2");
    private static readonly byte[] Magic="ER-AUTO-LN2"u8.ToArray();
    private const byte Probe=1, Reply=2, Advertise=3;
    private const int IdentityOffset=12,NonceOffset=20,PacketSize=36;
    private static readonly int[] Ports=Enumerable.Range(FirstPort,LastPort-FirstPort+1).Where(IsDiscoveryPort).ToArray();
    private readonly CancellationTokenSource stop=new();
    private readonly object sync=new();
    private readonly Dictionary<ulong,(IPEndPoint Endpoint,long Last)> peers=new();
    private readonly ulong identity=BinaryPrimitives.ReadUInt64LittleEndian(RandomNumberGenerator.GetBytes(8))|1ul;
    private readonly IPAddress? seed;
    private readonly Link[] links=[];
    private readonly UdpClient? rendezvous;
    private readonly Task tx=Task.CompletedTask,multicastRx=Task.CompletedTask;
    private int disposed;

    internal AutoLanDiscovery(string? explicitPeer) {
        if(!string.IsNullOrWhiteSpace(explicitPeer)) {
            if(!IPAddress.TryParse(explicitPeer.Trim(),out seed)||!WifiLanProbe.Private(seed))return;
        }

        try {
            links=Interfaces().Where(l=>seed is null||l.Address.Peer(seed)).Take(4)
                .Select(l=>TryBind(l.Address.Address,l.Index) is {} socket?new Link(l.Address,l.Index,socket):null)
                .OfType<Link>().ToArray();
        }catch(Exception e) when(e is SocketException or NetworkInformationException or UnauthorizedAccessException) { return; }

        if(links.Length==0)return;
        foreach(var link in links)link.Receive=Receive(link,stop.Token);
        if(seed is null) {
            rendezvous=OpenRendezvous(Group)??OpenRendezvous(IPAddress.Any);
            if(rendezvous!=null)multicastRx=ReceiveRendezvous(rendezvous,stop.Token);
        }
        tx=Announce(stop.Token);
    }

    private sealed class Link(WifiV4 address,int index,UdpClient socket) {
        internal readonly WifiV4 Address=address;
        internal readonly int Index=index;
        internal readonly UdpClient Socket=socket;
        internal readonly IPEndPoint Local=(IPEndPoint)socket.Client.LocalEndPoint!;
        internal readonly Dictionary<Guid,(IPEndPoint Endpoint,ulong? Expected,long Sent)> Pending=new();
        internal readonly Dictionary<IPEndPoint,long> Replied=new(), Advertised=new();
        internal Task Receive=Task.CompletedTask;
        internal bool Multicast;
    }

    internal static IEnumerable<(WifiV4 Address,int Index)> Interfaces() {
        var seen=new HashSet<IPAddress>();
        foreach(var n in NetworkInterface.GetAllNetworkInterfaces().OrderByDescending(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)) {
            if(n.OperationalStatus!=OperationalStatus.Up||n.NetworkInterfaceType is not
                (NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet or
                 NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT)||
                new[]{"virtual","wintun","wireguard","easytier","eldr-","vpn","tunnel","tap-windows"}
                    .Any(w=>(n.Name+" "+n.Description).Contains(w,StringComparison.OrdinalIgnoreCase)))continue;
            IPInterfaceProperties p;
            int index;
            try {p=n.GetIPProperties();index=p.GetIPv4Properties()?.Index??0;}
            catch(NetworkInformationException){continue;}
            if(index<=0)continue;
            foreach(var a in p.UnicastAddresses)
                if(WifiLanProbe.Private(a.Address)&&a.PrefixLength is >=1 and <=31&&seen.Add(a.Address))
                    yield return (new WifiV4(a.Address,a.PrefixLength),index);
        }
    }

    internal static bool IsDiscoveryPort(int port)=>port is >=FirstPort and <=LastPort&&port!=47586;
    // The host socket binds one real local IPv4, and exclusively owns its unicast port.
    // 47586 is reserved for overlay RTT; 47584 belongs to the pre-existing game transport.
    internal static UdpClient? TryBind(IPAddress address,int interfaceIndex=0) {
        if(!WifiLanProbe.Private(address))return null;
        foreach(var port in Ports) {
            UdpClient? socket=null;
            try {
                socket=new UdpClient(AddressFamily.InterNetwork){Ttl=1,MulticastLoopback=false,ExclusiveAddressUse=true};
                PinUnicast(socket.Client,interfaceIndex);
                socket.Client.Bind(new IPEndPoint(address,port));
                return socket;
            }catch(SocketException){socket?.Dispose();}
            catch(UnauthorizedAccessException){socket?.Dispose();}
        }
        return null;
    }

    internal static void PinUnicast(Socket socket,int index) {
        if(!OperatingSystem.IsWindows()||index<=0)return;
        // Windows IP_UNICAST_IF expects a DWORD in network byte order.
        socket.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(index));
    }
    private UdpClient? OpenRendezvous(IPAddress bind) {
        UdpClient? listener=null;
        try {
            listener=new UdpClient(AddressFamily.InterNetwork){ExclusiveAddressUse=false};
            listener.Client.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
            listener.Client.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.PacketInformation,true);
            listener.Client.Bind(new IPEndPoint(bind,RendezvousPort));
            foreach(var link in links)try {listener.JoinMulticastGroup(Group,link.Address.Address);link.Multicast=true;}
                catch(SocketException){}
            if(links.Any(l=>l.Multicast))return listener;
        }catch(Exception e) when(e is SocketException or UnauthorizedAccessException or PlatformNotSupportedException){}
        listener?.Dispose();
        return null;
    }

    private bool OnLan(Link link,IPEndPoint endpoint)=>IsDiscoveryPort(endpoint.Port)&&links.All(l=>!l.Local.Address.Equals(endpoint.Address))&&
        link.Address.Peer(endpoint.Address)&&(seed is null||seed.Equals(endpoint.Address));
    private static double Age(long then,long now)=>Stopwatch.GetElapsedTime(then,now).TotalMilliseconds;

    internal (int Count,IPAddress? Peer,bool LocalAvailable) Snapshot() {
        if(Volatile.Read(ref disposed)!=0||links.Length==0||links.All(l=>l.Receive.IsCompleted))return (0,null,false);
        lock(sync) {
            var alive=Live();
            return (alive.Length,alive.FirstOrDefault().Endpoint?.Address,true);
        }
    }
    internal IPEndPoint? SelectedEndpoint() {
        if(Volatile.Read(ref disposed)!=0)return null;
        lock(sync)return Live().FirstOrDefault().Endpoint is {} p?new IPEndPoint(p.Address,p.Port):null;
    }
    internal IReadOnlyList<IPEndPoint> LocalEndpoints()=>Volatile.Read(ref disposed)!=0?[]:
        links.Where(l=>!l.Receive.IsCompleted).Select(l=>new IPEndPoint(l.Local.Address,l.Local.Port)).ToArray();
    private (IPEndPoint Endpoint,long Last)[] Live() {
        var now=Stopwatch.GetTimestamp();
        return peers.Values.Where(p=>Age(p.Last,now)<=6500).OrderBy(p=>WifiLanProbe.UInt(p.Endpoint.Address)).ThenBy(p=>p.Endpoint.Port).ToArray();
    }

    internal static byte[] Packet(byte kind,ulong sender,Guid nonce) {
        var b=new byte[PacketSize];
        Magic.CopyTo(b,0);b[Magic.Length]=kind;
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(IdentityOffset,8),sender);
        nonce.TryWriteBytes(b.AsSpan(NonceOffset,16));
        return b;
    }
    internal static bool TryPacket(ReadOnlySpan<byte> b,out byte kind,out ulong sender,out Guid nonce) {
        kind=0;sender=0;nonce=default;
        if(b.Length!=PacketSize||!b[..Magic.Length].SequenceEqual(Magic)||b[Magic.Length] is not (Probe or Reply or Advertise))return false;
        kind=b[Magic.Length];sender=BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(IdentityOffset,8));
        nonce=new Guid(b.Slice(NonceOffset,16));
        return sender!=0&&nonce!=Guid.Empty;
    }

    private async Task Announce(CancellationToken ct) {
        try {
            using var tick=new PeriodicTimer(TimeSpan.FromMilliseconds(1700));
            do {
                ct.ThrowIfCancellationRequested();
                IPEndPoint[] known;
                lock(sync) {
                    var now=Stopwatch.GetTimestamp();
                    foreach(var p in peers.Where(x=>Age(x.Value.Last,now)>6500).ToArray())peers.Remove(p.Key);
                    known=peers.Values.Select(p=>p.Endpoint).ToArray();
                    foreach(var l in links) {
                        foreach(var p in l.Pending.Where(x=>Age(x.Value.Sent,now)>3500).ToArray())l.Pending.Remove(p.Key);
                        foreach(var p in l.Replied.Where(x=>Age(x.Value,now)>6500).ToArray())l.Replied.Remove(p.Key);
                        foreach(var p in l.Advertised.Where(x=>Age(x.Value,now)>6500).ToArray())l.Advertised.Remove(p.Key);
                    }
                }
                foreach(var link in links) {
                    if(seed is {} target) {
                        var hit=known.Where(k=>k.Address.Equals(target)).ToArray();
                        var targets=hit.Length==0?Ports.Select(p=>new IPEndPoint(target,p)):hit;
                        foreach(var endpoint in targets)await Challenge(link,endpoint,null,ct).ConfigureAwait(false);
                    }else {
                        foreach(var endpoint in known.Where(k=>OnLan(link,k)))
                            await Challenge(link,endpoint,null,ct).ConfigureAwait(false);
                        if(link.Multicast) try {
                            var s=link.Socket.Client;
                            s.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastInterface,link.Local.Address.GetAddressBytes());
                            s.SetSocketOption(SocketOptionLevel.IP,SocketOptionName.MulticastTimeToLive,1);
                            await Send(link,Packet(Advertise,identity,Guid.NewGuid()),new IPEndPoint(Group,RendezvousPort),ct).ConfigureAwait(false);
                        }catch(SocketException){}
                    }
                }
            }while(await tick.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }catch(Exception e) when(e is OperationCanceledException or ObjectDisposedException){}
    }
    private ValueTask Challenge(Link link,IPEndPoint endpoint,ulong? expected,CancellationToken ct) {
        Guid challenge=Guid.NewGuid();
        lock(sync) {
            var now=Stopwatch.GetTimestamp();
            if(link.Pending.Count>=40||link.Pending.Values.Any(p=>p.Endpoint.Equals(endpoint)&&Age(p.Sent,now)<800))
                return ValueTask.CompletedTask;
            link.Pending[challenge]=(endpoint,expected,now);
        }
        return Send(link,Packet(Probe,identity,challenge),endpoint,ct);
    }

    private async Task ReceiveRendezvous(UdpClient listener,CancellationToken ct) {
        var buffer=new byte[PacketSize+1];
        try {
            while(!ct.IsCancellationRequested) {
                SocketReceiveMessageFromResult packet;
                try {
                    packet=await listener.Client.ReceiveMessageFromAsync(buffer.AsMemory(),SocketFlags.None,new IPEndPoint(IPAddress.Any,0),ct).ConfigureAwait(false);
                }catch(SocketException e) when(e.SocketErrorCode is SocketError.MessageSize or SocketError.ConnectionReset){continue;}
                // On Windows a multicast group bind is sometimes rejected. An ANY
                // fallback is receive-only and accepts only group-destined packets
                // delivered through one of our joined physical interfaces, never
                // direct unicast. All challenges are sent by the exclusive link socket.
                if(packet.ReceivedBytes!=PacketSize||!Group.Equals(packet.PacketInformation.Address)||
                    packet.RemoteEndPoint is not IPEndPoint peer||
                    !TryPacket(buffer.AsSpan(0,packet.ReceivedBytes),out byte kind,out ulong sender,out _)||kind!=Advertise||sender==identity)continue;
                var link=links.FirstOrDefault(l=>l.Multicast&&l.Index==packet.PacketInformation.Interface&&OnLan(l,peer));
                if(link is null)continue;
                lock(sync) {
                    var now=Stopwatch.GetTimestamp();
                    if((link.Advertised.Count>=24&&!link.Advertised.ContainsKey(peer))||
                        (link.Advertised.TryGetValue(peer,out long last)&&Age(last,now)<1200))continue;
                    link.Advertised[peer]=now;
                }
                await Challenge(link,peer,sender,ct).ConfigureAwait(false);
            }
        }catch(Exception e) when(e is SocketException or OperationCanceledException or ObjectDisposedException){}
    }
    private async Task Receive(Link link,CancellationToken ct) {
        try {
            while(!ct.IsCancellationRequested) {
                UdpReceiveResult packet;
                try{packet=await link.Socket.ReceiveAsync(ct).ConfigureAwait(false);}
                catch(SocketException e) when(e.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionRefused){continue;}
                var peer=packet.RemoteEndPoint;
                if(!OnLan(link,peer)||!TryPacket(packet.Buffer,out byte kind,out var sender,out var nonce)||sender==identity)continue;
                bool respond=false;
                bool reverse=false;
                lock(sync) {
                    long now=Stopwatch.GetTimestamp();
                    if(kind==Reply) {
                        if(link.Pending.TryGetValue(nonce,out var pending)&&pending.Endpoint.Equals(peer)&&
                            (pending.Expected is null||pending.Expected==sender)&&Age(pending.Sent,now)<=3500&&(peers.Count<16||peers.ContainsKey(sender))) {
                            link.Pending.Remove(nonce);
                            var current=peers.GetValueOrDefault(sender);
                            if(current.Endpoint is null||Age(current.Last,now)>3500||current.Endpoint.Equals(peer)||
                                WifiLanProbe.UInt(peer.Address)<WifiLanProbe.UInt(current.Endpoint.Address))
                                peers[sender]=(peer,now);
                        }
                    }else if(kind==Probe&&(link.Replied.Count<24||link.Replied.ContainsKey(peer))&&
                        (!link.Replied.TryGetValue(peer,out long last)||Age(last,now)>800)) {
                        link.Replied[peer]=now;respond=true;
                        reverse=seed is null&&(!peers.TryGetValue(sender,out var current)||!current.Endpoint.Equals(peer)||Age(current.Last,now)>2500);
                    }
                }
                if(respond)await Send(link,Packet(Reply,identity,nonce),peer,ct).ConfigureAwait(false);
                if(reverse)await Challenge(link,peer,sender,ct).ConfigureAwait(false);
            }
        }catch(Exception e) when(e is SocketException or OperationCanceledException or ObjectDisposedException){}
    }

    private static async ValueTask Send(Link link,byte[] bytes,IPEndPoint target,CancellationToken ct) {
        try{await link.Socket.SendAsync(bytes.AsMemory(),target,ct).ConfigureAwait(false);}
        catch(SocketException){}
    }
    public void Dispose() {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        stop.Cancel();rendezvous?.Dispose();
        foreach(var link in links)link.Socket.Dispose();
        _=Task.WhenAll(links.Select(l=>l.Receive).Append(tx).Append(multicastRx)).ContinueWith(t=>{_=t.Exception;stop.Dispose();},TaskScheduler.Default);
    }
}
