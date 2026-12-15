using System.Diagnostics;
using System.Text;
namespace EldenRingLauncher;

internal static class CoopSaveBackup
{
    private static string GameSaves=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"EldenRing");
    private static string Backups=>Path.Combine(Workspace.Root,"_backup_saves");
    private static readonly HashSet<string> Ext=new(StringComparer.OrdinalIgnoreCase){"sl2","co2","err","errsolo","errco2","errcoop","errlocal","voice","addons","custom"};
    private static bool IsSave(string path) {
        string n=Path.GetFileName(path);
        if(n.EndsWith(".bak",StringComparison.OrdinalIgnoreCase))n=n[..^4];
        return n.StartsWith("ER0000.",StringComparison.OrdinalIgnoreCase)&&Ext.Contains(n[7..]);
    }
    private static bool Account(string s)=>s.Length is >=15 and <=20&&s.All(char.IsAsciiDigit);
    private static string Profile(string root,string account) {
        if(!Account(account))throw new IOException("Некорректный ID Steam.");
        string p=Path.Combine(root,account);Disk.Check(p);return p;
    }
    private static IEnumerable<string> Dirs(string p) {
        Disk.Check(p);
        return Directory.Exists(p)?Directory.GetDirectories(p,"*",new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true}):[];
    }
    private static string[] SaveFiles(string dir) {
        Disk.Check(dir);
        return Directory.Exists(dir)?Directory.GetFiles(dir,"ER0000.*").Where(IsSave).Order(StringComparer.OrdinalIgnoreCase).ToArray():[];
    }
    private static void Closed(){if(GameLauncher.GameRunning())throw new IOException("Сначала полностью закройте Elden Ring.");}
    private static bool BackupProfile(string saves,string backups,string id,string prefix,CancellationToken ct,Action ensureClosed) {
        ct.ThrowIfCancellationRequested();ensureClosed();
        var source=Profile(saves,id);var files=SaveFiles(source);
        if(files.Length==0)throw new IOException("В этом профиле нет распознанных сохранений.");
        string accountBackups=Profile(backups,id);
        var latest=Dirs(accountBackups).Where(x=>Path.GetFileName(x).StartsWith(prefix+"-",StringComparison.Ordinal)
            &&!x.EndsWith(".partial",StringComparison.OrdinalIgnoreCase)).OrderByDescending(Path.GetFileName,StringComparer.Ordinal).FirstOrDefault();
        if(latest!=null&&SaveFiles(latest).Length==files.Length&&files.All(file=>{
            var previous=Path.Combine(latest,Path.GetFileName(file));
            return Disk.FileOk(previous)&&ConflictValidator.Match(ConflictValidator.Hash(file,ct),ConflictValidator.Hash(previous,ct));
        })) return false;
        string target=Path.Combine(accountBackups,prefix+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfffffff",System.Globalization.CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N"));
        string stage=target+".partial";Disk.Check(stage);Directory.CreateDirectory(stage);
        try {
            foreach(var file in files) {
                ct.ThrowIfCancellationRequested();
                var expected=ConflictValidator.Hash(file,ct);
                var dest=Path.Combine(stage,Path.GetFileName(file));
                Disk.Copy(file,dest,ct);
                if(!ConflictValidator.Match(expected,ConflictValidator.Hash(dest,ct))||
                   !ConflictValidator.Match(expected,ConflictValidator.Hash(file,ct)))
                    throw new IOException("Сохранение изменилось во время резервирования: "+Path.GetFileName(file));
            }
            ct.ThrowIfCancellationRequested();ensureClosed();Directory.Move(stage,target);return true;
        }finally {if(Directory.Exists(stage))Directory.Delete(stage,true);}
    }
    internal static int BackupBeforeLaunch(CancellationToken ct,string? saves=null,string? backups=null,Action? ensureClosed=null) {
        ct.ThrowIfCancellationRequested();
        saves??=GameSaves;backups??=Backups;ensureClosed??=Closed;
        ensureClosed();
        int count=0;
        foreach(var folder in Dirs(saves)) {
            ct.ThrowIfCancellationRequested();
            string account=Path.GetFileName(folder);
            if(!Account(account)||SaveFiles(folder).Length==0)continue;
            if(BackupProfile(saves,backups,account,"before-launch",ct,ensureClosed))count++;
        }
        return count;
    }
}
