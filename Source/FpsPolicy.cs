using System.Runtime.InteropServices;
namespace EldenRingLauncher;

internal static class FpsPolicy
{
    // DEVMODEW layout; use the current primary Windows display mode, not the list of supported modes.
    [StructLayout(LayoutKind.Explicit,Size=220)]
    private struct DisplayMode {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(184)] public uint Frequency;
    }
    [DllImport("user32.dll",EntryPoint="EnumDisplaySettingsW",CharSet=CharSet.Unicode,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CurrentMode(string? device,int mode,ref DisplayMode info);
    internal static int RefreshRate() {
        var mode=new DisplayMode{Size=220};
        return OperatingSystem.IsWindows()&&CurrentMode(null,-1,ref mode)&&mode.Frequency is >= 30 and <= 480
            ?(int)mode.Frequency:60;
    }
    internal static LauncherConfig SelectDisplayPreset(LauncherConfig c,bool automatic,bool installed) =>
        c with {
            FpsCap=automatic?0:60,
            Enabled=automatic&&installed?c.Enabled|Mods.Fps:c.Enabled
        };
    internal static int AutomaticCap(int refreshRate) => Math.Clamp(refreshRate,60,240);
    internal static LauncherConfig Resolve(LauncherConfig c,Func<int>? read=null) {
        // The stock ERR runtime has no documented independent render/physics caps.
        // Never load a third-party frame unlocker in an ERR plan, including fallback profiles.
        if(c.Enabled.HasFlag(Mods.Reforged))
            return c with {Enabled=c.Enabled & ~Mods.Fps,FpsCap=60};
        if(!c.Enabled.HasFlag(Mods.Fps))return c;
        int? cap=c.FpsCap==0?AutomaticCap((read??RefreshRate)()):c.FpsCap;
        return cap switch {
            <=60 => c with {Enabled=c.Enabled & ~Mods.Fps},
            >60 => c with {FpsCap=cap},
            _ => c
        };
    }
}
