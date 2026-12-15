namespace EldenRingLauncher;

internal sealed record TierProbe(RoomSnapshot Snapshot, string? Issue=null) {
    internal static TierProbe Pending=>new(RoomSnapshot.Offline,"EasyTier Game ещё запускает локальный сервис.");
}

// A single failed CLI probe is not a disconnect. Never reuse stale peers for sending.
internal sealed class RoomConnection {
    internal RoomSnapshot View {get;private set;}=RoomSnapshot.Offline;
    internal bool Refreshing {get;private set;}
    private int misses;
    internal void Update(RoomSnapshot snapshot) {
        if(snapshot.Ready) {
            View=snapshot;misses=0;Refreshing=false;return;
        }
        if(View.Ready&&++misses<3){Refreshing=true;return;}
        View=RoomSnapshot.Offline;Refreshing=false;misses=0;
    }
    internal void Reset(){View=RoomSnapshot.Offline;Refreshing=false;misses=0;}
    internal static string Status(RoomSnapshot current,bool refreshing,bool hosting,bool chatReady,bool timedOut,string? issue) {
        if(refreshing)return "Проверяю связь. Список игроков обновится автоматически.";
        if(current.Ready) {
            if(current.Peers.Count==0)return hosting?"Комната открыта. Ожидаю друзей.":
                "Адаптер готов, но других игроков не видно. Проверьте код комнаты или попросите друга открыть её.";
            return chatReady?"Комната подключена.":"Комната подключена, но чат недоступен.";
        }
        return timedOut?(issue??"У адаптера нет IP комнаты. Проверьте подключение к интернету."):"Подключаю игровой адаптер…";
    }
    // Return only fixed, safe text. EasyTier output can contain room credentials.
    internal static string? Explain(string? output) {
        if(string.IsNullOrWhiteSpace(output))return null;
        bool Has(string term)=>output.Contains(term,StringComparison.OrdinalIgnoreCase);
        if(Has("wintun")||Has("windivert"))
            return "EasyTier Game сообщил об ошибке драйвера WinTUN или WinDivert. Проверьте комплект драйверов и разрешение Windows.";
        if(Has("access is denied")||Has("permission denied"))
            return "Windows отказала EasyTier в доступе. Проверьте разрешение на запуск адаптера.";
        if(Has("address already in use")||Has("10048"))
            return "Локальный порт EasyTier занят. Выйдите из комнаты и подключитесь снова.";
        if(Has("connection refused")||Has("10061"))
            return "Локальный сервис EasyTier Game не отвечает. Выйдите из комнаты и подключитесь снова.";
        return null;
    }
}
