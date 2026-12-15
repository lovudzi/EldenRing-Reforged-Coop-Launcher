using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace EldenRingLauncher;

/// <summary>Launcher-to-launcher UDP RTT, not Seamless Co-op game-server RTT.</summary>
internal sealed class OverlayLanLatency : IDisposable {
    // Separate from the in-launcher diagnostic probe and the game's LAN transport.
    internal const int Port=47586;
    private readonly Link[] links;
    private int disposed;

    internal OverlayLanLatency(string? host) {
        IPAddress? seed=null;
        if(!string.IsNullOrWhiteSpace(host)&&(!IPAddress.TryParse(host.Trim(),out seed)||!WifiLanProbe.Private(seed))) {
            links=[];return;
        }
        try {
            var addresses=AutoLanDiscovery.Interfaces()
                .Where(x=>seed==null||x.Address.Peer(seed))
                .OrderByDescending(x=>x.Address.Prefix).Take(seed is null?6:1);
            links=addresses.Select(x=>Link.TryStart(x.Address,seed,x.Index)).OfType<Link>().ToArray();
        }catch(Exception e) when(e is NetworkInformationException or SocketException or UnauthorizedAccessException) {links=[];}
    }

    internal (int Count,double? Ms) Read() {
        var current=links.SelectMany(l=>l.Read()).GroupBy(p=>p.Ip).Select(g=>g.Min(p=>p.Ms)).Order().ToArray();
        return current.Length==0?(0,null):(current.Length,(current[(current.Length-1)/2]+current[current.Length/2])/2);
    }
    public void Dispose() {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        foreach(var l in links)l.Dispose();
    }

    // Fixed size, no payload, equal-size response, no password/SteamID on the wire.
    private const byte Ping=1,Pong=2;
    private const int NonceOffset=8, Length=24;
    private static byte[] Probe() {
        var data=new byte[Length];
        "EROVR01"u8.CopyTo(data);data[7]=Ping;
        RandomNumberGenerator.Fill(data.AsSpan(NonceOffset));
        return data;
    }
    private static bool Valid(ReadOnlySpan<byte> p)=>p.Length==Length&&p[..7].SequenceEqual("EROVR01"u8)&&p[7] is Ping or Pong;

    private sealed class Link : IDisposable {
        private const int PeerLimit=8;
        private readonly WifiV4 local;
        private readonly IPAddress? seed;
        private readonly UdpClient udp=new(AddressFamily.InterNetwork);
        private readonly CancellationTokenSource stop=new();
        private readonly object sync=new();
        private readonly Dictionary<IPAddress,Peer> peers=new();
        private readonly Task tx,rx;
        private bool disposed;

        private sealed class Peer {
            internal long Contact;
            internal long LastReply;
            internal long ProbeAt;
            internal long SampleAt;
            internal byte[]? Pending;
            internal double Ms;
        }
        private Link(WifiV4 local,IPAddress? seed,int index) {
            this.local=local;this.seed=seed;
            try {
                udp.Client.ExclusiveAddressUse=true;
                AutoLanDiscovery.PinUnicast(udp.Client,index);
                udp.Client.Bind(new IPEndPoint(local.Address,Port));
                if(seed!=null)peers.Add(seed,new Peer{Contact=Stopwatch.GetTimestamp()});
                tx=Transmit(stop.Token);rx=Receive(stop.Token);
            }catch{udp.Dispose();stop.Dispose();throw;}
        }
        internal static Link? TryStart(WifiV4 local,IPAddress? seed,int index) {
            try{return new(local,seed,index);}
            catch(Exception e) when(e is SocketException or UnauthorizedAccessException){return null;}
        }

        private async Task Transmit(CancellationToken ct) {
            try {
                using var tick=new PeriodicTimer(TimeSpan.FromSeconds(2));
                do {
                    if(ct.IsCancellationRequested)return;
                    (IPAddress Ip,byte[] Bytes)[] pending;
                    lock(sync) {
                        var now=Stopwatch.GetTimestamp();
                        foreach(var ip in peers.Where(p=>!p.Key.Equals(seed)&&Age(p.Value.Contact,now)>8_000).Select(p=>p.Key).ToArray())
                            peers.Remove(ip);
                        pending=peers.Select(p=>{
                            var data=Probe();p.Value.Pending=data;p.Value.ProbeAt=now;
                            return(p.Key,data);
                        }).ToArray();
                    }
                    foreach(var (ip,data) in pending)await Send(ip,data,ct).ConfigureAwait(false);
                }while(await tick.WaitForNextTickAsync(ct).ConfigureAwait(false));
            }catch(Exception e) when(e is OperationCanceledException or ObjectDisposedException){}
        }
        private async Task Receive(CancellationToken ct) {
            try {
                while(!ct.IsCancellationRequested) {
                    UdpReceiveResult packet;
                    try{packet=await udp.ReceiveAsync(ct).ConfigureAwait(false);}
                    catch(SocketException e) when(e.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionRefused){continue;}
                    var ip=packet.RemoteEndPoint.Address;var data=packet.Buffer;
                    if(packet.RemoteEndPoint.Port!=Port||!local.Peer(ip)||seed!=null&&!ip.Equals(seed)||!Valid(data))continue;
                    bool answer=false;
                    long now=Stopwatch.GetTimestamp();
                    lock(sync) {
                        if(data[7]==Ping) {
                            if(!peers.TryGetValue(ip,out var peer)) {
                                if(peers.Count>=PeerLimit)continue;
                                peer=new Peer();peers.Add(ip,peer);
                            }
                            if(Age(peer.LastReply,now)<950)continue;
                            peer.LastReply=peer.Contact=now;answer=true;
                        } else if(peers.TryGetValue(ip,out var peer)&&peer.Pending!=null&&
                            Age(peer.ProbeAt,now)<=1_900&&
                            CryptographicOperations.FixedTimeEquals(peer.Pending.AsSpan(NonceOffset),data.AsSpan(NonceOffset))) {
                            peer.Ms=Age(peer.ProbeAt,now);peer.SampleAt=peer.Contact=now;peer.Pending=null;
                        }
                    }
                    if(answer) {
                        data[7]=Pong;
                        await Send(ip,data,ct).ConfigureAwait(false);
                    }
                }
            }catch(Exception e) when(e is SocketException or OperationCanceledException or ObjectDisposedException){}
        }
        private async ValueTask Send(IPAddress ip,byte[] data,CancellationToken ct) {
            try{await udp.SendAsync(data.AsMemory(),new IPEndPoint(ip,Port),ct).ConfigureAwait(false);}
            catch(SocketException){}
        }
        private static double Age(long stamp,long now)=>stamp==0?double.PositiveInfinity:Stopwatch.GetElapsedTime(stamp,now).TotalMilliseconds;
        internal (IPAddress Ip,double Ms)[] Read() {
            lock(sync) {
                if(disposed)return [];
                long now=Stopwatch.GetTimestamp();
                return peers.Where(p=>Age(p.Value.SampleAt,now)<=6_500).Select(p=>(p.Key,p.Value.Ms)).ToArray();
            }
        }
        public void Dispose() {
            lock(sync){if(disposed)return;disposed=true;peers.Clear();}
            stop.Cancel();udp.Dispose();
            _=Task.WhenAll(tx,rx).ContinueWith(t=>{_=t.Exception;stop.Dispose();},TaskScheduler.Default);
        }
    }
}
