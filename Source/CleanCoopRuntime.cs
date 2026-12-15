using System.Text.Json;

namespace EldenRingLauncher;

/// <summary>Private .co2 runtime for a non-Reforged session; never edits a source DLL, INI or locale.</summary>
internal sealed record CleanCoopRuntime(string DirectoryPath,string IniDigest,string SidecarsDigest)
{
    internal const string StarterSha="e005b67d0d1d594e1e0571243c3f94acc4e1bb7bfc48af76bad1d1a85b43368b";
    internal const string CrashpadSha="d799b428ecc200a47b08b27f6b33ed5fe1f1e065136f380f6a6e78088c404649";
    internal const string EnglishSha="7d6b55e6a19e906596db48895fe37e3d69c4594d1685967bfd6ba37d189fd771";
    internal string Dll=>Path.Combine(DirectoryPath,"ersc.dll");
    internal string Ini=>Path.Combine(DirectoryPath,"ersc_settings.ini");
    private static readonly string Crashpad=Path.Combine("crashpad","crashpad_handler.exe");

    internal static bool Applies(Plan p)=>p.Coop is not null&&!p.Config.Enabled.HasFlag(Mods.Reforged);
    internal static void VerifyNoErr(Plan plan) {
        if(Applies(plan)&&(plan.ErrData!=null||plan.ErrDlls.Count!=0||plan.MergedRegulation!=null||plan.Patch!=null||
            plan.ShimonErrSha!=null))
            throw new IOException("Профиль без Reforged содержит остатки сборки ERR. Пересоберите профиль.");
    }

    private static void HashMatches(string file,string sha,CancellationToken ct) {
        if(!Disk.FileOk(file)||!ConflictValidator.Match(sha,ConflictValidator.Hash(file,ct)))
            throw new IOException("Seamless Co-op 2.0.3: отсутствует или изменён "+Path.GetFileName(file)+". Восстановите файл из официального комплекта.");
    }

    internal static void VerifyStarter(string file,CancellationToken ct) {
        Disk.Pe64(file);
        HashMatches(file,StarterSha,ct);
    }

    internal static void VerifySource(string source,CancellationToken ct) {
        var dll=ModScanner.CoopDll(source)??throw new IOException("Не найдена DLL Seamless Co-op 2.0.3.");
        Coop203.VerifyDll(dll,ct);
        HashMatches(Path.Combine(source,"locale","english.json"),EnglishSha,ct);
        Coop203.ValidateLocale(source,ct);
        var handler=Path.Combine(source,Crashpad);
        HashMatches(handler,CrashpadSha,ct);
        Disk.Pe64(handler);
    }

    private static string[] LocaleNames(string root,CancellationToken ct) {
        string dir=Path.Combine(root,"locale");Disk.Check(dir);
        var names=new List<string>();
        foreach(string path in Directory.EnumerateFiles(dir,"*.json",SearchOption.TopDirectoryOnly)) {
            ct.ThrowIfCancellationRequested();Disk.Check(path);
            var name=Path.GetFileName(path);
            if(name.Length>128||!name.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.'))
                throw new IOException("Недопустимое имя JSON локализации Co-op.");
            if(names.Count>=64)throw new IOException("Слишком много локализаций Seamless Co-op.");
            using var json=JsonDocument.Parse(Disk.ReadBytes(path,1024*1024));
            if(json.RootElement.ValueKind!=JsonValueKind.Object||!json.RootElement.EnumerateObject().Any())
                throw new IOException("Пустая таблица локализации Seamless Co-op: "+name);
            names.Add(name);
        }
        if(!names.Contains("english.json",StringComparer.OrdinalIgnoreCase)||
            names.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=names.Count)
            throw new IOException("Неоднозначный комплект локализации Seamless Co-op.");
        return names.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    private static string SnapshotSidecars(string root,CancellationToken ct) {
        var files=new[]{Crashpad}.Concat(LocaleNames(root,ct).Select(x=>Path.Combine("locale",x)));
        return string.Join(";",files.Select(x=>x+":"+ConflictValidator.Hash(Path.Combine(root,x),ct)));
    }
    internal static CleanCoopRuntime Prepare(Plan plan,string target,CancellationToken ct) {
        if(!Applies(plan))throw new IOException("Изолированный runtime .co2 предназначен только для Co-op без Reforged.");
        VerifyNoErr(plan);
        string source=plan.Coop!;
        VerifySource(source,ct);
        var input=new IniDocument(Path.Combine(source,"ersc_settings.ini"));
        var password=input.Get("PASSWORD/cooppassword");
        if(!IniDocument.PasswordOk(password))password=AutoBuilder.SteamPassword(plan.Config,source);
        if(!IniDocument.PasswordOk(password))throw new IOException("Укажите общий пароль в «Параметры Seamless Co-op».");
        Disk.Check(target);
        if(Directory.Exists(target))throw new IOException("Временная папка Co-op уже существует.");
        Directory.CreateDirectory(target);
        try {
            var dll=ModScanner.CoopDll(source)!;
            File.Copy(dll,Path.Combine(target,"ersc.dll"),overwrite:false);
            string settings=Path.Combine(target,"ersc_settings.ini");
            Disk.Copy(input.Pathname,settings,ct);
            var staged=new IniDocument(settings);
            if(!input.Values.OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase)
                .SequenceEqual(staged.Values.OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase)))
                throw new IOException("Настройки Co-op изменились при подготовке. Повторите запуск.");
            staged.Save(new Dictionary<string,string>{{"SAVE/save_file_extension","co2"},{"PASSWORD/cooppassword",password!}});
            // The original already remains untouched; do not retain a redundant plaintext password backup.
            File.Delete(settings+".bak");
            foreach(string name in LocaleNames(source,ct))
                Disk.Copy(Path.Combine(source,"locale",name),Path.Combine(target,"locale",name),ct);
            Directory.CreateDirectory(Path.Combine(target,"crashpad"));
            File.Copy(Path.Combine(source,Crashpad),Path.Combine(target,Crashpad),overwrite:false);
            var result=new CleanCoopRuntime(target,ConflictValidator.Hash(settings,ct),SnapshotSidecars(target,ct));
            result.Verify(ct);
            return result;
        }catch {
            Directory.Delete(target,true);
            throw;
        }
    }

    internal void Verify(CancellationToken ct) {
        VerifySource(DirectoryPath,ct);
        if(!ConflictValidator.Match(IniDigest,ConflictValidator.Hash(Ini,ct))||SidecarsDigest!=SnapshotSidecars(DirectoryPath,ct))
            throw new IOException("Временный runtime Seamless Co-op изменён после подготовки.");
        var doc=new IniDocument(Ini);
        if(doc.Get("SAVE/save_file_extension")!="co2"||!IniDocument.PasswordOk(doc.Get("PASSWORD/cooppassword")))
            throw new IOException("Временный Seamless Co-op должен использовать .co2 и непустой пароль.");
        var language=doc.Get("LANGUAGE/mod_language_override");
        if(!string.IsNullOrEmpty(language)&&(!language.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_')||
            !LocaleNames(DirectoryPath,ct).Any(n=>n.Equals(language+".json",StringComparison.OrdinalIgnoreCase))))
            throw new IOException("В INI выбрана локализация Seamless Co-op, которой нет в комплекте. Очистите mod_language_override или восстановите JSON.");
    }
}
