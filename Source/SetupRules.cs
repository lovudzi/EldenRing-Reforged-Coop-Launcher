namespace EldenRingLauncher;

internal static class SetupRules
{
    internal const string AppName="Elden Ring Launcher";
    internal const string Exe="EldenRingLauncher.exe";
    internal const string SetupExe="EldenRingLauncher_Setup.exe";
    internal const string RegistryKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\EldenRingLauncher-R238";
    internal static string Target(string raw) {
        var path=Path.TrimEndingDirectorySeparator(Disk.Full(raw.Trim()));
        if(string.Equals(path,Path.GetPathRoot(path),StringComparison.OrdinalIgnoreCase))
            throw new IOException("Выберите отдельную папку для установки, не корень диска.");
        Disk.Check(path);
        if(OperatingSystem.IsWindows()) {
            var drive=new DriveInfo(Path.GetPathRoot(path)!);
            if(drive.DriveType!=DriveType.Fixed)throw new IOException("Выберите локальный несъёмный диск.");
            var system=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if(string.Equals(path,system,StringComparison.OrdinalIgnoreCase)||AutoBuilder.Inside(path,system))
                throw new IOException("Выберите папку вне каталога Windows.");
        }
        return path;
    }
    internal static void CopyAtomic(string source,string target,CancellationToken ct,bool replace,bool keepZone=false) {
        Disk.Check(target);
        var stage=target+".stage-"+Guid.NewGuid().ToString("N");
        try {
            Disk.Copy(source,stage,ct);
            if(keepZone)ToolTrust.CopyZone(source,stage);
            ct.ThrowIfCancellationRequested();File.Move(stage,target,replace);
        }
        finally {if(File.Exists(stage))File.Delete(stage);}
    }
}
