using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace EldenRingLauncher;

/// <summary>Optional same-user background process. It never loads WebView2 or touches other windows.</summary>
internal static class LauncherTray {
    private const byte Open = 1, Repair = 2;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Entry = "ZovMezhduzemya.LauncherTray";
    private static string CurrentExe => Path.GetFullPath(Environment.ProcessPath!);
    private static string Channel(string path) {
        string full = Path.GetFullPath(path).ToUpperInvariant();
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..24];
        using var process=Process.GetCurrentProcess();
        return "ZovMezhduzemya.Chrome." + process.SessionId + "." + hash;
    }
    private static string StopName(string exe) => @"Local\" + Channel(exe) + ".Exit";
    private static string MutexName(string exe) => @"Local\" + Channel(exe) + ".Running";
    private static string RunCommand(string exe) => "\"" + exe + "\" --tray";
    private static bool Recoverable(Exception e) => ContentScan.Recoverable(e) ||
        e is System.Security.SecurityException or System.ComponentModel.Win32Exception or InvalidOperationException;

    internal static void Start() {
        var info = new ProcessStartInfo(CurrentExe) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory };
        info.ArgumentList.Add("--tray");
        Process.Start(info)?.Dispose();
    }
    private static bool StartsWithWindows(string exe) {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Entry) is string value &&
            value.Equals(RunCommand(exe), StringComparison.OrdinalIgnoreCase);
    }
    internal static void ClearStartup(string installedExe) {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
        if (key?.GetValue(Entry) is string command &&
            command.Equals(RunCommand(Path.GetFullPath(installedExe)), StringComparison.OrdinalIgnoreCase))
            key.DeleteValue(Entry, false);
    }

    private static bool Take(Mutex mutex, int milliseconds) {
        try { return mutex.WaitOne(milliseconds); }
        catch (AbandonedMutexException) { return true; }
    }

    internal static void Run() {
        var exe = CurrentExe;
        using var gate = new Mutex(false, MutexName(exe));
        if (!Take(gate, 0)) return;
        try {
            using var menu = new ContextMenuStrip();
            using var tray = new NotifyIcon {
                Text = "Зов Междуземья · панель лаунчера", Icon = Branding.Icon, ContextMenuStrip = menu, Visible = true
            };
            using var dispatch = new Control();
            _ = dispatch.Handle;
            using var debounce = new System.Windows.Forms.Timer { Interval = 600 };
            using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName(exe));
            var quitDispatch = ThreadPool.RegisterWaitForSingleObject(stop, (_, _) => {
                try { dispatch.BeginInvoke((Action)Application.ExitThread); } catch (InvalidOperationException) { }
            }, null, Timeout.Infinite, true);
            bool sending = false;
            long lastLaunch = -5000;
            async Task Request(bool open) {
                if (sending) return;
                sending = true;
                try {
                    if (await Signal(exe, open ? Open : Repair)) return;
                    if (open && Environment.TickCount64-lastLaunch>=3000) {
                        lastLaunch=Environment.TickCount64;
                        Process.Start(new ProcessStartInfo(exe) {
                            UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory
                        })?.Dispose();
                    }
                } catch (Exception e) when (Recoverable(e)) {
                    if (open) MessageBox.Show("Не удалось открыть лаунчер: " + e.Message, Branding.ShortName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                } finally { sending = false; }
            }
            menu.Items.Add("Открыть лаунчер").Click += async (_, _) => await Request(true);
            menu.Items.Add("Обновить верхнюю панель").Click += async (_, _) => await Request(false);
            var startup = new ToolStripMenuItem("Запускать помощник с Windows");
            menu.Items.Add(startup);
            void ReadStartup() {
                try { startup.Checked = StartsWithWindows(exe); }
                catch (Exception e) when (Recoverable(e)) { startup.Enabled = false; }
            }
            menu.Opening += (_, _) => ReadStartup();
            startup.Click += (_, _) => {
                try {
                    if (StartsWithWindows(exe)) ClearStartup(exe);
                    else {
                        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                        // Do not replace the auto-start choice of another installation.
                        if (key.GetValue(Entry) is string existing &&
                            !existing.Equals(RunCommand(exe), StringComparison.OrdinalIgnoreCase))
                            throw new IOException("Автозапуск уже включён в другой копии лаунчера.");
                        key.SetValue(Entry, RunCommand(exe), RegistryValueKind.String);
                    }
                    ReadStartup();
                } catch (Exception e) when (Recoverable(e)) {
                    MessageBox.Show(e.Message, Branding.ShortName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            menu.Items.Add("Выйти из помощника").Click += (_, _) => Application.ExitThread();
            tray.MouseClick += async (_, e) => { if (e.Button == MouseButtons.Left) await Request(true); };
            debounce.Tick += async (_, _) => { debounce.Stop(); await Request(false); };
            void QueueRepair() {
                if (dispatch.IsDisposed || !dispatch.IsHandleCreated) return;
                try { dispatch.BeginInvoke(() => { debounce.Stop(); debounce.Start(); }); }
                catch (InvalidOperationException) { }
            }
            EventHandler display = (_, _) => QueueRepair();
            UserPreferenceChangedEventHandler preference = (_, e) => {
                if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.Window or UserPreferenceCategory.VisualStyle)
                    QueueRepair();
            };
            SystemEvents.DisplaySettingsChanged += display;
            SystemEvents.UserPreferenceChanged += preference;
            try { Application.Run(); }
            finally {
                SystemEvents.DisplaySettingsChanged -= display;
                SystemEvents.UserPreferenceChanged -= preference;
                quitDispatch.Unregister(null);
                tray.Visible = false;
            }
        } finally { gate.ReleaseMutex(); }
    }

    private static async Task<bool> Signal(string exe, byte command) {
        using var timeout = new CancellationTokenSource(650);
        using var pipe = new NamedPipeClientStream(".", Channel(exe), PipeDirection.Out,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try {
            await pipe.ConnectAsync(timeout.Token);
            await pipe.WriteAsync(new byte[]{command}, timeout.Token);
            return true;
        } catch (OperationCanceledException) { return false; }
          catch (IOException) { return false; }
    }

    internal static async Task Listen(Action<bool> repairOwned, CancellationToken ct) {
        try {
            string channel = Channel(CurrentExe);
            long lastRepair=0;
            while (!ct.IsCancellationRequested) {
                await using var pipe = new NamedPipeServerStream(channel, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 256, 256);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(600);
                byte[] command = new byte[1];
                try {
                    if (await pipe.ReadAsync(command, deadline.Token).ConfigureAwait(false) != 1) continue;
                    if (command[0] == Open) repairOwned(true);
                    else if (command[0] == Repair && Environment.TickCount64-lastRepair>=250) {
                        lastRepair=Environment.TickCount64;
                        repairOwned(false);
                    }
                } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                  catch (IOException) { }
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
          catch (Exception e) when (Recoverable(e)) { }
    }

    // Before replacing our executable, stop only our same-session, same-installation tray.
    // Keep its mutex for the replacement so it cannot start again between stop and commit.
    internal static IDisposable QuiesceForReplace(string target) {
        var gate = new Mutex(false, MutexName(target));
        try {
            if (EventWaitHandle.TryOpenExisting(StopName(target), out var stop)) using (stop) stop.Set();
            if (!Take(gate, 4000))
                throw new IOException("Закройте помощник лаунчера в области уведомлений и повторите операцию.");
            return new ReplaceGate(gate);
        } catch { gate.Dispose(); throw; }
    }
    private sealed class ReplaceGate(Mutex gate) : IDisposable {
        public void Dispose() { gate.ReleaseMutex(); gate.Dispose(); }
    }

    internal static void ReplaceOwnedImage(string target, Action operation) {
        using var gate=QuiesceForReplace(target);
        AfterImageUnlock(operation);
    }

    private static void AfterImageUnlock(Action operation) {
        for (int attempt=0;;attempt++) {
            try { operation(); return; }
            catch (IOException e) when (attempt<20 && (e.HResult&0xffff) is 32 or 33) { Thread.Sleep(100); }
        }
    }
}
