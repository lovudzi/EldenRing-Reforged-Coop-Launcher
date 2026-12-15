using System.Net;
using System.Runtime.InteropServices;

namespace EldenRingLauncher;

/// <summary>Temporary Windows IPv4 route for the verified local peer, never a global interface/default-route change.</summary>
internal sealed class SplitLanRoute : IDisposable {
    internal const uint LifetimeSeconds=12*60*60,Metric=1;
    internal readonly record struct Path(uint Interface,IPAddress NextHop);
    internal interface IRouteTable {
        Path? Best(IPAddress destination);
        uint Create(uint index,IPAddress localPeer);
        uint RemoveOwned(uint index,IPAddress localPeer);
    }
    private readonly IRouteTable routes;
    private readonly uint index;
    private readonly IPAddress peer;
    private readonly Action<string> log;
    private bool owned;

    internal static SplitLanRoute Open(WifiV4 link,int index,IPAddress peer,Action<string> log) =>
        Open(link,index,peer,log,new WindowsRoutes());

    internal static SplitLanRoute Open(WifiV4 link,int index,IPAddress peer,Action<string> log,IRouteTable routes) {
        if(index<=0||!WifiLanProbe.Private(link.Address)||!link.Peer(peer))
            throw new IOException("LAN: адрес друга не принадлежит физической локальной подсети.");
        var route=new SplitLanRoute(routes,(uint)index,peer,log);
        if(route.Direct()) {
            log($"LAN: Windows уже направляет {peer} напрямую через интерфейс {index} ({link.Address}/{link.Prefix}).");
            return route;
        }
        try {
            uint result=routes.Create((uint)index,peer);
            route.owned=result==0;
            if(!route.Direct()) {
                string reason=result switch {
                    0=>"VPN или другая настройка сохранила приоритет даже после добавления маршрута",
                    5 or 1314=>"Windows не разрешила добавить временный маршрут; нужны права администратора или разрешение локальной сети в VPN",
                    _=>$"Windows не смогла выбрать этот маршрут (код {result})"
                };
                throw new IOException($"LAN: {peer} не направляется напрямую через {link.Address}. {reason}. VPN и Zapret не изменены.");
            }
            log(route.owned
                ?$"LAN: временный маршрут {peer}/32 через {link.Address}, метрика маршрута {Metric}. Шлюзы и VPN не изменены."
                :$"LAN: прямой маршрут к {peer} появился до запуска; существующий маршрут оставлен без изменений.");
            return route;
        }catch {
            route.Dispose();
            throw;
        }
    }

    private SplitLanRoute(IRouteTable routes,uint index,IPAddress peer,Action<string> log)
        =>(this.routes,this.index,this.peer,this.log)=(routes,index,peer,log);

    private bool Direct()=>routes.Best(peer) is {} best&&best.Interface==index&&IPAddress.Any.Equals(best.NextHop);
    internal void Verify() {
        if(!Direct())throw new IOException($"LAN: Windows больше не направляет {peer} напрямую через физический адаптер. Игра не запускалась.");
    }
    public void Dispose() {
        if(!owned)return;
        owned=false;
        var error=routes.RemoveOwned(index,peer);
        if(error!=0)log($"LAN: не удалось убрать свой маршрут {peer}/32 (Windows {error}); его срок действия ограничен.");
        else log($"LAN: временный маршрут {peer}/32 больше не используется.");
    }

    // Windows SDK netioapi.h: SOCKADDR_INET is a 28-byte union, IP_ADDRESS_PREFIX is 32 bytes.
    [StructLayout(LayoutKind.Explicit,Size=28)]
    internal struct Address {
        [FieldOffset(0)] internal ushort Family;
        [FieldOffset(4)] internal uint V4;
        internal static Address From(IPAddress address)=>new(){Family=2,V4=BitConverter.ToUInt32(address.GetAddressBytes())};
        internal IPAddress ToIp()=>new(BitConverter.GetBytes(V4));
    }
    [StructLayout(LayoutKind.Explicit,Size=104)]
    internal struct Row {
        [FieldOffset(0)] internal ulong Luid;
        [FieldOffset(8)] internal uint Index;
        [FieldOffset(12)] internal Address Destination;
        [FieldOffset(40)] internal byte Prefix;
        [FieldOffset(44)] internal Address NextHop;
        [FieldOffset(72)] internal byte SitePrefixLength;
        [FieldOffset(76)] internal uint ValidLifetime;
        [FieldOffset(80)] internal uint PreferredLifetime;
        [FieldOffset(84)] internal uint Metric;
        [FieldOffset(88)] internal uint Protocol;
        [FieldOffset(95)] internal byte Immortal;
        [FieldOffset(100)] internal uint Origin;
    }
    [StructLayout(LayoutKind.Explicit,Size=56)]
    internal struct BestRow {
        [FieldOffset(12)] internal uint NextHop;
        [FieldOffset(16)] internal uint Index;
    }
    private sealed class WindowsRoutes : IRouteTable {
        // GetBestRoute2 requires an interface selector. The legacy IPv4 query with source=0
        // is intentional here: we need the unconstrained route GBE's wildcard socket will use.
        [DllImport("iphlpapi.dll",ExactSpelling=true)] static extern uint GetBestRoute(
            uint destination,uint source,out BestRow row);
        [DllImport("iphlpapi.dll",ExactSpelling=true)] static extern void InitializeIpForwardEntry(out Row row);
        [DllImport("iphlpapi.dll",ExactSpelling=true)] static extern uint CreateIpForwardEntry2(in Row row);
        [DllImport("iphlpapi.dll",ExactSpelling=true)] static extern uint GetIpForwardEntry2(ref Row row);
        [DllImport("iphlpapi.dll",ExactSpelling=true)] static extern uint DeleteIpForwardEntry2(in Row row);
        private Row? created;
        public Path? Best(IPAddress destination) {
            uint status=GetBestRoute(Address.From(destination).V4,0,out var row);
            return status==0?new Path(row.Index,new IPAddress(BitConverter.GetBytes(row.NextHop))):null;
        }
        public uint Create(uint index,IPAddress peer) {
            InitializeIpForwardEntry(out var row);
            row.Index=index;
            row.Destination=Address.From(peer);
            row.Prefix=32;
            row.NextHop=Address.From(IPAddress.Any);
            row.SitePrefixLength=0;
            row.Metric=Metric;
            row.Protocol=3; // MIB_IPPROTO_NETMGMT
            row.Immortal=0;
            row.ValidLifetime=LifetimeSeconds;
            row.PreferredLifetime=LifetimeSeconds;
            uint result=CreateIpForwardEntry2(in row);
            if(result==0) {
                var saved=row;
                if(GetIpForwardEntry2(ref saved)==0)row=saved;
                created=row;
            }
            return result;
        }
        public uint RemoveOwned(uint index,IPAddress peer) {
            if(created is not {} saved||index!=saved.Index||!peer.Equals(saved.Destination.ToIp()))return 0;
            var found=saved;
            uint error=GetIpForwardEntry2(ref found);
            if(error==1168)return 0; // route expired / already removed
            if(error!=0)return error;
            // Do not remove a route that an administrator or VPN changed independently.
            if(found.Prefix!=32||found.Metric!=saved.Metric||found.Protocol!=saved.Protocol||
               found.Luid!=saved.Luid||found.Immortal!=saved.Immortal||found.Origin!=saved.Origin||
               found.ValidLifetime>saved.ValidLifetime)return 0;
            error=DeleteIpForwardEntry2(in found);
            return error==1168?0:error;
        }
    }
}
