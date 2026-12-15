using Tomlyn;
using Tomlyn.Model;

namespace EldenRingLauncher;

internal sealed record ErrStockLaunch(string Exe,string Root);
internal sealed record ErrNative(string File, TomlTable Options);
internal sealed record ReforgedRecipe(string Source,string Sha,string Directory,
    IReadOnlyList<(string Id,string Folder)> Layers,IReadOnlyList<ErrNative> Natives,bool? DisableArxan)
{
    internal static ErrStockLaunch? Stock(Plan p) {
        if(!p.Config.Enabled.HasFlag(Mods.Reforged)||p.ErrData==null)return null;
        return For(p.Config);
    }

    internal static ErrStockLaunch? For(LauncherConfig c)=>c.Enabled.HasFlag(Mods.Reforged)?StockAt(ContentScan.ErrAt(c.Reforged)):null;

    private static ErrStockLaunch? StockAt(ErrLayout? layout) {
        if(layout is null)return null;
        var exe=Path.Combine(layout.Root,"internals","launcher","ReforgedLauncher.exe");
        if(!Disk.FileOk(exe))return null;
        Disk.Pe64(exe);
        return new(exe,layout.Root);
    }

    internal static ReforgedRecipe? Find(Plan p,CancellationToken ct) {
        if(p.ErrData==null||p.Config.Mode!=LaunchMode.ModEngine3)return null;
        var layout=ContentScan.ErrAt(p.Config.Reforged);
        if(layout is null)return null;
        var root=layout.Root;
        if(p.Config.ReforgedProfile is {} saved&&SignatureIndex.Below(saved,root)) {
            if(!Disk.FileOk(saved))throw new IOException("Указанный штатный профиль Reforged больше не найден: "+saved);
            return Read(saved,root,p.ErrData,p.ErrDlls,ct)??throw new IOException(
                "Указанный штатный профиль не содержит распознанную DLL и основной пакет этого Reforged или пытается запуститься онлайн.");
        }
        var loader=Path.Combine(root,"internals","modengine");
        var locations=new[]{root,loader,Path.Combine(loader,"profiles"),Path.Combine(loader,"config"),
            Path.Combine(root,"internals","launcher"),Path.Combine(root,"internals","launcher","profiles"),Path.Combine(root,"profiles")};
        var candidates=new List<(int Rank,ReforgedRecipe Recipe)>();
        var incompatible=new List<string>();
        foreach(var dir in locations.Where(System.IO.Directory.Exists)) {
            Disk.Check(dir);
            foreach(var path in System.IO.Directory.EnumerateFiles(dir).Take(512)) {
                ct.ThrowIfCancellationRequested();
                string name=Path.GetFileName(path);
                bool me3=Path.GetExtension(name).Equals(".me3",StringComparison.OrdinalIgnoreCase);
                if(!me3&&!name.Equals("config_eldenring.toml",StringComparison.OrdinalIgnoreCase))continue;
                if(!Disk.FileOk(path))continue;
                try {
                    var r=Read(path,root,p.ErrData,p.ErrDlls,ct);
                    if(r is not null)candidates.Add((me3?(name.Contains("offline",StringComparison.OrdinalIgnoreCase)||name.Contains("seamless",StringComparison.OrdinalIgnoreCase)?0:1):2,r));
                } catch(Exception e) when(e is IOException or ArgumentException or FormatException or InvalidOperationException) {
                    incompatible.Add(name+": "+e.Message);
                }
            }
        }
        var best=candidates.OrderBy(c=>c.Rank).ThenBy(c=>c.Recipe.Source,SignatureIndex.Cmp).ToArray();
        if(best.Length>1&&best[0].Rank==best[1].Rank)throw new IOException(
            "Найдено несколько равноправных настроек Reforged. Оставьте один штатный offline .me3 в выбранной установке: "+string.Join("; ",best.Where(x=>x.Rank==best[0].Rank).Select(x=>x.Recipe.Source)));
        if(best.Length>0)return best[0].Recipe;
        if(layout.Natives.Any(n=>SignatureIndex.Eq(SignatureIndex.CanonicalErrRoot(n),root))||StockAt(layout)!=null||incompatible.Count>0)throw new IOException(
            "Не найден совместимый штатный offline .me3 или config_eldenring.toml Reforged с его основным пакетом и DLL. Лаунчер больше не подменяет его неполным профилем. В архиве только с DLL, INI и логами этот порядок не задан. Выберите сохранённый offline .me3 или config_eldenring.toml через «Расположение компонентов → Штатный профиль ERR»."+
            (incompatible.Count==0?"":Environment.NewLine+string.Join(Environment.NewLine,incompatible.Take(4))));
        return null;
    }

    internal static ReforgedRecipe? Read(string config,string root,string main,IReadOnlyList<string> core,CancellationToken ct) {
        string cwd=Path.GetDirectoryName(config)!;
        if(!SignatureIndex.Below(config,root)||!(Path.GetExtension(config).Equals(".me3",StringComparison.OrdinalIgnoreCase)||
            Path.GetExtension(config).Equals(".toml",StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Профиль ERR должен находиться внутри выбранной установки Reforged и иметь расширение .me3 или .toml.");
        var bytes=Disk.ReadBytes(config,128*1024);
        var text=Disk.Utf8.GetString(bytes).TrimStart('\ufeff');
        var syntax=Toml.Parse(text);
        if(syntax.HasErrors)throw new IOException("Ошибка формата TOML: "+syntax.Diagnostics);
        var model=syntax.ToModel();
        bool me3=Path.GetExtension(config).Equals(".me3",StringComparison.OrdinalIgnoreCase);
        if(me3&&(model.GetValueOrDefault("profileVersion") is not string v||v!="v1"||
            model.GetValueOrDefault("start_online") is true))return null;
        string PathAt(string value,bool isDll,bool validate=true) {
            ct.ThrowIfCancellationRequested();
            string path=Disk.Full(Path.GetFullPath(value,cwd));
            if(!SignatureIndex.Below(path,root))throw new IOException("Путь выходит за пределы пакета Reforged: "+path);
            if(validate) {
                Disk.Check(path);
                if(isDll) {
                    if(!Path.GetExtension(path).Equals(".dll",StringComparison.OrdinalIgnoreCase))throw new IOException("Нужен путь к DLL: "+path);
                    Disk.Pe64(path,true);
                } else if(!System.IO.Directory.Exists(path))throw new IOException("Не найдена папка: "+path);
            }
            return path;
        }
        var packages=new List<(string Original,string Id,string Folder,TomlTable Row)>();
        var natives=new List<ErrNative>();
        static void Native(TomlTable row,List<ErrNative> target,Func<string,bool,bool,string> resolve) {
            if(row.GetValueOrDefault("enabled") is false)return;
            var value=row.GetValueOrDefault("path") as string??throw new IOException("В DLL Reforged не задан путь.");
            // The chosen separate Co-op is inserted once. A vendor file of the same name is not copied.
            if(Path.GetFileName(value).Equals("ersc.dll",StringComparison.OrdinalIgnoreCase))return;
            string path=resolve(value,true,false);
            if(row.GetValueOrDefault("optional") is true&&!Disk.FileOk(path))return;
            resolve(value,true,true);
            target.Add(new(path,row));
        }
        if(me3) {
            if(model.GetValueOrDefault("supports") is not TomlTableArray games||
               !games.Any(g=>g.GetValueOrDefault("game") as string=="eldenring"))return null;
            if(model.GetValueOrDefault("packages") is TomlTableArray rows)
                foreach(var row in rows.Where(row=>row.GetValueOrDefault("enabled") is not false)) {
                    string value=(row.GetValueOrDefault("path")??row.GetValueOrDefault("source")) as string??throw new IOException("У пакета ME3 не задан path.");
                    string id=row.GetValueOrDefault("id") as string??value;
                    packages.Add((id,"err-package-"+(packages.Count+1),PathAt(value,false),row));
                }
            if(model.GetValueOrDefault("natives") is TomlTableArray dlls)
                foreach(var row in dlls)Native(row,natives,PathAt);
        } else {
            var extension=model.GetValueOrDefault("extension") as TomlTable;
            var assets=extension?.GetValueOrDefault("mod_loader") as TomlTable;
            if(assets?.GetValueOrDefault("enabled") is false)return null;
            if(assets?.GetValueOrDefault("loose_params") is true)
                throw new IOException("Штатный ME2 использует loose_params. Для ME3 требуется штатный профиль.");
            if(assets?.GetValueOrDefault("mods") is TomlArray mods)
                foreach(var row in mods.OfType<TomlTable>().Where(row=>row.GetValueOrDefault("enabled") is not false)) {
                    string value=row.GetValueOrDefault("path") as string??throw new IOException("У пакета ME2 не задан path.");
                    packages.Add((value,"err-package-"+(packages.Count+1),PathAt(value,false),new()));
                }
            // ME2 lists highest override priority first. ME3 applies highest priority last.
            packages.Reverse();
            if(model.GetValueOrDefault("modengine") is TomlTable me&&me.GetValueOrDefault("external_dlls") is TomlArray dlls)
                foreach(var dll in dlls)Native(new TomlTable{["path"]=dll as string??throw new IOException("Некорректный external_dlls.")},natives,PathAt);
        }
        if(!packages.Any(p=>SignatureIndex.Eq(p.Folder,main))||!natives.Any(n=>core.Contains(n.File,SignatureIndex.Cmp)))return null;
        if(natives.Select(n=>Path.GetFileName(n.File)).Distinct(SignatureIndex.Cmp).Count()!=natives.Count)
            throw new IOException("В штатном профиле указаны две DLL с одинаковым именем.");
        var ids=packages.Select(p=>p.Original).ToArray();
        if(ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length)throw new IOException("Повторяющийся ID пакета Reforged.");
        var pending=packages.Select(p=>(p.Id,p.Folder,After:new HashSet<int>())).ToArray();
        for(int i=0;i<packages.Count;i++)
            foreach(var key in new[]{"load_before","load_after"})
            foreach(var dep in Dependencies(packages[i].Row,key)) {
                int j=Array.IndexOf(ids,dep.Id);
                if(j<0&&Path.IsPathFullyQualified(dep.Id))
                    j=packages.FindIndex(p=>SignatureIndex.Eq(p.Folder,dep.Id));
                if(j<0) {
                    if(!dep.Optional)throw new IOException("Не найдена зависимость пакета Reforged: "+dep.Id);
                    continue;
                }
                if(key=="load_after")pending[i].After.Add(j);else pending[j].After.Add(i);
            }
        var result=new List<(string,string)>();
        var done=new HashSet<int>();
        while(done.Count<pending.Length) {
            var next=Enumerable.Range(0,pending.Length).FirstOrDefault(i=>!done.Contains(i)&&pending[i].After.IsSubsetOf(done),-1);
            if(next<0)throw new IOException("Цикл загрузки пакетов Reforged.");
            done.Add(next);result.Add((pending[next].Id,pending[next].Folder));
        }
        return new(config,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),root,result,natives,model.GetValueOrDefault("disable_arxan") as bool?);
    }

    internal static IEnumerable<(string Id,bool Optional)> Dependencies(TomlTable r,string key) =>
        (r.GetValueOrDefault(key) as TomlArray??new()).OfType<TomlTable>().Select(row=>
            (row.GetValueOrDefault("id") as string??throw new IOException("Не задан ID зависимости Reforged."),row.GetValueOrDefault("optional") is true));
}

internal static class ReforgedToml
{
    internal static object? GetValueOrDefault(this TomlTable t,string key)=>t.TryGetValue(key,out var value)?value:null;
}
