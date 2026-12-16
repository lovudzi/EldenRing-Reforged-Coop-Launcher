using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace EldenRingLauncher;

internal sealed partial class MainForm {
    private Version? availableLauncherUpdate,attemptedAutoLauncherUpdate;
    private string? autoUpdateStatus;
    private VerifiedUpdateInstaller? fullLauncherInstaller;

    private void PresentUpdateBaseMismatch(UpdateBaseMismatchException failure) {
        fullLauncherInstaller=failure.Installer;
        if(fullLauncherInstaller is {} installer) {
            availableLauncherUpdate=installer.Version;
            autoUpdateStatus=failure.Message+" Скачайте полный установщик. После скачивания проверьте SHA-256 и запустите файл вручную: "+installer.Sha256;
        }else autoUpdateStatus=failure.Message+" Проверьте обновления на GitHub или установите полный релиз вручную.";
        if(!closing)PublishWeb(force:true);
    }

    private void OpenFullLauncherInstaller() {
        if(WebLocked()||fullLauncherInstaller is not {} installer||
            installer.Version<=LauncherUpdate.CurrentVersion)return;
        // Exact URL from the authenticated release check; WebView never provides a URL.
        using var browser=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            installer.Url.AbsoluteUri){UseShellExecute=true});
    }
    private bool manualLauncherUpdate,autoUpdatesStartupComplete;
    private long autoUpdateStartTick;

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo {internal uint Size,Time;}
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr handle);

    private bool AutoUpdateIdle() {
        if(closing||!webReady||!autoUpdatesStartupComplete||busy||discoveryCancellation is not null||validating is not null||manualLauncherUpdate||
            webPrompt is not null||!IsHandleCreated||!Enabled||!IsWindowEnabled(Handle)||
            OwnedForms.Any(w=>w.Visible)||net.EasyTierSelected||
            lanGuard is not null||webDependencies.Phase=="installing"||GameActiveForInput())return false;
        var last=new LastInputInfo{Size=(uint)Marshal.SizeOf<LastInputInfo>()};
        return GetLastInputInfo(ref last)&&unchecked((uint)Environment.TickCount-last.Time)>=45_000u;
    }

    private async Task<bool> AutoUpdateWindowReady() {
        if(!AutoUpdateIdle()||approvedWeb is not { IsDisposed:false } host)return false;
        try {
            return await host.IsUpdateDialogClosedAsync()&&AutoUpdateIdle();
        }catch(Exception e) when(e is InvalidOperationException or TimeoutException or COMException){return false;}
    }

    private void SetLauncherAutoUpdate(bool enabled) {
        if(!WebUpdatePin.Value||WebLocked()||config.AutoLauncherUpdates==enabled)return;
        var next=config with {AutoLauncherUpdates=enabled};
        ConfigStore.Save(next);config=next;
        attemptedAutoLauncherUpdate=null;
        if(!enabled)autoUpdateStatus=null;
        autoUpdateStartTick=Environment.TickCount64;
        PublishWeb(force:true);
    }

    private async Task WatchLauncherUpdates() {
        var ct=lifetime.Token;
        try {
            await Task.Delay(TimeSpan.FromSeconds(2),ct);
            while(!closing) {
                try {
                    Version? latest=await LauncherUpdate.LatestVersionAsync(ct);
                    availableLauncherUpdate=latest is not null&&latest>LauncherUpdate.CurrentVersion?latest:null;
                    if(fullLauncherInstaller is not null&&fullLauncherInstaller.Version!=availableLauncherUpdate) {
                        fullLauncherInstaller=null;autoUpdateStatus=null;
                    }
                    attemptedAutoLauncherUpdate=fullLauncherInstaller?.Version;
                    if(!closing)PublishWeb(force:true);
                }catch(Exception e) when(!ct.IsCancellationRequested&&UpdateProbeError(e)) {
                    // A blocked GitHub or malformed release must never block normal startup.
                }
                long next=Environment.TickCount64+6*60*60*1000;
                while(!closing&&Environment.TickCount64<next) {
                    var found=availableLauncherUpdate;
                    if(WebUpdatePin.Value&&config.AutoLauncherUpdates&&found is not null&&found!=attemptedAutoLauncherUpdate&&
                        Environment.TickCount64-autoUpdateStartTick>=45_000&&await AutoUpdateWindowReady())
                        await InstallUpdateWhileIdle(found,ct);
                    await Task.Delay(found is null?TimeSpan.FromMinutes(1):TimeSpan.FromSeconds(15),ct);
                }
            }
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){}
    }

    private static bool UpdateProbeError(Exception e)=>ContentScan.Recoverable(e)||
        e is HttpRequestException or InvalidOperationException or CryptographicException or System.Text.Json.JsonException or
        System.ComponentModel.Win32Exception or KeyNotFoundException or TimeoutException or OperationCanceledException;

    private async Task InstallUpdateWhileIdle(Version version,CancellationToken ct) {
        string? download=null;
        try {
            attemptedAutoLauncherUpdate=version;
            autoUpdateStatus="Скачиваю и проверяю подписанное обновление…";
            PublishWeb(force:true);
            download=await LauncherUpdate.DownloadLatestAsync(ct);
            while(!closing&&config.AutoLauncherUpdates&&!ct.IsCancellationRequested) {
                if(await AutoUpdateWindowReady()) {
                    bool prepared=false;
                    await Exclusive("Готовлю перезапуск с подписанным обновлением…",async token=>{
                        token.ThrowIfCancellationRequested();
                        if(GameActiveForInput())throw new IOException("Игра запущена. Обновление пропущено.");
                        await Task.Run(()=>LauncherUpdate.StartWorker(download),token);
                        prepared=true;
                    },refresh:false);
                    if(prepared&&!closing)Close();
                    else if(!closing){
                        autoUpdateStatus="Не удалось применить обновление. Используйте ручную проверку в настройках.";
                        PublishWeb(force:true);
                    }
                    break;
                }
                autoUpdateStatus="Обновление проверено. Установится после завершения работы в лаунчере.";
                if(!closing)PublishWeb();
                await Task.Delay(TimeSpan.FromSeconds(15),ct);
            }
        }catch(UpdateBaseMismatchException failure) when(!ct.IsCancellationRequested) {
            PresentUpdateBaseMismatch(failure);
        }catch(Exception e) when(!ct.IsCancellationRequested&&UpdateProbeError(e)) {
            autoUpdateStatus="Автообновление не применено: "+e.Message;
            if(!closing)PublishWeb(force:true);
        }finally{
            if(download is not null)try{File.Delete(download);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
