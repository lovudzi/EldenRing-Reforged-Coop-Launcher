using System.Security.Cryptography;

namespace EldenRingLauncher;

internal static class LanEngine {
    internal const string Sha256="70d9826a402d3a78b0c07e9f7ea7c6832468a1113013f31ea570fccaa5445ea9";
    private const string Resource="EldenRingLauncher.Tools.GbeWin64.dll";
    private static readonly object CacheLock=new();
    private static string InstalledPath=>Path.Combine(Workspace.Root,"_lan_emu","release-2026_09_27","steam_api64.dll");

    internal static bool Installed(CancellationToken ct) {
        var file=InstalledPath;
        try {
            if(!Disk.FileOk(file))return false;
            Disk.Pe64(file,true);
            return ConflictValidator.Match(Sha256,ConflictValidator.Hash(file,ct));
        }catch(Exception e) when(ContentScan.Recoverable(e)){return false;}
    }

    internal static void InstallVerified(string source,CancellationToken ct) {
        lock(CacheLock) {
            var target=InstalledPath;
            if(Installed(ct))return;
            Disk.Pe64(source,true);Disk.Check(target);
            if(!ConflictValidator.Match(Sha256,ConflictValidator.Hash(source,ct)))
                throw new IOException("DLL из официального архива отличается от закреплённой версии gbe_fork.");
            string temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                Disk.Copy(source,temp,ct);
                if(!ConflictValidator.Match(Sha256,ConflictValidator.Hash(temp,ct)))
                    throw new IOException("Проверка рабочей копии gbe_fork не пройдена.");
                ct.ThrowIfCancellationRequested();Disk.Check(target);
                if(File.Exists(target))
                    throw new IOException("В рабочей папке уже есть несовместимый адаптер gbe_fork. Он не был перезаписан.");
                File.Move(temp,target,overwrite:false);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }

    internal static (string Path,string Sha256) Resolve() {
        lock(CacheLock) {
            var path=InstalledPath;
            Disk.Check(path);
            if(!Disk.FileOk(path)) {
                using var source=typeof(LanEngine).Assembly.GetManifestResourceStream(Resource)??throw new IOException("Адаптер экспериментального офлайн-LAN не установлен. Откройте «Настройки → Компоненты сети» или используйте Steam-кооп / EasyTier Game.");
                var data=new byte[checked((int)source.Length)];source.ReadExactly(data);
                if(!ConflictValidator.Match(Sha256,Convert.ToHexString(SHA256.HashData(data))))
                    throw new IOException("Не совпадает SHA-256 встроенной DLL gbe_fork.");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                Disk.Check(path);
                string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(data);output.Flush(true);}
                    Disk.Pe64(temp,requireDll:true);
                    if(File.Exists(path))throw new IOException("Путь к DLL gbe_fork уже занят. Ничего не перезаписано.");
                    File.Move(temp,path,overwrite:false);
                } finally{if(File.Exists(temp))File.Delete(temp);}
            }
            Disk.Pe64(path,requireDll:true);
            if(!ConflictValidator.Match(Sha256,ConflictValidator.Hash(path,CancellationToken.None)))
                throw new IOException("DLL gbe_fork в рабочей папке не прошла проверку SHA-256. Игра не запускалась.");
            return (path,Sha256);
        }
    }
}
