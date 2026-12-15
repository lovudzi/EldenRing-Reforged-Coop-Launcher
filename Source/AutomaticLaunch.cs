using System.Net;
namespace EldenRingLauncher;

internal enum LaunchTransport { Solo, SteamCoop, EasyTier, Lan }
internal readonly record struct AutoLaunchDecision(LaunchTransport Transport,CardNetworkStatus Network,IPAddress? Peer=null,bool WaitForLan=false)
{
    internal static AutoLaunchDecision Determine(bool coop,bool easyTier,bool rosterReady,int tierPeers,double? ping,
        CardLanScan lan,int lanPeers,IPAddress? peer,bool host=false) {
        if(!coop)return new(LaunchTransport.Solo,CardNetworkStatus.Solo);
        if(easyTier)return new(LaunchTransport.EasyTier,CardNetworkStatus.Resolve(false,false,CardLanScan.Idle,0,true,rosterReady,tierPeers,ping));
        if(lan==CardLanScan.Reachable&&lanPeers>0&&peer is not null)
            return new(LaunchTransport.Lan,CardNetworkStatus.Resolve(false,true,lan,lanPeers,false,false,0,null,host),peer);
        return new(LaunchTransport.SteamCoop,CardNetworkStatus.Resolve(false,true,
            lan==CardLanScan.Reachable?CardLanScan.Missing:lan,0,false,false,0,null),WaitForLan:lan==CardLanScan.Searching);
    }
    internal LauncherConfig Apply(LauncherConfig saved,bool trade)=>saved with {
        // User-selected mods and the stored game mode are left intact.
        Mode=Transport==LaunchTransport.Lan?LaunchMode.ModEngine3:saved.Mode,
        ExperimentalLan=Transport==LaunchTransport.Lan,
        ExperimentalTrade=trade&&Transport!=LaunchTransport.Solo,
        LanPeer=Transport==LaunchTransport.Lan?Peer?.ToString():null
    };
}
