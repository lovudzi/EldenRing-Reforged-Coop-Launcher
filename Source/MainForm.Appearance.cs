using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace EldenRingLauncher;

internal sealed partial class MainForm {
    private static string WallpaperFile=>Path.Combine(Workspace.Root,"appearance","wallpaper.png");
    private readonly InterfaceAudio interfaceAudio=new();
    private bool connectionChimed;
    private long connectionLastSeen;
    private NotifyIcon? inTray;
    private ContextMenuStrip? trayMenu;
    private string? themePhotoUri;
    private bool photoBusy;
    private long checkedRegistryAt=-1000;
    private bool cachedWindowsLight;

    private string ThemeMode=>AppearancePolicy.Normalize(config.WebThemeMode);
    private string ThemeState(){
        long now=Environment.TickCount64;
        if(ThemeMode=="windows"&&now-checkedRegistryAt>=500) {
            checkedRegistryAt=now;
            cachedWindowsLight=Branding.WindowsLight();
        }
        return AppearancePolicy.Scene(ThemeMode,cachedWindowsLight,DateTime.Now.Hour);
    }

    private static Color EdgeColor(string phase)=>phase switch {
        "morning"=>Color.FromArgb(248,236,217),"day"=>Color.FromArgb(250,244,222),
        "evening"=>Color.FromArgb(27,18,16),_=>Color.FromArgb(12,19,32)
    };

    private void PlayInterfaceSound(InterfaceCue cue) {
        if(!webReady||closing||!config.UiSounds||knownGameRunning||GameActiveForInput())return;
        if(busy&&(cue is InterfaceCue.Tap or InterfaceCue.Hover or InterfaceCue.Tab))return;
        interfaceAudio.Play(cue,InterfaceAudioPcm.Volume(config.UiSoundVolume),config.UiSoundPack);
    }
    private void CheckConnectionSound(bool connected) {
        long now=Environment.TickCount64;
        if(knownGameRunning){interfaceAudio.Stop();}
        if(!connected) {
            if(connectionChimed&&now-connectionLastSeen>6500)connectionChimed=false;
            return;
        }
        connectionLastSeen=now;
        if(!connectionChimed) {
            connectionChimed=true;
            PlayInterfaceSound(InterfaceCue.Confirm);
        }
    }

    private void InitLauncherBranding() {
        Text=Branding.Title+" · R"+LauncherUpdate.CurrentVersion.ToString(3);
        Icon=Branding.Icon;
        trayMenu=new ContextMenuStrip{ShowImageMargin=false,BackColor=Color.FromArgb(21,24,30),ForeColor=Color.FromArgb(236,221,191)};
        var open=new ToolStripMenuItem("Открыть лаунчер");
        var exit=new ToolStripMenuItem("Закрыть лаунчер");
        open.Click+=(_,_)=>ShowFromTray();
        exit.Click+=(_,_)=>Close();
        trayMenu.Items.Add(open);trayMenu.Items.Add(exit);
        inTray=new NotifyIcon{Icon=Branding.Icon,Text=Branding.ShortName,ContextMenuStrip=trayMenu,Visible=true};
        inTray.DoubleClick+=(_,_)=>ShowFromTray();
        FormClosed+=(_,_)=>{if(inTray!=null){inTray.Visible=false;inTray.Dispose();inTray=null;}trayMenu?.Dispose();interfaceAudio.Dispose();};
    }
    private void ShowFromTray() {
        if(closing)return;
        Show();
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();
    }
    private void SelectTheme(string value) {
        if(!AppearancePolicy.IsMode(value)||value==ThemeMode)return;
        var next=config with {WebThemeMode=value};
        ConfigStore.Save(next);config=next;
        checkedRegistryAt=-1000;
    }
    private void LoadThemePhoto(ApprovedWebHost host) {
        try {
            string path=WallpaperFile;
            if(Disk.FileOk(path))SetThemePhoto(host,Disk.ReadBytes(path,8*1024*1024));
        }catch(Exception e) when(ContentScan.Recoverable(e)){
            host.Publish("toast","Не удалось загрузить сохранённый фон. Используется встроенная сцена.");
        }
    }
    private void SetThemePhoto(ApprovedWebHost host,byte[]? data) {
        string? uri=data!=null?AppearancePolicy.PhotoUri(Convert.ToHexString(SHA256.HashData(data))):null;
        host.SetPersonalWallpaper(data,uri);
        themePhotoUri=uri;
    }
    private async Task ChooseThemePhoto() {
        if(photoBusy||approvedWeb is not {} host)return;
        photoBusy=true;
        try{
            using var chooser=new OpenFileDialog{Title="Выберите изображение для фона",
                Filter="Изображения (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png",
                Multiselect=false,CheckFileExists=true,CheckPathExists=true,RestoreDirectory=true};
            if(chooser.ShowDialog(this)!=DialogResult.OK||closing)return;
            string file=chooser.FileName;
            byte[] data=await Task.Run(()=>ReadWallpaper(file,lifetime.Token),lifetime.Token);
            if(closing||host.IsDisposed||WebLocked())return;
            await Task.Run(()=>StoreWallpaper(WallpaperFile,data,lifetime.Token),lifetime.Token);
            if(!closing&&!host.IsDisposed){SetThemePhoto(host,data);host.Publish("toast","Свой фон включён.");PlayInterfaceSound(InterfaceCue.Confirm);}
        }catch(ArgumentException){
            throw new IOException("Windows не смогла прочитать изображение. Выберите корректный JPEG или PNG.");
        }catch(OutOfMemoryException){
            throw new IOException("Windows не смогла прочитать изображение. Выберите корректный JPEG или PNG.");
        }finally{photoBusy=false;}
    }
    private void ClearThemePhoto() {
        if(photoBusy||approvedWeb is not {} host)return;
        string path=WallpaperFile;
        Disk.Check(path);File.Delete(path);SetThemePhoto(host,null);
        host.Publish("toast","Теперь используется встроенная сцена.");
    }
    private static byte[] ReadWallpaper(string file,CancellationToken ct) {
        var bytes=Disk.ReadBytes(file,12*1024*1024);
        if(!bytes.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})&&!bytes.AsSpan().StartsWith(new byte[]{255,216,255}))
            throw new IOException("Поддерживаются только файлы JPEG и PNG.");
        ct.ThrowIfCancellationRequested();
        using var stream=new MemoryStream(bytes,false);
        using var img=Image.FromStream(stream,true,false);
        if(img.Width is <1 or >8192||img.Height is <1 or >8192||(long)img.Width*img.Height>25_000_000L)
            throw new IOException("Выберите изображение не больше 25 мегапикселей.");
        float scale=Math.Min(1f,Math.Min(1600f/img.Width,1000f/img.Height));
        using var bitmap=new Bitmap(Math.Max(1,(int)(img.Width*scale)),Math.Max(1,(int)(img.Height*scale)),PixelFormat.Format24bppRgb);
        using(var g=Graphics.FromImage(bitmap)) {
            g.Clear(Color.FromArgb(13,15,18));
            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(img,new Rectangle(0,0,bitmap.Width,bitmap.Height));
        }
        using var output=new MemoryStream();
        bitmap.Save(output,ImageFormat.Png);
        if(output.Length>8*1024*1024)throw new IOException("Подготовленный фон превышает 8 МБ.");
        ct.ThrowIfCancellationRequested();return output.ToArray();
    }
    private static void StoreWallpaper(string path,byte[] data,CancellationToken ct){
        Disk.Check(path);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary=path+"."+Guid.NewGuid().ToString("N");Disk.Check(temporary);
        try{
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(data);output.Flush(true);}
            ct.ThrowIfCancellationRequested();Disk.Check(path);File.Move(temporary,path,true);
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}
