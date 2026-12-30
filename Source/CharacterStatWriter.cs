using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace EldenRingLauncher;

internal static partial class CharacterSaveStore {
    private const int StatSaveStart=0x300,StatSaveBlock=0x280010,StatSaveSummary=0x19003A0;
    private static uint StatU32(ReadOnlySpan<byte> b,int at)=>BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
    private static ulong StatU64(ReadOnlySpan<byte> b,int at)=>BinaryPrimitives.ReadUInt64LittleEndian(b[at..]);
    private static (int Stats,int Hash) StatOffsets(ReadOnlySpan<byte> body,ulong account) {
        uint version=StatU32(body,0);
        if(version is not (251 or 252 or 262))throw new IOException("Версия персонажа не подтверждена для записи характеристик.");
        int pgd=0x20;
        for(int i=0;i<5120;i++){
            uint h=StatU32(body,pgd);
            pgd+=h==0?8:(h>>28) switch{8=>21,9=>16,12=>8,_=>throw new IOException("Неизвестная структура инвентаря.")};
        }
        // Fixed layout only for these revisions. World sections remain size-prefixed;
        // never locate a writable hash by searching for bytes that happen to match.
        int p=checked(CharacterQuestProgress.LocateFlagBlock(body)+0x1BF99F+1);
        for(int i=0;i<5;i++){
            if(p<0||p>body.Length-4)throw new IOException("Усечены данные мира.");
            uint len=StatU32(body,p);
            if(len>(i<2?0x10000u:0x100000u)||len>body.Length-p-4)throw new IOException("Неизвестный размер данных мира.");
            p=checked(p+4+(int)len);
        }
        p=checked(p+0x3D+2+4+4+4+1);
        if(p>body.Length-0x20100||StatU32(body,p)!=2)throw new IOException("Не подтверждён блок NetMan.");
        p+=0x20004+0xC;
        if(StatU32(body,p)>23||StatU32(body,p+4)>59||StatU32(body,p+8)>59)
            throw new IOException("Не подтверждён блок времени.");
        p+=0xC;
        uint baseVersion=StatU32(body,p);
        if(baseVersion==0||baseVersion>version||StatU32(body,p+4)!=baseVersion||
            StatU32(body,p+8)>1||StatU32(body,p+12)!=0||StatU64(body,p+16)!=account)
            throw new IOException("Не подтверждены версия и SteamID в хвосте персонажа.");
        p+=0x10+8+0x20+0x32;
        var data=body.Slice(pgd,0x1B0);
        Span<byte> klass=stackalloc byte[4];klass.Clear();klass[0]=data[0xB7];
        if(StatU32(body,p)!=CharacterStatIntegrity.ValueHash(data.Slice(0x60,4))||
           StatU32(body,p+4)!=CharacterStatIntegrity.AttributeHash(data)||
           StatU32(body,p+8)!=CharacterStatIntegrity.ValueHash(klass)||
           StatU32(body,p+0xC)!=CharacterStatIntegrity.ValueHash(data.Slice(0xB8,1))||
           StatU32(body,p+0x14)!=CharacterStatIntegrity.ValueHash(data.Slice(0x64,4))||
           StatU32(body,p+0x18)!=CharacterStatIntegrity.ValueHash(data.Slice(0x68,4)))
            throw new IOException("Внутренние контрольные суммы параметров персонажа не совпали.");
        return(pgd+CharacterStatIntegrity.AttributeOffset,p+4);
    }
    private static (int Stats,int Hash,int Slot) VerifiedStatOffsets(byte[] data,string account,int index) {
        if(index is <1 or >10||data.Length!=0x1BA03D0||!CharacterSaveStore.Account(account)||
           StatU64(data,StatSaveSummary+20)!=ulong.Parse(account,CultureInfo.InvariantCulture))
            throw new IOException("Формат или владелец сохранения не подтверждены для записи характеристик.");
        int start=StatSaveStart+(index-1)*StatSaveBlock;
        uint summaryVersion=StatU32(data,StatSaveSummary+16),slotVersion=StatU32(data,start+16);
        // Keep mutually confirmed summary and character revisions; 262 uses
        // the same guarded sections on the checked ordinary .co2/.voice saves.
        if(!((summaryVersion==252&&slotVersion is 251 or 252)||(summaryVersion==262&&slotVersion==262)))
            throw new IOException("Версии сводки и персонажа не подтверждены для записи характеристик.");
        var (stats,hash)=StatOffsets(data.AsSpan(start+16,StatSaveBlock-16),ulong.Parse(account,CultureInfo.InvariantCulture));
        return(start+16+stats,start+16+hash,start);
    }
    private static string StatEditFile(string account,string slot,string? root) {
        if(slot is not ("co2" or "voice"))throw new IOException("Запись статов разрешена только в подтверждённые .co2/.voice. Steam и ERR защищены.");
        return SlotFile(AccountPath(root??CoopSaveImport.SavesRoot,account),slot,true);
    }
    internal static string StatEditToken(string account,string slot,CharacterStatPreview.Snapshot hero,string? root=null) {
        string path=StatEditFile(account,slot,root);
        _=new VanillaStatBudget(hero);
        using var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        var actual=CharacterStatPreview.Read(path,hero.Slot);
        if(actual.Name!=hero.Name||actual.Level!=hero.Level||actual.Archetype!=hero.Archetype||!actual.Values.SequenceEqual(hero.Values))
            throw new IOException("Сохранение изменилось после чтения персонажа.");
        var bytes=Disk.ReadBytes(path,0x1BA03D0);
        _=VerifiedStatOffsets(bytes,account,hero.Slot);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }
    internal sealed record StatSaveResult(string Message,string? Before=null,string? After=null);
    internal static StatSaveResult SaveStats(string account,string slot,int index,string token,int[] desired,CancellationToken ct,
        string? root=null,string? backups=null,Action? closed=null) {
        (closed??=Closed)();
        string path=StatEditFile(account,slot,root);
        if(token.Length!=64||!token.All(Uri.IsHexDigit)||desired.Length!=8)
            throw new IOException("Недопустимый запрос перераспределения.");
        using var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        var bytes=Disk.ReadBytes(path,0x1BA03D0);
        string digest=Convert.ToHexString(SHA256.HashData(bytes));
        if(!ConflictValidator.Match(token,digest))throw new IOException("Сохранение изменилось. Перечитайте персонажа.");
        var previous=CharacterStatPreview.Read(path,index);
        var floor=new VanillaStatBudget(previous);
        if(desired.Where((x,i)=>x<floor.Floor(i)||x>99).Any()||desired.Sum()!=previous.Values.Sum())
            throw new IOException("Нарушена сумма характеристик или минимум класса.");
        if(!desired.Take(3).SequenceEqual(previous.Values.Take(3)))
            throw new IOException("Жизненная сила, Интеллект и Стойкость не записываются: не подтверждён перерасчёт производных HP/FP/выносливости.");
        if(desired.SequenceEqual(previous.Values))return new("Характеристики не изменились.");
        var (stats,hash,start)=VerifiedStatOffsets(bytes,account,index);
        string previousSlotDigest=Convert.ToHexString(bytes.AsSpan(start,16));
        var snapshot=Snapshot(account,backups??BackupRoot,"stats-1to1",new[]{path,path+".bak"},ct,(path,digest));
        for(int i=0;i<8;i++)BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(stats+4*i),(uint)desired[i]);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(hash),CharacterStatIntegrity.AttributeHash(bytes.AsSpan(stats-CharacterStatIntegrity.AttributeOffset,0x60)));
        MD5.HashData(bytes.AsSpan(start+16,StatSaveBlock-16),bytes.AsSpan(start,16));
        string staged=path+".elden-stats-"+Guid.NewGuid().ToString("N");Disk.Check(staged);
        try {
            using(var output=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(bytes);output.Flush(true);}
            var check=CharacterStatPreview.Read(staged,index);
            if(check.Name!=previous.Name||check.Level!=previous.Level||check.Archetype!=previous.Archetype||!check.Values.SequenceEqual(desired))
                throw new IOException("Не удалось подтвердить новые характеристики и исходный уровень.");
            var confirmed=Disk.ReadBytes(staged,0x1BA03D0);
            _=VerifiedStatOffsets(confirmed,account,index);
            if(!confirmed.AsSpan().SequenceEqual(bytes))throw new IOException("Временная копия изменилась.");
            closed();ct.ThrowIfCancellationRequested();Disk.Check(path);
            if(!ConflictValidator.Match(digest,ConflictValidator.Hash(path,ct)))throw new IOException("Сейв изменился после резервирования.");
            File.Replace(staged,path,null);
            return new("Характеристики записаны 1 к 1. Резервная копия: "+Path.GetFileName(snapshot)+".",
                previousSlotDigest,Convert.ToHexString(bytes.AsSpan(start,16)));
        }finally{if(File.Exists(staged))File.Delete(staged);}
    }
}
