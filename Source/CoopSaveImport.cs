namespace EldenRingLauncher;

internal sealed record CoopSaveImportResult(bool AlreadyCopied,string Target,string? Backup);

internal static class CoopSaveImport {
    internal static string SavesRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"EldenRing");
    private static readonly string[] ModSlots=["err","errlocal","errcoop","co2","voice"];
    internal static bool AllowedSource(string source,string target)=>
        ModSlots.Contains(target,StringComparer.OrdinalIgnoreCase)&&
        !source.Equals(target,StringComparison.OrdinalIgnoreCase)&&
        (source.Equals("sl2",StringComparison.OrdinalIgnoreCase)||ModSlots.Contains(source,StringComparer.OrdinalIgnoreCase));
    internal static bool DropsErrContent(string source,string target)=>
        source is "err" or "errlocal" or "errcoop"&&target is "co2" or "voice";
    internal static string? ActiveSlot(LauncherConfig c)=>c.Enabled.HasFlag(Mods.Coop)?AutoBuilder.CoopSaveExtension(c):
        c.Enabled.HasFlag(Mods.Reforged)?"err":c.Enabled.HasFlag(Mods.Voice)?"voice":null;
    internal static string[] MissingSlotSources(string slot,uint active,string? root=null) {
        root??=SavesRoot;
        if(!Directory.Exists(root))return [];
        Disk.Check(root);
        var eligible=Directory.EnumerateDirectories(root,"*",new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint})
            .Where(d=>ulong.TryParse(Path.GetFileName(d),out ulong n)&&n>=76561197960265728UL&&n<=76561202255233023UL);
        if(active!=0)eligible=eligible.Where(d=>Path.GetFileName(d)==(76561197960265728UL+active).ToString(System.Globalization.CultureInfo.InvariantCulture));
        return eligible.Where(d=>!Disk.FileOk(Path.Combine(d,"ER0000."+slot)))
            .SelectMany(d=>new[]{"sl2","err","errlocal","errcoop","co2","voice"}.Where(s=>AllowedSource(s,slot))
                .Select(s=>Path.Combine(d,"ER0000."+s)).Where(Disk.FileOk)).ToArray();
    }
    internal static CoopSaveImportResult Copy(string selected,CancellationToken ct,string? savesRoot=null,
        string? backupRoot=null,Action? ensureClosed=null,string targetExtension="errcoop") {
        if(!ModSlots.Contains(targetExtension,StringComparer.Ordinal))throw new IOException("Разрешён импорт только в отдельный модовый слот. Запись в .sl2 запрещена.");
        savesRoot=Path.TrimEndingDirectorySeparator(Disk.Full(savesRoot??SavesRoot));
        backupRoot=Disk.Full(backupRoot??Path.Combine(Workspace.Root,"_backup_saves"));
        ensureClosed??=()=>{if(GameLauncher.GameRunning())throw new IOException("Сначала полностью закройте Elden Ring.");};
        ct.ThrowIfCancellationRequested();ensureClosed();
        selected=Disk.Full(selected);Disk.Check(selected);Disk.Check(savesRoot);Disk.Check(backupRoot);
        var accountDir=Path.GetDirectoryName(selected)??throw new IOException("Выберите сейв внутри профиля Steam.");
        string account=Path.GetFileName(accountDir),name=Path.GetFileName(selected);
        if(!string.Equals(Path.GetDirectoryName(accountDir),savesRoot,StringComparison.OrdinalIgnoreCase)||
            account.Length is <15 or >20||!account.All(char.IsAsciiDigit)||
            !name.StartsWith("ER0000.",StringComparison.OrdinalIgnoreCase)||!AllowedSource(name[7..],targetExtension))
            throw new IOException("Выберите сохранение ER0000 из другого поддерживаемого режима в папке того же аккаунта Steam.");
        if(DropsErrContent(name[7..].ToLowerInvariant(),targetExtension)) {
            foreach(var hero in CharacterSaveFormat.Read(selected).Where(x=>x.Active)) {
                ct.ThrowIfCancellationRequested();
                try{_=new VanillaStatBudget(CharacterStatPreview.Read(selected,hero.Index));}
                catch(IOException e){throw new IOException("Перенос остановлен: в ячейке "+hero.Index+
                    " не подтверждены обычный стартовый класс и его характеристики. Сейвы не изменены.",e);}
            }
        }
        var target=Path.Combine(accountDir,"ER0000."+targetExtension);
        Disk.Check(target);
        var expected=ConflictValidator.Hash(selected,ct);
        if(File.Exists(target)) {
            if(ConflictValidator.Match(expected,ConflictValidator.Hash(target,ct)))return new(true,target,null);
            throw new IOException("ER0000."+targetExtension+" уже существует и отличается. Лаунчер его не перезапишет.");
        }
        // Backup first, and publish the target last without any overwrite or source mutation.
        var archive=Path.Combine(backupRoot,account,"before-copy-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfffffff",System.Globalization.CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N"));
        Disk.Check(archive);
        var backup=Path.Combine(archive,name);
        var stage=target+".import-"+Guid.NewGuid().ToString("N");
        try {
            var pendingArchive=archive+".partial";
            Disk.Check(pendingArchive);
            try {
                var copy=Path.Combine(pendingArchive,name);
                Disk.Copy(selected,copy,ct);
                if(!ConflictValidator.Match(expected,ConflictValidator.Hash(copy,ct)))
                    throw new IOException("Не удалось подтвердить резервную копию сейва.");
                ct.ThrowIfCancellationRequested();ensureClosed();Directory.Move(pendingArchive,archive);
            }finally {
                if(Directory.Exists(pendingArchive))Directory.Delete(pendingArchive,true);
            }
            Disk.Copy(backup,stage,ct);
            if(!ConflictValidator.Match(expected,ConflictValidator.Hash(stage,ct))||
                !ConflictValidator.Match(expected,ConflictValidator.Hash(selected,ct)))
                throw new IOException("Сейв изменился во время копирования. Исходный файл не изменён лаунчером.");
            ct.ThrowIfCancellationRequested();ensureClosed();
            File.Move(stage,target,overwrite:false);
            return new(false,target,backup);
        }finally {
            if(File.Exists(stage))File.Delete(stage);
        }
    }
}
