using Tomlyn;
using Tomlyn.Model;

namespace EldenRingLauncher;

internal static class ErrResourceLayers
{
    internal static List<(string Name,string Path)> Read(ErrStockLaunch stock,Plan plan,
        bool centered,LaunchTrace trace,CancellationToken ct) {
        string main=plan.ErrData??throw new IOException("Не найден mod Reforged.");
        string root=stock.Root;
        var list=new List<(string Name,string Path)>();
        bool explicitlySelected=plan.Config.ReforgedProfile is not null;
        string? profile=plan.Config.ReforgedProfile;
        if(profile is null) {
            var canonical=RefStockAudit.ProfilePath(root);
            profile=new[]{canonical,Path.Combine(Path.GetDirectoryName(canonical)!,"profiles","err_offline.me3"),
                Path.Combine(root,"profiles","err_offline.me3")}.FirstOrDefault(Disk.FileOk);
        }
        if(profile is string file) {
            try {
                if(!SignatureIndex.Below(file,root))throw new IOException("Профиль Reforged должен находиться в выбранном комплекте.");
                list=Path.GetExtension(file).Equals(".me3",StringComparison.OrdinalIgnoreCase)
                    ?ReadMe3(file,root,main,centered,ct)
                    :ReforgedRecipe.Read(file,root,main,plan.ErrDlls,ct)?.Layers
                        .Select(p=>(p.Id,p.Folder)).ToList()??throw new IOException("Профиль не подтверждает основной пакет ERR.");
                trace.VoiceEvidence("Слои ERR прочитаны из: "+file);
            }catch(Exception e) when(!explicitlySelected&&(ContentScan.Recoverable(e)||e is TomlException or InvalidOperationException)) {
                trace.VoiceEvidence("Старый профиль ERR не использован: "+e.Message+". Восстановлен штатный список из текущих папок.");
            }
        }
        void Add(string id,string path) {
            if(list.Any(x=>SignatureIndex.Eq(x.Path,path)))return;
            if(list.Any(x=>SignatureIndex.Cmp.Equals(x.Name,id)))throw new IOException("Повторяющийся ID пакета ERR: "+id);
            Disk.Check(path);
            if(!Directory.Exists(path))throw new IOException("Не найден слой ERR: "+path);
            list.Add((id,path));
        }
        if(list.Count==0)Add("err",main);
        var center=Path.Combine(root,"internals","addons","CenteredStatusBars");
        if(centered)Add("CenteredStatusBars",center);
        string addons=Path.Combine(root,"addons");
        if(Directory.Exists(addons)) {
            Disk.Check(addons);
            foreach(string item in Directory.EnumerateDirectories(addons)) {
                ct.ThrowIfCancellationRequested();
                Disk.Check(item);
                if(SignatureIndex.Cmp.Equals(Path.GetFileName(item),ErrOfflineSession.AddonName))continue;
                if(list.Any(x=>SignatureIndex.Eq(x.Path,item)))continue;
                if(File.Exists(Path.Combine(item,"regulation.bin"))) {
                    trace.VoiceEvidence("Сторонний пакет с regulation.bin не добавлен без подтверждения штатным профилем: "+item);
                    continue;
                }
                Add("err-addon-"+list.Count,item);
            }
        }
        foreach(var layer in list)trace.VoiceEvidence("До SHIMON: "+layer.Name+" → "+layer.Path);
        return list;
    }

    private static List<(string Name,string Path)> ReadMe3(string file,string root,string main,bool centered,CancellationToken ct) {
        var doc=Toml.ToModel(Disk.ReadText(file,128*1024));
        if(!Equals(doc.GetValueOrDefault("profileVersion"),"v1")||doc.GetValueOrDefault("start_online") is not false||
            doc.GetValueOrDefault("supports") is not TomlTableArray games||
            !games.Any(game=>game.GetValueOrDefault("game") is "eldenring" or "elden-ring"))
            throw new IOException("Нужен профиль Reforged v1 с явно выключенным онлайном.");
        var knownCenter=Path.Combine(root,"internals","addons","CenteredStatusBars");
        var managedAddon=Path.Combine(root,"addons",ErrOfflineSession.AddonName);
        var pending=new List<(string Name,string Path,TomlTable Row)>();
        var replaced=new HashSet<string>(StringComparer.Ordinal);
        foreach(var row in doc.GetValueOrDefault("packages") as TomlTableArray??new()) {
            ct.ThrowIfCancellationRequested();
            if(row.GetValueOrDefault("enabled") is false)continue;
            var raw=(row.GetValueOrDefault("path")??row.GetValueOrDefault("source")) as string??
                throw new IOException("В пакете ERR не указан путь.");
            var path=Path.TrimEndingDirectorySeparator(Disk.Full(Path.GetFullPath(raw,Path.GetDirectoryName(file)!)));
            var id=row.GetValueOrDefault("id") as string??raw;
            if(SignatureIndex.Eq(path,managedAddon)||!centered&&SignatureIndex.Eq(path,knownCenter)) {replaced.Add(id);continue;}
            if(!SignatureIndex.Below(path,root)||SignatureIndex.Eq(path,root)||
                Path.GetRelativePath(root,path).Split(Path.DirectorySeparatorChar).Any(seg=>
                    seg.StartsWith(".elden-launcher-",StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Пакет ERR указывает за пределы постоянных ресурсов установки: "+path);
            Disk.Check(path);
            if(!Directory.Exists(path))throw new IOException("В старом профиле Reforged не найден пакет: "+path);
            pending.Add((id,path,row));
        }
        if(!pending.Any(p=>SignatureIndex.Eq(p.Path,main))||pending.Select(p=>p.Name).Distinct(SignatureIndex.Cmp).Count()!=pending.Count)
            throw new IOException("В профиле Reforged не подтверждён основной пакет или повторяется ID.");
        var deps=pending.ToDictionary(p=>p.Name,_=>new HashSet<string>(StringComparer.Ordinal),StringComparer.Ordinal);
        foreach(var row in pending)
            foreach(string key in new[]{"load_after","load_before"})
                foreach(var edge in ShimonNativeProfile.Tables(row.Row,key)) {
                    string id=edge.GetValueOrDefault("id") as string??throw new IOException("В профиле ERR не указан ID зависимости.");
                    if(!deps.ContainsKey(id)) {
                        if(edge.GetValueOrDefault("optional") is true||replaced.Contains(id))continue;
                        throw new IOException("В профиле ERR не найден обязательный пакет: "+id);
                    }
                    if(key=="load_after")deps[row.Name].Add(id);else deps[id].Add(row.Name);
                }
        var result=new List<(string Name,string Path)>();
        var done=new HashSet<string>(StringComparer.Ordinal);
        while(pending.Count>0) {
            var index=pending.FindIndex(row=>deps[row.Name].IsSubsetOf(done));
            if(index<0)throw new IOException("Цикл приоритетов в штатном профиле ERR.");
            var current=pending[index];pending.RemoveAt(index);done.Add(current.Name);result.Add((current.Name,current.Path));
        }
        return result;
    }
}
