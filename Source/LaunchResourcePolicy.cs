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
}
