using System.Diagnostics;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace EldenRingLauncher;

internal static class LauncherShellShortcuts
{
    internal static string CreateDesktop()=>Create(DesktopShortcut,"Ярлык создан на рабочем столе.");
    internal static string CreateStart()=>Create(StartShortcut,"Ярлык создан в меню «Пуск».");

    private static string Create(string path,string status) {
        SetShortcut(path,ResolveTarget(),true);
        return status;
    }

    internal static string ShowTaskbarPinInstructions(IWin32Window? owner = null,string? target = null) {
        target??=ResolveTarget();
        if(!Disk.FileOk(target))throw new IOException("Не найден установленный лаунчер.");
        SetShortcut(StartShortcut,target,true);
        // Microsoft prohibits the TaskbarManager pinning API in installers.
        // Explorer is a user-controlled fallback, not an unattended pin request.
        MessageBox.Show(owner,"В открывшемся Проводнике щёлкните правой кнопкой мыши по выделенному ярлыку и выберите «Закрепить на панели задач» (в Windows 11 команда может быть в «Показать дополнительные параметры»). Или закрепите значок уже открытого лаунчера на панели задач.",SetupRules.AppName,MessageBoxButtons.OK,MessageBoxIcon.Information);
        string explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        var launch=new ProcessStartInfo(explorer){UseShellExecute=true,Arguments="/select,\""+StartShortcut+"\""};
        using var proc=Process.Start(launch);
        return "Открыт Проводник. Закрепление нужно подтвердить вручную в Windows.";
    }

    private static string ResolveTarget() {
        using var key=Registry.CurrentUser.OpenSubKey(SetupRules.RegistryKey);
        if(key?.GetValue("InstallLocation") is string value) {
            var root=SetupRules.Target(value);
            string installed=Path.Combine(root,SetupRules.Exe);
            if(Workspace.InstalledRoot(root)!=null&&Disk.FileOk(installed))return installed;
        }
        var here=Environment.ProcessPath??throw new IOException("Не удалось определить путь к лаунчеру.");
        if(!string.Equals(Path.GetFileName(here),SetupRules.Exe,StringComparison.OrdinalIgnoreCase)||!Disk.FileOk(here))
            throw new IOException("Сначала установите лаунчер или запустите EldenRingLauncher.exe из постоянной папки.");
        return here;
    }
    internal static string StartShortcut=>ShortcutPath(Environment.SpecialFolder.Programs);
    internal static string DesktopShortcut=>ShortcutPath(Environment.SpecialFolder.DesktopDirectory);
    private static string ShortcutPath(Environment.SpecialFolder folder) {
        string path=Environment.GetFolderPath(folder,Environment.SpecialFolderOption.DoNotVerify);
        if(string.IsNullOrWhiteSpace(path)||!Path.IsPathFullyQualified(path))
            throw new IOException("Windows не предоставила путь к системной папке ярлыков.");
        return Path.Combine(path,SetupRules.AppName+".lnk");
    }
    internal static void TryShortcut(string caption,Func<string> path,string target,bool create,List<string> warnings) {
        try {SetShortcut(path(),target,create);}
        catch(Exception e) {warnings.Add(caption+": "+e.Message);}
    }
    private static void SetShortcut(string path,string target,bool create) {
        Disk.Check(path);
        bool exists=File.Exists(path);
        if(!exists&&!create)return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var type=Type.GetTypeFromProgID("WScript.Shell")??throw new IOException("Windows не предоставляет создание ярлыков.");
        object shell=Activator.CreateInstance(type)??throw new IOException("Не удалось открыть службу ярлыков Windows.");
        object? link=null;
        try {
            link=((dynamic)shell).CreateShortcut(path);
            dynamic shortcut=link!;
            if(exists&&!string.Equals((string)shortcut.TargetPath,target,StringComparison.OrdinalIgnoreCase)) {
                if(create)throw new IOException("На этом месте уже есть чужой ярлык: "+path);
                return;
            }
            if(!create){File.Delete(path);return;}
            shortcut.TargetPath=target;shortcut.WorkingDirectory=Path.GetDirectoryName(target)!;
            shortcut.Description=Branding.Title;shortcut.IconLocation=target+",0";shortcut.Save();
            if(!Disk.FileOk(path))throw new IOException("Windows не сохранила ярлык.");
        } finally {
            if(link!=null&&Marshal.IsComObject(link))Marshal.ReleaseComObject(link);
            if(Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);
        }
    }
}
