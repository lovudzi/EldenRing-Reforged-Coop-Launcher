namespace EldenRingLauncher;

/// <summary>Session-scoped wiring for the author's Windows launcher. Never changes the source mods or saves.</summary>
internal sealed class ErrOfflineSession : IDisposable
{
    internal const string AddonName="EldenRingLauncher-SHIMON";
    private readonly string root,scratch;
    private readonly LaunchTrace trace;
    private readonly FileStream ownership,rootLock;
    private int serial;
    private bool disposed;
    internal ErrVoiceDirectRun? DirectVoice {get;private set;}
    private ErrOfflineSession(string root,LaunchTrace trace,CancellationToken ct) {
        this.root=root;this.trace=trace;
        scratch=Path.Combine(root,".elden-launcher-r245-session");
        Disk.Check(scratch);
        rootLock=ErrSessionRecovery.LockRoot(root);
        try {
            ErrSessionRecovery.UnderLock(root,trace,ct,ErrSessionRecovery.Active);
            if(ErrSessionRecovery.Active())throw new IOException("Сначала закройте Elden Ring и Reforged.");
            Directory.CreateDirectory(scratch);
            ownership=new FileStream(Path.Combine(scratch,"session.lock"),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
        }catch{rootLock.Dispose();throw;}
    }
    private void Note(string line) {
        using var s=new FileStream(Path.Combine(scratch,ErrSessionRecovery.Journal),FileMode.Append,FileAccess.Write,FileShare.Read);
        s.Write(System.Text.Encoding.UTF8.GetBytes(line+Environment.NewLine));s.Flush(true);
    }
    private void Park(string path) {
        Disk.Check(path);
        if(!File.Exists(path)&&!Directory.Exists(path))return;
        var backup=Path.Combine(scratch,"original-"+(++serial));
        bool dir=Directory.Exists(path);
        Note(backup+" -> "+path);
        if(dir)Directory.Move(path,backup);else File.Move(path,backup);
    }
    private string StageFile(string path,CancellationToken ct) {
        var temp=Path.Combine(scratch,"stage-"+(++serial),Path.GetFileName(path));
        Disk.Copy(path,temp,ct);return temp;
    }
    private void Mount(string stage,string target,bool directory) {
        Disk.Check(target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Note(ErrSessionRecovery.MountRecord(stage,target));
        if(directory)Directory.Move(stage,target);else File.Move(stage,target);
    }
    internal static void Verify(ErrStockLaunch stock, Plan plan,CancellationToken ct) {
        Disk.Pe64(stock.Exe);
        var native=Path.Combine(stock.Root,"internals","modengine","dll");
        foreach(string name in new[]{"reforged.dll","Scripts-Data-Exposer-FS.dll","ertransmogrify.dll","ermaterialparamexposer.dll"}) {
            ct.ThrowIfCancellationRequested();
            string? found=Directory.Exists(native)?Directory.EnumerateFiles(native,name,new EnumerationOptions{
                RecurseSubdirectories=true,MaxRecursionDepth=3,AttributesToSkip=FileAttributes.ReparsePoint}).FirstOrDefault(ModScanner.Native):null;
            if(found is null)throw new IOException("Неполная установка Reforged: не найдена "+name+" в "+native+".");
        }
        var me=Path.Combine(stock.Root,"internals","modengine","bin","win64");
        foreach(string name in new[]{"me3.exe","me3-launcher.exe","me3_mod_host.dll"}) {
            if(!Disk.FileOk(Path.Combine(me,name)))throw new IOException("Не найден файл комплектного ME3 Reforged: "+name+".");
            Disk.Pe64(Path.Combine(me,name));
        }
        if(plan.Config.FilesMode==BuildFiles.Original&&plan.Coop is string original&&CoopLocale(original) is null)
            throw new IOException("Рядом с исходной DLL Seamless Co-op не найдены JSON-файлы locale: "+original+". Выберите полностью распакованный мод.");
    }
    private static string? CoopLocale(string folder) {
        string path=Path.Combine(folder,"locale");
        Disk.Check(path);
        return Directory.Exists(path)&&Directory.EnumerateFiles(path,"*.json").Any(Disk.FileOk)?path:null;
    }
    private static string? CoopCrashpad(string folder) {
        string path=Path.Combine(folder,"crashpad"), exe=Path.Combine(path,"crashpad_handler.exe");
        return Disk.FileOk(exe)?path:null;
    }
    private string StageCoopDirectory(string source,string name,CancellationToken ct) {
        var staged=Path.Combine(scratch,"stage-"+(++serial),name);
        Directory.CreateDirectory(staged);
        if(name=="crashpad") {
            ct.ThrowIfCancellationRequested();
            string handler=Path.Combine(source,"crashpad_handler.exe");
            Disk.Check(handler);
            File.Copy(handler,Path.Combine(staged,"crashpad_handler.exe"),overwrite:false);
        } else {
            foreach(var (rel,file) in ConflictValidator.Assets(source,ct))
                if(Path.GetExtension(rel).Equals(".json",StringComparison.OrdinalIgnoreCase))
                    Disk.Copy(file,Path.Combine(staged,rel),ct);
        }
        return staged;
    }
    internal static ErrOfflineSession Prepare(ErrStockLaunch stock,Plan plan,LaunchTrace trace,CancellationToken ct,bool directVoice=false) {
        Verify(stock,plan,ct);
        var session=new ErrOfflineSession(stock.Root,trace,ct);
        try { session.Wire(stock,plan,ct,directVoice);return session; }
        catch(Exception e) {
            try {session.Dispose();}catch(Exception cleanup) {trace.Add("Откат ERR: "+cleanup.Message);throw new IOException(e.Message,e);}
            throw;
        }
    }
    private void Wire(ErrStockLaunch stock,Plan plan,CancellationToken ct,bool directVoice) {
        if(plan.Config.FilesMode==BuildFiles.Original) {
            if(!directVoice)return;
            string? privateCoop=null;
            if(plan.Coop is string originalCoop) {
                var dll=ModScanner.CoopDll(originalCoop)??throw new IOException("Не найдена активная DLL Seamless Co-op.");
                Coop203.VerifyDll(dll,ct);Coop203.ValidateLocale(originalCoop,ct);
                privateCoop=Path.Combine(scratch,"original-coop-runtime");
                Directory.CreateDirectory(privateCoop);
                Disk.Copy(dll,Path.Combine(privateCoop,"ersc.dll"),ct);
                Coop203.VerifyDll(Path.Combine(privateCoop,"ersc.dll"),ct);
                var iniPath=Path.Combine(privateCoop,"ersc_settings.ini");
                Disk.Copy(Path.Combine(originalCoop,"ersc_settings.ini"),iniPath,ct);
                var ini=new IniDocument(iniPath);
                var values=new Dictionary<string,string>{{"SAVE/save_file_extension",AutoBuilder.CoopSaveExtension(plan.Config)},{"GAMEPLAY/allow_invaders","0"}};
                if(!IniDocument.PasswordOk(ini.Get("PASSWORD/cooppassword"))&&AutoBuilder.SteamPassword(plan.Config,originalCoop) is string pw)
                    values["PASSWORD/cooppassword"]=pw;
                string locale=Path.Combine(privateCoop,"locale");
                Directory.Move(StageCoopDirectory(Path.Combine(originalCoop,"locale"),"locale",ct),locale);
                values[Coop203.LocaleKey]=Coop203.SelectLocale(plan,ini,locale,ct);
                ini.SaveStagedCoop(values);
                File.Delete(iniPath+".bak");
                IniDocument.ValidateForLaunch(iniPath);
                trace.Add("Язык текста Seamless Co-op (временный INI): "+values[Coop203.LocaleKey]+". Озвучка SHIMON не изменена.");
                if(CoopCrashpad(originalCoop) is string crashpad)
                    Directory.Move(StageCoopDirectory(crashpad,"crashpad",ct),Path.Combine(privateCoop,"crashpad"));
                trace.Add("Оригинальная ersc.dll сохранена байт-в-байт; INI и locale подготовлены рядом только для сеанса.");
            }
            var v=plan.Shimon is {} sh?ShimonNativeProfile.Read(sh,plan.ShimonEdition!.Value,ct):null;
            DirectVoice=ErrVoiceDirect.Build(stock,plan,v,v is null?Path.Combine(scratch,"voice"):plan.Shimon!.Root,trace,ct,
                Path.Combine(scratch,"voice"),privateCoop);
            return;
        }
        string offline=Path.Combine(stock.Root,"dll","offline"); // vendor READMEs: root/dll/offline
        string internalOffline=Path.Combine(stock.Root,"internals","modengine","dll","offline");
        string addon=Path.Combine(stock.Root,"addons",AddonName);
        Disk.Check(offline);Disk.Check(internalOffline);Disk.Check(addon);
        string? ownedVoice=null, voiceBank=null, stagedIni=null, stagedCoop=null, stagedLocale=null, stagedCrashpad=null, stagedQuest=null;
        void LinkVoice(string dst,string src) {
            Disk.Check(dst);Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            if(File.Exists(dst))File.Delete(dst);
            if(!VoiceProjection.Link(dst,src))
                throw new IOException("Не удалось создать жёсткую ссылку для "+src+
                    ". Для озвучки без копирования распакуйте SHIMON и Reforged на один том NTFS.");
        }
        if(plan.VoiceData!=null&&!directVoice) {
            var layers=plan.Shimon is {} shimon?ShimonVoice.Layers(shimon,plan.ShimonEdition!.Value)
                :new (string Label,string Folder)[]{("voice",plan.VoiceData)};
            if(plan.Shimon is {} voice)voiceBank=ShimonVoice.OverlayBank(voice,plan.ShimonEdition!.Value);
            ownedVoice=Path.Combine(scratch,"voice");
            foreach(var (_,layer) in layers)
                foreach(string kind in new[]{"sd","msg"}) {
                    string input=Path.Combine(layer,kind);
                    if(!Directory.Exists(input))continue;
                    foreach(var (rel,src) in ConflictValidator.Assets(input,ct)) {
                        if(Path.GetFileName(src).Equals("regulation.bin",StringComparison.OrdinalIgnoreCase))continue;
                        var destination=ownedVoice;
                        var dst=Path.Combine(destination,kind,rel);
                        LinkVoice(dst,src); // Later voiceover layer wins.
                    }
                }
            // The Reforged ME3 build searches sd before sd/enus, regardless of package order.
            // Keep the shipped relative paths, and also expose SHIMON's localized voice files
            // under the first prefix. No data bytes are copied and no original links are changed.
            if(plan.Shimon?.Overlay is string overlay) {
                var enus=Path.Combine(overlay,"sd","enus");int aliases=0;
                if(Directory.Exists(enus))
                    foreach(var (rel,src) in ConflictValidator.Assets(enus,ct)) {
                        if(Path.GetExtension(src).ToLowerInvariant() is not (".bnk" or ".wem")||
                            new FileInfo(src).Length==0)continue;
                        // Do not turn another locale folder into a reserved prefix.
                        if(rel.Split(Path.DirectorySeparatorChar)[0].ToLowerInvariant() is "enus" or "ja")continue;
                        LinkVoice(Path.Combine(ownedVoice,"sd",rel),src);
                        aliases++;
                    }
                trace.VoiceEvidence("SHIMON: "+aliases+" ссылок Wwise из mod_voiceover/sd/enus также доступны под sd.");
            }
            if(!Directory.Exists(ownedVoice))throw new IOException("У выбранной озвучки нет папок sd/msg для Reforged.");
            if(!directVoice&&(Directory.Exists(addon)||File.Exists(addon)))
                throw new IOException("Место для временной озвучки уже занято: "+addon+". Существующий слой не изменён.");
        }
        if(plan.Coop is string source) {
            var dll=ModScanner.CoopDll(source)??throw new IOException("Не найдена DLL Seamless Co-op.");
            if(directVoice)Coop203.VerifyDll(dll,ct);
            string sourceHash=ConflictValidator.Hash(dll,ct);
            string? locale=CoopLocale(source);
            string? crashpad=CoopCrashpad(source);
            // Do not mix sidecars with a different version of the DLL.
            foreach(var candidate in new[]{offline,internalOffline}) {
                if(locale!=null&&crashpad!=null)break;
                if(SignatureIndex.Eq(candidate,source)||ModScanner.CoopDll(candidate) is not string bundled
                    ||!ConflictValidator.Match(sourceHash,ConflictValidator.Hash(bundled,ct)))continue;
                locale??=CoopLocale(candidate);
                crashpad??=CoopCrashpad(candidate);
            }
            if(locale is null)throw new IOException("Нет папки locale с JSON-файлами от выбранной версии Seamless Co-op: "+
                source+". Выберите полностью распакованный мод. Исходные файлы не изменены.");
            ct.ThrowIfCancellationRequested();
            if(directVoice)Coop203.ValidateLocale(Path.GetDirectoryName(locale)!,ct);
            stagedCoop=Path.Combine(scratch,"stage-"+(++serial),Path.GetFileName(dll));
            Directory.CreateDirectory(Path.GetDirectoryName(stagedCoop)!);
            Disk.Check(dll);
            File.Copy(dll,stagedCoop,overwrite:false);
            if(!ConflictValidator.Match(sourceHash,ConflictValidator.Hash(stagedCoop,ct)))
                throw new IOException("DLL Seamless Co-op изменилась во время подготовки. Повторите запуск.");
            stagedIni=StageFile(Path.Combine(source,"ersc_settings.ini"),ct);
            var ini=new IniDocument(stagedIni);
            var values=directVoice?Coop203.Overrides(ini):new Dictionary<string,string>();
            values["SAVE/save_file_extension"]=directVoice?AutoBuilder.CoopSaveExtension(plan.Config):"err";
            if(!IniDocument.PasswordOk(ini.Get("PASSWORD/cooppassword"))&&AutoBuilder.SteamPassword(plan.Config,source) is string pw)
                values["PASSWORD/cooppassword"]=pw;
            stagedLocale=StageCoopDirectory(locale,"locale",ct);
            values[Coop203.LocaleKey]=Coop203.SelectLocale(plan,ini,stagedLocale,ct);
            ini.SaveStagedCoop(values);
            File.Delete(stagedIni+".bak");
            IniDocument.ValidateForLaunch(stagedIni);
            trace.Add("Язык текста Seamless Co-op (временный INI): "+values[Coop203.LocaleKey]+". Озвучка SHIMON не изменена.");
            if(crashpad!=null)stagedCrashpad=StageCoopDirectory(crashpad,"crashpad",ct);
            else trace.Add("В выбранной версии Co-op отсутствует crashpad_handler.exe; отчёты о сбоях Co-op могут быть недоступны.");
            trace.Add("Seamless Co-op: "+dll+"; SHA-256 "+sourceHash+"; локализация: "+locale);
        }
        bool questPath=QuestPathImport.IsQuest(plan.Quest?.Dll);
        if(plan.Quest is {} quest&&!questPath&&plan.Config.FilesMode==BuildFiles.Existing)stagedQuest=StageFile(quest.Dll,ct);
        ct.ThrowIfCancellationRequested();
        // These DLLs would otherwise be picked up despite the UI state. Keep originals to restore
        // after the game exits; the mod's normal launcher still works independently.
        foreach(string directory in new[]{offline,internalOffline}) {
            if(!Directory.Exists(directory))continue;
            foreach(string file in Directory.GetFiles(directory,"*.dll"))
                if(Path.GetFileName(file).Equals("ersc.dll",StringComparison.OrdinalIgnoreCase)||
                    OptionalMods.IsUnlocker(file)||QuestPathImport.IsQuest(file)||
                    (questPath&&OptionalMods.IsCandidateName(Component.Quest,Path.GetFileName(file)))||
                    (stagedQuest!=null&&Path.GetFileName(file).Equals(Path.GetFileName(stagedQuest),StringComparison.OrdinalIgnoreCase)))
                    Park(file);
        }
        if(ownedVoice!=null&&!directVoice) {
            Mount(ownedVoice,addon,true);
            if(plan.Shimon is {} voice) {
                ShimonVoice.SaveMode(voice,plan.ShimonEdition!.Value);
                ShimonVoice.RecordAddon(voice,plan.ShimonEdition.Value,addon,voiceBank!,trace);
                // Force the vendor to compose a fresh profile instead of reusing a stale
                // read-only one. Preserve the user's file byte-for-byte, with its attributes.
                var vendorProfile=RefStockAudit.ProfilePath(stock.Root);
                if(Directory.Exists(vendorProfile))throw new IOException("Путь штатного профиля ERR занят каталогом: "+vendorProfile);
                Park(vendorProfile);
                var after=Path.Combine(scratch,"stage-"+(++serial),Path.GetFileName(vendorProfile));
                Note(ErrSessionRecovery.MountRecord(after,vendorProfile));
                trace.Add("Reforged заново составит err_offline.me3 с SHIMON; прежний профиль сохранён на время сеанса.");
            }
        }
        if(stagedCoop!=null&&stagedIni!=null) {
            var realIni=Path.Combine(offline,"ersc_settings.ini");
            Park(realIni);
            Mount(stagedCoop,Path.Combine(offline,"ersc.dll"),false);
            Mount(stagedIni,realIni,false);
            var liveLocale=Path.Combine(offline,"locale");
            var liveCrashpad=Path.Combine(offline,"crashpad");
            Park(liveLocale);
            Park(liveCrashpad);
            if(stagedLocale!=null)Mount(stagedLocale,liveLocale,true);
            if(stagedCrashpad!=null)Mount(stagedCrashpad,liveCrashpad,true);
            trace.Add("ERR + Seamless Co-op: ER0000."+new IniDocument(realIni).Get("SAVE/save_file_extension")+"; прежние сейвы не перенесены.");
        }
        if(stagedQuest!=null)Mount(stagedQuest,Path.Combine(offline,Path.GetFileName(stagedQuest)),false);
        if(directVoice) {
            var authored=plan.Shimon is {} package?ShimonNativeProfile.Read(package,plan.ShimonEdition!.Value,ct):null;
            string staging=Path.Combine(scratch,"voice");
            authored?.Project(staging,trace,ct);
            DirectVoice=ErrVoiceDirect.Build(stock,plan,authored,staging,trace,ct);
        }
        if(ownedVoice!=null)trace.Add("Озвучка ERR: подключены sd и msg жёсткими ссылками, без regulation.bin.");
        if(plan.Config.Enabled.HasFlag(Mods.Fps))
            trace.Add("ERR оставлен на штатном лимите 60 FPS. Внешний анлокер не подключён: >60 влияет на механику.");
    }
    public void Dispose() {
        if(disposed)return;
        disposed=true;
        try {
            using(ownership) {
                if(ErrSessionRecovery.Active()) {
                    // The launcher can outlive the game, e.g. after a failed launch.
                    // Give its normal shutdown time, but never clean under a running game.
                    if(!GameLauncher.GameRunning()) {
                        var wait=System.Diagnostics.Stopwatch.StartNew();
                        while(ErrSessionRecovery.Active()&&!GameLauncher.GameRunning()&&wait.ElapsedMilliseconds<12000)
                            Thread.Sleep(150);
                    }
                    if(ErrSessionRecovery.Active()) {trace.Add("Откат ERR отложен до завершения игры и загрузчика.");return;}
                }
                ErrSessionRecovery.Replay(root,scratch,trace,ErrSessionRecovery.Active);
            }
            ErrSessionRecovery.RemoveScratch(scratch);
            trace.Add("Временный слой ERR отключён; исходные файлы восстановлены.");
        } finally {rootLock.Dispose();}
    }
}
