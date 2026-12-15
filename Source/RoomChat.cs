using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace EldenRingLauncher;

internal sealed class RoomChat : IDisposable {
    internal const int Port=45487;
    private UdpClient? udp;
    private ChatCodec? codec;
    private Task? receiver;
    private RoomCode? room;
    private IPAddress? address;
    private int adapterIndex;
    private volatile RoomPeer[] allowed=[];
    private readonly Action<string,RoomPeer,RoomMessage> received;
    internal RoomChat(Action<string,RoomPeer,RoomMessage> onMessage)=>received=onMessage;
    internal bool Update(RoomCode current,RoomSnapshot snapshot,string adapter) {
        var local=snapshot.Local;
        if(!snapshot.Ready||local is null||!PeerJson.Inside(local)) {Close();return false;}
        int index=TunnelIndex(local,adapter);
        if(index==0){Close();return false;}
        if(local.Equals(address)&&current==room&&adapterIndex==index&&udp!=null&&receiver is {IsCompleted:false}){
            allowed=snapshot.Peers.Take(240).ToArray();
            return true;
        }
        Close();UdpClient? socket=null;
        try {
            socket=new UdpClient(AddressFamily.InterNetwork);
            socket.Client.ExclusiveAddressUse=true;
            AutoLanDiscovery.PinUnicast(socket.Client,index);
            socket.Client.Bind(new IPEndPoint(local,Port));
            room=current;address=local;adapterIndex=index;udp=socket;codec=new(current);
            allowed=snapshot.Peers.Take(240).ToArray();
            receiver=Receive(socket,codec,adapter);
            return true;
        }catch(SocketException){socket?.Dispose();Close();return false;}
    }
    // Never use a physical LAN adapter with a coincidentally identical private IP.
    internal static bool OnTunnel(IPAddress local,string adapter)=>TunnelIndex(local,adapter)>0;
    private static int TunnelIndex(IPAddress local,string adapter) {
        try {
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()) {
                if(!nic.Name.Equals(adapter,StringComparison.OrdinalIgnoreCase)||nic.OperationalStatus!=OperationalStatus.Up)
                    continue;
                var ip=nic.GetIPProperties();
                if(ip.UnicastAddresses.Any(u=>u.Address.Equals(local)))
                    return ip.GetIPv4Properties()?.Index??0;
            }
        }catch(NetworkInformationException){}
        return 0;
    }
    private async Task Receive(UdpClient socket,ChatCodec crypt,string adapter) {
        try {
            while(true) {
                UdpReceiveResult datagram;
                try{datagram=await socket.ReceiveAsync().ConfigureAwait(false);}
                catch(SocketException e) when(e.SocketErrorCode==SocketError.ConnectionReset) {
                    if(!ReferenceEquals(socket,udp))return;
                    continue; // Windows reports ICMP unreachable for a peer that just left.
                }
                var from=datagram.RemoteEndPoint;
                if(!ReferenceEquals(socket,udp)||from.Port!=Port||allowed.FirstOrDefault(x=>x.Ip.Equals(from.Address)) is not RoomPeer peer)continue;
                var message=crypt.Decode(datagram.Buffer,from.Address,DateTimeOffset.UtcNow);
                if(message!=null&&ReferenceEquals(socket,udp))received(adapter,peer,message);
            }
        }catch(InvalidOperationException){}catch(SocketException){}
    }
    internal void SendTo(byte kind,string message,IPAddress peer) {
        if(udp is null||codec is null||address is null||!allowed.Any(p=>p.Ip.Equals(peer)))
            throw new IOException("Друг больше не доступен через туннель.");
        byte[] packet=codec.Encode(kind,message,address,DateTimeOffset.UtcNow);
        try{udp.Send(packet,new IPEndPoint(peer,Port));}catch(SocketException e){throw new IOException("Не удалось отправить проверку участнику.",e);}
    }

    internal int Send(byte kind,string message) {
        if(udp is null||codec is null||address is null)throw new IOException("Виртуальный адаптер комнаты ещё не готов.");
        var list=allowed;
        if(list.Length==0)throw new IOException("В комнате пока нет других участников.");
        byte[] packet=codec.Encode(kind,message,address,DateTimeOffset.UtcNow);
        int n=0;
        foreach(var peer in list)try{udp.Send(packet,new IPEndPoint(peer.Ip,Port));n++;}catch(SocketException){}
        if(n==0)throw new IOException("Не удалось отправить пакет участникам.");
        return n;
    }
    internal void Close() {
        var old=udp;udp=null;allowed=[];receiver=null;old?.Dispose();
        var crypt=codec;codec=null;crypt?.Dispose();address=null;room=null;
    }
    public void Dispose()=>Close();
}
