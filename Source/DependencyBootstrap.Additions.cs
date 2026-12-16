using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace EldenRingLauncher;

internal static partial class DependencyBootstrap {
    private const string WebViewLink="https://go.microsoft.com/fwlink/p/?LinkId=2124703";
    private const string FpsRepository="YmdElfDev/EldenRing-UnlockTheFps";
    private const string FpsPinnedUrl="https://github.com/"+FpsRepository+"/releases/download/v0.4.4/UnlockTheFps-v0.4.4-win64.zip";
    private const string FpsPinnedSha="3d71dd48db5a98d3ce4eea11fe606dc801a30278823d7a1776569c238e528505";
    private const string FpsDll="UnlockTheFps.dll",FpsIni="UnlockTheFps.ini";

    internal static bool WebViewAvailable() {
        try {
            return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString());
        } catch(WebView2RuntimeNotFoundException){return false;}
    }

    internal static bool EnsureWebViewAtStartup() {
        if(WebViewAvailable())return true;
        if(MessageBox.Show("Для окна лаунчера нужен Microsoft Edge WebView2 Runtime. Скачать и запустить официальный установщик Microsoft?",
           Branding.Title,MessageBoxButtons.YesNo,MessageBoxIcon.Information)!=DialogResult.Yes)return false;
        try {
            // No WebView can display the UI until the prerequisite is available.
            // Use a system dialog and leave all vendor installation confirmation visible.
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            InstallWebView(timeout.Token).GetAwaiter().GetResult();
            return true;
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is HttpRequestException or
            OperationCanceledException or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException) {
            MessageBox.Show("Не удалось установить WebView2: "+e.Message+"\n\nОфициальная страница: https://developer.microsoft.com/microsoft-edge/webview2/",
                Branding.Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return false;
        }
    }

    private static async Task InstallWebView(CancellationToken ct) {
        if(WebViewAvailable())return;
        Disk.Check(StageRoot);Directory.CreateDirectory(StageRoot);
        string file=Path.Combine(StageRoot,"webview2-"+Guid.NewGuid().ToString("N")+".exe");
        try {
            using var response=await OfficialDownload(Http,WebViewLink,ct).ConfigureAwait(false);
            using(var input=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                await BoundedCopy(input,output,15_000_000,ct).ConfigureAwait(false);
            if(ToolTrust.VerifySignature(file).State!=ToolTrust.SignatureState.Valid)
                throw new IOException("Windows не подтвердила цифровую подпись WebView2.");
            using var signer=new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
            if(!signer.GetNameInfo(X509NameType.SimpleName,false).Equals("Microsoft Corporation",StringComparison.OrdinalIgnoreCase))
                throw new IOException("У пакета WebView2 неожиданный издатель.");
            ct.ThrowIfCancellationRequested();
            using(var zone=new FileStream(file+ToolTrust.ZoneStream,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                zone.Write(System.Text.Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl="+WebViewLink+"\r\n"));
            using var installer=Process.Start(new ProcessStartInfo(file){UseShellExecute=true,WorkingDirectory=StageRoot})
                ??throw new IOException("Не удалось открыть установщик Microsoft.");
            await installer.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            if(!WebViewAvailable())throw new IOException("WebView2 не найден после завершения установщика (код "+installer.ExitCode+").");
        }finally{Delete(file);}
    }

    private static string? InstalledFps(LauncherConfig config) {
        var selected=OptionalMods.Find(Component.Fps,config.Fps);
        return (selected??VerifiedAddons.Find(Component.Fps))?.Dll;
    }

    // Only the official GitHub stable player ZIP and its GitHub-computed digest
    // are accepted. Never run the vendor profiles or any executable from the ZIP.
    private static async Task<(string Url,string Sha)> FindFpsRelease(CancellationToken ct) {
        using var request=new HttpRequestMessage(HttpMethod.Get,"https://api.github.com/repos/"+FpsRepository+"/releases/latest");
        request.Headers.UserAgent.ParseAdd("EldenRing-Reforged-Coop-Launcher/270");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response=await Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var source=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var data=new MemoryStream();
        await BoundedCopy(source,data,1_000_000,ct).ConfigureAwait(false);
        data.Position=0;
        return ParseFpsMetadata(data);
    }

    private static async Task<string> InstallFps(CancellationToken ct) {
        (string url,string sha) release;
        try{release=await FindFpsRelease(ct).ConfigureAwait(false);}
        catch(HttpRequestException e) when(e.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests) {
            // The public GitHub API may rate limit clients behind shared NAT.
            // Use only the independently published pinned asset in that case.
            release=(FpsPinnedUrl,FpsPinnedSha);
        }
        var (url,sha)=release;
        var archive=await Download(url,sha,".zip",25_000_000,ct).ConfigureAwait(false);
        var install=Path.Combine(Workspace.Tools,"unlockthefps",sha);
        var stage=Path.Combine(StageRoot,"fps-"+Guid.NewGuid().ToString("N"));
        try {
            Disk.Check(stage);Directory.CreateDirectory(stage);
            using(var zip=ZipFile.OpenRead(archive)) {
                if(zip.Entries.Count>250)throw new IOException("Неожиданный состав ZIP UnlockTheFps.");
                foreach(var leaf in new[]{FpsDll,FpsIni}) {
                    var items=zip.Entries.Where(x=>x.FullName=="UnlockTheFps/natives/"+leaf).ToArray();
                    if(items.Length!=1)throw new IOException("В архиве отсутствует однозначный файл "+leaf+".");
                    using var input=items[0].Open();
                    using var output=new FileStream(Path.Combine(stage,leaf),FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    await BoundedCopy(input,output,leaf==FpsIni?1_000_000:15_000_000,ct).ConfigureAwait(false);
                }
            }
            var addon=OptionalMods.Find(Component.Fps,stage);
            if(addon is null||!OptionalMods.HasFpsInitializer(addon.Dll)||!OptionalMods.RecognizedFpsConfig(addon.Ini))
                throw new IOException("DLL/INI из официального ZIP не соответствуют ожидаемому формату.");
            Disk.Check(install);Directory.CreateDirectory(install);
            // Do not overwrite any user's existing mod selection or customized INI.
            var dll=Path.Combine(install,FpsDll);var ini=Path.Combine(install,FpsIni);
            if(!File.Exists(ini))SetupRules.CopyAtomic(addon.Ini!,ini,ct,false);
            if(!File.Exists(dll))SetupRules.CopyAtomic(addon.Dll,dll,ct,false);
            if(!ConflictValidator.Match(ConflictValidator.Hash(addon.Dll,ct),ConflictValidator.Hash(dll,ct)))
                throw new IOException("У локальной DLL не совпадает контрольная сумма.");
            return dll;
        }finally{
            Delete(archive);
            if(Directory.Exists(stage))try{Directory.Delete(stage,true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    internal static (string Url,string Sha) ParseFpsMetadata(Stream data) {
        using var doc=JsonDocument.Parse(data);
        var release=doc.RootElement;
        string? tag=release.GetProperty("tag_name").GetString();
        if(tag is null||!Regex.IsMatch(tag,@"^v?\d+\.\d+\.\d+$",RegexOptions.CultureInvariant)||
            release.GetProperty("draft").GetBoolean()||release.GetProperty("prerelease").GetBoolean())
            throw new IOException("Для UnlockTheFps не найден подтверждённый стабильный выпуск.");
        var file="UnlockTheFps-v"+tag.TrimStart('v')+"-win64.zip";
        var canonical="https://github.com/"+FpsRepository+"/releases/download/"+tag+"/"+file;
        var matches=release.GetProperty("assets").EnumerateArray().Where(a=>a.GetProperty("name").GetString()==file).ToArray();
        if(matches.Length!=1||matches[0].GetProperty("browser_download_url").GetString()!=canonical||
           !matches[0].TryGetProperty("digest",out var digest)||digest.ValueKind!=JsonValueKind.String||
           digest.GetString() is not string sum||!Regex.IsMatch(sum,"^sha256:[0-9a-f]{64}$",RegexOptions.CultureInvariant))
            throw new IOException("GitHub не опубликовал ожидаемый x64 ZIP UnlockTheFps с SHA-256. Установка пропущена.");
        if(canonical==FpsPinnedUrl&&!ConflictValidator.Match(FpsPinnedSha,sum[7..]))
            throw new IOException("Хэш выпуска UnlockTheFps v0.4.4 отличается от закреплённого.");
        return (canonical,sum[7..]);
    }
}
