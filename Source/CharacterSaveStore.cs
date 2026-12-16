using System.Globalization;
namespace EldenRingLauncher;

internal static partial class CharacterSaveStore {
    internal static readonly string[] Slots=["sl2","err","errcoop","errlocal","co2","voice"];
    internal static string BackupRoot=>Path.Combine(Workspace.Root,"_backup_saves");
    internal static string Title(string slot)=>slot switch {
        "sl2"=>"Steam оригинал (.sl2) · защищено от записи", "err"=>"Reforged соло (.err)", 
        "errcoop"=>"Reforged внешний кооп (.errcoop)", "errlocal"=>"Кооп в папке Reforged (.errlocal)",
        "co2"=>"Обычный Seamless (.co2)", "voice"=>"Только озвучка (.voice)", _=>slot
    };
    internal sealed record SlotInfo(string Slot,string Path,DateTime? Changed) {
        public override string ToString()=>Title(Slot)+" · "+(Changed?.ToLocalTime().ToString("g",CultureInfo.CurrentCulture)??"пусто");
    }
    internal sealed record History(string Label,string Archive,string[] Slots) {
        public override string ToString()=>Label+" · "+string.Join(", ",Slots.Select(x=>"."+x));
    }
    internal static bool Account(string s)=>ulong.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out ulong n)&&
        s.Length==17&&n is >76561197960265728UL and <=76561202255233023UL;
    internal static string[] Accounts(string? root=null) {
        root??=CoopSaveImport.SavesRoot;Disk.Check(root);
        return Directory.Exists(root)?Directory.EnumerateDirectories(root,"*",new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint})
            .Select(Path.GetFileName).OfType<string>().Where(Account).Order().ToArray():[];
    }
    private static string AccountPath(string root,string account) {
        if(!Account(account))throw new IOException("Некорректный профиль Steam.");
        string p=Path.Combine(root,account);Disk.Check(p);return p;
    }
    private static string SlotFile(string folder,string slot,bool write=false) {
        if(!Slots.Contains(slot,StringComparer.Ordinal)||write&&slot=="sl2")
            throw new IOException("Steam .sl2 защищён от записи. Выберите модовый слот.");
        string file=Path.Combine(folder,"ER0000."+slot);Disk.Check(file);return file;
    }
    internal static SlotInfo[] Inventory(string account,string? root=null) {
        var folder=AccountPath(root??CoopSaveImport.SavesRoot,account);
        return Slots.Select(slot=>{var p=SlotFile(folder,slot);return new SlotInfo(slot,p,File.Exists(p)?File.GetLastWriteTimeUtc(p):null);}).ToArray();
    }
    internal static History[] Backups(string account,string? root=null) {
        string p=AccountPath(root??BackupRoot,account);
        if(!Directory.Exists(p))return [];
        return Directory.EnumerateDirectories(p,"*",new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint})
            .Where(x=>!x.EndsWith(".partial",StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(Directory.GetLastWriteTimeUtc).Take(100)
            .Select(x=>new History(Directory.GetLastWriteTime(x).ToString("g",CultureInfo.CurrentCulture)+" · "+Path.GetFileName(x).Split('-')[0],
                x,Slots.Skip(1).Where(s=>Disk.FileOk(SlotFile(x,s))).ToArray())).Where(x=>x.Slots.Length>0).Take(10).ToArray();
    }
    private static void Closed() {if(GameLauncher.GameRunning())throw new IOException("Сначала полностью закройте Elden Ring.");}
    private static string Snapshot(string account,string backupRoot,string reason,IEnumerable<string> paths,CancellationToken ct,
        params (string File, string Hash)[] expected) {
        var folder=AccountPath(backupRoot,account);
        string target=Path.Combine(folder,reason+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N"));
        string stage=target+".partial";
        Disk.Check(stage);Directory.CreateDirectory(stage);
        try {
            foreach(var input in paths.Distinct(SignatureIndex.Cmp)) {
                if(!File.Exists(input))continue;
                string hash=expected.FirstOrDefault(e=>SignatureIndex.Eq(e.File,input)).Hash??ConflictValidator.Hash(input,ct);
                string dest=Path.Combine(stage,Path.GetFileName(input));
                Disk.Copy(input,dest,ct);
                if(!ConflictValidator.Match(hash,ConflictValidator.Hash(dest,ct)))throw new IOException("Не удалось подтвердить резервную копию.");
                File.SetLastWriteTimeUtc(dest,File.GetLastWriteTimeUtc(input));
            }
            ct.ThrowIfCancellationRequested();Directory.Move(stage,target);return target;
        }finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
    }
    private static string Replace(string source,string target,string id,string backups,string reason,CancellationToken ct,Action closed,bool copyOriginal) {
        if(!Disk.FileOk(source))throw new IOException("Исходное сохранение не найдено.");
        var incoming=ConflictValidator.Hash(source,ct);
        string? existing=File.Exists(target)?ConflictValidator.Hash(target,ct):null;
        if(existing!=null&&ConflictValidator.Match(incoming,existing))return "Слоты уже совпадают. Запись не требовалась.";
        string backup=Snapshot(id,backups,reason,copyOriginal?[source,target,target+".bak"]:[target,target+".bak"],ct);
        if(copyOriginal&&!ConflictValidator.Match(incoming,ConflictValidator.Hash(Path.Combine(backup,Path.GetFileName(source)),ct)))
            throw new IOException("Исходник изменился до завершения резервирования.");
        string temp=target+".elden-"+Guid.NewGuid().ToString("N");
        string? oldBak=null;
        try {
            Disk.Copy(source,temp,ct);
            if(!ConflictValidator.Match(incoming,ConflictValidator.Hash(temp,ct))||existing!=null&&
                (!Disk.FileOk(target)||!ConflictValidator.Match(existing,ConflictValidator.Hash(target,ct))||
                !ConflictValidator.Match(existing,ConflictValidator.Hash(Path.Combine(backup,Path.GetFileName(target)),ct))))
                throw new IOException("Сохранение изменилось при копировании. Запись остановлена.");
            File.SetLastWriteTimeUtc(temp,File.GetLastWriteTimeUtc(source));
            closed();ct.ThrowIfCancellationRequested();
            Disk.Check(target+".bak");
            if(File.Exists(target+".bak")){oldBak=temp+".oldbak";File.Move(target+".bak",oldBak);}
            try {
                if(existing is null)File.Move(temp,target,overwrite:false);
                else File.Replace(temp,target,null);
            }catch {
                if(oldBak!=null)File.Move(oldBak,target+".bak",overwrite:false);
                throw;
            }
            if(oldBak!=null)File.Delete(oldBak);
            return "Сохранение применено; предыдущие файлы в "+Path.GetFileName(backup)+".";
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static string Restore(string account,string slot,string archive,CancellationToken ct,string? root=null,string? backups=null,Action? closed=null) {
        (closed??=Closed)();
        backups??=BackupRoot;
        var target=SlotFile(AccountPath(root??CoopSaveImport.SavesRoot,account),slot,true);
        archive=Path.TrimEndingDirectorySeparator(Disk.Full(archive));Disk.Check(archive);
        if(!SignatureIndex.Eq(Path.GetDirectoryName(archive),AccountPath(backups,account))||archive.EndsWith(".partial",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Резервная копия должна принадлежать тому же профилю.");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        return Replace(SlotFile(archive,slot),target,account,backups,"restore",ct,closed,false);
    }
    internal static string DeleteCharacter(string account,string slot,CharacterSaveFormat.Entry selected,CancellationToken ct,
        string? root=null,string? backups=null,Action? closed=null) {
        (closed??=Closed)();
        if(slot is not ("co2" or "voice"))throw new IOException("Удаление ячейки подтверждено только для обычных модовых слотов (.co2/.voice); .sl2 и ERR защищены.");
        if(selected.Index is <1 or >10||!selected.Active)throw new IOException("Выберите занятую ячейку.");
        var target=SlotFile(AccountPath(root??CoopSaveImport.SavesRoot,account),slot,true);
        const int start=0x300,block=0x280010,summary=start+10*block,summaryLength=0x60010;
        int offset=start+(selected.Index-1)*block;
        int flag=0x1901D04+selected.Index-1,profile=0x1901D0E+(selected.Index-1)*0x24C;
        string ReadHash(string path)=>ConflictValidator.Hash(path,ct);
        // Keep a read handle that denies ordinary writes until atomic replacement.
        using var locked=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        var original=CharacterSaveFormat.Read(target,verifyActive:true);
        if(original[selected.Index-1]!=selected)throw new IOException("Персонаж изменился. Перечитайте список перед удалением.");
        _=CharacterStatPreview.Read(target,selected.Index);
        byte[] source=new byte[locked.Length];locked.ReadExactly(source);
        uint commonVersion=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(summary+16));
        uint slotVersion=System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(offset+16));
        if(commonVersion!=252||slotVersion is not (251 or 252))
            throw new IOException("Эта версия поддерживается для просмотра, но не подтверждена для удаления персонажа.");
        if(System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(source.AsSpan(summary+20))!=
            ulong.Parse(account,CultureInfo.InvariantCulture))throw new IOException("SteamID в сохранении не совпадает с выбранным профилем.");
        string originalHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source));
        var backup=Snapshot(account,backups??BackupRoot,"character-delete",new[]{target,target+".bak"},ct,(target,originalHash));
        string staged=target+".elden-edit-"+Guid.NewGuid().ToString("N");Disk.Check(staged);
        try {
            source.AsSpan(offset+16,block-16).Clear();
            System.Security.Cryptography.MD5.HashData(source.AsSpan(offset+16,block-16),source.AsSpan(offset,16));
            source[flag]=0;source.AsSpan(profile,0x24C).Clear();
            System.Security.Cryptography.MD5.HashData(source.AsSpan(summary+16,summaryLength-16),source.AsSpan(summary,16));
            using(var output=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(source);output.Flush(true);}
            var check=CharacterSaveFormat.Read(staged,verifyActive:true);
            if(check[selected.Index-1].Active||check.Where((_,i)=>i!=selected.Index-1)
                .Where((x,i)=>x!=original[i<selected.Index-1?i:i+1]).Any()||
                !ConflictValidator.Match(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source)),ReadHash(staged)))
                throw new IOException("Не удалось подтвердить остальные ячейки после подготовки.");
            closed();ct.ThrowIfCancellationRequested();Disk.Check(target);
            if(!ConflictValidator.Match(originalHash,ReadHash(target)))throw new IOException("Файл изменился после резервирования; запись отменена.");
            File.Replace(staged,target,null);
            return "Персонаж удалён; резервная копия: "+Path.GetFileName(backup)+".";
        }finally{if(File.Exists(staged))File.Delete(staged);}
    }
    internal static bool CanTransferHero(string sourceSlot,string targetSlot)=>
        sourceSlot is "sl2" or "co2" or "voice" && targetSlot is "co2" or "voice" && sourceSlot!=targetSlot;

    internal sealed record HeroTransferResult(string Message,string Digest,int DestinationIndex);
    internal static HeroTransferResult TransferHero(string account,string sourceSlot,string targetSlot,CharacterSaveFormat.Entry hero,
        int destinationIndex,CancellationToken ct,string? root=null,string? backups=null,Action? closed=null) =>
        TransferCore(account,sourceSlot,targetSlot,hero,destinationIndex,ct,root,backups,closed,null,null,null,null);

    internal static HeroTransferResult SyncLinkedHero(string account,string sourceSlot,string targetSlot,
        CharacterSaveFormat.Entry sourceHero,CharacterSaveFormat.Entry destinationHero,string sourceDigest,string destinationDigest,
        CancellationToken ct,string? root=null,string? backups=null,Action? closed=null,PrincipalStatEdit? edit=null) {
        if(sourceSlot is not ("co2" or "voice")||targetSlot is not ("co2" or "voice")||sourceSlot==targetSlot||
            !destinationHero.Active||destinationHero.Index is <1 or >10||
            sourceDigest?.Length!=32||destinationDigest?.Length!=32||
            !sourceDigest.All(char.IsAsciiHexDigit)||!destinationDigest.All(char.IsAsciiHexDigit))
            throw new IOException("Автосинхронизация требует подтверждённую связь двух обычных модовых ячеек.");
        return TransferCore(account,sourceSlot,targetSlot,sourceHero,destinationHero.Index,ct,root,backups,closed,
            destinationHero,sourceDigest,destinationDigest,edit);
    }

    private static HeroTransferResult TransferCore(string account,string sourceSlot,string targetSlot,CharacterSaveFormat.Entry hero,
        int destinationIndex,CancellationToken ct,string? root,string? backups,Action? closed,
        CharacterSaveFormat.Entry? expectedDestination,string? sourceDigest,string? destinationDigest,PrincipalStatEdit? edit) {
        (closed??=Closed)();
        if(!CanTransferHero(sourceSlot,targetSlot))throw new IOException(
            "Перенос одного героя доступен из Steam, обычного коопа или озвучки в обычный кооп или озвучку. ERR и запись в Steam не поддерживаются.");
        if(!hero.Active||hero.Index is <1 or >10||destinationIndex is <0 or >10)
            throw new IOException("Выберите занятую исходную и пустую целевую ячейки.");
        var folder=AccountPath(root??CoopSaveImport.SavesRoot,account);
        var source=SlotFile(folder,sourceSlot);
        var target=SlotFile(folder,targetSlot,true);
        if(!Disk.FileOk(target))throw new IOException("Сначала создайте сохранение в целевом режиме игры.");
        const int start=0x300,block=0x280010,summary=start+10*block,summaryLength=0x60010,profileSize=0x24C;
        const int flags=0x1901D04,profiles=0x1901D0E;
        using var origin=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var locked=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        var beforeSource=CharacterSaveFormat.Read(source,verifyActive:true);
        var beforeTarget=CharacterSaveFormat.Read(target,verifyActive:true);
        if(destinationIndex==0)destinationIndex=Array.FindIndex(beforeTarget,x=>!x.Active)+1;
        if(destinationIndex==0)throw new IOException("В целевом сохранении нет свободных ячеек.");
        var existing=beforeTarget[destinationIndex-1];
        if(beforeSource[hero.Index-1]!=hero||(expectedDestination is null?existing.Active:existing!=expectedDestination))
            throw new IOException(expectedDestination is null?"Исходный герой изменился или целевая ячейка занята.":"Связанная ячейка не соответствует подтверждённому выбору.");
        var sourceStats=CharacterStatPreview.Read(source,hero.Index);
        if(expectedDestination is not null) {
            var targetStats=CharacterStatPreview.Read(target,destinationIndex);
            bool edited=sourceDigest is not null&&destinationDigest is not null&&PrincipalSaveSync.MatchesEdit(edit,
                sourceSlot,hero.Index,hero.Seconds,sourceDigest,existing.Seconds,destinationDigest);
            if(hero.Name!=existing.Name||sourceStats.Archetype!=targetStats.Archetype||(hero.Seconds<=existing.Seconds&&!edited)||
                beforeSource.Count(x=>x.Active&&x.Name==hero.Name)!=1||beforeTarget.Count(x=>x.Active&&x.Name==hero.Name)!=1)
                throw new IOException("Не подтверждены уникальное имя, класс и более свежий прогресс связанного героя.");
        }
        byte[] from=new byte[origin.Length],to=new byte[locked.Length];
        origin.ReadExactly(from);locked.ReadExactly(to);
        uint V(byte[] bytes,int index)=>System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(index));
        ulong Owner(byte[] bytes)=>System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(summary+20));
        int fromOffset=start+(hero.Index-1)*block,toOffset=start+(destinationIndex-1)*block;
        if(expectedDestination is not null&&(!string.Equals(sourceDigest,Convert.ToHexString(from.AsSpan(fromOffset,16)),StringComparison.OrdinalIgnoreCase)||
            !string.Equals(destinationDigest,Convert.ToHexString(to.AsSpan(toOffset,16)),StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Подтверждённая связанная ячейка изменилась во время синхронизации.");
        var id=ulong.Parse(account,CultureInfo.InvariantCulture);
        if(Owner(from)!=id||Owner(to)!=id)throw new IOException("Оба файла должны принадлежать выбранному аккаунту Steam.");
        if(V(from,summary+16)!=252||V(to,summary+16)!=252||V(from,fromOffset+16) is not (251 or 252))
            throw new IOException("Версия сохранений не подтверждена для переноса одного героя.");
        if(!from.AsSpan(summary+summaryLength).SequenceEqual(to.AsSpan(summary+summaryLength)))
            throw new IOException("Данные калибровок в сохранениях различаются. Перенос героя остановлен.");
        string Digest(byte[] bytes)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var original=Digest(to);
        var backup=Snapshot(account,backups??BackupRoot,expectedDestination is null?"character-transfer":"hero-sync",new[]{target,target+".bak"},ct,(target,original));
        string staged=target+".elden-transfer-"+Guid.NewGuid().ToString("N");Disk.Check(staged);
        try {
            from.AsSpan(fromOffset,block).CopyTo(to.AsSpan(toOffset,block));
            from.AsSpan(profiles+(hero.Index-1)*profileSize,profileSize).CopyTo(to.AsSpan(profiles+(destinationIndex-1)*profileSize,profileSize));
            to[flags+destinationIndex-1]=1;
            System.Security.Cryptography.MD5.HashData(to.AsSpan(summary+16,summaryLength-16),to.AsSpan(summary,16));
            using(var output=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(to);output.Flush(true);}
            var published=CharacterSaveFormat.Read(staged,verifyActive:true);
            var expected=beforeTarget.ToArray();expected[destinationIndex-1]=hero with {Index=destinationIndex};
            if(!published.SequenceEqual(expected)||!ConflictValidator.Match(Digest(to),ConflictValidator.Hash(staged,ct)))
                throw new IOException("Проверка нового сохранения не пройдена.");
            _=CharacterStatPreview.Read(staged,destinationIndex);
            closed();ct.ThrowIfCancellationRequested();Disk.Check(target);
            if(!ConflictValidator.Match(original,ConflictValidator.Hash(target,ct)))throw new IOException("Целевой файл изменился после резервирования; запись отменена.");
            File.Replace(staged,target,null);
            return new((expectedDestination is null?"Герой скопирован в ячейку ":"Прогресс героя обновлён в ячейке ")+destinationIndex+" без изменений класса и предметов. Копия прежнего сохранения: "+Path.GetFileName(backup)+".",
                Convert.ToHexString(from.AsSpan(fromOffset,16)),destinationIndex);
        }finally{if(File.Exists(staged))File.Delete(staged);}
    }

    internal static string Clear(string account,string slot,CancellationToken ct,string? root=null,string? backups=null,Action? closed=null) {
        (closed??=Closed)();
        var target=SlotFile(AccountPath(root??CoopSaveImport.SavesRoot,account),slot,true);
        string[] live=new[]{target,target+".bak"}.Where(File.Exists).ToArray();
        if(live.Length==0)return "Этот слот уже пуст.";
        var hashes=live.Select(x=>(File:x,Hash:ConflictValidator.Hash(x,ct))).ToArray();
        var backup=Snapshot(account,backups??BackupRoot,"clear",live,ct,hashes);
        string parked=Path.Combine(Path.GetDirectoryName(target)!,".elden-cleared-"+Guid.NewGuid().ToString("N"));
        Disk.Check(parked);Directory.CreateDirectory(parked);
        var moved=new List<string>();
        try {
            closed();ct.ThrowIfCancellationRequested();
            foreach(var (file,hash) in hashes) {
                if(!ConflictValidator.Match(hash,ConflictValidator.Hash(file,ct)))throw new IOException("Сохранение изменилось; очистка остановлена.");
                File.Move(file,Path.Combine(parked,Path.GetFileName(file)),overwrite:false);
                moved.Add(file);
            }
        }catch {
            foreach(var old in moved.AsEnumerable().Reverse())File.Move(Path.Combine(parked,Path.GetFileName(old)),old,overwrite:false);
            throw;
        }
        foreach(var old in moved)File.Delete(Path.Combine(parked,Path.GetFileName(old)));
        Directory.Delete(parked);
        return "Слот очищен; можно восстановить из "+Path.GetFileName(backup)+".";
    }
    internal static string? PullNewest(string account,string targetSlot,CancellationToken ct,string? root=null,string? backups=null,Action? closed=null) {
        (closed??=Closed)();
        var folder=AccountPath(root??CoopSaveImport.SavesRoot,account);
        var target=SlotFile(folder,targetSlot,true);
        string[] family=targetSlot is "err" or "errcoop" or "errlocal"?["err","errcoop","errlocal"]:["co2","voice"];
        var candidates=family.Select(s=>SlotFile(folder,s)).Where(Disk.FileOk)
            .Select(p=>(Path:p,When:File.GetLastWriteTimeUtc(p))).OrderByDescending(x=>x.When).ToArray();
        if(candidates.Length==0||SignatureIndex.Eq(candidates[0].Path,target))return null;
        if(candidates.Length>1&&candidates[1].When==candidates[0].When)return null;
        var incoming=CharacterSaveFormat.Read(candidates[0].Path,verifyActive:true);
        if(!incoming.Any(x=>x.Active))return null;
        if(Disk.FileOk(target)) {
            var existing=CharacterSaveFormat.Read(target,verifyActive:true);
            if(existing.Any(x=>x.Active)&&!existing.Where(x=>x.Active).Select(x=>(x.Index,x.Name))
                .SequenceEqual(incoming.Where(x=>x.Active).Select(x=>(x.Index,x.Name))))
                throw new IOException("Автосинхронизация отменена: в двух слотах разные персонажи. Выберите сохранение вручную.");
        }
        return Replace(candidates[0].Path,target,account,backups??BackupRoot,"autosync",ct,closed,true);
    }
}
