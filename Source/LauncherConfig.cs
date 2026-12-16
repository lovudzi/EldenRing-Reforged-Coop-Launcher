using System.Text;
using System.Text.Json;

namespace EldenRingLauncher;

[Flags]
public enum Mods { None = 0, Coop = 1, Reforged = 2, Voice = 4, Fps = 8, Quest = 16 }
public enum BuildFiles { Existing, Adapted, Original }
public enum ErrCoopSource { Automatic, InsideReforged, External }
public enum LaunchMode { Standard, ModEngine2, ModEngine3 }
public sealed record LauncherConfig
{
    [System.Text.Json.Serialization.JsonIgnore] internal bool ExperimentalLan { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal bool ExperimentalTrade { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal string? LanPeer { get; init; }
    public int Version { get; init; } = 1;
    public LaunchMode Mode { get; init; }
    public BuildFiles FilesMode { get; init; }
    public Mods Enabled { get; init; }
    public string? Root { get; init; }
    public string? Game { get; init; }
    public string? Steam { get; init; }
    public string? Engine { get; init; }
    public string? VanillaMessages { get; init; }
    public string? Me3Executable { get; init; }
    public bool Me3Manual { get; init; }
    public string? Me3Profile { get; init; }
    public string? Coop { get; init; }
    public string? ReforgedProfile { get; init; }
    public string? Reforged { get; init; }
    public string? Voice { get; init; }
    public VoiceEdition? SelectedVoiceEdition { get; init; }
    public string? VoiceOverPath { get; init; }
    public string? VoiceDubPath { get; init; }
    public bool AshTheme { get; init; }
    public string WebThemeMode { get; init; }=AppearancePolicy.Default;
    public bool StartupAnimation { get; init; }=true;
    public bool SkipIntroLogos { get; init; }=true;
    public int PanelOpacity { get; init; }=AppearancePolicy.DefaultPanelOpacity;
    public int WallpaperOpacity { get; init; }=AppearancePolicy.DefaultWallpaperOpacity;
    public bool WebHints { get; init; } = true;
    public bool WebCompact { get; init; }
    public bool ReduceMotion { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal ulong? CheckedLanAccount { get; init; }
    public bool LanDiscoveryEnabled { get; init; } = true;
    public bool LanHosting { get; init; }
    public string? LanDirectPeer { get; init; }
    public bool OverlayEnabled { get; init; }
    public bool OverlayRight { get; init; } = true;
    public int OverlayOpacity { get; init; } = 78;
    public bool OverlayUseInsert { get; init; }
    public bool OverlayQuests { get; init; } = true;
    public bool AutoLauncherUpdates { get; init; }
    public bool UiSounds { get; init; }=true;
    public int UiSoundVolume { get; init; }=InterfaceAudioPcm.DefaultVolume;
    public string UiSoundPack { get; init; }=InterfaceAudio.Relic;
    public bool SyncModSaves { get; init; }
    public PrincipalCharacter? MainHero { get; init; }
    public bool HighGamePriority { get; init; }
    public bool BackgroundGameEconomy { get; init; }
    public string? Fps { get; init; }
    public string? Quest { get; init; }
    public bool QuestPathSelected { get; init; }
    public int? FpsCap { get; init; } = 0;
    public string? EasyTierCore { get; init; }
    public bool CoopManual { get; init; }
    public ErrCoopSource ErrCoopSource { get; init; }
    public string? LastCoopSettingsIni { get; init; }
    public Dictionary<string,string>? ModFingerprints { get; init; }
    public bool SignatureScanCompleted { get; init; }
    public string Patches { get; init; } = Path.Combine(AppContext.BaseDirectory, "patches");
    public PatchMeta? Patch { get; init; }
    public ResolvedFiles? Files { get; init; }
}
public sealed record PrincipalCharacter(string Account,string Slot,int Index,string Name,byte Archetype,
    Dictionary<string,int>? Links=null,Dictionary<string,uint>? MinSeconds=null,PrincipalStatEdit? StatEdit=null);
public sealed record PrincipalStatEdit(string Slot,int Index,uint Seconds,string Before,string After);
public sealed record ResolvedFiles(string? EldenRingExe, string? ModEngine2Exe, string? OriginalToml,
    string? CoopDll, string? CoopIni, string[] ReforgedDlls, string? ReforgedRegulation, string? VoiceAssets,
    string? VoiceRegulation, string? PatchedRegulation, string? PatchMetaFile, string? FpsDll=null, string? QuestDll=null);

public static class ConfigStore
{
    public static readonly string Pathname = Path.Combine(AppContext.BaseDirectory, "launcher_config.json");
    public static readonly JsonSerializerOptions Json = new() {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };
    public static LauncherConfig Read() {
        if (!File.Exists(Pathname)) return new();
        var c = JsonSerializer.Deserialize<LauncherConfig>(Disk.ReadText(Pathname, 128 * 1024), Json);
        if (c is null || c.Version != 1 || (c.Enabled & ~(Mods.Coop | Mods.Reforged | Mods.Voice | Mods.Fps | Mods.Quest)) != 0 ||
            !Enum.IsDefined(c.Mode) || string.IsNullOrWhiteSpace(c.Patches)) throw new IOException("Некорректный launcher_config.json.");
        return c;
    }
    public static void Save(LauncherConfig c)=>SavePrepared(PrepareSave(c,CancellationToken.None));
    internal static void SavePrepared(string payload)=>Disk.Write(Pathname,payload);
    internal static string PrepareSave(LauncherConfig c,CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        string? Find(string? root, params string[] pieces) {
            var path=Disk.Child(root,pieces); return Disk.FileOk(path)?path:null;
        }
        var voice=ModScanner.VoiceData(c.Voice);
        string[] dlls;
        try {dlls=ModScanner.ErrDlls(c.Reforged,ct).ToArray();}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException) {dlls=[];}
        var files=new ResolvedFiles(Find(c.Game,"eldenring.exe"),Find(c.Engine,"modengine2_launcher.exe"),
            Find(c.Engine,"config_eldenring.toml"),ModScanner.CoopDll(c.Coop),Find(c.Coop,"ersc_settings.ini"),
            dlls,Find(ModScanner.ErrData(c.Reforged),"regulation.bin"),voice,Find(voice,"regulation.bin"),
            Find(c.Patches,"regulation.bin"),Find(c.Patches,ConflictValidator.MetaName),OptionalMods.Find(Component.Fps,c.Fps)?.Dll,(c.QuestPathSelected?QuestPathImport.Installed(QuestPathImport.Target):OptionalMods.Find(Component.Quest,c.Quest))?.Dll);
        ct.ThrowIfCancellationRequested();
        return JsonSerializer.Serialize(c with {Files=files}, Json) + Environment.NewLine;
    }
}

internal static class Disk
{
    public static readonly UTF8Encoding Utf8 = new(false, true);
    public static string Full(string path) {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            path.Any(char.IsControl) || OperatingSystem.IsWindows() &&
            (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/')))
            throw new IOException("Нужен абсолютный путь к локальному диску: " + path);
        var full = Path.GetFullPath(path);
        if (full[(Path.GetPathRoot(full)?.Length ?? 0)..].Contains(':')) throw new IOException("Недопустимый поток файла.");
        return full;
    }
    public static void Check(string path) {
        string? p = Full(path);
        while (p is not null) {
            try {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Ссылки и точки соединения не поддерживаются: " + p);
            } catch (FileNotFoundException) { } catch (DirectoryNotFoundException) { }
            p = Path.GetDirectoryName(p);
        }
    }
    public static bool FileOk(string? path) {
        if (path is null) return false;
        try { Check(path); return File.Exists(path) && new FileInfo(path).Length > 0; }
        catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
    }
    public static string? Child(string? root, params string[] pieces) =>
        string.IsNullOrWhiteSpace(root) ? null : pieces.Aggregate(root, Path.Combine);

    public static byte[] ReadBytes(string path, int max) {
        Check(path);
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (s.Length > max) throw new IOException("Файл слишком большой: " + path);
        byte[] bytes = new byte[s.Length];
        s.ReadExactly(bytes);
        if (s.ReadByte() >= 0) throw new IOException("Файл изменился при чтении: " + path);
        return bytes;
    }
    public static string ReadText(string path, int max) {
        var b = ReadBytes(path, max);
        return Utf8.GetString(b.AsSpan(b.AsSpan().StartsWith(new byte[]{239,187,191}) ? 3 : 0));
    }
    public static void Write(string path, string value, byte[]? expected = null, bool bom = false, bool createOnly = false) {
        Check(path); Check(path + ".bak");
        Directory.CreateDirectory(Path.GetDirectoryName(Full(path))!);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Check(tmp);
        try {
            var bytes = Utf8.GetBytes(value);
            using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                if (bom) output.Write(new byte[] {239,187,191});
                output.Write(bytes); output.Flush(true);
            }
            Check(path); Check(path + ".bak");
            if (expected is not null && !ReadBytes(path, 1024 * 1024).AsSpan().SequenceEqual(expected))
                throw new IOException("Файл изменён после открытия. Откройте настройки снова.");
            if (!createOnly && File.Exists(path)) File.Replace(tmp, path, path + ".bak"); else File.Move(tmp, path);
        } finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    public static void Copy(string from, string to, CancellationToken token) {
        Check(from); Check(to);
        Directory.CreateDirectory(Path.GetDirectoryName(Full(to))!);
        Check(to);
        using var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buf = new byte[131072]; int n;
        while ((n = input.Read(buf)) != 0) { token.ThrowIfCancellationRequested(); output.Write(buf, 0, n); }
    }

    public static void Pe64(string file,bool requireDll=false) {
        Check(file);
        using var b = new BinaryReader(File.OpenRead(file));
        if (b.BaseStream.Length < 70 || b.ReadUInt16() != 0x5a4d) throw new IOException("Некорректный PE: " + file);
        b.BaseStream.Position = 60;
        int offset = b.ReadInt32();
        if (offset < 64 || offset > b.BaseStream.Length - 6) throw new IOException("Некорректный PE: " + file);
        b.BaseStream.Position = offset;
        if (b.ReadUInt32() != 0x4550 || b.ReadUInt16() != 0x8664) throw new IOException("Нужен x64 PE-файл: " + file);
        if(requireDll) {
            if(offset>b.BaseStream.Length-24)throw new IOException("Некорректный заголовок DLL: "+file);
            b.BaseStream.Position=offset+22;
            if((b.ReadUInt16()&0x2000)==0)throw new IOException("Нужна DLL, не EXE: "+file);
        }
    }
}
