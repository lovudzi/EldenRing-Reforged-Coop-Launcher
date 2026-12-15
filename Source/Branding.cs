using System.IO.Compression;
using System.Runtime.InteropServices;
namespace EldenRingLauncher;

internal static class Branding {
    internal const string Title="Зов Междуземья · Elden Ring Launcher";
    internal const string ShortName="Зов Междуземья";
    internal const string AppId="ZovMezhduzemya.EldenRingLauncher";
    private static readonly Lazy<Icon> AppIcon=new(()=>{
        try{if(Environment.ProcessPath is string exe&&System.Drawing.Icon.ExtractAssociatedIcon(exe) is {} icon)return icon;}
        catch(Exception e) when(e is IOException or ArgumentException or System.ComponentModel.Win32Exception){}
        return SystemIcons.Application;
    });
    internal static Icon Icon=>AppIcon.Value;
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    internal static void Identify()=>_=SetCurrentProcessExplicitAppUserModelID(AppId);
    internal static bool WindowsLight() {
        try {
            return Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",0) is int v&&v==1;
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is System.Security.SecurityException){return false;}
    }
    // The setup host uses GDI+, so its background is a JPEG rendition of the bundled night scene.
    internal static Bitmap? Backdrop(string scene="night") {
        using var resource=typeof(Branding).Assembly.GetManifestResourceStream("EldenRingLauncher.ApprovedUi.zip");
        if(resource==null)return null;
        using var archive=new ZipArchive(resource,ZipArchiveMode.Read);
        if(scene is not ("morning" or "day" or "evening" or "night"))scene="night";
        var item=archive.GetEntry("setup-"+scene+".jpg");
        if(item==null||item.Length>3_000_000)return null;
        using var input=item.Open();
        using var seekable=new MemoryStream();input.CopyTo(seekable);seekable.Position=0;
        using var image=Image.FromStream(seekable,false,true);
        return new Bitmap(image);
    }
}
