using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace EldenRingLauncher;

internal static class LaunchResourcePolicy {
    [StructLayout(LayoutKind.Sequential)]
    private struct Power { public uint Version,ControlMask,StateMask; }
    [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(nint process,int category,in Power state,uint bytes);
    internal static bool SetEco(bool enabled) {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return false;
        using var launcher=Process.GetCurrentProcess();
        var state=new Power{Version=1,ControlMask=enabled?1u:0u,StateMask=enabled?1u:0u};
        try{return SetProcessInformation(launcher.Handle,4,state,12);}
        catch(Exception e) when(e is Win32Exception or InvalidOperationException or EntryPointNotFoundException){return false;}
    }
    internal static string High(string gameDirectory,bool staged,DateTime began) {
        string expected=Path.Combine(gameDirectory,"eldenring.exe");
        string? root=Path.GetDirectoryName(gameDirectory);
        var candidates=Process.GetProcessesByName("eldenring");
        try {
            foreach(var proc in candidates)try {
                if(proc.HasExited||proc.StartTime.ToUniversalTime()<began||proc.MainModule?.FileName is not string path)continue;
                string? dir=Path.GetDirectoryName(path);
                if(!SignatureIndex.Eq(path,expected)&&!(staged&&dir!=null&&root!=null&&
                    SignatureIndex.Eq(Path.GetDirectoryName(dir),root)&&Path.GetFileName(dir).StartsWith(".elden-lan-",StringComparison.Ordinal)
                    &&Path.GetFileName(path).Equals("eldenring.exe",StringComparison.OrdinalIgnoreCase)))continue;
                proc.PriorityClass=ProcessPriorityClass.High;
                return "Приоритет запущенной игры: High.";
            }catch(Exception e) when(e is Win32Exception or InvalidOperationException or NotSupportedException){}
            return "Windows не разрешила подтвердить или повысить приоритет процесса игры. Оставлен штатный приоритет.";
        }finally{foreach(var p in candidates)p.Dispose();}
    }
}
