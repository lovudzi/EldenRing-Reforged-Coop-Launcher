using System.Diagnostics;

namespace EldenRingLauncher;

internal static class GameLauncher
{
    public static bool SteamRunning()=>Running("steam");
    public static bool GameRunning()=>Running("eldenring");
    internal static bool SeamlessBootstrapRunning()=>Running("ersc_launcher");
    internal static bool ReforgedBootstrapRunning()=>Running("ReforgedLauncher")||Running("me3-launcher");
    private static bool GameRunning(Process[] items) {
        try {
            foreach(var p in items) {
                try {if(!p.HasExited)return true;}
                catch(InvalidOperationException) {}
                catch(System.ComponentModel.Win32Exception e) when(e.NativeErrorCode is 87 or 1168) {}
                catch(System.ComponentModel.Win32Exception) {return true;}
            }
            return false;
        }finally{foreach(var p in items)p.Dispose();}
    }
    private static bool Running(string image) {
        Process[] items=Process.GetProcessesByName(image);
        if(image=="eldenring")return GameRunning(items);
        try{return items.Length!=0;}finally{foreach(var p in items)p.Dispose();}
    }

    internal static string? SteamExe(string? saved) =>
        ModScanner.Steam(saved)?saved:ModScanner.SteamCandidates().FirstOrDefault();

    public static async Task StartSteam(string? steam,CancellationToken ct,LaunchTrace? trace=null) {
        ct.ThrowIfCancellationRequested();
        if(SteamRunning()){trace?.Add("Процесс Steam уже запущен.");return;}
        string path=SteamExe(steam)??throw new IOException(
            @"Не найден steam.exe. Проверьте установку Steam и ключ HKCU\Software\Valve\Steam\SteamPath.");
        var info=new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path)!,UseShellExecute=true};
        trace?.Add("Запуск Steam: "+CommandLine(info)+" | Рабочая папка: "+info.WorkingDirectory);
        try {
            using var child=Process.Start(info)??throw new IOException("Windows не вернула процесс Steam.");
        }catch(System.ComponentModel.Win32Exception e) {
            throw new IOException($"Не удалось запустить steam.exe: {path} (код Windows {e.NativeErrorCode}). {e.Message}",e);
        }
        var deadline=Stopwatch.StartNew();
        TimeSpan? detected=null;
        while(deadline.Elapsed<TimeSpan.FromSeconds(75)) {
            ct.ThrowIfCancellationRequested();
            if(SteamRunning()) {
                detected??=deadline.Elapsed;
                if(deadline.Elapsed-detected.Value>=TimeSpan.FromSeconds(5)){
                    trace?.Add("Процесс Steam обнаружен. Вход в аккаунт Steam не проверялся.");return;
                }
            } else detected=null;
            await Task.Delay(350,ct);
        }
        throw new IOException("Процесс steam.exe не удержался запущенным за 75 секунд. Откройте Steam и войдите в аккаунт.");
    }

    // Follow the same quote/backslash rules as Windows ProcessStartInfo.ArgumentList.
    internal static string CommandLine(ProcessStartInfo info) {
        static string Arg(string value) {
            if(value.Length>0&&!value.Any(c=>char.IsWhiteSpace(c)||c=='"'))return value;
            var text=new System.Text.StringBuilder().Append('"');int slashes=0;
            foreach(char c in value) {
                if(c=='\\'){slashes++;continue;}
                text.Append('\\',c=='"'?slashes*2+1:slashes).Append(c);slashes=0;
            }
            return text.Append('\\',slashes*2).Append('"').ToString();
        }
        return string.Join(" ",new[]{Arg(info.FileName)}.Concat(info.ArgumentList.Select(Arg)));
    }

    internal static ProcessStartInfo StartInfo(PreparedRun run,string? lanGame=null,string? standardGame=null) {
        var p=run.Plan;
        if(run.Stock is {} stock) {
            // PromptPlus requires a real Windows console; do not capture its streams.
            var vendor=new ProcessStartInfo(stock.Exe){WorkingDirectory=stock.Root,UseShellExecute=true,
                WindowStyle=ProcessWindowStyle.Minimized};
            vendor.ArgumentList.Add("--offline");vendor.ArgumentList.Add("--silent");return vendor;
        }
        if(p.Config.Mode==LaunchMode.Standard) {
            if(p.Coop is null) {
                if(!ModScanner.Steam(p.Steam))throw new IOException("Для обычного запуска укажите установленный клиент Steam.");
                var steam=new ProcessStartInfo(p.Steam){WorkingDirectory=Path.GetDirectoryName(p.Steam)!,UseShellExecute=true};
                steam.ArgumentList.Add("-applaunch");steam.ArgumentList.Add("1245620");
                return steam;
            }
            var directory=standardGame??p.Game;
            var platform=Path.Combine(directory,"ersc_launcher.exe");
            Disk.Check(platform);
            return new ProcessStartInfo(platform){WorkingDirectory=directory,UseShellExecute=true};
        }
        if(run.Toml is null)throw new IOException("Профиль не подготовлен.");
        if(p.Engine is null)throw new IOException(p.Config.Mode==LaunchMode.ModEngine3?"Не найден me3.exe.":"Не найден modengine2_launcher.exe.");
        if(p.Config.Mode==LaunchMode.ModEngine3) {
            var start=ProfileInfo(run.ReforgedMe3??p.Engine,run.Toml);
            start.ArgumentList.Add("--exe");
            start.ArgumentList.Add(Path.Combine(lanGame??p.Game,"eldenring.exe"));
            if(p.Shimon!=null) {
                start.WorkingDirectory=p.Game;
                start.ArgumentList.Add("--game");
                start.ArgumentList.Add("eldenring");
                start.ArgumentList.Insert(0,"--crash-reporting=false");
            }
            if(run.Recipe!=null)start.WorkingDirectory=run.Recipe.Directory;
            if(lanGame is not null) {
                start.WorkingDirectory=lanGame;
                start.ArgumentList.Add("--skip-steam-init=true");
                start.ArgumentList.Add("--online=false");
                if(p.Shimon is null){start.ArgumentList.Add("--game");start.ArgumentList.Add("eldenring");}
            }
            GameIntroLogos.AddArgument(start,p.Config.SkipIntroLogos,run.IntroLogosSupported);
            return start;
        }
        Disk.Check(p.Engine);Disk.Check(Path.Combine(p.Game,"eldenring.exe"));
        var result=new ProcessStartInfo(p.Engine){WorkingDirectory=Path.GetDirectoryName(p.Engine)!,UseShellExecute=false};
        foreach(string arg in new[]{"-t","er","-c",run.Toml,"-p",Path.Combine(p.Game,"eldenring.exe")})result.ArgumentList.Add(arg);
        return result;
    }

    public static async Task Launch(PreparedRun run,LaunchTrace trace,CancellationToken ct,Action? started=null,Action<string>? fallbackNotice=null,Func<CoopSessionProof,Task>? proved=null) {
        if(run.DirectStockMe3 is null)trace.Bind(StartInfo(run),run.Toml);
        VerifyRoute(run.Plan);
        if(run.Plan.Config.ExperimentalLan&&(run.Plan.Coop is null||run.Plan.Config.Mode!=LaunchMode.ModEngine3||
            (run.Stock is not null?run.DirectStockMe3 is null:
                run.Toml is null||run.Plan.Config.Enabled.HasFlag(Mods.Reforged))))
            throw new IOException("Офлайн LAN требует допустимый профиль ME3 и Seamless Co-op 2.0.3. Переход на Steam запрещён.");
        if(!run.Plan.Config.ExperimentalLan&&!SteamRunning()) {
            trace.Add(SteamGameLanguage.Ensure(run.Plan.Game).Summary);
            await StartSteam(run.Plan.Steam,ct,trace);
        }
        var current=await Task.Run(()=>ConflictValidator.VerifySelection(run.Plan.Config,ct),ct);
        if(current.Shimon!=run.Plan.Shimon||current.ShimonEdition!=run.Plan.ShimonEdition||current.ShimonErrSha!=run.Plan.ShimonErrSha||
            current.Patch!=run.Plan.Patch||current.Engine!=run.Plan.Engine||current.ErrData!=run.Plan.ErrData||
            current.VoiceData!=run.Plan.VoiceData||current.Coop!=run.Plan.Coop||current.Fps!=run.Plan.Fps||current.Quest!=run.Plan.Quest||current.QuestData!=run.Plan.QuestData||!current.ErrDlls.SequenceEqual(run.Plan.ErrDlls,StringComparer.OrdinalIgnoreCase))
            throw new IOException("Компоненты изменились после подготовки. Повторите запуск.");
        
        if(run.ReforgedMe3!=null&&!SignatureIndex.Eq(run.ReforgedMe3,Me3Runtime.RequireErrAttachBuild(run.Recipe!.Directory,ct)))
            throw new IOException("Комплектный ME3 Reforged изменился после проверки.");
        if(run.Recipe is {} recipe&&!ConflictValidator.Match(recipe.Sha,ConflictValidator.Hash(recipe.Source,ct)))
            throw new IOException("Штатный профиль Reforged изменился после подготовки. Соберите профиль заново.");
        if(run.Toml is not null&&!ConflictValidator.Match(run.TomlSha256,ConflictValidator.Hash(run.Toml,ct)))
            throw new IOException("Сгенерированный TOML изменён после подготовки.");
        if(run.GuardFile is {} source&&run.GuardHash is {} original&&!ConflictValidator.Match(original,ConflictValidator.Hash(source,ct)))
            throw new IOException("regulation.bin из штатного пакета Reforged изменился после подготовки.");
        string? overlayHash=run.GuardHash??current.Patch?.PatchSha256;
        if(overlayHash!=null&&!ConflictValidator.Match(overlayHash,
            ConflictValidator.Hash(Path.Combine(run.Folder,"active_profile","regulation.bin"),ct)))
            throw new IOException("Патч в профиле повреждён.");
        ct.ThrowIfCancellationRequested();
        if(GameRunning())throw new IOException("Закройте уже запущенную Elden Ring.");
        if(current.Config.Mode==LaunchMode.Standard&&current.Coop!=null) {
            string? dll=ModScanner.CoopDll(current.Coop);
            if(dll is null)throw new IOException("Файлы Co-op изменились во время ожидания Steam.");
            if(dll.EndsWith(".off",StringComparison.OrdinalIgnoreCase))
                throw new IOException("DLL Co-op отключена. Исходная папка не изменена.");
        }
        trace.TrackCoop=current.Coop!=null;
        if(current.Coop!=null) {
            var count=CoopSaveBackup.BackupBeforeLaunch(ct);
            trace.Add("Резервирование сейвов коопа: "+count+" новых снимков; оригиналы не перемещены.");
        }
        async Task Prove(string? regulation,string? dll=null,string? ini=null) {
            if(current.Coop is null)return;
            var proof=CoopSessionProof.Create(current,regulation,ct,dll,ini);
            trace.Add("Код совместимости: "+proof.Code+"; regulation.bin: "+proof.Regulation);
            if(proved!=null)await proved(proof);
        }
        CleanCoopRuntime.VerifyNoErr(current);
        if(run.Stock is null) {
            if(CleanCoopRuntime.Applies(current)) {
                if(current.Config.Mode!=LaunchMode.Standard&&run.CoopRuntime is null)
                    throw new IOException("Не подготовлены изолированные файлы Seamless Co-op (.co2).");
                if(run.CoopRuntime is {} runtime) {
                    runtime.Verify(ct);
                    trace.Add("Co-op без Reforged: одна проверенная ersc.dll 2.0.3, временный INI (.co2), locale и crashpad; исходные файлы не изменены.");
                    trace.Add("Язык текста Seamless Co-op (временный INI): "+new IniDocument(runtime.Ini).Get(Coop203.LocaleKey)+". Озвучка SHIMON не изменена.");
                    await Prove(run.EffectiveRegulation,runtime.Dll,runtime.Ini);
                }
            }else {
                AutoBuilder.VerifyPreparedCoopSave(current);
                await Prove(run.EffectiveRegulation);
            }
            if(current.Shimon is {} voice) {
                ShimonVoice.VerifyMe3(run,trace,ct);
                ShimonVoice.RecordMode(voice,current.ShimonEdition!.Value,trace);
            }
        }
        if(current.Config.Enabled==Mods.None)VerifyCleanGame(current.Game);
        if(current.Config.Mode==LaunchMode.ModEngine3&&run.Toml!=null)
            _=LaunchDiagnostics.InspectProfile(run.Toml,ct,trace);
        bool directInvoked=false,gameSeen=false;
        bool identifyOwned=current.Coop is null && (current.Config.BackgroundGameEconomy||current.Config.HighGamePriority);
        try {
            if(run.Stock is {} native && current.Config.FilesMode!=BuildFiles.Original&&ErrSettings.EnsureInitialized(native.Root))
                trace.Add("Создан штатный reforged.toml: первый запуск не откроет меню настроек.");
            bool directVoice=run.DirectStockMe3!=null;
            SplitLanRoute? OpenLanRoute() {
                if(!current.Config.ExperimentalLan)return null;
                if(!System.Net.IPAddress.TryParse(current.Config.LanPeer,out var destination)||
                    LanStage.NetworkFor(destination) is not {} network)
                    throw new IOException("LAN: не найден физический Wi-Fi/Ethernet интерфейс в подсети второго ПК.");
                return SplitLanRoute.Open(network.Address,network.Index,destination,trace.Add);
            }
            using var route=OpenLanRoute();
            var standard=CleanCoopRuntime.Applies(current)&&current.Config.Mode==LaunchMode.Standard?
                LanStage.PrepareStandardCoop(current,ct):default((LanStageSession Session,CleanCoopRuntime Runtime)?);
            using var standardSession=standard?.Session;
            if(standard is {} preparedStandard) {
                trace.Add("Обычный Co-op: изолированная Game, штатные ersc_launcher.exe и Steam API; проверенный runtime .co2.");
                await Prove(Path.Combine(preparedStandard.Session.GameDirectory,"regulation.bin"),preparedStandard.Runtime.Dll,preparedStandard.Runtime.Ini);
                preparedStandard.Runtime.Verify(ct);
                trace.Add("Язык текста Seamless Co-op (временный INI): "+new IniDocument(preparedStandard.Runtime.Ini).Get(Coop203.LocaleKey)+". Озвучка SHIMON не изменена.");
            }
            using var lan=current.Config.ExperimentalLan?LanStage.Prepare(current.Game,current.Config.LanPeer,ct,current.Config.CheckedLanAccount):null;
            using var lanFirewall=lan!=null&&System.Net.IPAddress.TryParse(current.Config.LanPeer,out var peer)&&LanStage.LocalFor(peer) is {} local
                ?ScopedLanFirewall.Open(lan.GameExe,local,peer,(17,LanStage.GamePort),(6,LanStage.GamePort)):null;
            if(lanFirewall?.Warning is string firewallWarning)trace.Add(firewallWarning);
            if(lan!=null&&Running("winws"))
                trace.Add("Запущен winws.exe (Zapret). Лаунчер его не останавливал; проверка маршрута Windows не отменяет фильтрацию WinDivert.");
            using var session=run.Stock is {} stock?ErrOfflineSession.Prepare(stock,current,trace,ct,directVoice):null;
            if(lan!=null&&run.Stock!=null&&session?.DirectVoice==null)
                throw new IOException("Изолированный профиль LAN не подготовлен. Автоматический переход на Steam запрещён.");
            if(session?.DirectVoice is {} direct) {
                string verified=Me3Runtime.RequireErrAttachBuild(direct.Root,ct);
                if(!SignatureIndex.Eq(verified,run.DirectStockMe3))throw new IOException("Путь к комплектному ME3 Reforged изменился.");
                // Existing err_offline.me3 is evidence, not the profile we pass to the game.
                if(direct.Authored!=null)RefStockAudit.ExplainDirectRoute(direct.Root,trace);
                var info=direct.Command(verified,lan?.GameDirectory??current.Game);
                if(lan!=null) {
                    info.ArgumentList.Add("--skip-steam-init=true");
                    info.ArgumentList.Add("--online=false");
                    trace.Add("LAN: подготовлена изолированная копия Game; оригинальная steam_api64.dll не изменялась.");
                }
                bool logoFlag=GameIntroLogos.AddArgument(info,current.Config.SkipIntroLogos,
                    Me3Runtime.SupportsIntroLogos(verified,verifiedErrFork:true,ct));
                trace.Add(GameIntroLogos.Describe(current.Config.SkipIntroLogos,logoFlag,"ME3 Reforged"));
                trace.Bind(info,direct.Profile);
                var text=Disk.ReadText(direct.Profile,128*1024);
                trace.StockProfile(direct.Profile,text);
                await Me3SelfCheck.VerifyWithCli(verified,direct.Profile,trace,ct,pinnedVendor:true);
                if(Disk.ReadText(direct.Profile,128*1024)!=text)
                    throw new IOException("Прямой профиль ME3 изменился после проверки. Игра не запускалась.");
                if(current.Coop!=null) {
                    var folder=direct.CoopRuntime??Path.Combine(direct.Root,"dll","offline");
                    await Prove(direct.EffectiveRegulation,ModScanner.CoopDll(folder),Path.Combine(folder,"ersc_settings.ini"));
                }
                // Confirm no other starter won the race during the CLI preflight.
                if(GameRunning()||ReforgedBootstrapRunning())throw new IOException("Уже работает Elden Ring или другой загрузчик Reforged.");
                try {
                    route?.Verify();
                    directInvoked=true;
                    await Observe(info,trace,ct,started:()=>{gameSeen=true;started?.Invoke();direct.Capture(trace,final:false);},
                        expectedOwnedGame:identifyOwned?(lan?.GameExe??Path.Combine(current.Game,"eldenring.exe")):null);
                } finally {
                    direct.Capture(trace,final:true);
                    if(direct.Authored!=null)ShimonRuntimeProof.Save(trace);
                }
                return;
            }
            var stockWithVoice=run.Plan.Shimon!=null?run.Stock:null;
            if(stockWithVoice!=null)trace.VoiceEvidence("Для этой сборки Reforged не подтверждён совместимый прямой ME3. Используется штатный режим Offline.");
            try {
                if(run.IntroLogosSupported&&!Me3Runtime.SupportsIntroLogos(run.ReforgedMe3??current.Engine!,run.ReforgedMe3!=null,ct))
                    throw new IOException("ME3 изменился после проверки. Повторите запуск.");
                var launchInfo=StartInfo(run,lan?.GameDirectory,standardSession?.GameDirectory);
                string routeName=run.Stock!=null?"Штатный Reforged Launcher":
                    current.Config.Mode==LaunchMode.Standard?(current.Coop is null?"Steam":"Штатный Seamless Co-op"):
                    current.Config.Mode==LaunchMode.ModEngine2?"ModEngine 2":"Выбранный ME3";
                trace.Add(GameIntroLogos.Describe(current.Config.SkipIntroLogos,run.IntroLogosSupported,routeName));
                if(standardSession is not null)trace.Bind(launchInfo,run.Toml);
                if(lan!=null) {
                    trace.Add("LAN: изолированная Game для Seamless Co-op; запуск Steam не выполняется.");
                    trace.Bind(launchInfo,run.Toml);
                }
                if(run.CoopRuntime is {} launchRuntime)launchRuntime.Verify(ct);
                if(GameRunning())throw new IOException("Другой экземпляр Elden Ring появился во время подготовки Co-op.");
                route?.Verify();
                await Observe(launchInfo,trace,ct,started:()=>{
                    started?.Invoke();
                    if(stockWithVoice is {} stockAudio)RefStockAudit.Capture(stockAudio.Root,trace,final:false);
                },expectedOwnedGame:identifyOwned?(lan?.GameExe??standardSession?.GameExe??Path.Combine(current.Game,"eldenring.exe")):null);
            }finally{
                if(stockWithVoice is {} stockAudio)RefStockAudit.Capture(stockAudio.Root,trace,final:true);
            }
        }
        catch(IOException e) when(current.ErrData!=null) {
            var hint=LaunchDiagnostics.RecentReforgedAttachError(ContentScan.ErrAt(current.Config.Reforged)?.Root,trace.BeganUtc);
            var stockLog=run.Stock is {} offline?LaunchDiagnostics.RecentReforgedLauncherLog(offline.Root,trace.BeganUtc):null;
            var meLog=trace.StockLogs().SelectMany(log=>log.Value.Split('\n')).LastOrDefault(LaunchDiagnostics.IsErrorLine);
            var detail=new[]{hint,meLog,stockLog}.Where(x=>!string.IsNullOrWhiteSpace(x)).ToArray();
            if(current.Coop is null&&directInvoked&&!gameSeen&&!ct.IsCancellationRequested&&!GameRunning()&&!ReforgedBootstrapRunning()&&run.Stock is not null) {
                var cause=LaunchDiagnostics.PresentFailure("Прямой запуск ME3",
                    e.Message+Environment.NewLine+string.Join(Environment.NewLine,detail)).Summary;
                if(QuestPathImport.IsQuest(current.Quest?.Dll)) {
                    var previous=current with {Config=current.Config with {Enabled=current.Config.Enabled&~Mods.Quest,QuestPathSelected=false},Quest=null};
                    trace.FallbackReason=cause;
                    trace.Add("Повтор без QuestPath, остальные выбранные моды сохранены: "+cause);
                    fallbackNotice?.Invoke("Повтор без QuestPath: "+cause);
                    await Launch(run with {Plan=previous,DirectStockMe3=run.DirectStockMe3},trace,ct,started,fallbackNotice);
                    return;
                }
                throw new IOException("Резервный штатный запуск отключён: он может подключить незапланированный Co-op. "+cause,e);
            }
            if(detail.Length==0)throw;
            foreach(var row in detail)trace.Add(row!);
            throw new IOException(e.Message+Environment.NewLine+string.Join(Environment.NewLine,detail),e);
        }
    }

    internal static void VerifyCleanGame(string game) {
        var stockEntry=Path.Combine(game,"start_protected_game.exe");
        if(!Disk.FileOk(stockEntry))throw new IOException(
            "Не найден штатный запуск EAC: "+stockEntry+". В Steam выполните проверку целостности файлов игры.");
        foreach(string name in new[]{"dinput8.dll","dxgi.dll","version.dll","winmm.dll","dsound.dll","winhttp.dll"}) {
            var path=Path.Combine(game,name);
            if(File.Exists(path))throw new IOException("Чистый запуск остановлен: в Game обнаружен возможный DLL-загрузчик "+path+
                ". Лаунчер его не удаляет. Проверьте происхождение файла и восстановите чистую установку через Steam.");
        }
    }

    internal static void VerifyRoute(Plan plan) {
        if(ReforgedRecipe.Stock(plan)!=null)return;
        if(plan.Config.Mode==LaunchMode.ModEngine2&&plan.VoiceData!=null)
            throw new IOException("Обычный ModEngine2 2.1 не поддерживает замену звука. Для озвучки выберите «Запустить готовый профиль ME3…».");
        if(plan.Config.Mode==LaunchMode.ModEngine2&&plan.ErrData!=null&&plan.Coop is null)
            throw new IOException("Для Reforged без Co-op нужен штатный профиль с отдельными сейвами. Запустите пакет через его профиль ME3.");
    }

    internal static Task Observe(ProcessStartInfo info,LaunchTrace trace,CancellationToken ct,TimeSpan? observationLimit=null,
        Func<bool>? gameProbe=null,Action? started=null,string? expectedOwnedGame=null) =>
        Task.Run(()=>ObserveCore(info,trace,ct,observationLimit,gameProbe??GameRunning,started,expectedOwnedGame),ct);

    private static async Task ObserveCore(ProcessStartInfo info,LaunchTrace trace,CancellationToken ct,
        TimeSpan? observationLimit,Func<bool> gameProbe,Action? started,string? expectedOwnedGame) {
        bool capture=!info.UseShellExecute;
        info.RedirectStandardOutput=capture;
        info.RedirectStandardError=capture;
        info.CreateNoWindow=capture;
        if(capture){info.StandardOutputEncoding=System.Text.Encoding.UTF8;info.StandardErrorEncoding=System.Text.Encoding.UTF8;}
        trace.Add("Команда запуска: "+CommandLine(info));
        trace.Add("Рабочий каталог: "+info.WorkingDirectory);
        using var child=new Process{StartInfo=info};
        var errors=new Queue<string>();
        var output=new Queue<string>();
        object sync=new();
        var errorDone=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var outputDone=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void Remember(Queue<string> queue,string raw,string stream) {
            var clean=CleanDiagnostic(raw);
            if(clean.Length==0)return;
            lock(sync){
                if(queue.Count>=16)queue.Dequeue();
                queue.Enqueue(clean);
            }
            trace.Add(stream+": "+clean);
        }
        string Detail() {
            if(!capture)return "";
            lock(sync) {
                bool useStderr=errors.Any(LaunchDiagnostics.IsErrorLine)||
                    errors.Count>0&&!output.Any(LaunchDiagnostics.IsErrorLine);
                var lines=useStderr?errors:output;
                if(lines.Count==0)return "";
                string? reason=lines.LastOrDefault(LaunchDiagnostics.IsErrorLine);
                var tail=lines.TakeLast(7).ToArray();
                var excerpt=string.Join(Environment.NewLine,tail);
                if(excerpt.Length>1600)excerpt=excerpt[^1600..];
                if(reason!=null&&!excerpt.Contains(reason,StringComparison.Ordinal))
                    excerpt=(reason.Length<=900?reason:reason[..900]+"…")+Environment.NewLine+excerpt;
                return Environment.NewLine+Environment.NewLine+(useStderr?"stderr":"stdout")+":"+Environment.NewLine+excerpt;
            }
        }

        child.OutputDataReceived+=(_,row)=>{if(row.Data is string data)Remember(output,data,"stdout");else outputDone.TrySetResult();};
        child.ErrorDataReceived+=(_,row)=>{if(row.Data is string data)Remember(errors,data,"stderr");else errorDone.TrySetResult();};
        try {
            if(!child.Start())throw new IOException("Windows не вернула процесс для "+info.FileName+".");
        }catch(System.ComponentModel.Win32Exception e){
            throw new IOException($"Не удалось запустить {Path.GetFileName(info.FileName)} (код Windows {e.NativeErrorCode}). {e.Message}",e);
        }
        trace.Add("PID загрузчика: "+child.Id);
        DateTime? childStartedUtc=null;
        int childSession=0;
        if(expectedOwnedGame is not null)try {
            childStartedUtc=child.StartTime.ToUniversalTime();childSession=child.SessionId;
        }catch(Exception e) when(OwnedGameProcess.Unavailable(e)){childStartedUtc=null;}
        bool ownedMe3=Path.GetFileName(info.FileName).Equals("me3.exe",StringComparison.OrdinalIgnoreCase);
        bool readOut=false,readErr=false,ended=false;
        try {
            if(capture){child.BeginOutputReadLine();readOut=true;child.BeginErrorReadLine();readErr=true;}
            var clock=Stopwatch.StartNew();
            TimeSpan limit=observationLimit??TimeSpan.FromSeconds(90);
            TimeSpan? seen=null,gone=null;
            int? loaderExit=null;
            bool stable=false;
            while(true) {
                ct.ThrowIfCancellationRequested();
                bool running=gameProbe();
                if(running) {
                    gone=null;
                    if(seen is null){
                        seen=clock.Elapsed;trace.Add("Обнаружен процесс eldenring.exe.");
                        if(expectedOwnedGame!=null&&childStartedUtc is DateTime rootStart)
                            trace.OwnedGame=OwnedGameProcess.Find(child,rootStart,childSession,expectedOwnedGame);
                        started?.Invoke();
                    }
                    if(clock.Elapsed-seen.Value>=TimeSpan.FromSeconds(8))stable=true;
                }
                if(loaderExit is null&&child.HasExited) {
                    loaderExit=child.ExitCode;
                    trace.Add("Код выхода загрузчика: "+loaderExit+" (0 не подтверждает запуск игры)");
                }
                if(!running&&seen!=null) {
                    gone??=clock.Elapsed;
                    if(clock.Elapsed-gone.Value>=TimeSpan.FromMilliseconds(750)) {
                        ended=true;
                        if(ownedMe3&&!child.HasExited) {
                            var grace=Stopwatch.StartNew();
                            while(!child.HasExited&&grace.Elapsed<TimeSpan.FromSeconds(2))
                                await Task.Delay(100,ct);
                            // Never kill Steam, the vendor launcher, or any of their descendants.
                            ct.ThrowIfCancellationRequested();
                            if(!child.HasExited&&!gameProbe()) {
                                try {
                                    child.Kill();
                                    if(child.WaitForExit(700))trace.Add("Остановлен только оставшийся процесс ME3 этой сессии.");
                                    else trace.Add("ME3 не подтвердил завершение за 700 мс.");
                                }
                                catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception) {
                                    trace.Add("Не удалось остановить ME3: "+e.Message);
                                }
                            }
                        }
                        if(capture)await Task.WhenAny(Task.WhenAll(errorDone.Task,outputDone.Task),Task.Delay(900,ct));
                        if(!stable) {
                            string detail=Detail();
                            string exit=loaderExit is int failureCode&&failureCode!=0?" Код выхода загрузчика: "+failureCode+".":"";
                            throw new IOException("eldenring.exe завершился сразу после запуска."+exit+detail+trace.NativeErrorHint(detail));
                        }
                        trace.Add("Elden Ring завершена. Сессия закрыта.");
                        return;
                    }
                } else if(!running&&seen is null&&loaderExit is int code&&code!=0) {
                    if(capture)await Task.WhenAny(Task.WhenAll(errorDone.Task,outputDone.Task),Task.Delay(900,ct));
                    ct.ThrowIfCancellationRequested();
                    string detail=Detail();
                    throw new IOException(Path.GetFileName(info.FileName)+" завершился с кодом "+code+"."+detail+trace.NativeErrorHint(detail));
                } else if(!running&&seen is null&&clock.Elapsed>=limit)
                    throw new IOException("Процесс eldenring.exe не появился за "+limit.TotalSeconds+" секунд. Проверьте окно Steam и «Диагностику запуска»."+Detail());
                await Task.Delay(250,ct);
            }
        }finally {
            if(ownedMe3&&!ended&&!ct.IsCancellationRequested&&!child.HasExited&&!gameProbe()) {
                try {child.Kill();}catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception) {
                    trace.Add("Не удалось остановить ME3: "+e.Message);
                }
            }
            if(readOut)try{child.CancelOutputRead();}catch(InvalidOperationException){}
            if(readErr)try{child.CancelErrorRead();}catch(InvalidOperationException){}
        }
    }

    private static string CleanDiagnostic(string line) {
        var noAnsi=System.Text.RegularExpressions.Regex.Replace(line.Length>4000?line[..4000]:line,
            "\u001b\\[[0-?]*[ -/]*[@-~]","",System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        return LaunchDiagnostics.Redact(new string(noAnsi.Where(c=>!char.IsControl(c)||c=='\t').ToArray()),[]).Trim();
    }

    internal static ProcessStartInfo ProfileInfo(string exe,string profile) {
        Disk.Pe64(exe);Disk.Check(profile);
        if(!Path.GetFileName(exe).Equals("me3.exe",StringComparison.OrdinalIgnoreCase)||
           !Path.GetExtension(profile).Equals(".me3",StringComparison.OrdinalIgnoreCase)||!Disk.FileOk(profile))
            throw new IOException("Нужны me3.exe и существующий файл профиля .me3.");
        var info=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)!};
        foreach(string s in new[]{"launch","--profile",profile})info.ArgumentList.Add(s);
        return info;
    }
}
