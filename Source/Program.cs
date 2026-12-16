namespace EldenRingLauncher;

internal static class Program
{
    [STAThread]
    static void Main(string[] args) {
        LauncherUpdate.ReplaceOwnedImage=LauncherTray.ReplaceOwnedImage;
        if(LauncherUpdate.TryRunWorker(args,out int updateExit)){Environment.ExitCode=updateExit;return;}
        if(args.Length==2&&args[0]=="--easytier-room-worker") {
            Environment.ExitCode=Guid.TryParseExact(args[1],"N",out var id)?TierWorker.Run(id):1;return;
        }
        // The controller can paint before DefaultBackgroundColor is applied.
        Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR","FF0D0F12");
        Branding.Identify();
        ApplicationConfiguration.Initialize();
        if(args.Length==1&&args[0]=="--tray"){LauncherTray.Run();return;}
        LanStage.Candidate=LanEngine.Resolve;
        if(args.Length>0&&(args[0]=="--uninstall"||args[0]=="--remove-installed")){InstallerForm.Uninstall(args);return;}
        bool setup=args.Length==1&&args[0]=="--install"||args.Length==0&&
            string.Equals(Path.GetFileName(Environment.ProcessPath),SetupRules.SetupExe,StringComparison.OrdinalIgnoreCase);
        if(setup){Application.Run(new InstallerForm());return;}
        if(!DependencyBootstrap.EnsureWebViewAtStartup())return;
        PendingRoom? room=null;
        string? warning=null;
        if(args.Length==2&&args[0]=="--resume-room")try {room=RoomVault.Take(args[1]);}
            catch(Exception e) when(ContentScan.Recoverable(e)){warning="EasyTier Game: "+e.Message;}
        var launcher = new MainForm(room,warning);
        launcher.Shown+=(_,_)=>launcher.StartTrayListener();
        Application.Run(launcher);
    }
}
