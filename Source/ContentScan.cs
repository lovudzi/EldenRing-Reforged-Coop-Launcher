using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace EldenRingLauncher;

internal sealed record ErrLayout(string Root,string Data,string[] Natives);
internal sealed class SignatureIndex
{
    internal static readonly StringComparer Cmp=StringComparer.OrdinalIgnoreCase;
    internal readonly HashSet<string> Regulations=new(Cmp), ErrNatives=new(Cmp), AudioRoots=new(Cmp), TextRoots=new(Cmp), Coops=new(Cmp);
    internal readonly HashSet<string> Subset=new(Cmp);
    internal readonly Dictionary<string,string> Anchors=new(Cmp);
    private readonly Dictionary<string,int> errAssets=new(Cmp);
    internal static bool Eq(string? a,string? b)=>Cmp.Equals(a,b);
    internal static bool Below(string child,string parent)=>Eq(child,parent)||
        child.StartsWith(Path.EndsInDirectorySeparator(parent)?parent:parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    internal static IEnumerable<string> Parents(string? start) {
        for(var p=start;p!=null;p=Path.GetDirectoryName(p))yield return p;
    }
    internal static string? VoiceRoot(string file,string? boundary=null,bool selectedAssets=false) {
        var parents=Parents(Path.GetDirectoryName(file));
        if(boundary!=null) {
            var within=parents.TakeWhile(p=>Below(p,boundary)&&!Eq(p,boundary)).Reverse();
            parents=selectedAssets?within.Concat(parents):within;
        }
        var ext=Path.GetExtension(file);
        if(Eq(ext,".bnk")||Eq(ext,".wem"))
            return parents
                .Where(p=>Eq(Path.GetFileName(p),"sd")||Eq(Path.GetFileName(p),"sound"))
                .Select(Path.GetDirectoryName).FirstOrDefault(p=>p!=null&&!Eq(p,Path.GetPathRoot(p)));
        if(file.EndsWith(".msgbnd.dcx",StringComparison.OrdinalIgnoreCase))
            foreach(var p in parents) {
                var parent=Path.GetDirectoryName(p);
                if((Eq(Path.GetFileName(p),"rus")||selectedAssets&&Eq(Path.GetFileName(p),"engus"))&&Eq(Path.GetFileName(parent),"msg")&&Path.GetDirectoryName(parent) is string root&&
                    !Eq(root,Path.GetPathRoot(root))&&(boundary is null||selectedAssets||Below(root,boundary)))return root;
            }
        return null;
    }
    internal void Record(string folder,string file,string scope,bool selectedVoiceAssets) {
        var leaf=Path.GetFileName(file).ToLowerInvariant();
        if(leaf=="regulation.bin"&&!ModScanner.Game(folder)&&!Disk.FileOk(Path.Combine(folder,"patch_meta.json"))&&Disk.FileOk(file))
            Regulations.Add(folder);
        if(leaf is "ersc.dll" or "ersc.dll.off" or "ersc_settings.ini")
            if(Disk.FileOk(file))Coops.Add(folder);
        if(ModScanner.IsErrNative(leaf)&&ModScanner.Native(file))ErrNatives.Add(file);
        if(VoiceRoot(file,scope,selectedVoiceAssets) is string source&&Disk.FileOk(file)) {
            var set=leaf.EndsWith(".msgbnd.dcx",StringComparison.OrdinalIgnoreCase)?TextRoots:AudioRoots;
            set.Add(source);
            if(!Anchors.TryGetValue(source,out var previous)||SignatureIndex.Cmp.Compare(file,previous)<0)Anchors[source]=file;
        }
        string? layer=leaf.EndsWith(".emevd.dcx")||leaf.EndsWith(".emevd")?"event":
            leaf.EndsWith(".chrbnd.dcx")||leaf.EndsWith(".anibnd.dcx")||leaf.EndsWith(".chrbnd")||leaf.EndsWith(".anibnd")?"chr":null;
        if(layer!=null&&Parents(folder).TakeWhile(x=>Below(x,scope)).FirstOrDefault(x=>Eq(Path.GetFileName(x),layer)) is string resource&&
            Path.GetDirectoryName(resource) is string data&&Below(data,scope)&&Disk.FileOk(file))
            errAssets[data]=errAssets.GetValueOrDefault(data)|(layer=="event"?1:2);
    }
    internal static string? CanonicalErrRoot(string native) {
        if(!Eq(Path.GetFileName(native),"reforged.dll"))return null;
        foreach(var dir in Parents(Path.GetDirectoryName(native)).Take(12)) {
            var engine=Path.GetDirectoryName(dir);
            if(!Eq(Path.GetFileName(dir),"dll")||!Eq(Path.GetFileName(engine),"modengine"))continue;
            var internals=Path.GetDirectoryName(engine);
            if(Eq(Path.GetFileName(internals),"internals"))return Path.GetDirectoryName(internals);
        }
        return null;
    }
    private static bool IsShimonLayer(string data) {
        var leaf=Path.GetFileName(data);
        if(!Eq(leaf,"mod")&&!Eq(leaf,"mod_voiceover"))return false;
        return ShimonVoice.Find(data) is ShimonPackage p&&
            (Eq(data,p.Base)||Eq(data,Path.Combine(p.Root,"mod_voiceover")));
    }
    internal ErrLayout[] Layouts() {
        var roots=new Dictionary<string,ErrLayout>(Cmp);
        var dataRoots=Regulations.Where(x=>!IsShimonLayer(x)).ToHashSet(Cmp);
        var claimed=new HashSet<string>(Cmp);
        var canonical=ErrNatives.Select(x=>(Dll:x,Root:CanonicalErrRoot(x))).Where(p=>p.Root!=null).ToArray();
        foreach(var group in canonical.GroupBy(x=>x.Root!,Cmp)) {
            string package=group.Key;
            if(!Subset.Contains(package)||!dataRoots.TryGetValue(Path.Combine(package,"mod"),out var data))continue;
            var dlls=group.Select(x=>x.Dll).Order(Cmp).ToArray();
            roots[package]=new(package,data,dlls);claimed.Add(data);
        }
        var canonicalDlls=canonical.Select(x=>x.Dll).ToHashSet(Cmp);
        var orphan=new List<string>();
        var within=new Dictionary<string,List<string>>(Cmp);
        foreach(var dll in ErrNatives) {
            if(canonicalDlls.Contains(dll))continue; // a missing sibling cannot be substituted by another package
            var data=Parents(Path.GetDirectoryName(dll)).FirstOrDefault(dataRoots.Contains);
            if(data is null){orphan.Add(dll);continue;}
            if(claimed.Contains(data))continue;
            if(!within.TryGetValue(data,out var list))within[data]=list=[];
            list.Add(dll);
        }
        foreach(var p in within)if(!roots.ContainsKey(p.Key))roots[p.Key]=new(p.Key,p.Key,p.Value.Order(Cmp).ToArray());
        if(orphan.Count==0)return roots.Values.ToArray();
        // A DLL and data folder can be siblings, but never invent a pairing across
        // different collections when there are multiple viable data folders.
        var left=dataRoots.Where(x=>!within.ContainsKey(x)&&!claimed.Contains(x)).ToArray();
        foreach(var dll in orphan) {
            var parent=Path.GetDirectoryName(dll)!;
            foreach(string group in Parents(parent)) {
                if(Eq(group,Path.GetPathRoot(group))||!Subset.Contains(group))break;
                var scoped=left.Where(x=>Below(x,group)).ToArray();
                var strong=scoped.Where(x=>errAssets.GetValueOrDefault(x)==3).Take(2).ToArray();
                var matching=strong.Length==0?scoped.Where(x=>!AudioRoots.Contains(x)).Take(2).ToArray():strong;
                if(matching.Length==0)continue;
                if(matching.Length==1) {
                    var all=orphan.Where(x=>Below(x,group)).Order(Cmp).ToArray();
                    var data=matching[0];
                    if(!roots.Values.Any(x=>Below(x.Data,group)))roots[group]=new(group,data,all);
                }
                break;
            }
        }
        return roots.Values.OrderBy(x=>x.Root,Cmp).ToArray();
    }
}

internal static class ContentScan
{
    private static readonly Regex VariantName=new(@"(?:^|[^a-z0-9])(?:backups?|optional|old)(?=$|[^a-z]|versions?(?:$|[^a-z])|files?(?:$|[^a-z])|copy(?:$|[^a-z]))",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool IsVariantDirectory(string name)=>VariantName.IsMatch(name);
    private static readonly EnumerationOptions Local=new(){IgnoreInaccessible=false,AttributesToSkip=FileAttributes.ReparsePoint};
    private static readonly ConcurrentDictionary<string,(long Timestamp,ErrLayout? Result)> ErrCache=new(SignatureIndex.Cmp);
    private static readonly ConcurrentDictionary<string,(long Timestamp,string? Result)> VoiceCache=new(SignatureIndex.Cmp);
    private static readonly ConcurrentDictionary<string,(string? Path,long Time)> BundledCache=new(SignatureIndex.Cmp);
    internal static void Invalidate() {ErrCache.Clear();VoiceCache.Clear();BundledCache.Clear();VoiceAnchors.Clear();}
    internal static void LearnBundled(string root,string data,IEnumerable<string> paths) {
        var list=paths.Distinct(SignatureIndex.Cmp).ToArray();
        BundledCache[root]=(list.Length==1?list[0]:null,Environment.TickCount64);
    }
    internal static string? Bundled(string root,string data) {
        long now=Environment.TickCount64;
        if(BundledCache.TryGetValue(root,out var cached)&&
            (cached.Path is not null&&ModScanner.CoopDll(cached.Path)!=null||cached.Path is null&&now-cached.Time<60000))return cached.Path;
        bool canonical=ErrAt(root)?.Natives.Any(x=>SignatureIndex.Eq(SignatureIndex.CanonicalErrRoot(x),root))==true;
        var scan=Walk([canonical?root:data],null,30000,CancellationToken.None);
        LearnBundled(root,data,scan.Coops.Where(x=>ModScanner.CoopDll(x)!=null));
        return BundledCache[root].Path;
    }
    internal static IEnumerable<string> Defaults() {
        string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if(!string.IsNullOrEmpty(desktop))yield return desktop;
        string documents=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if(!string.IsNullOrEmpty(documents))yield return documents;
        if(!string.IsNullOrEmpty(profile)) {
            if(OperatingSystem.IsWindows()) {
                string? relocated=null;
                try {
                    using var shell=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
                    relocated=shell?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") as string;
                }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException){}
                if(!string.IsNullOrWhiteSpace(relocated))yield return Environment.ExpandEnvironmentVariables(relocated);
            }
            yield return Path.Combine(profile,"Downloads");
        }
        if(OperatingSystem.IsWindows())
            foreach(var d in DriveInfo.GetDrives()) {
                string? candidate=null;
                try {if((d.DriveType is DriveType.Fixed or DriveType.Removable)&&d.IsReady)candidate=d.RootDirectory.FullName;}
                catch(IOException){}catch(UnauthorizedAccessException){}
                if(candidate!=null)yield return candidate;
            }
    }

    private static bool SkipSystem(string p) {
        if(!OperatingSystem.IsWindows())return false;
        string? parent=Path.GetDirectoryName(p);
        if(parent is null||!SignatureIndex.Eq(parent,Path.GetPathRoot(parent)))return false;
        return new[]{"Windows","System Volume Information","$Recycle.Bin","Recovery"}.Contains(Path.GetFileName(p),SignatureIndex.Cmp);
    }
    internal static SignatureIndex Walk(IEnumerable<string> roots,ScanReport? report,int limit,CancellationToken ct,
        bool gatherTools=false, bool broad=false,IEnumerable<string>? priority=null,bool selectedVoiceAssets=false, TimeSpan? timeBudget=null) {
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        bool TimedOut()=>timeBudget is {} budget&&System.Diagnostics.Stopwatch.GetElapsedTime(start)>=budget;
        var index=new SignatureIndex();
        var queue=new Queue<(string Path,bool Broad,string Scope)>();
        var seen=new HashSet<string>(SignatureIndex.Cmp);
        var urgent=new Queue<(string Path,bool Broad,string Scope)>();
        var generated=new HashSet<string>(SignatureIndex.Cmp);
        if(gatherTools)foreach(var folder in new[]{Workspace.Active,ProfileBuilder.PatchCache})generated.Add(folder);
        void Enqueue(IEnumerable<string> list,Queue<(string,bool,string)> target,bool isBroad) {
            foreach(var raw in list) {
                try {
                    var p=Path.TrimEndingDirectorySeparator(Disk.Full(raw));
                    if(Directory.Exists(p)&&seen.Add(p))target.Enqueue((p,isBroad,p));
                }catch(Exception e) when(Recoverable(e)){}
            }
        }
        Enqueue(priority??[],urgent,false);
        Enqueue(roots,queue,broad);
        int files=0,visited=0,turn=0;
        // Nearby user folders and Steam get priority, but cannot starve the
        // breadth-first walk of the fixed drives.
        bool Next(out (string Path,bool Broad,string Scope) node) =>
            ++turn%4==0?(queue.TryDequeue(out node)||urgent.TryDequeue(out node)):
                (urgent.TryDequeue(out node)||queue.TryDequeue(out node));
        while(Next(out var node)) {
            ct.ThrowIfCancellationRequested();
            try {
                string p=node.Path;
                if(++visited>limit||TimedOut()){if(report!=null)report.Limited=true;break;}
                Disk.Check(p);
                index.Subset.Add(p);
                if(report!=null)report.Visited++;
                if(gatherTools&&report!=null) {
                    if(File.Exists(Path.Combine(p,"eldenring.exe"))&&ModScanner.Game(p))report.Add(Component.Game,p);
                    if(File.Exists(Path.Combine(p,"modengine2_launcher.exe"))&&ModScanner.Engine(p))report.Add(Component.Engine,p);
                    if(Disk.FileOk(Path.Combine(p,"patch_meta.json"))&&ModScanner.Patch(p))report.Add(Component.Patches,p);
                }
                foreach(var f in Directory.EnumerateFiles(p,"*",Local)) {
                    ct.ThrowIfCancellationRequested();
                    if(++files>2_000_000||TimedOut()){if(report!=null)report.Limited=true;return index;}
                    index.Record(p,f,node.Scope,selectedVoiceAssets);
                    if(report is null)continue;
                    foreach(var k in new[]{Component.Fps,Component.Quest})
                        if(OptionalMods.IsCandidateName(k,Path.GetFileName(f))&&OptionalMods.Find(k,f) is Addon addon)report.Add(k,addon.Dll);
                    if(OptionalMods.IsFpsIniName(Path.GetFileName(f))&&OptionalMods.RecognizedFpsConfig(f)&&report.FpsConfigOnly.Count<500)
                        report.FpsConfigOnly.Add(f);
                    if(gatherTools&&report.Me3Profiles.Count<100&&f.EndsWith(".me3",StringComparison.OrdinalIgnoreCase)&&
                        ModScanner.IsEldenProfile(f)&&!report.Me3Profiles.Contains(f,SignatureIndex.Cmp))report.Me3Profiles.Add(f);
                }
                var next=!node.Broad&&broad?urgent:queue;
                foreach(var d in Directory.EnumerateDirectories(p,"*",Local)) {
                    ct.ThrowIfCancellationRequested();
                    if(generated.Contains(d)||node.Broad&&SkipSystem(d)||IsVariantDirectory(Path.GetFileName(d)))continue;
                    if(TimedOut()){if(report!=null)report.Limited=true;return index;}
                    if(seen.Count>=limit*2){if(report!=null)report.Limited=true;break;}
                    if(seen.Add(d))next.Enqueue((d,node.Broad,node.Scope));
                }
            }catch(Exception e) when(Recoverable(e)) {if(report!=null)report.Inaccessible++;}
        }
        return index;
    }

    internal static bool Recoverable(Exception e)=>e is IOException or UnauthorizedAccessException or ArgumentException or
        System.Security.SecurityException or NotSupportedException;

    internal static ErrLayout? ErrAt(string? root,bool fresh=false) {
        if(root is null||!Directory.Exists(root))return null;
        try {
            var key=Path.TrimEndingDirectorySeparator(Disk.Full(root));
            Disk.Check(key);
            long now=Environment.TickCount64;
            if(!fresh&&ErrCache.TryGetValue(key,out var old)&&
                (old.Result is null||Disk.FileOk(Path.Combine(old.Result.Data,"regulation.bin"))&&old.Result.Natives.All(Disk.FileOk)))
                return old.Result;
            var scan=Walk([key],null,30000,CancellationToken.None);
            var results=scan.Layouts();
            var found=results.FirstOrDefault(x=>SignatureIndex.Eq(x.Root,key))??(results.Length==1?results[0]:null);
            if(ErrCache.Count>256)ErrCache.Clear();
            if(found is not null)ErrCache[key]=(now,found);
            return found;
        }catch(Exception e) when(Recoverable(e)){return null;}
    }
    internal static void Learn(ErrLayout layout) {
        if(ErrCache.Count>256)ErrCache.Clear();
        ErrCache[layout.Root]=(Environment.TickCount64,layout);
    }
    internal static void LearnVoice(string root,string anchor) {
        VoiceAnchors[root]=anchor;
        VoiceCache[root]=(Environment.TickCount64,root);
    }
    private static readonly ConcurrentDictionary<string,string> VoiceAnchors=new(SignatureIndex.Cmp);
    internal static string? VoiceAt(string? root) {
        if(root is null||!Directory.Exists(root)||ModScanner.Game(root))return null;
        try {
            var key=Path.TrimEndingDirectorySeparator(Disk.Full(root));Disk.Check(key);
            long now=Environment.TickCount64;
            if(VoiceCache.TryGetValue(key,out var cached)&&cached.Result!=null&&
                VoiceAnchors.TryGetValue(cached.Result,out var anchor)&&Disk.FileOk(anchor))return cached.Result;
            var index=Walk([key],null,30000,CancellationToken.None,selectedVoiceAssets:true);
            var err=index.Layouts().Select(x=>x.Data).ToHashSet(SignatureIndex.Cmp);
            var candidates=index.AudioRoots.Concat(index.TextRoots).Except(err,SignatureIndex.Cmp).Distinct(SignatureIndex.Cmp)
                .Where(x=>!ModScanner.Game(x)&&(SignatureIndex.Below(x,key)||!SignatureIndex.Eq(ErrAt(x)?.Data,x))).ToArray();
            var audio=candidates.Where(index.AudioRoots.Contains).ToArray();
            var preferred=audio.Length==0?candidates:audio;
            string? found=preferred.Contains(key,SignatureIndex.Cmp)?key:preferred.Length==1?preferred[0]:null;
            if(VoiceCache.Count>256){VoiceCache.Clear();VoiceAnchors.Clear();}
            if(found!=null){
                VoiceAnchors[found]=index.Anchors[found];
                VoiceCache[key]=(now,found);
            }
            return found;
        }catch(Exception e) when(Recoverable(e)){return null;}
    }
    internal static string? VoiceAnchor(string? root) => root!=null&&VoiceAt(root) is string resolved&&
        VoiceAnchors.TryGetValue(resolved,out var file)&&Disk.FileOk(file)?file:null;
}
