using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace EldenRingLauncher;

internal enum Component { Game, Engine, Coop, Reforged, Voice, Patches, Fps, Quest }
internal sealed class ScanReport
{
    public Dictionary<Component, List<string>> Found { get; } =
        Enum.GetValues<Component>().ToDictionary(x => x, _ => new List<string>());
    public string? Steam { get; set; }
    public string? PreferredSteamGame { get; set; }
    public List<string> Me3Profiles { get; } = [];
    public int Visited { get; set; }
    public int Inaccessible { get; set; }
    public bool Limited { get; set; }
    public HashSet<string> CoopIncomplete { get; } = new(SignatureIndex.Cmp);
    public HashSet<string> FpsConfigOnly { get; } = new(SignatureIndex.Cmp);
    public HashSet<string> VoiceTextOnly { get; } = new(SignatureIndex.Cmp);
    public void Add(Component c,string path) {
        if (!Found[c].Contains(path, StringComparer.OrdinalIgnoreCase)) Found[c].Add(path);
    }
}
internal static class ModScanner
{
    public static bool Game(string? p) => Disk.FileOk(Disk.Child(p, "eldenring.exe"));
    public static bool Steam(string? p) => Path.GetFileName(p)?.Equals("steam.exe", StringComparison.OrdinalIgnoreCase) == true && Disk.FileOk(p);
    public static bool Engine(string? p) => Disk.FileOk(Disk.Child(p,"modengine2_launcher.exe")) &&
        Disk.FileOk(Disk.Child(p,"config_eldenring.toml")) && Disk.FileOk(Disk.Child(p,"modengine2","bin","modengine2.dll"));
    public static string? CoopDll(string? p) {
        if (!Disk.FileOk(Disk.Child(p,"ersc_settings.ini"))) return null;
        string? active = Disk.Child(p,"ersc.dll"), off = Disk.Child(p,"ersc.dll.off");
        if (Native(active) && !File.Exists(off!)) return active;
        if (Native(off) && !File.Exists(active!)) return off;
        return null;
    }
    public static string? ErrData(string? p)=>ContentScan.ErrAt(p)?.Data;
    private static readonly string[] ErrNames = ["err.dll","reforged.dll","erreforged.dll","elden_ring_reforged.dll"];
    internal static bool IsErrNative(string name)=>ErrNames.Contains(name,SignatureIndex.Cmp);
    internal static bool Native(string? file) {
        try {
            if(!Disk.FileOk(file))return false;
            Disk.Pe64(file!,true);return true;
        }catch(Exception e) when(ContentScan.Recoverable(e)){return false;}
    }
    internal static string? BundledCoop(string? root,string? data) {
        if(root is null||data is null)return null;
        return ContentScan.Bundled(root,data);
    }
    internal static IEnumerable<string> ErrEvidence(string? root)=>ContentScan.ErrAt(root)?.Natives??[];
    public static List<string> ErrDlls(string? root, CancellationToken ct) {
        string[] candidates=ContentScan.ErrAt(root)?.Natives??[];
        if(candidates.Length<=1)return candidates.ToList();
        string first=ConflictValidator.Hash(candidates[0],ct);
        if(candidates.Skip(1).Any(x=>!ConflictValidator.Match(first,ConflictValidator.Hash(x,ct))))
            throw new IOException("Найдено несколько разных основных DLL Reforged. Укажите папку одной установки или используйте её штатный профиль.");
        return [candidates[0]];
    }
    public static bool Err(string? root)=>ContentScan.ErrAt(root)!=null;
    public static string? VoiceData(string? p)=>ShimonVoice.Find(p)?.Base??ContentScan.VoiceAt(p);
    public static bool Patch(string? p) => Disk.FileOk(Disk.Child(p,"regulation.bin"));

    public static IEnumerable<string> SteamCandidates() {
        var paths = new List<string>();
        if (OperatingSystem.IsWindows()) foreach (var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})
        foreach (var view in new[]{RegistryView.Registry32,RegistryView.Registry64}) try {
            using var k = RegistryKey.OpenBaseKey(hive,view);
            using var steam = k.OpenSubKey(@"Software\Valve\Steam");
            if (steam is null) continue;
            foreach (var name in new[]{"SteamPath","InstallPath"})
                if (steam.GetValue(name) is string directory) paths.Add(Path.Combine(directory,"steam.exe"));
            if (steam.GetValue("SteamExe") is string exe) paths.Add(exe);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        foreach (var special in new[]{Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.ProgramFiles}) {
            string dir = Environment.GetFolderPath(special);
            if (!string.IsNullOrEmpty(dir)) paths.Add(Path.Combine(dir,"Steam","steam.exe"));
        }
        return paths.Where(Steam).Select(Disk.Full).Distinct(StringComparer.OrdinalIgnoreCase);
    }
    private static readonly Regex VdfQuoted = new("\"((?:\\\\.|[^\"\\\\])*)\"",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    internal static IReadOnlyList<string> VdfPathValues(string text) {
        // Old format stores "1" "D:\\SteamLibrary"; modern format uses "path".
        var tokens = VdfQuoted.Matches(text).Cast<Match>().ToArray();
        var roots = new List<string>();
        for (int i=0;i+1<tokens.Length;i++) {
            var left = tokens[i]; var right=tokens[i+1];
            if (text.AsSpan(left.Index+left.Length,right.Index-left.Index-left.Length).Trim().Length!=0) continue;
            string key=left.Groups[1].Value, value=right.Groups[1].Value.Replace("\\\\","\\").Replace("\\\"","\"");
            if (key.Equals("path",StringComparison.OrdinalIgnoreCase) || key.All(char.IsAsciiDigit))
                if (Path.IsPathFullyQualified(value)) roots.Add(value);
        }
        return roots;
    }
    private static IEnumerable<string> SteamLibraries(string steam) {
        var libraries=new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetDirectoryName(steam)! };
        foreach (var sub in new[]{"steamapps","config"}) {
            string vdf=Path.Combine(Path.GetDirectoryName(steam)!,sub,"libraryfolders.vdf");
            if (!Disk.FileOk(vdf)) continue;
            try { foreach(var dir in VdfPathValues(Disk.ReadText(vdf,1024*1024))) libraries.Add(Disk.Full(dir)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or RegexMatchTimeoutException) { }
        }
        return libraries;
    }
    public static IEnumerable<string> SteamGames(string steam) {
        foreach (var library in SteamLibraries(steam)) {
            string apps=Path.Combine(library,"steamapps"), manifest=Path.Combine(apps,"appmanifest_1245620.acf");
            string name="ELDEN RING";
            if (Disk.FileOk(manifest)) try {
                var m=Regex.Match(Disk.ReadText(manifest,256*1024),"\"installdir\"\\s+\"([^\"\\r\\n]+)\"",
                    RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
                var raw=m.Groups[1].Value;
                if (m.Success&&raw is not("." or "..")&&raw.IndexOfAny(Path.GetInvalidFileNameChars())<0&&raw==Path.GetFileName(raw)) name=raw;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RegexMatchTimeoutException) { }
            string game=Path.Combine(apps,"common",name,"Game");
            if (Game(game)) yield return game;
        }
    }
    public static ScanReport Scan(LauncherConfig c,CancellationToken ct,IEnumerable<string>? defaultRoots=null,bool allLocalDrives=false,TimeSpan? timeBudget=null) {
        ct.ThrowIfCancellationRequested();
        ContentScan.Invalidate();
        var result=new ScanReport {Steam= Steam(c.Steam) ? c.Steam : SteamCandidates().FirstOrDefault()};
        var games=new List<string>();
        if(result.Steam!=null) {
            games.AddRange(SteamGames(result.Steam));
            if(games.Count==1)result.PreferredSteamGame=games[0];
        }
        if(Game(c.Game))games.Insert(0,c.Game!);
        foreach(var game in games)result.Add(Component.Game,game);
        string? configuredRoot=null;
        if(!string.IsNullOrEmpty(c.Root))try {
            var path=Disk.Full(c.Root);
            if(Directory.Exists(path))configuredRoot=path;
        }catch(Exception e) when(ContentScan.Recoverable(e)){}
        var selected=allLocalDrives?null:configuredRoot;
        var defaults=(defaultRoots??ContentScan.Defaults()).ToArray();
        // Keep explicit stored paths valid even outside the discovery area. Only
        // new automatic discoveries honor the selected scope.
        var roots=selected is null?defaults:[selected];
        var priority=selected is null?games.AsEnumerable()
            .Concat(configuredRoot!=null?[configuredRoot]:[])
            .Concat(result.Steam!=null?SteamLibraries(result.Steam).Where(x=>!SignatureIndex.Eq(x,Path.GetPathRoot(x))):[])
            .Concat(defaults.Where(p=>!SignatureIndex.Eq(p,Path.GetPathRoot(p)))):[];

        var index=ContentScan.Walk(roots,result,selected is null?70000:110000,ct,
            gatherTools:true,broad:selected is null,priority:priority,timeBudget:timeBudget);
        ct.ThrowIfCancellationRequested();
        Populate(result,index,ct,requireShimon:allLocalDrives);
        if(Engine(c.Engine))result.Add(Component.Engine,c.Engine!);
        return result;
    }
    private static void Populate(ScanReport result,SignatureIndex index,CancellationToken ct=default,bool requireShimon=false) {
        var err=index.Layouts();
        foreach(var layout in err) {
            ct.ThrowIfCancellationRequested();
            ContentScan.Learn(layout);result.Add(Component.Reforged,layout.Root);
            bool canonical=layout.Natives.Any(x=>SignatureIndex.Eq(SignatureIndex.CanonicalErrRoot(x),layout.Root));
            var bundled=index.Coops.Where(x=>SignatureIndex.Below(x,canonical?layout.Root:layout.Data)&&CoopDll(x)!=null).ToArray();
            ContentScan.LearnBundled(layout.Root,layout.Data,bundled);
        }
        foreach(var folder in index.Coops) {
            ct.ThrowIfCancellationRequested();
            if(CoopDll(folder)!=null)result.Add(Component.Coop,folder);else result.CoopIncomplete.Add(folder);
        }
        var errData=err.Select(x=>x.Data).ToHashSet(SignatureIndex.Cmp);
        foreach(var voice in index.AudioRoots.Concat(index.TextRoots).Except(errData,SignatureIndex.Cmp).Distinct(SignatureIndex.Cmp)) {
            ct.ThrowIfCancellationRequested();
            if(Game(voice))continue;
            if(ShimonVoice.Find(voice) is ShimonPackage shimon){result.Add(Component.Voice,shimon.Root);continue;}
            if(requireShimon)continue;
            result.Add(Component.Voice,voice);
            ContentScan.LearnVoice(voice,index.Anchors[voice]);
            if(!index.AudioRoots.Contains(voice))result.VoiceTextOnly.Add(voice);
        }
    }
    internal static bool IsEldenProfile(string path) {
        try {
            if(!Disk.FileOk(path))return false;
            var text=Disk.ReadText(path,512*1024);
            return Regex.IsMatch(text,@"(?im)^\s*game\s*=\s*[""']eldenring[""']\s*(?:#.*)?$",RegexOptions.None,TimeSpan.FromSeconds(1));
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or RegexMatchTimeoutException){return false;}
    }
    internal static string? PickProfile(IEnumerable<string> paths) {
        var all=paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return all.OrderBy(x=>Path.GetFileName(x).Equals("elden-ru.me3",StringComparison.OrdinalIgnoreCase)?0:
            Path.GetFileName(x).Contains("voiceover",StringComparison.OrdinalIgnoreCase)?2:
            Path.GetFileName(x).Equals("eldenring-default.me3",StringComparison.OrdinalIgnoreCase)?3:1)
            .ThenBy(x=>x.Length).FirstOrDefault();
    }
    internal static bool Installed(LauncherConfig c,Component k,string? p) => k switch {
        Component.Game=>Game(p), Component.Engine=>Engine(p), Component.Coop=>CoopDll(p)!=null,
        Component.Reforged=>Err(p), Component.Voice=>VoiceData(p)!=null, Component.Patches=>Patch(p),
        Component.Fps=>OptionalMods.Find(k,p)!=null||c.FilesMode==BuildFiles.Adapted&&VerifiedAddons.Find(k)!=null, Component.Quest=>OptionalMods.Find(k,p)!=null||QuestResources.Find(p)!=null||
            c.QuestPathSelected&&QuestPathImport.Installed(QuestPathImport.Target)!=null,_=>false
    };
    internal static LauncherConfig WithoutMissing(LauncherConfig c) {
        Mods flags=c.Enabled;
        foreach(var x in new[]{(Mods.Coop,Component.Coop,c.Coop),(Mods.Reforged,Component.Reforged,c.Reforged),
                               (Mods.Voice,Component.Voice,c.Voice),(Mods.Fps,Component.Fps,c.Fps),(Mods.Quest,Component.Quest,c.Quest)}) {
            if(!flags.HasFlag(x.Item1))continue;
            if(x.Item1==Mods.Coop&&CoopDll(EffectiveCoop(c))!=null)continue;
            if(!Installed(c,x.Item2,x.Item3))flags &= ~x.Item1;
        }
        return c with {Enabled=flags};
    }
    internal static string? SteamCoop(string? game) {
        var installed=Disk.Child(game,"SeamlessCoop");
        return Game(game)&&CoopDll(installed) is string dll&&
            Path.GetFileName(dll).Equals("ersc.dll",StringComparison.OrdinalIgnoreCase)?installed:null;
    }
    internal static string? EffectiveCoop(LauncherConfig c) {
        var installed=Disk.Child(c.Game,"SeamlessCoop");
        if(c.Mode==LaunchMode.Standard)return installed;
        if(c.CoopManual)return c.Coop;
        return SteamCoop(c.Game)
            ??(c.Enabled.HasFlag(Mods.Reforged)?BundledCoop(c.Reforged,ErrData(c.Reforged)):null)
            ??(CoopDll(c.Coop)!=null?c.Coop:installed);
    }
    internal static string? Resolve(Component kind,string selection,CancellationToken ct) {
        var choices=ResolveOptions(kind,selection,ct);
        return choices.Count==1?choices[0]:null;
    }
    internal static IReadOnlyList<string> ResolveOptions(Component kind,string selection,CancellationToken ct) {
        static IReadOnlyList<string> Candidate(string? path)=>path is null?[]:[path];
        string p=Path.TrimEndingDirectorySeparator(Disk.Full(selection));Disk.Check(p);
        if(kind==Component.Voice&&ShimonVoice.Find(p) is ShimonPackage shimon)return [shimon.Root];
        if(File.Exists(p)) {
            string leaf=Path.GetFileName(p).ToLowerInvariant();
            if(kind is Component.Fps or Component.Quest)return Candidate(OptionalMods.Find(kind,p)?.Dll);
            if(kind==Component.Coop&&leaf is "ersc.dll" or "ersc.dll.off" or "ersc_settings.ini")
                return Candidate(CoopDll(Path.GetDirectoryName(p))!=null?Path.GetDirectoryName(p):null);
            if(kind==Component.Voice&&SignatureIndex.VoiceRoot(p,selectedAssets:true) is string voice&&SignatureIndex.Eq(VoiceData(voice),voice))return [voice];
            if(kind==Component.Reforged&&(leaf=="regulation.bin"||IsErrNative(leaf))) {
                if(leaf=="regulation.bin")return Candidate(ErrAtDataDirectory(p));
                foreach(var parent in SignatureIndex.Parents(Path.GetDirectoryName(p)).Where(x=>!SignatureIndex.Eq(x,Path.GetPathRoot(x)))) {
                    if(ContentScan.ErrAt(parent) is ErrLayout layout&&layout.Natives.Contains(p,SignatureIndex.Cmp))return [layout.Root];
                }
            }
            return [];
        }
        if(!Directory.Exists(p))return [];
        var report=new ScanReport();
        var index=ContentScan.Walk([p],report,110000,ct,selectedVoiceAssets:kind==Component.Voice);
        if(kind==Component.Voice) {
            var combined=index.AudioRoots.Concat(index.TextRoots).Distinct(SignatureIndex.Cmp)
                .Where(x=>!SignatureIndex.Below(x,p)&&SignatureIndex.Eq(ErrData(x),x)).ToArray();
            foreach(var x in combined){index.AudioRoots.Remove(x);index.TextRoots.Remove(x);}
        }
        Populate(report,index);
        if(kind==Component.Reforged&&report.Found[kind].Count==0&&(index.Regulations.Count>0||index.ErrNatives.Count>0)) {
            foreach(string parent in SignatureIndex.Parents(Path.GetDirectoryName(p)).Take(4)) {
                ct.ThrowIfCancellationRequested();
                if(SignatureIndex.Eq(parent,Path.GetPathRoot(parent))||Game(parent))break;
                var nearby=ContentScan.Walk([parent],null,18000,ct);
                var anchored=nearby.Layouts().Where(x=>index.Regulations.Contains(x.Data)||x.Natives.Any(index.ErrNatives.Contains)).ToArray();
                if(anchored.Length==0)continue;
                foreach(var layout in anchored){ContentScan.Learn(layout);report.Add(kind,layout.Root);}
                break;
            }
        }
        var matches=report.Found[kind];
        if(kind==Component.Voice&&matches.Count>1) {
            var audio=matches.Where(x=>!report.VoiceTextOnly.Contains(x)).ToList();
            if(audio.Count>0)matches=audio;
        }
        if(matches.FirstOrDefault(x=>SignatureIndex.Eq(x,p)) is string exact)return [exact];
        if(matches.Count!=0)return matches.Order(SignatureIndex.Cmp).ToArray();
        if(kind==Component.Reforged&&(index.Regulations.Count>0||index.ErrNatives.Count>0))
            throw new IOException("Комплект Reforged не подтверждён: для запуска нужны regulation.bin и известная x64 DLL Reforged, например err.dll или elden_ring_reforged.dll. Один regulation.bin не определяет мод.");
        if(kind==Component.Coop&&report.CoopIncomplete.Count>0)
            throw new IOException("Найдена только часть Seamless Co-op: для запуска нужны одна ersc.dll и её ersc_settings.ini в одной папке.");
        if(kind==Component.Fps&&report.FpsConfigOnly.Count>0)
            throw new IOException("Найден INI Unlock FPS, но рядом нет подходящей DLL. Без DLL мод не загрузится.");
        if(report.Limited)throw new IOException("Поиск достиг предела. Выберите более узкую папку.");
        return [];
    }
    private static string? ErrAtDataDirectory(string path) {
        foreach(string parent in SignatureIndex.Parents(Path.GetDirectoryName(path)).Where(x=>!SignatureIndex.Eq(x,Path.GetPathRoot(x))))
            if(ContentScan.ErrAt(parent) is ErrLayout layout&&SignatureIndex.Eq(Path.Combine(layout.Data,"regulation.bin"),path))return layout.Root;
        return null;
    }
    public static string? Choose(string? current,IEnumerable<string> candidates,Func<string?,bool> good) {
        if(good(current)) return current;
        var found=candidates.Where(x=>good(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x.Length).ToArray();
        if(found.Length==0) return current;
        if(found.Length==1 || found.Skip(1).All(x=>x.StartsWith(found[0]+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))) return found[0];
        return current;
    }
}
