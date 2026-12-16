using System.IO.Compression;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace EldenRingLauncher;

/// <summary>Hosts application resources and one normalized user wallpaper at a private origin. No arbitrary files or host objects.</summary>
internal sealed class ApprovedWebHost : UserControl
{
    internal const string AssetResource = "EldenRingLauncher.ApprovedUi.zip";
    private const string DocumentUrl = "https://launcher.invalid/index.html";
    private const long MaxAssetBytes = 32 * 1024 * 1024;
    private const long MaxBundleBytes = 96 * 1024 * 1024;
    private const string Headers =
        "Cache-Control: no-store\r\n" +
        "X-Content-Type-Options: nosniff\r\n" +
        "Referrer-Policy: no-referrer\r\n" +
        "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data:; font-src 'self' data:; media-src 'self'; connect-src 'none'; base-uri 'none'; " +
        "form-action 'none'; object-src 'none'; frame-src 'none'; frame-ancestors 'none'\r\n";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly WebView2 view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(13, 15, 18), AllowExternalDrop = false };
    private readonly HashSet<string> allowedCommands;
    private readonly Dictionary<string, string> pending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (byte[] Bytes, string Mime)> assets = new(StringComparer.Ordinal);
    private readonly TaskCompletionSource landing = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private byte[]? personalWallpaper;
    private string? personalWallpaperUri;

    internal void SetPersonalWallpaper(byte[]? bytes,string? uri) {
        if(bytes!=null&&(bytes.Length>8*1024*1024||!bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})||uri==null))
            throw new IOException("Сохранённый фон не соответствует формату PNG.");
        personalWallpaper=bytes;
        personalWallpaperUri=uri;
    }
    private Task? initializing;
    private bool ready;
    private bool failed;
    private bool economyPause;
    private bool economyTransition;
    internal bool EconomyPaused => economyPause || economyTransition;

    // Caller is the UI thread. Hide the controller before suspending; a focus
    // change while the COM call is pending must never leave the surface blank.
    internal void SetEconomyPaused(bool paused)
    {
        if(IsDisposed || failed || economyPause==paused)return;
        economyPause=paused;
        view.Visible=!paused;
        _=ApplyEconomyAsync();
    }

    private async Task ApplyEconomyAsync()
    {
        if(economyTransition||!ready||IsDisposed||view.CoreWebView2 is not { } core)return;
        economyTransition=true;
        try {
            while(!IsDisposed&&!failed) {
                bool desired=economyPause;
                try {
                    if(desired) {
                        view.Visible=false;
                        if(!core.IsSuspended)_=await core.TrySuspendAsync();
                    } else {
                        if(core.IsSuspended)core.Resume();
                        view.Visible=true;
                    }
                } catch(Exception e) when(e is InvalidOperationException or System.Runtime.InteropServices.COMException
                   or System.Runtime.InteropServices.InvalidComObjectException) {
                    // Older or busy WebView runtimes can decline this optimization.
                }
                if(desired==economyPause)break;
            }
        }finally{economyTransition=false;}
        if(!EconomyPaused&&!IsDisposed&&!failed)FlushPending(core);
    }

    private void FlushPending(CoreWebView2 core)
    {
        if(!IsDocument(core.Source))return;
        foreach(var json in pending.Values)core.PostWebMessageAsJson(json);
        pending.Clear();
    }

    internal event Action<string, JsonElement>? CommandReceived;
    internal event Action<string>? HostFailed;

    internal ApprovedWebHost(IEnumerable<string> allowedCommands)
    {
        this.allowedCommands = new HashSet<string>(allowedCommands, StringComparer.Ordinal);
        Dock = DockStyle.Fill;
        Controls.Add(view);
    }

    /// <summary>Call from the UI thread after adding the control to a created Form.</summary>
    internal Task InitializeAsync() => initializing ??= InitializeCoreAsync();

    private async Task InitializeCoreAsync()
    {
        if (!IsHandleCreated) CreateControl();
        ReadAssets();
        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EldenRingLauncher", "WebView2");
        // Evergreen is preinstalled on supported Windows 11. An offline distribution may ship a fixed runtime nearby.
        var fixedRuntime = Path.Combine(AppContext.BaseDirectory, "tools", "webview2");
        var environment = await CoreWebView2Environment.CreateAsync(
            File.Exists(Path.Combine(fixedRuntime, "msedgewebview2.exe")) ? fixedRuntime : null, profile);
        if (IsDisposed) throw new ObjectDisposedException(nameof(ApprovedWebHost));
        await view.EnsureCoreWebView2Async(environment);
        if (IsDisposed) throw new ObjectDisposedException(nameof(ApprovedWebHost));
        CoreWebView2 core = view.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = true;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.NavigationStarting += (_, args) => args.Cancel = !IsDocument(args.Uri);
        core.FrameNavigationStarting += (_, args) => args.Cancel = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, args) => { args.Cancel = true; args.Handled = true; };
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, args) => ServeResource(environment, args);
        core.WebMessageReceived += (_, args) => ReceiveMessage(args);
        core.ProcessFailed += (_, args) =>
        {
            if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessExited)
                Fail("Сбой интерфейса WebView2: " + args.ProcessFailedKind);
        };
        core.NavigationCompleted += (_, args) =>
        {
            if (!args.IsSuccess || !IsDocument(core.Source))
            {
                if (!ready) Fail("Не удалось открыть интерфейс лаунчера: " + args.WebErrorStatus);
                return;
            }
            if (failed || IsDisposed) return;
            ready = true;
            landing.TrySetResult();
            if (economyPause) _=ApplyEconomyAsync();
            else FlushPending(core);
        };
        core.Navigate(DocumentUrl);
        await landing.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    internal async Task<bool> IsUpdateDialogClosedAsync() {
        if(!ready||failed||IsDisposed||view.CoreWebView2 is not {} core||!IsDocument(core.Source))return false;
        return await core.ExecuteScriptAsync("!document.querySelector('dialog[open]')").WaitAsync(TimeSpan.FromSeconds(2))=="true";
    }

    private void Fail(string message)
    {
        if (failed || IsDisposed) return;
        failed = true;
        ready = false;
        pending.Clear();
        landing.TrySetException(new InvalidOperationException(message));
        HostFailed?.Invoke(message);
    }

    internal void Publish(string type, object? state)
    {
        if (failed || IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke((Action)(() => Publish(type, state)));
            return;
        }
        var json = JsonSerializer.Serialize(new { type, state }, JsonOptions);
        if (EconomyPaused || !ready || view.CoreWebView2 is not { } core || !IsDocument(core.Source))
        {
            pending[type] = json;
            return;
        }
        core.PostWebMessageAsJson(json);
    }

    private void ReceiveMessage(CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (failed || !IsDocument(args.Source) || !IsDocument(view.CoreWebView2.Source)) return;
        if (ApprovedWebBoundary.TryCommand(args.WebMessageAsJson,allowedCommands,out var action,out var message))
            CommandReceived?.Invoke(action,message);
    }

    private static bool IsDocument(string? value)=>ApprovedWebBoundary.IsDocument(value);
    private void ServeResource(CoreWebView2Environment environment, CoreWebView2WebResourceRequestedEventArgs args)
    {
        var request = args.Request;
        if(request.Method=="GET"&&personalWallpaper is {} wallpaper&&request.Uri==personalWallpaperUri) {
            args.Response=environment.CreateWebResourceResponse(new MemoryStream(wallpaper,false),200,"OK",
                Headers+"Content-Type: image/png\r\n");
            return;
        }
        if (request.Method == "GET" && Uri.TryCreate(request.Uri, UriKind.Absolute, out var uri)
            && ApprovedWebBoundary.IsAssetOrigin(uri) && assets.TryGetValue(uri.AbsolutePath, out var asset))
        {
            // WebView2 reads the stream asynchronously. Stream ownership follows the response.
            args.Response = environment.CreateWebResourceResponse(new MemoryStream(asset.Bytes, false), 200, "OK",
                Headers + "Content-Type: " + asset.Mime + "\r\n");
        }
        else
        {
            args.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", Headers);
        }
    }

    private void ReadAssets()
    {
        using var resource = typeof(ApprovedWebHost).Assembly.GetManifestResourceStream(AssetResource)
            ?? throw new InvalidDataException("В сборке отсутствуют файлы интерфейса лаунчера.");
        using var archive = new ZipArchive(resource, ZipArchiveMode.Read);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;
            var parts = entry.FullName.Split('/');
            if (parts.Any(part => part.Length == 0 || part is "." or ".." ||
                part.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not '.' and not '-' and not '_')))
                throw new InvalidDataException("Недопустимый путь в архиве интерфейса.");
            total += entry.Length;
            if (entry.Length > MaxAssetBytes || total > MaxBundleBytes)
                throw new InvalidDataException("Превышен допустимый размер архива интерфейса.");
            var mime = Path.GetExtension(entry.Name).ToLowerInvariant() switch
            {
                ".html" => "text/html; charset=utf-8",
                ".css" => "text/css; charset=utf-8",
                ".js" or ".mjs" => "text/javascript; charset=utf-8",
                ".json" => "application/json; charset=utf-8",
                ".svg" => "image/svg+xml",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".webp" => "image/webp",
                ".woff" => "font/woff",
                ".woff2" => "font/woff2",
                ".ico" => "image/x-icon",
                _ => throw new InvalidDataException("Неподдерживаемый тип ресурса интерфейса: " + entry.Name)
            };
            using var input = entry.Open();
            var bytes = new byte[(int)entry.Length];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1) throw new InvalidDataException("Повреждён ресурс интерфейса.");
            if (!assets.TryAdd("/" + entry.FullName, (bytes, mime)))
                throw new InvalidDataException("Повторяющийся ресурс интерфейса.");
        }
        if (!assets.ContainsKey("/index.html")) throw new InvalidDataException("Не найдена стартовая страница интерфейса.");
    }
}
