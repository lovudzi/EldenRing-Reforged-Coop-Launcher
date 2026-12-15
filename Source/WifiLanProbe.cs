using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace EldenRingLauncher;

internal sealed record WifiV4(IPAddress Address,int Prefix) {
    internal bool IsIphoneRange => Prefix==28&&Address.GetAddressBytes().AsSpan(0,3).SequenceEqual(new byte[]{172,20,10})&&Address.GetAddressBytes()[3]<16;
    internal bool Peer(IPAddress peer) {
        if(peer.Equals(Address)||!WifiLanProbe.Private(peer)||Prefix is <1 or >31)return false;
        uint a=WifiLanProbe.UInt(Address),b=WifiLanProbe.UInt(peer),mask=uint.MaxValue<<(32-Prefix);
        if((a&mask)!=(b&mask))return false;
        return Prefix==31||(b&~mask)!=0&&(b&~mask)!=~mask;
    }
}

internal static class WifiLanProbe {
    internal const int Port=47585;
    private static readonly byte[] Magic="ER-WIFI-TEST-v1"u8.ToArray();
    internal static IReadOnlyList<WifiV4> Find() {
        var result=new List<WifiV4>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()) {
            if(nic.NetworkInterfaceType!=NetworkInterfaceType.Wireless80211||nic.OperationalStatus!=OperationalStatus.Up)continue;
            try {
                foreach(var u in nic.GetIPProperties().UnicastAddresses)
                    if(Private(u.Address)&&u.PrefixLength is >=1 and <=31)
                        result.Add(new(u.Address,u.PrefixLength));
            }catch(NetworkInformationException){}
        }
        // Never consult gateways, DNS, Steam or the tunnel to show a Wi-Fi address.
        return result.Distinct().OrderByDescending(x=>x.IsIphoneRange).ThenBy(x=>UInt(x.Address)).ToArray();
    }
    internal static bool Private(IPAddress ip) {
        if(ip.AddressFamily!=AddressFamily.InterNetwork)return false;
        var b=ip.GetAddressBytes();
        return b[0]==10||b[0]==172&&b[1] is >=16 and <=31||b[0]==192&&b[1]==168||b[0]==169&&b[1]==254;
    }
    internal static uint UInt(IPAddress ip)=>System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());
    internal static byte[] Request() {
        byte[] bytes=new byte[32];Magic.CopyTo(bytes,0);bytes[15]=1;RandomNumberGenerator.Fill(bytes.AsSpan(16));return bytes;
    }
    internal static bool Valid(ReadOnlySpan<byte> bytes,byte kind)=>bytes.Length==32&&bytes[..15].SequenceEqual(Magic)&&bytes[15]==kind;
    private static UdpClient Bind(IPAddress local,int port) {
        var udp=new UdpClient(AddressFamily.InterNetwork);
        try {
            udp.Client.ExclusiveAddressUse=true;
            if(OperatingSystem.IsWindows()) {
                var physical=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211&&
                    n.OperationalStatus==OperationalStatus.Up).Select(n=>n.GetIPProperties()).FirstOrDefault(p=>
                    p.UnicastAddresses.Any(a=>a.Address.Equals(local)));
                int index=physical?.GetIPv4Properties()?.Index??0;
                if(index<=0)throw new IOException("Wi-Fi: физический адаптер изменился.");
                udp.Client.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31,IPAddress.HostToNetworkOrder(index));
            }
            udp.Client.Bind(new IPEndPoint(local,port));return udp;
        }
        catch{udp.Dispose();throw;}
    }
    internal static async Task<IPAddress?> Listen(WifiV4 wifi,CancellationToken ct) {
        using var udp=Bind(wifi.Address,Port);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        try {
            while(true) {
                var packet=await udp.ReceiveAsync(deadline.Token).ConfigureAwait(false);
                if(!wifi.Peer(packet.RemoteEndPoint.Address)||!Valid(packet.Buffer,1))continue;
                packet.Buffer[15]=2; // The response is no larger than the request and carries no private data.
                await udp.SendAsync(packet.Buffer.AsMemory(),packet.RemoteEndPoint,deadline.Token).ConfigureAwait(false);
                return packet.RemoteEndPoint.Address;
            }
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested){return null;}
    }
    internal static async Task<double?> Check(WifiV4 wifi,IPAddress other,CancellationToken ct) {
        if(!wifi.Peer(other))throw new IOException("Укажите другой частный IPv4 из текущей Wi‑Fi подсети.");
        using var udp=Bind(wifi.Address,0);
        var endpoint=new IPEndPoint(other,Port);
        var request=Request();
        for(int i=0;i<3;i++) {
            ct.ThrowIfCancellationRequested();
            using var attempt=CancellationTokenSource.CreateLinkedTokenSource(ct);
            attempt.CancelAfter(TimeSpan.FromMilliseconds(850));
            long began=Stopwatch.GetTimestamp();
            try {
                await udp.SendAsync(request.AsMemory(),endpoint,attempt.Token).ConfigureAwait(false);
                while(true) {
                    var packet=await udp.ReceiveAsync(attempt.Token).ConfigureAwait(false);
                    if(endpoint.Equals(packet.RemoteEndPoint)&&Valid(packet.Buffer,2)&&packet.Buffer.AsSpan(16).SequenceEqual(request.AsSpan(16)))
                        return Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                }
            }catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
            catch(SocketException e) when(e.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionRefused){}
        }
        return null;
    }
}
