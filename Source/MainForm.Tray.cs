namespace EldenRingLauncher;

internal sealed partial class MainForm {
    internal void StartTrayListener() => _ = LauncherTray.Listen(open => {
        if (IsDisposed || !IsHandleCreated) return;
        try {
            BeginInvoke(() => {
                if (closing || knownGameRunning || GameLauncher.GameRunning()) return;
                RepairOwnedChrome();
                if (!open) return;
                if (WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
                Activate();
            });
        } catch (InvalidOperationException) { }
    }, lifetime.Token);
}
