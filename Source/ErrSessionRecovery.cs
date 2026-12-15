using System.Globalization;
using System.Text.RegularExpressions;

namespace EldenRingLauncher;

internal static class ErrSessionRecovery
{
    internal const string Journal="restore.txt";
    private const string MountPrefix="mount: ";
    private const string LegacyMount="Временный файл/каталог: ";
    private const string Arrow=" -> ";
    private static readonly Regex SessionName=new(@"^\.elden-launcher-r[0-9]+(?:\.[0-9]+)*-session$",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex Numbered=new(@"^(?:original|stage|unmounted)-[1-9][0-9]*$",
        RegexOptions.CultureInvariant);
    private static readonly StringComparer Paths=OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal;
    private sealed record Step(bool IsMount,string Target,string? Stored,int Order);

    internal static string MountRecord(string stage,string target)=>MountPrefix+stage+Arrow+target;
    internal static bool Active()=>GameLauncher.GameRunning()||GameLauncher.ReforgedBootstrapRunning();

    internal static FileStream LockRoot(string root) {
        string path=Path.Combine(root,"internals","modengine",".elden-launcher-files.lock");
        Disk.Check(path);
        return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }

    internal static bool ForConfig(LauncherConfig config,LaunchTrace trace,CancellationToken ct,bool deferIfActive) {
        var layout=ContentScan.ErrAt(config.Reforged);
        if(layout is null)return false;
        return ForRoot(layout.Root,trace,ct,deferIfActive);
    }

    internal static bool ForRoot(string root,LaunchTrace trace,CancellationToken ct,bool deferIfActive=false,Func<bool>? active=null) {
        active??=Active;
        Disk.Check(root);
        if(!SessionFolders(root).Any())return false;
        if(active()){
            if(deferIfActive)return false;
            throw new IOException("Дождитесь закрытия Elden Ring и Reforged перед новым запуском.");
        }
        using var rootLock=LockRoot(root);
        return UnderLock(root,trace,ct,active);
    }

    private static IEnumerable<string> SessionFolders(string root)=>Directory.EnumerateDirectories(root,".elden-launcher-*-session")
        .Where(p=>SessionName.IsMatch(Path.GetFileName(p)));

    internal static bool UnderLock(string root,LaunchTrace trace,CancellationToken ct,Func<bool> active) {
        bool recovered=false;
        foreach(var folder in SessionFolders(root).OrderByDescending(Directory.GetLastWriteTimeUtc)) {
            ct.ThrowIfCancellationRequested();
            Disk.Check(folder);
            if(active())throw new IOException("Дождитесь закрытия Elden Ring и Reforged перед новым запуском.");
            string lockFile=Path.Combine(folder,"session.lock");
            Disk.Check(lockFile);
            using(var lease=new FileStream(lockFile,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)) {
                if(active())throw new IOException("Восстановление отложено, пока работает игра.");
                Replay(root,folder,trace,active);
            }
            RemoveScratch(folder);
            recovered=true;
        }
        if(recovered)trace.Add("Reforged: предыдущая сессия автоматически восстановлена.");
        return recovered;
    }

    internal static void Replay(string root,string folder,LaunchTrace trace,Func<bool> active) {
        Disk.Check(folder);
        var journal=Path.Combine(folder,Journal);
        Disk.Check(journal);
        var parts=ReadSteps(root,folder,journal);
        var parks=parts.Where(s=>!s.IsMount).ToDictionary(s=>s.Target,Paths);
        var referenced=new HashSet<string>(parks.Values.Select(s=>s.Stored!),Paths);
        // Reject foreign folders and unreferenced originals before modifying anything.
        foreach(string child in Directory.EnumerateFileSystemEntries(folder)) {
            Disk.Check(child);
            string leaf=Path.GetFileName(child);
            if(leaf.StartsWith("original-",StringComparison.Ordinal)&&!referenced.Contains(child))
                throw new IOException("Обнаружена исходная копия без записи восстановления.");
            if(leaf is not (Journal or "session.lock" or "voice" or "locale")&&!Numbered.IsMatch(leaf))
                throw new IOException("Неизвестный файл в данных подготовки Reforged.");
        }
        foreach(var s in parks.Values) {
            Disk.Check(s.Stored!);
            Disk.Check(s.Target);
            if(!Exists(s.Stored!)&&!Exists(s.Target))throw new IOException("Не найдена исходная копия Reforged.");
        }
        foreach(var s in parts.AsEnumerable().Reverse()) {
            if(active())throw new IOException("Восстановление отложено, пока работает игра.");
            Disk.Check(s.Target);
            if(s.IsMount) {
                // A missing parked copy means the original still occupies its path
                // (move not started or it was already restored in an earlier replay).
                if(parks.TryGetValue(s.Target,out var original)&&!Exists(original.Stored!))continue;
                if(!Exists(s.Target))continue;
                string stage=s.Stored??LegacyStage(folder,s.Target,s.Order);
                Disk.Check(stage);
                // Old/new journals are write-ahead. If the staged data still exists,
                // installation either never happened or was already reversed.
                if(Exists(stage))continue;
                Directory.CreateDirectory(Path.GetDirectoryName(stage)!);
                Move(s.Target,stage);
                continue;
            }
            if(!Exists(s.Stored!))continue;
            // Do not discard an unexpected replacement made by another application.
            // Separate it before restoring the original; no prompt or copy is needed.
            if(Exists(s.Target)) {
                string conflict=Path.Combine(root,"internals","modengine","launcher-recovered",
                    Guid.NewGuid().ToString("N"),Path.GetFileName(s.Target));
                Disk.Check(conflict);Directory.CreateDirectory(Path.GetDirectoryName(conflict)!);
                Move(s.Target,conflict);
                trace.Add("Восстановление ERR: отдельно сохранён изменённый файл "+conflict);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(s.Target)!);
            Move(s.Stored!,s.Target);
        }
    }

    // Only read complete, flushed records. A torn last append cannot have
    // authorized a subsequent move. Files not referenced by a complete record
    // are never discarded if they might be originals.
    private static List<Step> ReadSteps(string root,string folder,string journal) {
        if(Directory.Exists(journal))throw new IOException("Неверный формат данных подготовки ERR.");
        if(!File.Exists(journal))return [];
        var bytes=Disk.ReadBytes(journal,1024*1024);
        int safe=Array.LastIndexOf(bytes,(byte)'\n');
        if(safe<0)return [];
        var lines=Disk.Utf8.GetString(bytes.AsSpan(0,safe)).Split('\n');
        var result=new List<Step>();
        var moves=new HashSet<string>(Paths);
        var mounts=new HashSet<string>(Paths);
        var backups=new HashSet<string>(Paths);
        foreach(string raw in lines) {
            string line=raw.TrimEnd('\r');
            if(line.Length==0)continue;
            bool modern=line.StartsWith(MountPrefix,StringComparison.Ordinal);
            bool legacy=line.StartsWith(LegacyMount,StringComparison.Ordinal);
            bool mount=modern||legacy;
            string target;
            string? stored=null;
            if(legacy)target=line[LegacyMount.Length..];
            else {
                string pair=modern?line[MountPrefix.Length..]:line;
                int at=pair.IndexOf(Arrow,StringComparison.Ordinal);
                if(at<1)throw new IOException("Невозможно прочитать данные восстановления ERR.");
                stored=Disk.Full(pair[..at]);target=pair[(at+Arrow.Length)..];
            }
            target=Disk.Full(target);
            if(!AllowedTarget(root,target,mount)||!(mount?mounts:moves).Add(target))
                throw new IOException("Небезопасный или повторный путь восстановления ERR.");
            Disk.Check(target);
            if(stored is not null) {
                Disk.Check(stored);
                string leaf=Path.GetFileName(stored);
                string? parent=Path.GetDirectoryName(stored);
                bool valid=!mount
                    ? Paths.Equals(parent,folder)&&leaf.StartsWith("original-",StringComparison.Ordinal)&&Numbered.IsMatch(leaf)&&backups.Add(stored)
                    : IsStage(folder,stored,target);
                if(!valid)throw new IOException("Исходный путь восстановления не принадлежит лаунчеру.");
            }
            result.Add(new(mount,target,stored,result.Count+1));
        }
        return result;
    }

    private static bool AllowedTarget(string root,string target,bool mount) {
        string name=Path.GetFileName(target),parent=Path.GetDirectoryName(target)!;
        if(mount&&Paths.Equals(target,Path.Combine(root,"addons",ErrOfflineSession.AddonName)))return true;
        if(Paths.Equals(target,RefStockAudit.ProfilePath(root)))return true;
        bool top=Paths.Equals(parent,Path.Combine(root,"dll","offline"));
        bool inner=Paths.Equals(parent,Path.Combine(root,"internals","modengine","dll","offline"));
        if(!top&&(mount||!inner))return false;
        if(name.Equals("ersc.dll",StringComparison.OrdinalIgnoreCase))return true;
        if(top&&name.Equals("ersc_settings.ini",StringComparison.OrdinalIgnoreCase))return true;
        if(top&&(Paths.Equals(name,"locale")||Paths.Equals(name,"crashpad")))return true;
        return OptionalMods.IsCandidateName(Component.Quest,name)
            ||(!mount&&OptionalMods.IsCandidateName(Component.Fps,name));
    }

    private static bool IsStage(string folder,string stage,string target) {
        string leaf=Path.GetFileName(stage), name=Path.GetFileName(target);
        string? parent=Path.GetDirectoryName(stage);
        if(Paths.Equals(parent,folder))
            return Paths.Equals(leaf,"voice")&&Paths.Equals(name,ErrOfflineSession.AddonName)
                ||Paths.Equals(leaf,"locale")&&Paths.Equals(name,"locale");
        if(parent is null||!Paths.Equals(Path.GetDirectoryName(parent),folder))return false;
        string stageDir=Path.GetFileName(parent);
        return stageDir.StartsWith("stage-",StringComparison.Ordinal)&&Numbered.IsMatch(stageDir)
            &&(Paths.Equals(leaf,name)||Paths.Equals(name,"ersc.dll")&&Paths.Equals(leaf,"ersc.dll.off"));
    }

    private static string LegacyStage(string folder,string target,int order) {
        string name=Path.GetFileName(target);
        if(Paths.Equals(name,ErrOfflineSession.AddonName))return Path.Combine(folder,"voice");
        if(Paths.Equals(name,"locale"))return Path.Combine(folder,"locale");
        foreach(string sub in Directory.EnumerateDirectories(folder,"stage-*")) {
            Disk.Check(sub);
            string entry=Path.Combine(sub,name);
            if(IsStage(folder,entry,target)&&Exists(entry))return entry;
            if(Paths.Equals(name,"ersc.dll")&&Exists(entry+".off"))return entry+".off";
        }
        return Path.Combine(folder,"unmounted-"+order.ToString(CultureInfo.InvariantCulture));
    }

    private static bool Exists(string path)=>File.Exists(path)||Directory.Exists(path);
    private static void Move(string source,string target) {
        Disk.Check(source);Disk.Check(target);
        if(Directory.Exists(source))Directory.Move(source,target);else File.Move(source,target);
    }
    internal static void RemoveScratch(string folder) {
        Disk.Check(folder);
        // Remove the journal last, so a partially interrupted cleanup can resume.
        foreach(var entry in Directory.EnumerateFileSystemEntries(folder)) {
            Disk.Check(entry);
            if(Paths.Equals(Path.GetFileName(entry),Journal))continue;
            if(Directory.Exists(entry))Directory.Delete(entry,true);else File.Delete(entry);
        }
        File.Delete(Path.Combine(folder,Journal));
        Directory.Delete(folder);
    }
}
