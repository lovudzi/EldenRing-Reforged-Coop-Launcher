namespace EldenRingLauncher;

internal static class AppearancePolicy {
    internal const string Default="night";
    internal const int DefaultPanelOpacity=78;
    internal const int DefaultWallpaperOpacity=83;
    internal static bool IsWallpaperOpacity(int value)=>value is >=0 and <=100;
    internal static int WallpaperOpacity(int value)=>IsWallpaperOpacity(value)?value:DefaultWallpaperOpacity;
    internal static bool IsPanelOpacity(int value)=>value is >=45 and <=100;
    internal static int PanelOpacity(int value)=>IsPanelOpacity(value)?value:DefaultPanelOpacity;
    internal static bool IsMode(string? mode)=>mode is "day" or "night" or "windows" or "clock";
    internal static string Normalize(string? mode)=>IsMode(mode)?mode!:Default;
    internal static string Scene(string? mode,bool windowsLight,int hour) => Normalize(mode) switch {
        "day"=>"day",
        "windows"=>windowsLight?"day":"night",
        "clock"=>hour switch { >=6 and <12=>"morning", >=12 and <18=>"day", >=18 and <23=>"evening", _=>"night" },
        _=>"night"
    };
    internal static string? PhotoUri(string? hash)=>hash is {Length:64}&&hash.All(char.IsAsciiHexDigit)
        ?"https://launcher.invalid/custom-theme.png?v="+hash.ToLowerInvariant():null;
}
