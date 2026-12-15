using System.Globalization;

namespace EldenRingLauncher;

internal enum CardNetworkTone { Offline, Waiting, Connected, Missing }
internal enum CardLanScan { Idle, Searching, Missing, Reachable }

internal readonly record struct CardNetworkStatus(string Text,CardNetworkTone Tone,string? Hint=null)
{
    internal static CardNetworkStatus Solo=>new("Соло-игра",CardNetworkTone.Offline);
    internal static CardNetworkStatus NotSelected=>new("Кооп: сеть не выбрана",CardNetworkTone.Offline);
    private const string LanHint="Доступность второго лаунчера, не вход в игровой мир. Метка «Хост» берётся из настроек этой машины.";

    internal static CardNetworkStatus Resolve(bool solo,bool preferLan,CardLanScan lan,int lanPeers,
        bool easyTier,bool rosterReady,int easyTierPeers,double? ping,bool host=false) {
        if(solo)return Solo;
        if(preferLan||!easyTier&&lan!=CardLanScan.Idle) {
            if(lan==CardLanScan.Reachable&&lanPeers>0)
                return new((host?"LAN: Хост · ":"LAN: подключено · ")+Players(lanPeers),CardNetworkTone.Connected,LanHint);
            if(lan==CardLanScan.Missing)return new("LAN: игроков нет",CardNetworkTone.Missing,LanHint);
            if(lan==CardLanScan.Searching)return new("LAN: поиск игроков...",CardNetworkTone.Waiting,LanHint);
            return NotSelected;
        }
        if(!easyTier)return NotSelected;
        if(!rosterReady||easyTierPeers<=0)return new("EasyTier: ожидание игроков",CardNetworkTone.Waiting);
        string latency=ping is double ms&&double.IsFinite(ms)&&ms>=0?
            Math.Round(ms,MidpointRounding.AwayFromZero).ToString("0",CultureInfo.InvariantCulture)+" мс":"пинг измеряется…";
        return new("EasyTier: "+Players(easyTierPeers)+" · "+latency,CardNetworkTone.Connected,
            "Число других участников в комнате. Пинг по текущим измерениям EasyTier Game.");
    }

    private static string Players(int count) {
        var last=count%10;var tens=count%100;
        string form=tens is >=11 and <=14?"игроков":last==1?"игрок":last is >=2 and <=4?"игрока":"игроков";
        return count.ToString(CultureInfo.InvariantCulture)+" "+form;
    }
}
