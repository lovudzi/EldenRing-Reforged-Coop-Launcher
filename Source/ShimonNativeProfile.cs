using Tomlyn;
using Tomlyn.Model;

namespace EldenRingLauncher;

internal sealed record ShimonNativeLayer(string Id,string Source,string Relative,TomlTable Definition) {
    internal bool Enabled=>Definition.GetValueOrDefault("enabled") is not false;
    internal string At(string staged)=>Path.Combine(staged,Relative);
}

internal sealed record ShimonNativeProfile(string File,VoiceEdition Edition,
    ShimonNativeLayer[] Layers,ShimonNativeLayer[] Ordered) {
    internal static ShimonNativeProfile Read(ShimonPackage voice,VoiceEdition fallback,CancellationToken ct) {
        var mode=Disk.FileOk(voice.ModeFile)?Disk.ReadText(voice.ModeFile,4096).Trim():"";
        VoiceEdition edition=mode switch {
            "russian"=>VoiceEdition.Dub,
            "voiceover"=>VoiceEdition.VoiceOver,
            ""=>fallback,
            _=>throw new IOException("Недопустимый режим в VoiceMode.txt: "+voice.ModeFile)
        };
        var dub=ReadOne(voice,"elden-ru.me3",VoiceEdition.Dub,ct);
        var over=ReadOne(voice,"elden-voiceover.me3",VoiceEdition.VoiceOver,ct);
        return edition==VoiceEdition.VoiceOver?over:dub;
    }

    private static ShimonNativeProfile ReadOne(ShimonPackage voice,string file,VoiceEdition edition,CancellationToken ct) {
        string path=Path.Combine(voice.Root,file);
        if(!Disk.FileOk(path))throw new IOException("Не найден родной профиль SHIMON: "+path);
        var syntax=Toml.Parse(Disk.ReadText(path,128*1024));
        if(syntax.HasErrors)throw new IOException("Ошибка формата в родном профиле SHIMON: "+path+". "+syntax.Diagnostics);
        var profile=syntax.ToModel();
        if(!Equals(profile.GetValueOrDefault("profileVersion"),"v1")||
            profile.GetValueOrDefault("start_online") is true||
            profile.GetValueOrDefault("supports") is not TomlTableArray games||
            !games.Any(game=>game.GetValueOrDefault("game") is string p&&p is "eldenring" or "elden-ring"))
            throw new IOException("Родной профиль SHIMON должен быть профилем v1 для Elden Ring Offline: "+path);
        if(profile.GetValueOrDefault("packages") is not TomlTableArray rows||rows.Count is <1 or >64)
            throw new IOException("Нет списка [[packages]] в "+path);
        var items=new List<ShimonNativeLayer>();
        foreach(var row in rows) {
            ct.ThrowIfCancellationRequested();
            string src=(row.GetValueOrDefault("path")??row.GetValueOrDefault("source")) as string??
                throw new IOException("У пакета SHIMON не указан путь: "+path);
            var full=Path.TrimEndingDirectorySeparator(Disk.Full(Path.GetFullPath(src,voice.Root)));
            if(!SignatureIndex.Below(full,voice.Root)||SignatureIndex.Eq(full,voice.Root))
                throw new IOException("Пакет SHIMON выходит за пределы распакованной сборки: "+full);
            Disk.Check(full);
            if(!Directory.Exists(full))throw new IOException("Не найдена папка из штатного профиля SHIMON: "+full);
            var id=row.GetValueOrDefault("id") as string;
            if(string.IsNullOrWhiteSpace(id))throw new IOException("В родном профиле SHIMON пакету нужен явный id: "+path);
            if(row.TryGetValue("enabled",out var flag)&&flag is not bool)
                throw new IOException("Неверный enabled для пакета SHIMON: "+id);
            items.Add(new(id,full,Path.GetRelativePath(voice.Root,full),row));
        }
        var active=items.Where(item=>item.Enabled).ToArray();
        if(active.Length==0||items.Select(x=>x.Id).Distinct(SignatureIndex.Cmp).Count()!=items.Count)
            throw new IOException("Повторяющийся id или все пакеты SHIMON выключены: "+path);
        var pending=active.ToList();var done=new List<ShimonNativeLayer>();
        var needed=active.ToDictionary(i=>i.Id,_=>new HashSet<string>(StringComparer.Ordinal),StringComparer.Ordinal);
        foreach(var layer in active)
            foreach(string key in new[]{"load_after","load_before"})
                foreach(var (id,optional) in Edges(layer.Definition,key)) {
                    if(!needed.ContainsKey(id)) {
                        if(optional)continue;
                        throw new IOException("В родном профиле SHIMON пакет "+layer.Id+" требует отсутствующий пакет "+id+".");
                    }
                    if(key=="load_after")needed[layer.Id].Add(id);else needed[id].Add(layer.Id);
                }
        while(pending.Count>0) {
            var next=pending.FirstOrDefault(x=>needed[x.Id].All(id=>done.Any(d=>d.Id==id)))??
                throw new IOException("Цикл приоритетов в родном профиле SHIMON: "+path);
            pending.Remove(next);done.Add(next);
        }
        return new(path,edition,items.ToArray(),done.ToArray());
    }

    internal static IEnumerable<TomlTable> Tables(TomlTable row,string key) {
        return row.GetValueOrDefault(key) switch {
            null=>[],
            TomlTableArray list=>list,
            TomlArray list when list.All(entry=>entry is TomlTable)=>list.Cast<TomlTable>(),
            _=>throw new IOException("ME3 v1: "+key+" требует объекты { id = \"…\", optional = false }, а не строки.")
        };
    }
    private static IEnumerable<(string Id,bool Optional)> Edges(TomlTable row,string key) {
        foreach(var dep in Tables(row,key))
            yield return (dep.GetValueOrDefault("id") as string??throw new IOException("Нет id зависимости SHIMON."),
                dep.GetValueOrDefault("optional") as bool? ?? throw new IOException("Нет optional зависимости SHIMON."));
    }
    internal static TomlTable Edge(string id)=>new(){{"id",id},{"optional",false}};

    internal TomlTable ProjectRow(ShimonNativeLayer layer,string staged,string after) {
        var row=new TomlTable();
        foreach(var entry in layer.Definition)row.Add(entry.Key,entry.Value);
        string key=row.ContainsKey("path")?"path":"source";
        row[key]=layer.At(staged).Replace('\\','/');
        if(layer.Enabled) {
            var existing=Tables(row,"load_after").ToArray();
            if(!existing.Any(x=>Equals(x.GetValueOrDefault("id"),after))) {
                var links=new TomlArray();
                foreach(var edge in existing)links.Add(edge);
                links.Add(Edge(after));
                row["load_after"]=links;
            }
        }
        return row;
    }

    internal void Project(string staged,LaunchTrace trace,CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        foreach(var layer in Layers) {
            string target=layer.At(staged);Disk.Check(target);Directory.CreateDirectory(target);
            int files=0,skip=0;
            foreach(var (relative,source) in ConflictValidator.Assets(layer.Source,ct)) {
                if(Path.GetFileName(source).Equals("regulation.bin",StringComparison.OrdinalIgnoreCase)){skip++;continue;}
                var dest=Path.Combine(target,relative);
                // Overlapping package roots can refer to the same original inode. No duplicate data.
                if(!System.IO.File.Exists(dest))Link(dest,source);
                files++;
            }
            trace.VoiceEvidence(layer.Id+": "+layer.Source+" → "+target+"; ссылок "+files+", исключено regulation.bin: "+skip+
                (layer.Enabled?"":"; выключен родным профилем"));
        }
        trace.VoiceEvidence("Родной профиль SHIMON: "+File+"; режим "+VoiceEditions.Label(Edition)+".");
    }
    internal static void Link(string dest,string source) {
        Disk.Check(dest);Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if(!VoiceProjection.Link(dest,source))
            throw new IOException("Не удалось создать жёсткую ссылку SHIMON: "+source+". SHIMON и Reforged должны быть на одном томе NTFS.");
    }
}
