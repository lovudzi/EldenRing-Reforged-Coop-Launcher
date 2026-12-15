using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace EldenRingLauncher;

internal sealed record LanStageSession(string GameDirectory,string GameExe,bool StandardCoop=false) : IDisposable {
    public void Dispose() {
        // The game can outlive a cancel/crash of the observer; leave the private files mounted
        // in that case, rather than tearing down a live executable and its sidecars.
        if(GameLauncher.GameRunning()||StandardCoop&&GameLauncher.SeamlessBootstrapRunning())return;
        Disk.Check(GameDirectory);
        if(Directory.Exists(GameDirectory))Directory.Delete(GameDirectory,true);
    }
}
internal static class LanStage {
    // Must be wired to the verified upstream asset. An absent hash fails closed.
    internal static Func<(string Path,string Sha256)>? Candidate { get; set; }
    internal const int GamePort=47584;
    // The pinned parser does substring matching. A SteamNetworkingMessages002
    // line would overwrite the distinct legacy SteamNetworking slot. ME3/ERSC
    // request that modern interface by its exact name directly from the API.
    internal const string SteamInterfaces="SteamClient020\nSteamMatchMaking009\n";
    private static readonly object AccountGate=new();
    private const ulong SteamIndividual=76561197960265728UL;
    internal static LanStageSession Prepare(string gameDir,string? ipv4,CancellationToken ct,ulong? checkedAccount=null) {
        var pinned=Candidate?.Invoke()??throw new IOException("Проверенная сборка gbe_fork не настроена. Игра не запускалась.");
        var ids=InstalledDlc(gameDir);
        var account=CurrentAccount();
        if(checkedAccount.HasValue&&checkedAccount.Value!=account)
            throw new IOException("Изменился локальный SteamID после сверки LAN. Повторите запуск.");
        CheckGamePort();
        return Prepare(gameDir,pinned.Path,pinned.Sha256,account,ipv4,ids,ct);
    }
    internal static ulong CurrentAccount() {
        lock(AccountGate)return ResolveAccount(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"EldenRing"),
            ActiveUser(),Path.Combine(Workspace.Root,"lan","local-account.txt"));
    }
    internal static void CheckGamePort() {
        try {
            using var udp=new Socket(AddressFamily.InterNetwork,SocketType.Dgram,ProtocolType.Udp){ExclusiveAddressUse=true};
            using var tcp=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp){ExclusiveAddressUse=true};
            // Probe the pinned game binary's footprint, not a discovery host listener.
            udp.Bind(new IPEndPoint(IPAddress.Any,GamePort));
            tcp.Bind(new IPEndPoint(IPAddress.Any,GamePort));
        }catch(SocketException e) {
            throw new IOException($"Goldberg: TCP/UDP {GamePort} не удалось открыть ({e.SocketErrorCode}). Закройте другую LAN-сессию и повторите запуск. Порт лаунчера отдельный.",e);
        }
    }
    internal static uint ActiveUser() {
        if(!OperatingSystem.IsWindows())return 0;
        using var key=Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
        return key?.GetValue("ActiveUser") is int id?unchecked((uint)id):0;
    }
    private static bool ValidId(ulong id)=>id>SteamIndividual&&id-SteamIndividual<=uint.MaxValue;
    internal static ulong ResolveAccount(string saves,uint active,string privateId) {
        Disk.Check(saves);
        var dirs=Directory.Exists(saves)?Directory.GetDirectories(saves):[];
        var identities=new List<ulong>();
        foreach(var dir in dirs) {
            if(!ulong.TryParse(Path.GetFileName(dir),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id)||!ValidId(id))continue;
            Disk.Check(dir);
            if(new[]{"errcoop","errlocal","co2","sl2","err","voice"}.Any(ext=>Disk.FileOk(Path.Combine(dir,"ER0000."+ext))))identities.Add(id);
        }
        ulong known=SteamIndividual+active;
        if(active!=0&&identities.Contains(known))return known;
        if(active!=0&&identities.Count>0)throw new IOException("Активная учётная запись Steam и найденный сейв принадлежат разным профилям. Запуск остановлен, чтобы не перепутать персонажей.");
        if(identities.Count==1)return identities[0];
        if(identities.Count>1)throw new IOException("Нельзя однозначно определить Steam-профиль: несколько профилей с сохранениями. Войдите в нужную учётную запись Steam.");
        if(active!=0)return known;
        if(Disk.FileOk(privateId)) {
            if(ulong.TryParse(Disk.ReadText(privateId,64).Trim(),out ulong saved)&&ValidId(saved))return saved;
            throw new IOException("Сохранённый локальный LAN ID повреждён.");
        }
        Span<byte> random=stackalloc byte[4];uint generated;
        do{RandomNumberGenerator.Fill(random);generated=BitConverter.ToUInt32(random);}while(generated==0);
        ulong result=SteamIndividual+generated;
        Disk.Write(privateId,result.ToString(CultureInfo.InvariantCulture)+Environment.NewLine);
        return result;
    }

    private sealed class Vdf {
        internal readonly Dictionary<string,string> Values=new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string,Vdf> Blocks=new(StringComparer.OrdinalIgnoreCase);
    }
    internal static uint[] ParseDlc(string text,string installDir) {
        var tokens=Regex.Matches(text,"""//[^\r\n]*|"[^"\r\n]*"|[{}]|[^\s{}"]+""",RegexOptions.CultureInvariant)
            .Select(m=>m.Value).Where(t=>!t.StartsWith("//",StringComparison.Ordinal)).ToArray();
        int i=0;
        Vdf Read(int depth) {
            if(depth>32)throw new IOException("Неверная вложенность манифеста Steam.");
            var n=new Vdf();
            while(i<tokens.Length&&tokens[i]!="}") {
                var key=tokens[i++].Trim('"');
                if(i==tokens.Length||tokens[i]=="}")throw new IOException("Неполный манифест Steam.");
                if(tokens[i]=="{"){i++;var b=Read(depth+1);if(i==tokens.Length)throw new IOException("Неполный блок Steam.");i++;n.Blocks.Add(key,b);}
                else n.Values.Add(key,tokens[i++].Trim('"'));
            }
            return n;
        }
        var doc=Read(0);
        if(i!=tokens.Length||!doc.Blocks.TryGetValue("AppState",out var app)||
            app.Values.GetValueOrDefault("appid")!="1245620"||!string.Equals(app.Values.GetValueOrDefault("installdir"),installDir,StringComparison.OrdinalIgnoreCase)||
            !app.Blocks.TryGetValue("InstalledDepots",out var depots))
            throw new IOException("Не удалось подтвердить установленные DLC по локальному манифесту Steam.");
        var result=new HashSet<uint>();
        foreach(var depot in depots.Blocks.Values)
            if(depot.Values.TryGetValue("dlcappid",out var value)) {
                if(!uint.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out uint id)||id==0)throw new IOException("Неверный ID DLC в манифесте.");
                result.Add(id);
            }
        return result.Order().ToArray();
    }
    private static uint[] InstalledDlc(string gameDir) {
        var game=Path.GetFullPath(gameDir);
        var install=Directory.GetParent(game);
        if(install?.Parent is not DirectoryInfo common||!common.Name.Equals("common",StringComparison.OrdinalIgnoreCase)||common.Parent is not DirectoryInfo apps)
            throw new IOException("Выберите Game из библиотеки Steam: не удалось подтвердить установленные DLC.");
        return ParseDlc(Disk.ReadText(Path.Combine(apps.FullName,"appmanifest_1245620.acf"),1048576),install.Name);
    }
    private static bool Private(IPAddress ip) {
        if(ip.AddressFamily!=AddressFamily.InterNetwork)return false;
        var a=ip.GetAddressBytes();
        return a[0]==10||a[0]==172&&a[1]>=16&&a[1]<=31||a[0]==192&&a[1]==168||a[0]==169&&a[1]==254;
    }
    internal static (WifiV4 Address,int Index)? NetworkFor(IPAddress peer) {
        if(!Private(peer))return null;
        return AutoLanDiscovery.Interfaces().Where(x=>x.Address.Peer(peer))
            .OrderByDescending(x=>x.Address.Prefix)
            .Select(x=>((WifiV4 Address,int Index)?)x).FirstOrDefault();
    }
    internal static IPAddress? LocalFor(IPAddress peer)=>NetworkFor(peer)?.Address.Address;
    internal static int InterfaceIndex(IPAddress local)=>AutoLanDiscovery.Interfaces()
        .FirstOrDefault(x=>x.Address.Address.Equals(local)).Index;
    private static IPAddress? SelectPeer(string? requested) {
        if(string.IsNullOrWhiteSpace(requested))return null;
        if(!IPAddress.TryParse(requested.Trim(),out var peer)||LocalFor(peer)==null)
            throw new IOException("Адрес второго устройства не находится в подсети физического Ethernet или Wi-Fi.");
        return peer;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newName,string existingName,IntPtr security);
    internal static bool IsStaticArchive(string relative) {
        if(relative!=Path.GetFileName(relative))return false;
        string stem=Path.GetFileNameWithoutExtension(relative);
        string ext=Path.GetExtension(relative);
        if(!ext.Equals(".bhd",StringComparison.OrdinalIgnoreCase)&&!ext.Equals(".bdt",StringComparison.OrdinalIgnoreCase))return false;
        return new[]{"Data0","Data1","Data2","Data3","DLC"}.Contains(stem,StringComparer.OrdinalIgnoreCase);
    }
    internal static LanStageSession Prepare(string gameDir,string dll,string expectedSha,ulong account,string? ipv4,IReadOnlyCollection<uint> dlcs,CancellationToken ct,long maxCopyBytes=4L*1024*1024*1024) {
        ct.ThrowIfCancellationRequested();
        gameDir=Path.TrimEndingDirectorySeparator(Disk.Full(gameDir));Disk.Check(gameDir);
        Disk.Pe64(dll,true);
        if(!ValidId(account)||dlcs.Any(x=>x==0)||!ConflictValidator.Match(expectedSha,ConflictValidator.Hash(dll,ct)))
            throw new IOException("Не подтверждён локальный профиль, список DLC или SHA-256 gbe_fork.");
        var peer=SelectPeer(ipv4);
        var result=Mirror(gameDir,experimentalLan:true,ct,maxCopyBytes);
        var stage=result.GameDirectory;
        try {
            var steam=Path.Combine(stage,"steam_api64.dll");Disk.Copy(dll,steam,ct);
            if(!ConflictValidator.Match(expectedSha,ConflictValidator.Hash(steam,ct)))throw new IOException("Не удалось подтвердить SHA-256 копии gbe_fork.");
            var settings=Path.Combine(stage,"steam_settings");
            Disk.Write(Path.Combine(stage,"steam_appid.txt"),"1245620\n");
            Disk.Write(Path.Combine(settings,"steam_appid.txt"),"1245620\n");
            Disk.Write(Path.Combine(settings,"steam_interfaces.txt"),SteamInterfaces);
            Disk.Write(Path.Combine(settings,"configs.user.ini"),"[user::general]\naccount_name=LAN Player "+(account%100000).ToString("D5",CultureInfo.InvariantCulture)+"\naccount_steamid="+account.ToString(CultureInfo.InvariantCulture)+"\n[user::saves]\nlocal_save_path=./gbe-saves\n");
            Disk.Write(Path.Combine(settings,"configs.main.ini"),"[main::connectivity]\ndisable_networking=0\nlisten_port="+GamePort.ToString(CultureInfo.InvariantCulture)+"\n");
            Disk.Write(Path.Combine(settings,"configs.app.ini"),"[app::dlcs]\nunlock_all=0\n"+string.Concat(dlcs.Distinct().Order().Select(id=>id.ToString(CultureInfo.InvariantCulture)+"=Installed Steam DLC\n")));
            if(peer is not null)Disk.Write(Path.Combine(settings,"custom_broadcasts.txt"),peer+":"+GamePort.ToString(CultureInfo.InvariantCulture)+"\n");
            return result;
        }catch {result.Dispose();throw;}
    }

    internal static (LanStageSession Session,CleanCoopRuntime Runtime) PrepareStandardCoop(Plan plan,CancellationToken ct,
        long maxCopyBytes=4L*1024*1024*1024,string? workspace=null) {
        if(!CleanCoopRuntime.Applies(plan)||plan.Config.Mode!=LaunchMode.Standard||plan.Config.ExperimentalLan)
            throw new IOException("Обычный Steam Co-op требует профиль без Reforged и без офлайн LAN.");
        var starter=Path.Combine(plan.Game,"ersc_launcher.exe");
        CleanCoopRuntime.VerifyStarter(starter,ct);
        var result=Mirror(plan.Game,experimentalLan:false,ct,maxCopyBytes,workspace);
        try {
            var privateStarter=Path.Combine(result.GameDirectory,"ersc_launcher.exe");
            File.Copy(starter,privateStarter,overwrite:false);
            CleanCoopRuntime.VerifyStarter(privateStarter,ct);
            var runtime=CleanCoopRuntime.Prepare(plan,Path.Combine(result.GameDirectory,"SeamlessCoop"),ct);
            string originalSteam=Path.Combine(plan.Game,"steam_api64.dll");
            var originalSha=ConflictValidator.Hash(originalSteam,ct);
            if(ConflictValidator.Match(LanEngine.Sha256,originalSha))
                throw new IOException("В папке игры уже лежит Steam-эмулятор. Обычный Co-op его не использует. Восстановите оригинальный steam_api64.dll проверкой файлов Steam.");
            if(!ConflictValidator.Match(originalSha,ConflictValidator.Hash(Path.Combine(result.GameDirectory,"steam_api64.dll"),ct)))
                throw new IOException("Изменился исходный Steam API при подготовке Co-op. Повторите запуск.");
            string namesake=Path.Combine(plan.Game,"regulation.bin");
            if(!ConflictValidator.Match(ConflictValidator.Hash(namesake,ct),
                ConflictValidator.Hash(Path.Combine(result.GameDirectory,"regulation.bin"),ct)))
                throw new IOException("Изменился regulation.bin при подготовке чистого Co-op. Повторите запуск.");
            return (result,runtime);
        }catch {result.Dispose();throw;}
    }

    private static LanStageSession Mirror(string gameDir,bool experimentalLan,CancellationToken ct,long maxCopyBytes,string? workspace=null) {
        gameDir=Path.TrimEndingDirectorySeparator(Disk.Full(gameDir));Disk.Check(gameDir);
        workspace??=Workspace.Root;
        var folder=Path.GetDirectoryName(gameDir)??throw new IOException("Некорректная папка игры.");
        foreach(string name in new[]{"eldenring.exe","steam_api64.dll","regulation.bin"})
            if(!Disk.FileOk(Path.Combine(gameDir,name)))throw new IOException("Файл установки не найден: "+name);
        var safeParent=SignatureIndex.Eq(Path.GetPathRoot(workspace),Path.GetPathRoot(gameDir))?
            Path.Combine(workspace,experimentalLan?"_lan_sessions":"_coop_sessions"):folder;
        Disk.Check(safeParent);
        var stage=Path.Combine(safeParent,(experimentalLan?".elden-lan-":".elden-co2-")+Guid.NewGuid().ToString("N"));
        var result=new LanStageSession(stage,Path.Combine(stage,"eldenring.exe"),StandardCoop:!experimentalLan);
        var files=new List<(string Source,string Relative,bool Shared)>();long total=0;
        var dirs=new Queue<string>();dirs.Enqueue(gameDir);
        while(dirs.TryDequeue(out var current)) {
            ct.ThrowIfCancellationRequested();Disk.Check(current);
            foreach(var entry in Directory.EnumerateFileSystemEntries(current)) {
                Disk.Check(entry);
                var rel=Path.GetRelativePath(gameDir,entry);
                if(new[]{"dinput8.dll","dxgi.dll","version.dll","winmm.dll","dsound.dll","winhttp.dll"}
                    .Contains(rel,StringComparer.OrdinalIgnoreCase))
                    throw new IOException("Изолированный LAN остановлен: в Game найден сторонний системный DLL-загрузчик "+rel+".");
                if(rel.Equals("steam_appid.txt",StringComparison.OrdinalIgnoreCase)||
                    rel.Equals("steam_settings",StringComparison.OrdinalIgnoreCase)||
                    rel.Equals("SeamlessCoop",StringComparison.OrdinalIgnoreCase)||
                    rel.Equals("ersc_launcher.exe",StringComparison.OrdinalIgnoreCase)||
                    rel.Equals("ersc.dll",StringComparison.OrdinalIgnoreCase)||
                    rel.Equals("ersc_settings.ini",StringComparison.OrdinalIgnoreCase)||
                    experimentalLan&&rel.Equals("steam_api64.dll",StringComparison.OrdinalIgnoreCase))continue;
                if(Directory.Exists(entry))dirs.Enqueue(entry);else {
                    bool shared=OperatingSystem.IsWindows()&&IsStaticArchive(rel);
                    if(!shared)total=checked(total+new FileInfo(entry).Length);
                    if(total>maxCopyBytes)throw new IOException("Изолированный LAN: превышен лимит копирования частных файлов (без общих архивов Data0–3/DLC). Ничего не скопировано.");
                    files.Add((entry,rel,shared));
                }
            }
        }
        if(new DriveInfo(Path.GetPathRoot(stage)!).AvailableFreeSpace<total+64*1024*1024)throw new IOException("Недостаточно места для изолированной копии игры.");
        try {
            Disk.Check(stage);Directory.CreateDirectory(stage);
            foreach(var item in files) {
                ct.ThrowIfCancellationRequested();
                var dest=Path.Combine(stage,item.Relative);
                if(!item.Shared){Disk.Copy(item.Source,dest,ct);continue;}
                Disk.Check(item.Source);Disk.Check(dest);
                // Only known top-level game data archives. Never share DLL/EXE/config/save files.
                // Windows hard links share bytes: this does not impose a new write ACL on the source.
                if(!CreateHardLinkW(dest,item.Source,IntPtr.Zero))
                    throw new IOException("Не удалось подключить архив игры "+item.Relative+"; код Windows "+Marshal.GetLastWin32Error()+".");
            }
            return result;
        }catch {result.Dispose();throw;}
    }

}
