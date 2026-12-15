using System.Text;

namespace EldenRingLauncher;

internal static class ProfileBuilder
{
    internal static string DataRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EldenRingLauncher","R234");
    internal static string PatchCache=>Path.Combine(DataRoot,"patches");

    internal static void PrepareOverlay(Plan p,string output,CancellationToken ct) {
        if(p.Shimon!=null||p.ErrData is null||p.VoiceData is null)return;
        RegulationMerger.InitGameCodec(p.Game);
        var err=Path.Combine(p.ErrData,"regulation.bin");
        var voice=Path.Combine(p.VoiceData,"regulation.bin");
        if(ConflictValidator.NeedsRegulationPatch(p.ErrData,p.VoiceData,ct)) {
            string merged=p.MergedRegulation??RegulationMerger.Build(Path.Combine(p.Game,"regulation.bin"),err,voice,PatchCache,ct);
            var expected=p.Patch?.PatchSha256??ConflictValidator.Hash(merged,ct);
            var dest=Path.Combine(output,"regulation.bin");Disk.Copy(merged,dest,ct);
            if(!ConflictValidator.Match(expected,ConflictValidator.Hash(dest,ct)))throw new IOException("Патч изменился при копировании.");
        }
        var root=p.Config.VanillaMessages??p.Game;
        var collisions=ConflictValidator.Collisions(p.ErrData,p.VoiceData,root,ct).ToArray();
        if(collisions.Length==0)return;
        var missing=collisions.Where(pair=>!Disk.FileOk(Path.Combine(root,pair.Key))).Select(pair=>pair.Key).ToArray();
        var scratch=Path.Combine(Path.GetDirectoryName(output)!,"vanilla_msg");
        try {
            var extracted=VanillaArchives.ReadMessages(p.Game,missing,scratch,ct);
            foreach(var pair in collisions) {
                var clean=Path.Combine(root,pair.Key);
                if(!Disk.FileOk(clean)&&!extracted.TryGetValue(pair.Key,out clean))
                    throw new IOException("В архивах Steam не найден ванильный "+pair.Key+". Проверьте файлы игры либо укажите извлечённую локализацию той же версии в «Поиск и пути».");
                var dest=Path.Combine(output,pair.Key);
                Disk.Check(dest);Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                RegulationMerger.MergeStrings(clean,pair.Err,pair.Voice,dest,ct);
            }
        }finally {if(Directory.Exists(scratch))Directory.Delete(scratch,true);}
    }

    internal static string Me3Path(string path)=>ConfigBuilder.QuoteToml(OperatingSystem.IsWindows()?Disk.Full(path).Replace('\\','/'):Disk.Full(path));

    internal static string MakeMe3(IEnumerable<string> dlls,IEnumerable<(string Label,string Folder)> descending, Mods mods,bool shimon=false,ReforgedRecipe? recipe=null) {
        var b=new StringBuilder("profileVersion = \"v1\"\r\nstart_online = false\r\n");
        if(recipe?.DisableArxan is bool disable)b.AppendLine("disable_arxan = "+(disable?"true":"false"));
        else if(shimon)b.AppendLine("disable_arxan = false");
        if(!mods.HasFlag(Mods.Coop)&&mods!=Mods.None) {
            b.Append("savefile = ").AppendLine(ConfigBuilder.QuoteToml(mods.HasFlag(Mods.Reforged)?"ER0000.err":mods.HasFlag(Mods.Voice)?"ER0000.voice":"ER0000.addons"));
        }
        b.AppendLine("\r\n[[supports]]\r\ngame = \"eldenring\"");
        string? preceding=null;
        foreach(var pkg in descending.Reverse()) {
            b.Append("\r\n[[packages]]\r\nid = ").AppendLine(ConfigBuilder.QuoteToml(pkg.Label));
            b.Append("path = ").AppendLine(Me3Path(pkg.Folder));
            if(preceding!=null)b.Append("load_after = [{ id = ").Append(ConfigBuilder.QuoteToml(preceding)).AppendLine(", optional = false }]");
            preceding=pkg.Label;
        }
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool questPath=dlls.Any(QuestPathImport.IsQuest);
        var ordered=OrderedNatives(questPath?dlls.Where(x=>!QuestPathImport.IsQuest(x)&&
            !OptionalMods.IsCandidateName(Component.Quest,Path.GetFileName(x))).ToArray():dlls,recipe,questPath)
            .Where(x=>!questPath||(!QuestPathImport.IsQuest(x.Native.File)&&!OptionalMods.IsCandidateName(Component.Quest,Path.GetFileName(x.Native.File)))).ToList();
        if(questPath)ordered.Add((new ErrNative(dlls.Single(QuestPathImport.IsQuest),new()),false,null));
        foreach(var entry in ordered) {
            string native=entry.Native.File;
            // ME3 0.13.0 derives Native::id() from the filename. A TOML id key is not a native ID.
            string name=Path.GetFileName(native);
            if(!names.Add(name))throw new IOException("ME3: две DLL имеют одно имя «"+name+"». Укажите одну копию.");
            if(!name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))throw new IOException(
                "ME3 требует активный файл .dll: "+native);
            Disk.Pe64(native,requireDll:true);
            b.Append("\r\n[[natives]]\r\npath = ").AppendLine(Me3Path(native));
            b.AppendLine("optional = "+TomlInline(entry.Native.Options.GetValueOrDefault("optional") is true));
            b.AppendLine("load_early = "+TomlInline(entry.Early));
            if(QuestPathImport.IsQuest(native)&&QuestPathImport.AfterToml(ordered.Select(x=>x.Native.File)) is string after)b.AppendLine(after);
            else if(entry.After!=null)b.Append("load_after = [{ id = ").Append(ConfigBuilder.QuoteToml(entry.After)).AppendLine(", optional = false }]");
            foreach(string key in new[]{"initializer","finalizer"})
                if(entry.Native.Options.TryGetValue(key,out var value))b.Append(key).Append(" = ").AppendLine(TomlInline(value));
        }
        return b.ToString();
    }

    private static string TomlInline(object value)=>value switch {
        bool flag => flag?"true":"false",
        string str=>ConfigBuilder.QuoteToml(str),
        long n=>n.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Tomlyn.Model.TomlTable t=>"{ "+string.Join(", ",t.Select(row=>ConfigBuilder.QuoteToml(row.Key)+" = "+TomlInline(row.Value)))+" }",
        _=>throw new IOException("Неподдерживаемое значение в инициализаторе Reforged.")
    };

    private static IEnumerable<(ErrNative Native,bool Early,string? After)> OrderedNatives(IEnumerable<string> dlls,ReforgedRecipe? recipe,bool questPath) {
        var source=dlls.Select(f=>new ErrNative(f,
            OptionalMods.IsCandidateName(Component.Fps,Path.GetFileName(f))&&OptionalMods.HasFpsInitializer(f)
                ?new() { ["initializer"]=new Tomlyn.Model.TomlTable { ["function"]="unlock_the_fps_init" } }
                :new())).ToArray();
        if(recipe==null) {
            foreach(var native in source)yield return (native,OptionalMods.IsCandidateName(Component.Fps,Path.GetFileName(native.File)),null);
            yield break;
        }
        var rows=recipe.Natives.Where(n=>!OptionalMods.IsUnlocker(n.File)&&!QuestPathImport.IsQuest(n.File)&&
            (!questPath||!OptionalMods.IsCandidateName(Component.Quest,Path.GetFileName(n.File)))).Concat(source).ToArray();
        string[] names=rows.Select(n=>Path.GetFileName(n.File)).ToArray();
        if(names.Distinct(SignatureIndex.Cmp).Count()!=names.Length)throw new IOException("DLL из профиля Reforged уже подключена отдельно: "+
            string.Join(", ",names.GroupBy(x=>x,SignatureIndex.Cmp).Where(g=>g.Count()>1).Select(g=>g.Key)));
        bool Early(int i)=>rows[i].Options.GetValueOrDefault("load_early") as bool? ?? OptionalMods.IsCandidateName(Component.Fps,names[i]);
        var prerequisites=rows.Select(_=>new HashSet<int>()).ToArray();
        for(int i=0;i<rows.Length;i++)foreach(var key in new[]{"load_before","load_after"})
            foreach(var dep in ReforgedRecipe.Dependencies(rows[i].Options,key)) {
                int j=Array.IndexOf(names,dep.Id);
                if(j<0) {
                    if(!dep.Optional&&!dep.Id.Equals("ersc.dll",StringComparison.OrdinalIgnoreCase))
                        throw new IOException("В штатном профиле Reforged нет DLL-зависимости «"+dep.Id+"» для "+names[i]+".");
                    continue;
                }
                int first=key=="load_after"?j:i,last=key=="load_after"?i:j;
                if(Early(last)&&!Early(first))throw new IOException("DLL ранней загрузки "+names[last]+" зависит от поздней DLL "+names[first]+".");
                prerequisites[last].Add(first);
            }
        var done=new HashSet<int>();
        // Order independent DLLs like the source, without making late DLLs prerequisites of early DLLs.
        string? early=null,late=null;
        while(done.Count<rows.Length) {
            int idx=Enumerable.Range(0,rows.Length).FirstOrDefault(i=>!done.Contains(i)&&prerequisites[i].IsSubsetOf(done),-1);
            if(idx<0)throw new IOException("Штатный профиль Reforged содержит цикл зависимостей DLL.");
            done.Add(idx);
            if(Early(idx)){yield return (rows[idx],true,early);early=names[idx];}
            else {yield return (rows[idx],false,late);late=names[idx];}
        }
    }
}
