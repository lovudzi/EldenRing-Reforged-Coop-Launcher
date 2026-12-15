using System.Globalization;
namespace EldenRingLauncher;

/// <summary>ERSC edits only: Reforged private-server preferences are not ERSC keys.</summary>
internal static class ErrCoopSettings {
    private static readonly string[] Paths=["dll/offline","internals/modengine/dll/offline","SeamlessCoop","internals/modengine/SeamlessCoop"];
    internal static string[] Internal(LauncherConfig c) {
        if(c.Reforged is not string value||!Directory.Exists(value))return [];
        string root=Disk.Full(value);Disk.Check(root);
        var known=Paths.Select(x=>Path.Combine(root,x)).Where(x=>ModScanner.CoopDll(x)!=null);
        var candidates=Directory.EnumerateFiles(root,"ersc_settings.ini",new EnumerationOptions{RecurseSubdirectories=true,
            MaxRecursionDepth=12,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true,MatchCasing=MatchCasing.CaseInsensitive})
            .Take(64).Select(p=>Path.GetDirectoryName(p)!).Where(x=>ModScanner.CoopDll(x)!=null);
        return known.Concat(candidates).Distinct(SignatureIndex.Cmp).ToArray();
    }
    internal static string? External(LauncherConfig c) {
        bool ExternalPath(string? path)=>path!=null&&ModScanner.CoopDll(path)!=null&&
            (c.Reforged is null||(!SignatureIndex.Eq(path,c.Reforged)&&!AutoBuilder.Inside(path,c.Reforged)));
        if(c.CoopManual&&ExternalPath(c.Coop))return c.Coop;
        return new[]{ModScanner.SteamCoop(c.Game),c.Coop,Path.Combine(Workspace.Root,"mods","seamless-coop-2.0.3")}.FirstOrDefault(ExternalPath);
    }
    internal static bool Valid(string key,string value) => key switch {
        "PASSWORD/cooppassword"=>IniDocument.PasswordOk(value),
        "GAMEPLAY/allow_invaders" or "GAMEPLAY/death_debuffs"=>value is "0" or "1",
        _=>Coop203.Baseline.ContainsKey(key)&&int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int n)&&n is >=0 and <=1000
    };
    internal static int Sync(LauncherConfig c,string folder,IReadOnlyDictionary<string,string> settings,Action commit) {
        if(settings.Any(p=>!Valid(p.Key,p.Value)))throw new IOException("Некорректный параметр Seamless Co-op.");
        var updates=new Dictionary<string,string>(settings,StringComparer.OrdinalIgnoreCase);
        updates["GAMEPLAY/allow_invaders"]="0";
        var paths=Internal(c).Append(folder).Concat(c.Enabled.HasFlag(Mods.Coop)&&c.ErrCoopSource!=ErrCoopSource.InsideReforged&&External(c) is string external?[external]:Array.Empty<string>())
            .Distinct(SignatureIndex.Cmp).Select(p=>Path.Combine(p,"ersc_settings.ini")).ToArray();
        // Preflight every target before the first write. Do not edit unrelated INIs.
        var items=paths.Select(p=>(Path:p,Doc:new IniDocument(p),Before:Disk.ReadBytes(p,1024*1024))).ToArray();
        foreach(var item in items)
            if(updates.Keys.FirstOrDefault(k=>item.Doc.Get(k)==null) is string missing)
                throw new IOException("В "+item.Path+" нет параметра "+missing+". Конфиги не изменены.");
        var changed=new List<(string Path,byte[] Before,byte[] After)>();
        try {
            foreach(var item in items) {
                if(updates.All(x=>item.Doc.Get(x.Key)==x.Value))continue;
                item.Doc.Save(updates);
                var actual=Disk.ReadBytes(item.Path,1024*1024);
                changed.Add((item.Path,item.Before,actual));
                var saved=new IniDocument(item.Path);
                if(updates.Any(x=>saved.Get(x.Key)!=x.Value))throw new IOException("Запись не подтверждена: "+item.Path);
            }
            commit();
        }catch(Exception failure) {
            var rollbackFailed=new List<string>();
            foreach(var item in changed.AsEnumerable().Reverse()) {
                try {
                    bool bom=item.Before.AsSpan().StartsWith(new byte[]{239,187,191});
                    Disk.Write(item.Path,Disk.Utf8.GetString(item.Before.AsSpan(bom?3:0)),item.After,bom);
                }catch(Exception e) when(ContentScan.Recoverable(e)) {rollbackFailed.Add(item.Path);}
            }
            if(rollbackFailed.Count>0)throw new IOException("Не удалось полностью отменить запись; проверьте резервные .bak: "+string.Join("; ",rollbackFailed),failure);
            throw;
        }
        return paths.Length;
    }
}
