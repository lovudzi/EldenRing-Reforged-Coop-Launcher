namespace EldenRingLauncher;

internal enum QuickLaunch { Configured, Solo, SteamCoop, LanCoop }
internal static class QuickSession
{
    internal static LauncherConfig Apply(LauncherConfig saved, QuickLaunch mode, bool trade, string? ipv4)
    {
        if(mode==QuickLaunch.Configured)return saved with {ExperimentalLan=false,ExperimentalTrade=false,LanPeer=null};
        // Quick presets prefer verified layering. Direct original files remain available under Configured.
        if(saved.FilesMode==BuildFiles.Original)saved=saved with {FilesMode=BuildFiles.Existing};
        var selected=Mods.Reforged | Mods.Voice;
        if(mode==QuickLaunch.Solo)
            return saved with {Enabled=selected,Mode=LaunchMode.ModEngine3,ExperimentalLan=false,ExperimentalTrade=false,LanPeer=null};
        if(mode is not (QuickLaunch.SteamCoop or QuickLaunch.LanCoop))throw new ArgumentOutOfRangeException(nameof(mode));
        var coop=saved with {Enabled=selected|Mods.Coop,Mode=LaunchMode.ModEngine3,
            ExperimentalLan=mode==QuickLaunch.LanCoop,ExperimentalTrade=trade,LanPeer=mode==QuickLaunch.LanCoop?ipv4?.Trim():null};
        return coop;
    }
}
