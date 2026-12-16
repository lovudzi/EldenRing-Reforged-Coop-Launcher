using System.Security.Cryptography;
using System.Diagnostics;
using System.Net;
using Microsoft.Win32;

namespace EldenRingLauncher;

internal sealed record DependencyItem(string Id,string Name,bool Required,string Status,string Detail);
internal sealed record DependencyState(string Phase,DependencyItem[] Items,string Message,bool Offer) {
    [System.Text.Json.Serialization.JsonIgnore] internal string? InstalledFpsPath {get;init;}
}
internal static partial class DependencyBootstrap {
    internal const string NpcapUrl="https://npcap.com/dist/npcap-1.90.exe";
    internal const string NpcapSha="682b57e1c05ef375931975c9d6ded40888f4bfdf9f4b11571e654f962f1199b6";
    internal const string GbeUrl="https://github.com/Detanup01/gbe_fork/releases/download/release-2026_09_27/emu-win-release-vs22.7z";
    internal const string GbeSha="300186c34f49a9ea75b33ce2af299267cc1dad0225cf45e81a229578d4e11c85";
    private const string GbeMember="release/regular/x64/steam_api64.dll";
    private static readonly SemaphoreSlim Gate=new(1,1);
    private static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
    private static string StageRoot=>Path.Combine(Workspace.Tools,"dependency-downloads");

    internal static DependencyState Probe(LauncherConfig config,CancellationToken ct) {
        bool pcap=false;string? pcapError=null;
        try{pcap=NpcapInstalled();}catch(Exception e) when(ContentScan.Recoverable(e)||e is System.Security.SecurityException) {
            pcapError="Не удалось проверить системную регистрацию Npcap.";
        }
        bool easy=TierBundle.FindInstalled(ct)!=null;
        bool gbe=LanEngine.Installed(ct);
        bool webview=OperatingSystem.IsWindows()&&WebViewAvailable();
        bool fps=InstalledFps(config)!=null;
        DependencyItem[] items=[
            new("webview","Microsoft Edge WebView2 Runtime",true,webview?"ready":"missing",webview?"Среда интерфейса доступна.":"Устанавливается официальным установщиком Microsoft."),
            new("fps","UnlockTheFps",false,fps?"ready":"missing",fps?"Мод найден. Включение отдельно на вкладке «Моды».":"Необязательный FPS-мод. Автоматически не включается."),
            new("npcap","Npcap",true,pcap?"ready":pcapError!=null?"error":"missing",pcap?"Драйвер и системные компоненты найдены.":pcapError??"Официальный интерактивный установщик; нужны права Windows."),
            new("easytier","EasyTier Game",true,easy?"ready":"missing",easy?"Проверены файлы комплекта EasyTier Game 1.5.5.":"Официальный комплект 1.5.5 не установлен."),
            new("gbe","gbe_fork (экспериментальный офлайн-LAN)",false,gbe?"ready":"missing",gbe?"Библиотека совпадает с закреплённым SHA-256.":"Нужен только для экспериментальной локальной игры без Steam-сети.")
        ];
        bool missing=items.Any(x=>x.Status!="ready");
        bool networkMissing=!pcap||!easy;
        return new(missing?"missing":"ready",items,missing?"Некоторые компоненты не установлены.":"Компоненты найдены и проверены.",networkMissing);
    }

    private static bool NpcapInstalled() {
        if(!OperatingSystem.IsWindows())return false;
        using var keys=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
        using var service=keys.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\npcap");
        var folder=Path.Combine(Environment.SystemDirectory,"Npcap");
        return service!=null&&Disk.FileOk(Path.Combine(folder,"wpcap.dll"))&&Disk.FileOk(Path.Combine(folder,"Packet.dll"));
    }

    internal static async Task<DependencyState> InstallAsync(LauncherConfig config,string scope,Action<DependencyState>? progress,CancellationToken ct) {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Компоненты устанавливаются только на Windows x64.");
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        string? fpsPath=null;
        var errors=new Dictionary<string,string>(StringComparer.Ordinal);
        void Report(string msg)=>progress?.Invoke(Probe(config,ct) with {Phase="installing",Message=msg,Offer=false});
        async Task Step(string id,Func<Task> run) {
            try{await run().ConfigureAwait(false);}
            catch(Exception e) when(ContentScan.Recoverable(e)||e is HttpRequestException or
                System.ComponentModel.Win32Exception or InvalidOperationException or CryptographicException or System.Security.SecurityException or System.Text.Json.JsonException or KeyNotFoundException) {
                errors[id]=WindowsAntivirusBlock(e)
                    ?id=="gbe"?"Защита Windows заблокировала архив офлайн-LAN. Не отключайте защиту. Для игры через интернет выберите EasyTier Game."
                    :"Защита Windows заблокировала файл. Установка остановлена; не добавляйте исключение."
                    :e is System.ComponentModel.Win32Exception {NativeErrorCode:1223}?"Установка отменена в Windows.":e.Message;
            }
        }
        try {
            if(scope is "core" or "all") {
                await Step("webview",()=>InstallWebView(ct)).ConfigureAwait(false);
                Report("Проверяю EasyTier Game…");
                await Step("easytier",async ()=>{
                    if(TierBundle.FindInstalled(ct)==null&&await Components.Ensure(Components.TierGame,null,null,true,ct).ConfigureAwait(false)==null)
                        throw new IOException("EasyTier Game не установлен.");
                });
            }
            if(scope is "core" or "npcap" or "all") {
                await Step("npcap",async ()=>{
                    if(NpcapInstalled())return;
                    Report("Скачиваю Npcap; подтвердите установку в официальном окне Windows.");
                    await InstallNpcap(ct).ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
            if((scope is "gbe" or "all")&&!LanEngine.Installed(ct)) {
                Report("Скачиваю и проверяю официальный архив gbe_fork…");
                await Step("gbe",()=>InstallGbe(ct)).ConfigureAwait(false);
            }
            if(scope is "fps" or "all") {
                await Step("fps",async ()=>{
                    if(InstalledFps(config)!=null)return;
                    Report("Проверяю официальный выпуск UnlockTheFps…");
                    using var expiry=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    expiry.CancelAfter(TimeSpan.FromMinutes(3));
                    try{fpsPath=await InstallFps(expiry.Token).ConfigureAwait(false);}
                    catch(OperationCanceledException) when(!ct.IsCancellationRequested){throw new IOException("Сервер UnlockTheFps не ответил вовремя.");}
                }).ConfigureAwait(false);
            }
            var state=Probe(fpsPath!=null?config with {Fps=fpsPath}:config,ct) with {InstalledFpsPath=fpsPath};
            if(errors.Count==0) {
                bool optionalRemaining=state.Items.Any(x=>!x.Required&&x.Status!="ready");
                bool coreReady=state.Items.All(x=>!x.Required||x.Status=="ready");
                return state with {Message=coreReady&&optionalRemaining
                    ?"Основные компоненты готовы. Офлайн-LAN и UnlockTheFps устанавливаются отдельно."
                    :"Проверка выбранных компонентов завершена."};
            }
            return new DependencyState("error",state.Items.Select(x=>errors.TryGetValue(x.Id,out string? issue)?x with {Status="error",Detail=issue}:x).ToArray(),
                "Не все компоненты установлены. Подробности ниже.",state.Offer) {InstalledFpsPath=fpsPath};
        }finally{Gate.Release();}
    }

    internal static bool WindowsAntivirusBlock(Exception e) {
        for(Exception? error=e;error!=null;error=error.InnerException) {
            if(error is System.ComponentModel.Win32Exception {NativeErrorCode:225 or 226})return true;
            if(unchecked((uint)error.HResult) is 0x800700E1 or 0x800700E2)return true;
        }
        return false;
    }

    private static async Task InstallNpcap(CancellationToken ct) {
        var path=await Download(NpcapUrl,NpcapSha,".exe",4_000_000,ct).ConfigureAwait(false);
        try {
            if(ToolTrust.VerifySignature(path).State!=ToolTrust.SignatureState.Valid)
                throw new IOException("Windows не подтвердила подпись Npcap. Установка не запускалась.");
            using(var signer=new System.Security.Cryptography.X509Certificates.X509Certificate2(
                System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path))) {
                var name=signer.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName,false);
                if(!name.Equals("Nmap Software LLC",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Неожиданный издатель подписанного Npcap: "+name);
            }
            ct.ThrowIfCancellationRequested();
            // The HTTPS client does not create Mark-of-the-Web. Preserve the normal OS provenance.
            using(var zone=new FileStream(path+ToolTrust.ZoneStream,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                zone.Write(System.Text.Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl="+NpcapUrl+"\r\n"));
            using var installer=Process.Start(new ProcessStartInfo(path){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(path)!})
                ??throw new IOException("Не удалось открыть официальный установщик Npcap.");
            // Do not suppress UI, elevate the launcher or kill the vendor installer if the user closes our window.
            await installer.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            if(!NpcapInstalled())throw new IOException("Npcap не найден после завершения установщика (код "+installer.ExitCode+").");
        }finally{Delete(path);}
    }

    private static async Task InstallGbe(CancellationToken ct) {
        var tar=Path.Combine(Environment.SystemDirectory,"tar.exe");
        if(!Disk.FileOk(tar)||ToolTrust.VerifySignature(tar).State!=ToolTrust.SignatureState.Valid)
            throw new IOException("Нет подтверждённого системного tar.exe с поддержкой 7z. Можно использовать Steam или EasyTier Game.");
        var archive=await Download(GbeUrl,GbeSha,".7z",20_000_000,ct).ConfigureAwait(false);
        var temp=archive+".dll";
        try {
            using var expired=CancellationTokenSource.CreateLinkedTokenSource(ct);
            expired.CancelAfter(TimeSpan.FromSeconds(30));var token=expired.Token;
            var input=new ProcessStartInfo(tar){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,
                RedirectStandardError=true,WorkingDirectory=StageRoot};
            foreach(string arg in new[]{"-xOf",archive,GbeMember})input.ArgumentList.Add(arg);
            using var extract=Process.Start(input)??throw new IOException("Не удалось открыть штатный архиватор Windows.");
            try {
                var outputError=extract.StandardError.ReadLineAsync(token).AsTask();
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    await BoundedCopy(extract.StandardOutput.BaseStream,output,25_000_000,token).ConfigureAwait(false);
                await extract.WaitForExitAsync(token).ConfigureAwait(false);
                if(extract.ExitCode!=0)throw new IOException("Системный архиватор не извлёк закреплённую DLL: "+(await outputError.ConfigureAwait(false)));
            }catch(OperationCanceledException) when(!ct.IsCancellationRequested) {
                throw new IOException("Системный архиватор не завершил распаковку за 30 секунд.");
            }finally{if(!extract.HasExited)extract.Kill();}
            LanEngine.InstallVerified(temp,ct);
        }finally{Delete(temp);Delete(archive);}
    }

    private static async Task<string> Download(string url,string sha,string extension,long limit,CancellationToken ct) {
        Disk.Check(StageRoot);Directory.CreateDirectory(StageRoot);
        var name=Path.Combine(StageRoot,"package-"+Guid.NewGuid().ToString("N")+extension);
        using var expired=CancellationTokenSource.CreateLinkedTokenSource(ct);
        expired.CancelAfter(TimeSpan.FromMinutes(3));var token=expired.Token;
        try {
            using var response=await OfficialDownload(Http,url,token).ConfigureAwait(false);
            if(response.Content.Headers.ContentLength>limit)throw new IOException("Пакет превышает лимит загрузки.");
            using var input=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using(var output=new FileStream(name,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                await BoundedCopy(input,output,limit,token).ConfigureAwait(false);
                output.Flush(true);
            }
            if(!ConflictValidator.Match(sha,ConflictValidator.Hash(name,token)))throw new IOException("SHA-256 официального пакета не совпал.");
            return name;
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested) {
            Delete(name);throw new IOException("Официальный сервер не завершил загрузку вовремя.");
        }catch{Delete(name);throw;}
    }

    internal static async Task<HttpResponseMessage> OfficialDownload(HttpClient client,string url,CancellationToken ct) {
        var origin=new Uri(url);
        if(origin.Scheme!="https"||!origin.IsDefaultPort||origin.UserInfo.Length!=0||
           origin.Host is not ("github.com" or "npcap.com" or "go.microsoft.com"))throw new IOException("Недопустимый адрес зависимости.");
        Uri next=origin;
        for(int i=0;i<4;i++) {
            var response=await client.GetAsync(next,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
            if(response.IsSuccessStatusCode)return response;
            int code=(int)response.StatusCode;var follow=response.Headers.Location;response.Dispose();
            if(code is not (301 or 302 or 303 or 307 or 308)||follow is null||!follow.IsAbsoluteUri||
                follow.Scheme!="https"||!follow.IsDefaultPort||follow.UserInfo.Length!=0||!AllowedRedirect(origin.Host,follow.Host))
                throw new HttpRequestException("Официальный сервер загрузки ответил HTTP "+code+" или предложил запрещённое перенаправление.");
            next=follow;
        }
        throw new HttpRequestException("Слишком много перенаправлений от официального сервера.");
    }

    internal static bool AllowedRedirect(string origin,string host)=>origin switch {
        "github.com"=>host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com",
        "go.microsoft.com"=>host is "go.microsoft.com" or "download.microsoft.com" or "msedge.sf.dl.delivery.mp.microsoft.com" or "msedge.dl.delivery.mp.microsoft.com",
        _=>false
    };

    private static async Task BoundedCopy(Stream input,Stream output,long limit,CancellationToken ct) {
        byte[] chunk=new byte[65536];int count;long length=0;
        while((count=await input.ReadAsync(chunk.AsMemory(),ct).ConfigureAwait(false))!=0) {
            length+=count;if(length>limit)throw new IOException("Пакет превысил допустимый размер.");
            await output.WriteAsync(chunk.AsMemory(0,count),ct).ConfigureAwait(false);
        }
    }
    private static void Delete(string file){try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}}
}
