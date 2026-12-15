namespace EldenRingLauncher;

internal static class Workspace
{
    internal const string Marker = "launcher-installation.r238";
    internal const string MarkerValue = "EldenRingLauncher-workspace-v1";
    internal static string? InstalledRoot(string app) => Disk.FileOk(Path.Combine(app,Marker)) &&
        Disk.ReadText(Path.Combine(app,Marker),256).Trim()==MarkerValue ? Path.Combine(app,"workspace") : null;
    internal static string Root => InstalledRoot(AppContext.BaseDirectory) ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EldenRingLauncher","R238","workspace");
    internal static string Tools => Path.Combine(Root,"tools");
    internal static string Active => Path.Combine(Root,"active_build");
    internal static void Create(string root) {
        foreach(string name in new[]{"mods","tools","active_build"}) {
            var dir=Path.Combine(root,name);Disk.Check(dir);Directory.CreateDirectory(dir);
        }
    }
}

internal static class AutoBuilder
{
    internal static string? ReadLocation(Component id,string selected,CancellationToken ct) {
        var choices=ReadOptions(id,selected,ct);
        return choices.Count==1?choices[0]:null;
    }
    internal static IReadOnlyList<string> ReadOptions(Component id,string selected,CancellationToken ct) {
        if(id==Component.Quest&&OptionalMods.Find(id,selected)==null&&QuestResources.Find(selected,ct) is string resources)
            return [resources];
        var options=ModScanner.ResolveOptions(id,selected,ct);
        if(options.Count==0) {
            throw new IOException("В выбранной папке не найдены обязательные файлы мода.");
        }
        return options.Select(Disk.Full).ToArray();
    }
    internal static bool Inside(string path,string folder) => Disk.Full(path).StartsWith(
        Path.TrimEndingDirectorySeparator(Disk.Full(folder))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);

    internal static string? SteamPassword(LauncherConfig c,string coopFolder) {
        string current=Path.Combine(coopFolder,"ersc_settings.ini");
        string? source=Disk.Child(c.Game,"SeamlessCoop","ersc_settings.ini");
        if(!Disk.FileOk(source)||string.Equals(source,current,StringComparison.OrdinalIgnoreCase))return null;
        try {
            string? password=new IniDocument(source!).Get("PASSWORD/cooppassword");
            return IniDocument.PasswordOk(password)?password:null;
        }catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}catch(System.Text.DecoderFallbackException){return null;}
    }
    internal static string CoopSaveExtension(Mods mods)=>mods.HasFlag(Mods.Reforged)?"errcoop":"co2";
    internal static string CoopSaveExtension(LauncherConfig c)=>c.Enabled.HasFlag(Mods.Reforged)&&c.ErrCoopSource==ErrCoopSource.InsideReforged?"errlocal":CoopSaveExtension(c.Enabled);
    private static bool ManagedCoopExtension(string? value)=>
        "co2".Equals(value,StringComparison.OrdinalIgnoreCase)||"errcoop".Equals(value,StringComparison.OrdinalIgnoreCase)||"errco2".Equals(value,StringComparison.OrdinalIgnoreCase)||
        "err".Equals(value,StringComparison.OrdinalIgnoreCase)||"errlocal".Equals(value,StringComparison.OrdinalIgnoreCase);
    internal static void VerifyPreparedCoopSave(Plan plan) {
        if(plan.Coop is null)return;
        string expected=CoopSaveExtension(plan.Config);
        var actual=new IniDocument(ConflictValidator.InputIni(plan.Config,plan.Coop)).Get("SAVE/save_file_extension");
        if(!expected.Equals(actual,StringComparison.OrdinalIgnoreCase))throw new IOException(
            "Слот Co-op изменился после подготовки. Ожидался ER0000."+expected+". Повторите запуск.");
    }
    internal static void VerifyCoop(LauncherConfig c,string folder) {
        string path=Path.Combine(folder,"ersc_settings.ini");
        var doc=new IniDocument(path);
        var password=doc.Get("PASSWORD/cooppassword");
        if(!IniDocument.PasswordOk(password)&&
            (c.Mode==LaunchMode.Standard||password is null||SteamPassword(c,folder) is null))
            throw new IOException("Укажите общий пароль в «Параметры Seamless Co-op».");
        string? ext=doc.Get("SAVE/save_file_extension");
        if(!IniDocument.SaveExtensionOk(ext))throw new IOException("В INI Co-op нет безопасного расширения сейвов. Сохранения не изменены.");
        if(!ManagedCoopExtension(ext))throw new IOException("В Co-op задан пользовательский слот ."+ext+
            ". Он не изменён: нельзя подтвердить, что он не используется другой сборкой. Если готовы перейти на отдельный слот, укажите в "+path+
            " параметр save_file_extension = "+CoopSaveExtension(c)+". Старый файл сейва оставьте на месте.");
    }
    internal static string? CoopForEditor(LauncherConfig c) =>
        !c.Enabled.HasFlag(Mods.Coop)&&c.CoopManual&&ModScanner.CoopDll(c.Coop)!=null?c.Coop:c.Enabled.HasFlag(Mods.Reforged)?Coop203.ResolveForErr(c,CancellationToken.None):ModScanner.EffectiveCoop(c);
    internal static LauncherConfig SaveCoopSettings(LauncherConfig c,string folder,IniDocument opened,
        IReadOnlyDictionary<string,string> updates,Action<LauncherConfig> saveConfig) {
        string path=Path.Combine(Disk.Full(folder),"ersc_settings.ini");
        if(!SignatureIndex.Eq(CoopForEditor(c),folder)||!SignatureIndex.Eq(opened.Pathname,path)||
            ModScanner.CoopDll(folder) is null)
            throw new IOException("Путь к Seamless Co-op изменился. Откройте настройки заново.");
        if(updates.Keys.Any(key=>!IniDocument.CoopKeys.Contains(key,StringComparer.OrdinalIgnoreCase)))
            throw new IOException("В редактор передан неизвестный параметр Seamless Co-op.");
        var committed=c with {Coop=c.Coop??folder,LastCoopSettingsIni=path};
        // Save reference first. A JSON permissions error must not leave the INI partially updated.
        // Do not export the session password to launcher_config.json.
        saveConfig(committed);
        try {
            opened.Save(updates);
            var actual=new IniDocument(path);
            if(updates.Any(pair=>actual.Get(pair.Key)!=pair.Value))
                throw new IOException("Не удалось подтвердить записанные значения в "+path+".");
        }catch(UnauthorizedAccessException e) {
            throw new UnauthorizedAccessException("Нет прав на запись: "+path+
                ". Это каталог активной копии Co-op.",e);
        }catch(IOException e) when((e.HResult&0xffff)==5) {
            throw new UnauthorizedAccessException("Нет прав на запись: "+path,e);
        }
        return committed;
    }
    internal static void ApplySettings(Plan plan,CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        if(plan.Config.Mode==LaunchMode.Standard&&plan.Coop is null)return;
        if(plan.Shimon is ShimonPackage shimon){
            ShimonVoice.SaveMode(shimon,plan.ShimonEdition!.Value);
            ShimonVoice.SaveGame(shimon,plan.Game);
        }
        if(plan.Coop is string coop&&!CleanCoopRuntime.Applies(plan)) {
            VerifyCoop(plan.Config,coop);
            var ini=new IniDocument(Path.Combine(coop,"ersc_settings.ini"));
            var data=new Dictionary<string,string>();
            var ext=ini.Get("SAVE/save_file_extension");
            string expected=CoopSaveExtension(plan.Config);
            if(!expected.Equals(ext,StringComparison.OrdinalIgnoreCase))data["SAVE/save_file_extension"]=expected;
            if(!IniDocument.PasswordOk(ini.Get("PASSWORD/cooppassword"))&&SteamPassword(plan.Config,coop) is string password)
                data["PASSWORD/cooppassword"]=password;
            if(data.Count!=0)try{ini.Save(data);}
            catch(UnauthorizedAccessException e){
                throw new IOException("Нет прав на обновление "+ini.Pathname+
                    ". Откройте настройки Co-op с правами администратора или подключите копию мода из доступной папки.",e);
            }
            IniDocument.ValidateForLaunch(Path.Combine(coop,"ersc_settings.ini"));
            VerifyPreparedCoopSave(plan);
        }
        if(plan.Fps is Addon fps&&plan.Config.FpsCap is int cap)OptionalMods.SetFps(fps,cap);
    }
    internal static Task<string?> FindEngine(LauncherConfig c,bool download,CancellationToken ct) =>
        Task.FromResult<string?>(Me3Runtime.Default(AppContext.BaseDirectory,Me3Runtime.UserRoot,ct));
    internal static async Task<LauncherConfig> WithEngine(LauncherConfig c,CancellationToken ct) {
        if(c.Enabled==Mods.None)return c with {Mode=LaunchMode.Standard};
        if(ReforgedRecipe.For(c)!=null)return c with {Mode=LaunchMode.ModEngine3};
        var me=await FindEngine(c,true,ct);
        return c with {Mode=LaunchMode.ModEngine3,Me3Executable=me??throw new IOException("ME3 не установлен.")};
    }
}
