using Tomlyn;
using Tomlyn.Model;
using System.Text.RegularExpressions;

namespace EldenRingLauncher;

internal sealed record ShimonPackage(string Root,string Base,string? Overlay,string Profile)
{
    internal string ModeFile=>Path.Combine(Root,"VoiceMode.txt");
    internal string GameFile=>Path.Combine(Root,"GamePath.txt");
}

internal static class ShimonVoice
{
    // Match the publisher's two supplied profiles, not inferred folders or translated labels.
    private static readonly Regex PackagePaths=new(
        """(?m)^[ \t]*path[ \t]*=[ \t]*["'](?<path>mod(?:_voiceover)?)["'][ \t]*\r?$""",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));

    private static bool VendorProfile(string profile,bool overlay) {
        if(!Disk.FileOk(profile)||!ModScanner.IsEldenProfile(profile))return false;
        string[] paths=PackagePaths.Matches(Disk.ReadText(profile,65536)).Select(m=>m.Groups["path"].Value).ToArray();
        return overlay?paths.SequenceEqual(new[]{"mod","mod_voiceover"}):paths.SequenceEqual(new[]{"mod"});
    }

    private static string? Bank(string package) {
        string sd=Path.Combine(package,"sd");
        if(!Directory.Exists(sd))return null;
        foreach(string preferred in new[]{Path.Combine(sd,"enus","vcmain.bnk"),Path.Combine(sd,"vcmain.bnk")})
            if(NonEmpty(preferred))return preferred;
        var dirs=new Queue<string>();
        var enus=Path.Combine(sd,"enus");
        if(Directory.Exists(enus))dirs.Enqueue(enus);
        dirs.Enqueue(sd);
        var options=new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true};
        int budget=2048;
        while(budget-->0&&dirs.TryDequeue(out var directory)) {
            Disk.Check(directory);
            foreach(string file in Directory.EnumerateFiles(directory,"*",options).Take(4096))
                if((Path.GetExtension(file).Equals(".bnk",StringComparison.OrdinalIgnoreCase)||
                    Path.GetExtension(file).Equals(".wem",StringComparison.OrdinalIgnoreCase))&&NonEmpty(file))return file;
            foreach(string folder in Directory.EnumerateDirectories(directory,"*",options).Take(512))
                if(dirs.Count<2048)dirs.Enqueue(folder);
        }
        return null;
    }

    private static ShimonPackage? At(string root) {
        var main=Path.Combine(root,"elden-ru.me3");
        var assets=Path.Combine(root,"mod");
        var overlay=Path.Combine(root,"mod_voiceover");
        try {
            if(!Directory.Exists(assets))return null;
            Disk.Check(assets);
            var mode=Path.Combine(root,"VoiceMode.txt");
            bool hasProfile=VendorProfile(main,false)||
                Disk.FileOk(main)&&Disk.FileOk(Path.Combine(root,"elden-voiceover.me3"))&&ModScanner.IsEldenProfile(main);
            bool marker=Disk.FileOk(mode)&&Disk.ReadText(mode,1024).Trim() is "" or "russian" or "voiceover";
            if(!hasProfile&&!marker)return null;
            string? over=Directory.Exists(overlay)?overlay:null;
            if(over is not null)Disk.Check(over);
            string? anchor=hasProfile?main:Bank(assets)??(over is not null?Bank(over):null);
            return anchor is null?null:new(root,assets,over,anchor);
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is RegexMatchTimeoutException){return null;}
    }

    internal static ShimonPackage? Find(string? selected) {
        if(string.IsNullOrWhiteSpace(selected))return null;
        string? start=Directory.Exists(selected)?selected:File.Exists(selected)?Path.GetDirectoryName(selected):null;
        if(start is null||!Path.IsPathFullyQualified(start))return null;
        foreach(var root in SignatureIndex.Parents(Path.TrimEndingDirectorySeparator(start)).Take(12)) {
            if(At(root) is not ShimonPackage p)continue;
            if(SignatureIndex.Eq(start,root)||SignatureIndex.Below(start,p.Base)||
                SignatureIndex.Below(start,Path.Combine(root,"mod_voiceover")))return p;
        }
        return null;
    }

    internal static VoiceEdition Edition(LauncherConfig c,ShimonPackage p) {
        if(c.SelectedVoiceEdition is VoiceEdition explicitEdition)return explicitEdition;
        return Disk.FileOk(p.ModeFile)&&Disk.ReadText(p.ModeFile,1024).Trim()=="voiceover"?VoiceEdition.VoiceOver:VoiceEdition.Dub;
    }

    internal static string? Loader(ShimonPackage p) =>
        Components.Check(Components.Me3,Path.Combine(p.Root,"loader","me3","bin","me3.exe"))
            ??Components.Check(Components.Me3,Path.Combine(p.Root,"loader","me3.exe"))
            ??Components.Check(Components.Me3,Path.Combine(p.Root,"loader","bin","me3.exe"));

    private static bool NonEmpty(string path)=>Disk.FileOk(path)&&new FileInfo(path).Length>0;

    internal static string OverlayBank(ShimonPackage p,VoiceEdition edition) =>
        (p.Overlay is string overlay?Bank(overlay):null)??throw new IOException(
            "SHIMON («"+VoiceEditions.Label(edition)+"»): нет непустого файла .bnk/.wem в "+
            Path.Combine(p.Root,"mod_voiceover","sd")+". Укажите полностью распакованный комплект SHIMON. Один слой mod не запускается.");

    internal static IReadOnlyList<(string Label,string Folder)> Layers(ShimonPackage p,VoiceEdition edition) {
        _=OverlayBank(p,edition);
        // The managed profile always mounts the user's complete Russian audio layer.
        // VoiceMode.txt still records the selected publisher mode.
        return [("elden-ru-auto",p.Base),("elden-voiceover",p.Overlay!)];
    }

    private static string Token(VoiceEdition edition)=>edition==VoiceEdition.VoiceOver?"voiceover":"russian";

    internal static void RecordMode(ShimonPackage p,VoiceEdition edition,LaunchTrace trace) {
        string wanted=Token(edition);
        if(!Disk.FileOk(p.ModeFile)||Disk.ReadText(p.ModeFile,4096).Trim()!=wanted)
            throw new IOException("SHIMON: не подтверждён режим "+wanted+" в "+p.ModeFile+".");
        trace.VoiceEvidence("Режим SHIMON: "+VoiceEditions.Label(edition)+"; проверено "+p.ModeFile+" = "+wanted);
    }

    private static string VerifyBankAt(ShimonPackage p,string source,string targetRoot) {
        var relative=Path.GetRelativePath(p.Overlay!,source);
        var target=Path.GetFullPath(relative,targetRoot);
        if(!SignatureIndex.Below(target,targetRoot)||!NonEmpty(source)||!NonEmpty(target)||
            new FileInfo(source).Length!=new FileInfo(target).Length)
            throw new IOException("SHIMON: звуковой файл второго слоя не найден в точке подключения: "+target+" (источник: "+source+").");
        return target;
    }

    internal static void RecordAddon(ShimonPackage p,VoiceEdition edition,string addon,string source,LaunchTrace trace) {
        string target=VerifyBankAt(p,source,addon);
        trace.VoiceEvidence("SHIMON addons: "+p.Base+" → "+p.Overlay+" (верхний слой), без regulation.bin.");
        trace.VoiceEvidence("SHIMON: проверен звуковой файл "+source+" → "+target);
        var localized=Path.Combine(p.Overlay!,"sd","enus");
        if(SignatureIndex.Below(source,localized)) {
            string primary=Path.Combine(addon,"sd",Path.GetRelativePath(localized,source));
            if(!NonEmpty(primary))throw new IOException("SHIMON: не найдена приоритетная ссылка Wwise: "+primary);
            trace.VoiceEvidence("SHIMON: проверена ссылка в первом пути поиска Wwise: "+primary);
        }
        RecordMode(p,edition,trace);
    }

    internal static void VerifyMe3(PreparedRun run,LaunchTrace trace,CancellationToken ct) {
        if(run.Plan.Shimon is not {} p||run.Stock!=null)return;
        ct.ThrowIfCancellationRequested();
        string profile=run.Toml??throw new IOException("SHIMON: не найден профиль ME3.");
        var doc=Toml.ToModel(Disk.ReadText(profile,128*1024));
        TomlTable[] rows=(doc.GetValueOrDefault("packages") as TomlTableArray??new()).ToArray();
        int a=Array.FindIndex(rows,r=>Equals(r.GetValueOrDefault("id"),"elden-ru-auto"));
        int b=Array.FindIndex(rows,r=>Equals(r.GetValueOrDefault("id"),"elden-voiceover"));
        if(a<0||b<=a||!ReforgedRecipe.Dependencies(rows[b],"load_after").Any(d=>d.Id=="elden-ru-auto"&&!d.Optional))
            throw new IOException("SHIMON: профиль ME3 должен подключать mod, затем mod_voiceover с обязательным load_after.");
        string Resolve(TomlTable row,string original,string label) {
            var raw=row.GetValueOrDefault("path") as string??throw new IOException("SHIMON: нет пути пакета "+label+".");
            string real=Path.GetFullPath(raw,Path.GetDirectoryName(Disk.Full(profile))!);
            string filtered=Path.Combine(run.Folder,"shimon_filtered",label);
            if(!(SignatureIndex.Eq(real,original)||SignatureIndex.Eq(real,filtered))||!Directory.Exists(real))
                throw new IOException("SHIMON: недоступный путь пакета "+label+": "+real);
            Disk.Check(real);
            return real;
        }
        string basePath=Resolve(rows[a],p.Base,"elden-ru-auto");
        string source=OverlayBank(p,run.Plan.ShimonEdition!.Value);
        string overlay=Resolve(rows[b],p.Overlay!,"elden-voiceover");
        string target=VerifyBankAt(p,source,overlay);
        trace.VoiceEvidence("SHIMON ME3: "+basePath+" → "+overlay+" (обязательный load_after).");
        trace.VoiceEvidence("SHIMON: проверен звуковой файл "+source+" → "+target);
    }

    internal static string? ErrRegulationGuard(ShimonPackage p,VoiceEdition edition,string? errData,CancellationToken ct) {
        if(errData==null)return null;
        var source=Path.Combine(errData,"regulation.bin");
        string? hash=null;
        foreach(var (_,layer) in Layers(p,edition)) {
            var regulation=Path.Combine(layer,"regulation.bin");
            Disk.Check(regulation);
            if(!File.Exists(regulation))continue;
            hash??=ConflictValidator.Hash(source,ct);
            if(!ConflictValidator.Match(hash,ConflictValidator.Hash(regulation,ct)))return hash;
        }
        return null;
    }

    private static void WriteValue(string file,string value) {
        try {
            var original=File.Exists(file)?Disk.ReadBytes(file,4096):null;
            bool bom=original is not null&&original.AsSpan().StartsWith(new byte[]{239,187,191});
            if(original!=null&&Disk.Utf8.GetString(original.AsSpan(bom?3:0)).Trim()==value)return;
            Disk.Write(file,value+Environment.NewLine,original,bom);
            if(Disk.ReadText(file,4096).Trim()!=value)
                throw new IOException("Запись не подтверждена: "+file);
        }catch(UnauthorizedAccessException e) {
            throw new IOException("Нет прав на запись "+file+". Выберите доступную для записи папку распакованного SHIMON.",e);
        }catch(IOException e) when((e.HResult&0xffff)==5){
            throw new IOException("Нет прав на запись "+file+". Выберите доступную для записи папку распакованного SHIMON.",e);
        }
    }

    internal static void WriteChoice(ShimonPackage p,VoiceEdition edition)=>WriteValue(p.ModeFile,Token(edition));

    internal static void SaveMode(ShimonPackage p,VoiceEdition edition) {
        _=Layers(p,edition);
        WriteValue(p.ModeFile,Token(edition));
    }

    internal static void SaveGame(ShimonPackage p,string game) {
        string exe=Path.Combine(Disk.Full(game),"eldenring.exe");
        if(!Disk.FileOk(exe))throw new IOException("Не найден eldenring.exe для GamePath.txt: "+exe);
        WriteValue(p.GameFile,exe);
    }
}
