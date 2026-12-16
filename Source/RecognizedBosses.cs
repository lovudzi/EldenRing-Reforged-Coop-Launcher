namespace EldenRingLauncher;

/// <summary>Fixed, curated vanilla victory flags. These are defeat bits, not flags granting rewards.</summary>
internal static class RecognizedBosses {
    internal sealed record Result(string Slot,int? Defeated,int CheckedCount,string? Reason);
    // Selected base-game/DLC encounters; bit offsets use the MIT eventflag_bst
    // block map pinned at f73952af6592004d3bb8e10118005341a7cac8c2.
    private static readonly (int Flag,int Byte,int Mask)[] Checks=[
        (14000800,1409350,128),
        (13000800,1405975,128),
        (20010800,1553350,128),
        (1252520800,1747975,128),
        (2054390800,787600,128),
        (19000800,1426225,128),
        (11000850,1387981,32),
        (11000800,1387975,128),
        (15000800,1412725,128),
        (1252380800,1710850,128),
        (21010800,1557850,128),
        (10000850,1383481,32),
        (10000800,1383475,128),
        (12050800,1400350,128),
        (16000800,1416100,128),
    ];
    internal static int Count(ReadOnlySpan<byte> flags) {
        if(flags.Length!=CharacterQuestProgress.FlagBytes)throw new IOException("Не подтверждён размер блока флагов.");
        int n=0;
        foreach(var x in Checks)if((flags[x.Byte]&x.Mask)!=0)n++;
        return n;
    }

    internal static Result Read(string path,string slot,CharacterSaveFormat.Entry[] entries) {
        if(slot is not ("sl2" or "co2" or "voice"))
            return new(slot,null,Checks.Length,"Для сейвов Reforged флаги боссов не подтверждены.");
        var occupied=entries.Where(x=>x.Active).Take(2).ToArray();
        if(occupied.Length!=1)
            return new(slot,null,Checks.Length,occupied.Length==0?"Нет подтверждённого сохранения.":"Несколько героев в сейве: активного определить нельзя.");
        try {
            Disk.Check(path);
            var stat=new FileInfo(path);
            var before=(stat.LastWriteTimeUtc,stat.Length);
            using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            var hero=CharacterSaveFormat.Read(file)[occupied[0].Index-1];
            if(hero!=occupied[0])throw new IOException("Сохранение изменилось при чтении.");
            var defeated=Count(CharacterQuestProgress.ReadCheckedFlags(file,hero));
            stat.Refresh();
            if(!stat.Exists||before!=(stat.LastWriteTimeUtc,stat.Length))throw new IOException("Сохранение изменилось при чтении.");
            return new(slot,defeated,Checks.Length,null);
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is OverflowException){
            return new(slot,null,Checks.Length,"Флаги боссов в этом сохранении не подтверждены.");
        }
    }
}
