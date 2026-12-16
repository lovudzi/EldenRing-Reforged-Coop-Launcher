using System.Diagnostics;
using System.Text.RegularExpressions;

namespace EldenRingLauncher;

internal static class Me3Runtime
{
    internal static readonly Version Minimum=new(0,13,0);
    // Hashes of the three companion Windows binaries from ERR 2.3.10.1's
    // internals/modengine/bin/win64. The distribution is not copied or redistributed.
    private static readonly (string Name,string Sha)[] ErrAttachBuild=[
        ("me3.exe","176be3c4f502686cdd8105b5ee50e6062eaf4224359ae4b23fd07240a93665a0"),
        ("me3-launcher.exe","3689d2d0cf5e8704e11831566812e07faab019c95c806beada7c7fd334d37665"),
        ("me3_mod_host.dll","f3a73a14c80ce4914534e1ab165bdac35e14478b9c6d9ad18fbe022f2ecf5050")];
    internal static bool UsesErrAttachConfig(string native)=>Path.GetFileName(native).Equals("reforged.dll",StringComparison.OrdinalIgnoreCase)&&
        Disk.ReadBytes(native,32*1024*1024).AsSpan().IndexOf("ME3_ATTACH_CONFIG"u8)>=0;

    internal static string RequireErrAttachBuild(string errRoot,CancellationToken ct) {
        string bin=Path.Combine(errRoot,"internals","modengine","bin","win64");
        string path=Path.Combine(bin,"me3.exe");
        if(Components.Check(Components.Me3,path)==null||!ErrAttachBuild.All(x=>
            ConflictValidator.Match(x.Sha,ConflictValidator.Hash(Path.Combine(bin,x.Name),ct))))
            throw new IOException("Эта версия reforged.dll требует ME3_ATTACH_CONFIG. Нужен её комплектный ME3 из ERR 2.3.10.1: "+bin+
                ". Все три файла ME3 должны быть из одного архива Reforged. Обычный ME3 0.13.0 не подходит.");
        return path;
    }
    internal static bool SupportsIntroLogos(string engine,bool verifiedErrFork,CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        // Full pin of all three official v0.13.0 Windows binaries; do not
        // infer CLI compatibility from a filename or ProductVersion.
        if(!verifiedErrFork)return Components.Verified(Components.Me3,engine,ct,requireLocal:false)!=null;
        try {
            var host=Path.Combine(Path.GetDirectoryName(engine)!,"me3_mod_host.dll");
            var cliBytes=Disk.ReadBytes(engine,16*1024*1024);
            var hostBytes=Disk.ReadBytes(host,16*1024*1024);
            return GameIntroLogos.HasVendorMarkers(cliBytes,hostBytes);
        }catch(Exception e) when(ContentScan.Recoverable(e)){return false;}
    }

    private static readonly Regex VersionPrefix=new(@"^v?(?<v>[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?)(?:$|[ +\-])",
        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(100));
    private static readonly object InstallGate=new();
    internal static string UserRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EldenRingLauncher");
    internal static string Bin(string root)=>Path.Combine(root,"tools","me3","bin");

    internal static Version? ParseVersion(string? text) {
        if(string.IsNullOrWhiteSpace(text))return null;
        var match=VersionPrefix.Match(text.Trim());
        return match.Success&&Version.TryParse(match.Groups["v"].Value,out var v)?v:null;
    }

    private static bool PinnedBin(string folder,CancellationToken ct,bool requireLocal=true) =>
        Components.Verified(Components.Me3,Path.Combine(folder,"me3.exe"),ct,requireLocal)!=null;

    internal static string RequireCompatible(string selected,CancellationToken ct) {
        string path=Components.Check(Components.Me3,selected)??throw new IOException(
            "Нужен комплект ME3 x64: me3.exe, me3-launcher.exe и me3_mod_host.dll в одной папке.");
        if(PinnedBin(Path.GetDirectoryName(path)!,ct,requireLocal:false))return path;
        if(SignatureIndex.Eq(path,Path.Combine(Bin(AppContext.BaseDirectory),"me3.exe"))||
            SignatureIndex.Eq(path,Path.Combine(Bin(UserRoot),"me3.exe")))
            throw new IOException("SHA-256 комплектного ME3 не совпал. Переустановите ME3 из лаунчера.");
        var info=FileVersionInfo.GetVersionInfo(path);
        var found=ParseVersion(info.ProductVersion)??ParseVersion(info.FileVersion);
        if(found is null)throw new IOException("Не удалось подтвердить версию выбранного ME3. Используйте комплектный ME3 0.13.0.");
        if(found<Minimum)throw new IOException($"ME3 {found} устарел. Для профиля v1 нужен ME3 {Minimum} или новее.");
        return path;
    }

    internal static string InstallBundled(string root,CancellationToken ct) {
        var bin=Bin(root);
        lock(InstallGate) {
            ct.ThrowIfCancellationRequested();
            if(PinnedBin(bin,ct))return Path.Combine(bin,"me3.exe");
            Disk.Check(bin);
            var temp=Path.Combine(Path.GetTempPath(),"EldenRingLauncher-me3-"+Guid.NewGuid().ToString("N")+".zip");
            try {
                using(var data=typeof(Me3Runtime).Assembly.GetManifestResourceStream("EldenRingLauncher.Tools.me3-windows-amd64.zip")
                    ??throw new IOException("В EXE нет комплектного архива ME3.")) {
                    using var target=new FileStream(temp,FileMode.CreateNew);
                    data.CopyTo(target);
                }
                ct.ThrowIfCancellationRequested();
                if(!ConflictValidator.Match(Components.Me3.Sha,ConflictValidator.Hash(temp,ct)))
                    throw new IOException("Нарушена контрольная сумма встроенного архива ME3 0.13.0.");
                var installed=Components.Install(Components.Me3,temp,ct,bin,replaceExisting:true);
                if(!PinnedBin(bin,ct))throw new IOException("Не удалось подтвердить контрольные суммы файлов ME3 после установки.");
                return installed;
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }

    internal static string Default(string root,string fallback,CancellationToken ct) {
        try{return InstallBundled(root,ct);}
        catch(Exception e) when(e is UnauthorizedAccessException || e is IOException&&(e.HResult&0xffff)==5) {
            return InstallBundled(fallback,ct);
        }
    }

    internal static string Resolve(LauncherConfig c,string root,string fallback,CancellationToken ct) {
        if(c.Me3Manual&&c.Me3Executable is string manual) {
            try {return RequireCompatible(manual,ct);}
            catch(Exception e) when(ContentScan.Recoverable(e)){/* The verified built-in version remains usable. */}
        }
        // Never consult PATH, Program Files, Local Programs, Steam or the vendor's older loader by default.
        return Default(root,fallback,ct);
    }
}
