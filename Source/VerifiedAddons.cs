namespace EldenRingLauncher;

internal static class VerifiedAddons {
    private const string FpsVersion="UnlockTheFps v0.4.4 (кросс-сборка из исходников, Windows x64 GNU)";
    private const string FpsSha="4a5c5f07f4030221c5edac6f1256b00055107641d5ba6fa95c6cf27b2bbc3127";
    private const string FpsIniSha="ccc9d3fbb9203c174ed6ca0df8e4c3dc21f264cd35f3e8b84a7f4872989dd102";
    private static string FpsDirectory(string root)=>Path.Combine(root,"_verified_dlls","UnlockTheFps");
    internal static Addon? Find(Component kind,string? root=null,CancellationToken ct=default,bool requireUnmarked=true) {
        if(kind!=Component.Fps)return null;
        var path=Path.Combine(FpsDirectory(root??AppContext.BaseDirectory),"UnlockTheFps.dll");
        if(!Disk.FileOk(path))return null;
        try {
            Disk.Pe64(path,true);
            if(!ConflictValidator.Match(FpsSha,ConflictValidator.Hash(path,ct))||requireUnmarked&&ToolTrust.HasInternetMark(path)||
                !OptionalMods.HasFpsInitializer(path))return null;
            var ini=Path.ChangeExtension(path,".ini");
            return new(path,Disk.FileOk(ini)?ini:null);
        }catch(Exception e) when(ContentScan.Recoverable(e)){return null;}
    }
    internal static bool SupportsFpsGame(string? game) {
        try {
            string? exe=Disk.Child(game,"eldenring.exe");
            if(!Disk.FileOk(exe))return false;
            var v=System.Diagnostics.FileVersionInfo.GetVersionInfo(exe!);
            return new Version(v.FileMajorPart,v.FileMinorPart,v.FileBuildPart,v.FilePrivatePart) is {} actual&&
                (actual==new Version(2,6,2,0)||actual==new Version(2,7,0,0));
        }catch(Exception e) when(ContentScan.Recoverable(e)){return false;}
    }
    internal static void CopyDistribution(string from,string target) {
        if(Find(Component.Fps,from,requireUnmarked:false) is not {} ready||ready.Ini is not string ini||
            !ConflictValidator.Match(FpsIniSha,ConflictValidator.Hash(ini,CancellationToken.None)))return;
        var path=FpsDirectory(target);Disk.Check(path);Directory.CreateDirectory(path);
        string dest=Path.Combine(path,"UnlockTheFps.dll"),cfg=Path.Combine(path,"UnlockTheFps.ini");
        if(Find(Component.Fps,target)==null)SetupRules.CopyAtomic(ready.Dll,dest,CancellationToken.None,true);
        if(!File.Exists(cfg))SetupRules.CopyAtomic(ini,cfg,CancellationToken.None,false);
    }
    internal static string? Explain(Plan p) =>
        p.Config.FilesMode==BuildFiles.Adapted&&p.Fps is {} fps&&SignatureIndex.Eq(fps.Dll,Find(Component.Fps)?.Dll)
        ? "Проверенная DLL: "+FpsVersion+" | SHA-256 "+FpsSha+" | "+fps.Dll
        : null;
}
