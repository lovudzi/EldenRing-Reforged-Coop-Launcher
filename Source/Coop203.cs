using System.Text.Json;
namespace EldenRingLauncher;

internal static class Coop203 {
    internal const string DllSha="2ebde62be864ba3d759728aac44c459f0f813e8b6d7a342304ce68f6513f280c";
    internal const string Slot="errcoop";
    internal static readonly IReadOnlyDictionary<string,string> Baseline=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
        ["GAMEPLAY/allow_invaders"]="0",["GAMEPLAY/death_debuffs"]="1",
        ["SCALING/enemy_health_scaling"]="35",["SCALING/enemy_damage_scaling"]="0",
        ["SCALING/enemy_posture_scaling"]="15",["SCALING/boss_health_scaling"]="100",
        ["SCALING/boss_damage_scaling"]="0",["SCALING/boss_posture_scaling"]="20"
    };
    internal static string? ResolveForErr(LauncherConfig config,CancellationToken ct) {
        if(config.ErrCoopSource==ErrCoopSource.InsideReforged)
            return ErrCoopSettings.Internal(config).FirstOrDefault();
        if(config.ErrCoopSource==ErrCoopSource.External)
            return ErrCoopSettings.External(config);
        string? defaultFolder=ModScanner.EffectiveCoop(config);
        if(config.CoopManual)return defaultFolder;
        var candidates=new[]{ModScanner.SteamCoop(config.Game),Path.Combine(Workspace.Root,"mods","seamless-coop-2.0.3"),
            ModScanner.BundledCoop(config.Reforged,ModScanner.ErrData(config.Reforged)),config.Coop};
        foreach(var folder in candidates.OfType<string>().Distinct(SignatureIndex.Cmp)) {
            ct.ThrowIfCancellationRequested();
            try {
                if(ModScanner.CoopDll(folder) is not string dll)continue;
                VerifyDll(dll,ct);ValidateLocale(folder,ct);_=Overrides(new IniDocument(Path.Combine(folder,"ersc_settings.ini")));
                return folder;
            }catch(Exception e) when(ContentScan.Recoverable(e)){}
        }
        return defaultFolder;
    }
    internal static bool IsSameBinary(string path,CancellationToken ct) {
        Disk.Check(path);
        return new FileInfo(path).Length==13979152&&ConflictValidator.Match(DllSha,ConflictValidator.Hash(path,ct));
    }
    internal static void VerifyDll(string path,CancellationToken ct) {
        Disk.Pe64(path,true);
        if(!ConflictValidator.Match(DllSha,ConflictValidator.Hash(path,ct)))
            throw new IOException("Хеш ersc.dll не совпадает с проверенным комплектом 2.0.3. Укажи распакованную папку Seamless Co-op 2.0.3: "+Path.GetDirectoryName(path));
    }
    internal static void ValidateLocale(string folder,CancellationToken ct) {
        var path=Path.Combine(folder,"locale","english.json");
        if(!Disk.FileOk(path))throw new IOException("В Seamless Co-op 2.0.3 не найден "+path+".");
        try {
            ct.ThrowIfCancellationRequested();
            using var json=JsonDocument.Parse(Disk.ReadBytes(path,1024*1024));
            if(json.RootElement.ValueKind!=JsonValueKind.Object||!json.RootElement.EnumerateObject().Any())
                throw new IOException("Seamless Co-op: english.json не содержит таблицу локализации: "+path);
        }catch(JsonException e){throw new IOException("Seamless Co-op: повреждён english.json: "+path,e);}
    }
    internal const string LocaleKey="LANGUAGE/mod_language_override";
    // Resolve only files already present in the selected ERSC runtime. In
    // particular, never relabel English JSON as Russian or change SHIMON/Steam.
    internal static string SelectLocale(string localeDirectory,string? explicitLocale,string? gameLocale,CancellationToken ct) {
        bool Usable(string? name) {
            ct.ThrowIfCancellationRequested();
            if(name is null||name.Length is <1 or >64||
                !name.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))return false;
            var path=Path.Combine(localeDirectory,name+".json");
            if(!Disk.FileOk(path))return false;
            try {
                using var json=JsonDocument.Parse(Disk.ReadBytes(path,1024*1024));
                return json.RootElement.ValueKind==JsonValueKind.Object&&json.RootElement.EnumerateObject().Any();
            }catch(Exception e) when(ContentScan.Recoverable(e)||e is JsonException){return false;}
        }
        foreach(var candidate in new[]{explicitLocale,gameLocale,"english"}.Select(x=>x?.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal))
            if(Usable(candidate))return candidate!;
        throw new IOException("В Seamless Co-op не найден пригодный locale/english.json. Восстановите официальный комплект модификации.");
    }

    internal static string SelectLocale(Plan plan,IniDocument ini,string localeDirectory,CancellationToken ct)=>
        SelectLocale(localeDirectory,ini.Get(LocaleKey),
            plan.Shimon!=null||plan.VoiceData!=null?"russian":SteamGameLanguage.ReadConfigured(plan.Game),ct);

    internal static Dictionary<string,string> Overrides(IniDocument doc) {
        foreach(string key in Baseline.Keys)
            if(doc.Get(key)==null)throw new IOException("В ersc_settings.ini от Seamless Co-op 2.0.3 отсутствует "+key+". Восстанови конфигурацию из комплекта 2.0.3.");
        // Preserve the saved rules in the staged session INI, rather than silently
        // replacing user choices with defaults. ERR does not support ERSC invasions.
        var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var (key,_) in Baseline) {
            var value=doc.Get(key)!;
            if(key=="GAMEPLAY/allow_invaders")value="0";
            if(!ErrCoopSettings.Valid(key,value))throw new IOException("Недопустимый параметр Co-op: "+key);
            values[key]=value;
        }
        return values;
    }
    internal static string? KnownRuntimeIssue(string line) {
        bool Has(string value)=>line.Contains(value,StringComparison.OrdinalIgnoreCase);
        if(Has("no sessions found"))return "Steam не нашёл сессию. Проверьте пароль, версию игры и открыт ли мир хоста.";
        if(Has("ersc.dll")&&(Has("failed")||Has("error")||Has("unavailable")))return "ME3 сообщил об ошибке инициализации ersc.dll. Подробность в диагностике запуска.";
        if((Has("seamless")||Has("ersc"))&&(Has("disconnected")||Has("connection lost")||Has("timed out")))
            return "В журнале Seamless Co-op отмечен обрыв или тайм-аут сессии.";
        return null;
    }
}
