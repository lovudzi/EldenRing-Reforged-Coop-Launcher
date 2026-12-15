using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EldenRingLauncher;

public sealed record PatchMeta(int Schema, string GameSha256, string ReforgedSha256, string VoiceSha256, string PatchSha256);
internal sealed record Plan(LauncherConfig Config, string Game, string Steam, string? Engine, string? Coop,
    IReadOnlyList<string> ErrDlls, string? ErrData, string? VoiceData, string? MergedRegulation, PatchMeta? Patch, Addon? Fps=null, Addon? Quest=null, ShimonPackage? Shimon=null, VoiceEdition? ShimonEdition=null, string? ShimonErrSha=null, string? QuestData=null,string? DllNote=null);
internal static class ConflictValidator
{
    internal const string MetaName = "patch_meta.json";
    internal const string Conflict = "Конфликт regulation.bin: нет подходящего патча под текущие версии ERR и озвучки.";

    public static string Hash(string path,CancellationToken ct) {
        Disk.Check(path);
        using var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(s.Length==0) throw new IOException("Пустой файл: "+path);
        using var h=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer=new byte[131072]; int n;
        while((n=s.Read(buffer))!=0) {ct.ThrowIfCancellationRequested();h.AppendData(buffer.AsSpan(0,n));}
        return Convert.ToHexString(h.GetHashAndReset());
    }
    internal static SortedDictionary<string,string> Assets(string path,CancellationToken ct) {
        var records = new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var root=Path.TrimEndingDirectorySeparator(Disk.Full(path));
        var pending=new Stack<string>(); pending.Push(root);
        int dirs=0;
        while(pending.TryPop(out var folder)) {
            ct.ThrowIfCancellationRequested(); Disk.Check(folder);
            if(++dirs>25000)throw new IOException("Слишком много каталогов в моде.");
            foreach(var file in Directory.EnumerateFiles(folder)) {
                ct.ThrowIfCancellationRequested(); Disk.Check(file);
                if(records.Count>=100000)throw new IOException("Слишком много файлов в моде.");
                var key=Path.GetRelativePath(root,file).Replace('\\','/');
                if(!records.TryAdd(key,file))throw new IOException("Повторяющийся путь в моде: "+key);
            }
            foreach(var d in Directory.EnumerateDirectories(folder)) pending.Push(d);
        }
        return records;
    }
    internal static bool Audio(string key) =>
        key.StartsWith("sd/",StringComparison.OrdinalIgnoreCase)||key.StartsWith("sound/",StringComparison.OrdinalIgnoreCase)||
        key.StartsWith("movie/",StringComparison.OrdinalIgnoreCase)||key.StartsWith("movie_dlc/",StringComparison.OrdinalIgnoreCase);

    internal static string VoiceHash(string voice,CancellationToken ct) =>
        Hash(Path.Combine(voice,"regulation.bin"),ct);

    internal static bool NeedsRegulationPatch(string err,string voice,CancellationToken ct) {
        string voiceBin=Path.Combine(voice,"regulation.bin");
        Disk.Check(voiceBin);
        return File.Exists(voiceBin)&&!Match(Hash(Path.Combine(err,"regulation.bin"),ct),Hash(voiceBin,ct));
    }
    internal static bool Match(string? a,string? b) =>
        a?.Length==64&&b?.Length==64&&a.All(Uri.IsHexDigit)&&b.All(Uri.IsHexDigit)&&a.Equals(b,StringComparison.OrdinalIgnoreCase);

    internal static PatchMeta Actual(string game,string err,string voice,string patch,CancellationToken ct) =>
        new(1,Hash(Path.Combine(game,"regulation.bin"),ct),Hash(Path.Combine(err,"regulation.bin"),ct),VoiceHash(voice,ct),Hash(patch,ct));

    internal static bool Matches(PatchMeta? a,PatchMeta b) =>
        a?.Schema==1&&Match(a.GameSha256,b.GameSha256)&&Match(a.ReforgedSha256,b.ReforgedSha256)&&
        Match(a.VoiceSha256,b.VoiceSha256)&&Match(a.PatchSha256,b.PatchSha256);

    internal static PatchMeta Verify(string folder,string game,string err,string voice,CancellationToken ct) {
        string bin=Path.Combine(folder,"regulation.bin"), file=Path.Combine(folder,MetaName);
        if(!Disk.FileOk(bin)||!Disk.FileOk(file))throw new IOException(Conflict);
        try {
            var approved=JsonSerializer.Deserialize<PatchMeta>(Disk.ReadText(file,65536),ConfigStore.Json);
            var current=Actual(game,err,voice,bin,ct);
            if(!Matches(approved,current))throw new IOException("Хэш игры, модов или готового файла не совпал.");
            return current;
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) {
            throw new IOException(Conflict+" "+e.Message,e);
        }
    }

    public static PatchMeta Register(LauncherConfig c,CancellationToken ct) {
        var err=ModScanner.ErrData(c.Reforged)??throw new IOException("Не найдена папка Reforged.");
        var voice=ModScanner.VoiceData(c.Voice)??throw new IOException("Не найдена папка озвучки.");
        if(!NeedsRegulationPatch(err,voice,ct))throw new IOException("Патч не требуется: у модов нет разных regulation.bin.");
        if(!ModScanner.Game(c.Game))throw new IOException("Не найдена игра.");
        string patch=Path.Combine(Disk.Full(c.Patches),"regulation.bin");
        var meta=Actual(c.Game!,err,voice,patch,ct);
        if(Match(meta.GameSha256,meta.PatchSha256)||
            File.Exists(Path.Combine(voice,"regulation.bin"))&&!Match(meta.ReforgedSha256,meta.VoiceSha256)&&
            (Match(meta.PatchSha256,meta.ReforgedSha256)||Match(meta.PatchSha256,meta.VoiceSha256)))
            throw new IOException("Выбран исходный regulation.bin. Нужен действительно объединённый файл.");
        ct.ThrowIfCancellationRequested();
        Disk.Write(Path.Combine(c.Patches,MetaName),JsonSerializer.Serialize(meta,ConfigStore.Json)+Environment.NewLine);
        return meta;
    }

    internal static bool IsMessage(string key) =>
        (key.StartsWith("msg/rus/",StringComparison.OrdinalIgnoreCase)||key.StartsWith("msg/engus/",StringComparison.OrdinalIgnoreCase))&&
        key.EndsWith(".msgbnd.dcx",StringComparison.OrdinalIgnoreCase);

    internal static IEnumerable<(string Key,string Err,string Voice)> Collisions(string err,string voice,string? cleanRoot,CancellationToken ct) {
        var e=Assets(err,ct);
        foreach(var file in Assets(voice,ct)) {
            ct.ThrowIfCancellationRequested();
            if(file.Key.Equals("regulation.bin",StringComparison.OrdinalIgnoreCase)||!e.TryGetValue(file.Key,out var previous))continue;
            if(new FileInfo(previous).Length==new FileInfo(file.Value).Length&&Match(Hash(previous,ct),Hash(file.Value,ct)))continue;
            if(Audio(file.Key)) {
                if(cleanRoot is not null) {
                    var baseline=Path.Combine(cleanRoot,file.Key);
                    if(Disk.FileOk(baseline)&&Match(Hash(previous,ct),Hash(baseline,ct)))continue;
                }
                throw new IOException("Оба пакета поставляют разный звуковой ресурс "+file.Key+
                    ". Без подтверждённой чистой базы или готового профиля лаунчер не заменяет банк ERR.");
            }
            if(!IsMessage(file.Key))throw new IOException("Несовместимый ресурс: "+file.Key+". Лаунчер не перезаписывает такие файлы.");
            yield return (file.Key,previous,file.Value);
        }
    }

    internal static string InputIni(LauncherConfig c,string coopFolder) =>
        Path.Combine(coopFolder,"ersc_settings.ini");
    public static Plan VerifySelection(LauncherConfig c,CancellationToken ct) {
        c=FpsPolicy.Resolve(c);
        bool coop=c.Enabled.HasFlag(Mods.Coop), err=c.Enabled.HasFlag(Mods.Reforged), voice=c.Enabled.HasFlag(Mods.Voice);
        var availableFps=c.FilesMode==BuildFiles.Adapted&&c.Enabled.HasFlag(Mods.Fps)?VerifiedAddons.Find(Component.Fps,ct:ct):null;
        var compatibleFps=availableFps!=null&&VerifiedAddons.SupportsFpsGame(c.Game)?availableFps:null;
        string? dllNote=null;
        if(availableFps!=null&&compatibleFps==null) {
            dllNote="Комплектный FPS Unlocker не выбран: версия EXE не подтверждена автором (2.6.2.0 / 2.7.0.0).";
            if(OptionalMods.Find(Component.Fps,c.Fps)==null)c=c with {Enabled=c.Enabled&~Mods.Fps};
        }
        bool fps=c.Enabled.HasFlag(Mods.Fps),quest=c.Enabled.HasFlag(Mods.Quest);
        Addon? questMod=quest?(c.QuestPathSelected?QuestPathImport.Installed(QuestPathImport.Target,compatible:c.FilesMode!=BuildFiles.Original):
            OptionalMods.Find(Component.Quest,c.Quest)):null;
        string? questData=quest&&questMod==null&&!c.QuestPathSelected?QuestResources.Find(c.Quest,ct):null;
        if(quest&&questMod==null&&questData==null)c=c with {Enabled=c.Enabled&~Mods.Quest};
        if(questMod!=null||questData!=null&&c.Mode==LaunchMode.Standard)c=c with {Mode=LaunchMode.ModEngine3};
        bool stock=ReforgedRecipe.For(c)!=null;
        if(c.ExperimentalTrade&&(!stock||!coop))
            throw new IOException("Экспериментальный обмен требует полного штатного комплекта Reforged с Co-op.");
        if(c.ExperimentalLan&&(!coop||err&&!stock||c.Mode!=LaunchMode.ModEngine3))
            throw new IOException("Для офлайн LAN нужен ME3 и Seamless Co-op. Для включённого Reforged нужен полный штатный комплект.");
        if(stock)c=c with {Mode=LaunchMode.ModEngine3};
        if(fps&&c.Mode!=LaunchMode.ModEngine3)throw new IOException("Для Unlock FPS и журнала квестов выберите ModEngine3.");
        if(c.Enabled==Mods.None)c=c with {Mode=LaunchMode.Standard};
        if(c.Mode==LaunchMode.Standard&&(err||voice))
            throw new IOException("Выберите ModEngine3 для озвучки или профиль Reforged.");
        if(!ModScanner.Game(c.Game))throw new IOException("Не найден eldenring.exe. Выберите папку Game установленной игры в «Настройки → Расположение компонентов».");
        var steam=GameLauncher.SteamExe(c.Steam);
        if(!c.ExperimentalLan&&steam is null&&!GameLauncher.SteamRunning())throw new IOException("Не найден steam.exe. Проверьте установку Steam.");
        string? engine=null, coopFolder=null, data=null, voiceRoot=null, patch=null;
        PatchMeta? verified=null;
        List<string> dlls=new();
        if(c.Mode==LaunchMode.ModEngine2) {
            if(!ModScanner.Engine(c.Engine))throw new IOException("Не найдена полная сборка ModEngine2.");
            if(!Path.GetFileName(Path.TrimEndingDirectorySeparator(c.Game!)).Equals("Game",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Укажите фактическую папку Steam-игры с именем Game.");
            engine=Path.Combine(c.Engine!,"modengine2_launcher.exe");
            Disk.Pe64(engine);
            Disk.Pe64(Path.Combine(c.Engine!,"modengine2","bin","modengine2.dll"));
        }
        if(c.Mode==LaunchMode.ModEngine3&&!stock) {
            engine=c.Me3Executable;
            if(!Disk.FileOk(engine)||!string.Equals(Path.GetFileName(engine),"me3.exe",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Не найден me3.exe. Установите ME3 в «Настройки → Расположение компонентов».");
            Disk.Pe64(engine!);
        }
        if(coop) {
            coopFolder=stock?Coop203.ResolveForErr(c,ct):ModScanner.EffectiveCoop(c);
            if(c.Mode==LaunchMode.Standard&&c.CoopManual&&ModScanner.CoopDll(c.Coop)!=null&&
               !string.Equals(Path.TrimEndingDirectorySeparator(c.Coop!),Path.Combine(c.Game!,"SeamlessCoop"),StringComparison.OrdinalIgnoreCase))
                throw new IOException("Для Co-op вне Steam Game выберите ModEngine2 или ModEngine3.");
            string dll=ModScanner.CoopDll(coopFolder)??throw new IOException("Не найден полный Co-op: одна ersc.dll и ersc_settings.ini.");
            Disk.Pe64(dll);
            if(!err)CleanCoopRuntime.VerifySource(coopFolder!,ct);
            else if(c.ExperimentalLan) {
                Coop203.VerifyDll(dll,ct);
                Coop203.ValidateLocale(coopFolder!,ct);
            }
            if(c.Mode==LaunchMode.Standard) {
                if(dll.EndsWith(".off",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Обычный режим требует установленную активную ersc.dll. Для отдельной копии выберите ME2 или ME3.");
                CleanCoopRuntime.VerifyStarter(Path.Combine(c.Game!,"ersc_launcher.exe"),ct);

            }
            AutoBuilder.VerifyCoop(c,coopFolder!);
        }
        if(err) {
            data=ModScanner.ErrData(c.Reforged)??throw new IOException("Не найден regulation.bin Reforged.");
            dlls=ModScanner.ErrDlls(c.Reforged,ct);
            if(dlls.Count==0)throw new IOException("Не найдены ключевые DLL Reforged.");
            foreach(string dll in dlls)Disk.Pe64(dll);

        }
        ShimonPackage? shimon=null;
        VoiceEdition? shimonEdition=null;
        if(voice) {
            shimon=ShimonVoice.Find(c.Voice);
            if(shimon!=null) {
                if(c.Mode!=LaunchMode.ModEngine3)throw new IOException("Для штатного пакета SHIMON выберите режим Mod Engine 3.");
                shimonEdition=ShimonVoice.Edition(c,shimon);
                foreach(var (label,folder) in ShimonVoice.Layers(shimon,shimonEdition.Value))
                    if(!Assets(folder,ct).Any(x=>(Audio(x.Key)||IsMessage(x.Key))&&new FileInfo(x.Value).Length>0))
                        throw new IOException("Пакет SHIMON не содержит распознанных ресурсов: "+folder);
            }
            voiceRoot=ModScanner.VoiceData(c.Voice)??throw new IOException("Не найдены файлы русской озвучки.");
            if(shimon==null&&!Assets(voiceRoot,ct).Any(x=>(Audio(x.Key)||IsMessage(x.Key))&&new FileInfo(x.Value).Length>0))
                throw new IOException("Не найдены ни звуковые файлы, ни русские текстовые архивы.");
        }
        if(data!=null&&voiceRoot!=null&&string.Equals(Path.GetFullPath(data),Path.GetFullPath(voiceRoot),StringComparison.OrdinalIgnoreCase))
            throw new IOException("ERR и озвучка указывают на один слой. Для независимых тумблеров нужны отдельные папки; для цельной сборки используйте её готовый профиль ME3.");
        if(c.FilesMode==BuildFiles.Existing&&!stock&&shimon==null&&data!=null&&voiceRoot!=null&&NeedsRegulationPatch(data,voiceRoot,ct)) {
            try {
                verified=Verify(c.Patches,c.Game!,data,voiceRoot,ct);
                patch=Path.Combine(c.Patches,"regulation.bin");
            }catch(IOException) { /* Staging will run version-aware three-way merge. */ }
        }
        if(c.Mode!=LaunchMode.Standard||coop) {
            var proxy=Path.Combine(c.Game!,"dinput8.dll");
            if(File.Exists(proxy))throw new IOException("В папке Game найден dinput8.dll. Это может быть отдельный загрузчик: параллельный запуск с ним заблокирован. Проверьте происхождение файла; лаунчер его не меняет.");
        }
        Addon? fpsMod=fps&&!stock?(compatibleFps??
            OptionalMods.Find(Component.Fps,c.Fps)??throw new IOException("Не найдена x64 DLL Unlock FPS.")):null;
        if(fpsMod!=null&&c.FpsCap is int cap&&OptionalMods.FpsIni(fpsMod.Ini,cap) is null)
            throw new IOException("Эта версия FPS Unlocker не предоставляет распознанный ключ INI. Выберите «Как в INI».");
        string? shimonGuard=shimon is null||stock?null:ShimonVoice.ErrRegulationGuard(shimon,shimonEdition!.Value,data,ct);
        return new Plan(c,c.Game!,steam??"",engine,coopFolder,dlls,data,voiceRoot,patch,verified,fpsMod,questMod,shimon,shimonEdition,shimonGuard,questData,dllNote);
    }
}
