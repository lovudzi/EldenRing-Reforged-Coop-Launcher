namespace EldenRingLauncher;

internal sealed partial class MainForm {
    private void RefreshWebEconomy(bool forceResume=false) {
        if(closing || !webReady || approvedWeb is not {IsDisposed:false} host)return;
        // Do not blank a launcher that remains visible on a second monitor
        // or next to a windowed game. A covered/minimized launcher can sleep.
        bool hidden=!Visible||WindowState==FormWindowState.Minimized;
        bool pause=hidden || !forceResume && (gameQuiet||knownGameRunning) &&
            !ContainsFocus && Form.ActiveForm!=this && InGameOverlay.ForegroundGameCovers(Bounds);
        host.SetEconomyPaused(pause);
        if(pause)webStateTimer.Stop();
        else if(!webStateTimer.Enabled)webStateTimer.Start();
    }
}
