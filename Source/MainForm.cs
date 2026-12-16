using System.Globalization;

namespace EldenRingLauncher;

/// <summary>Native window shell and session controller. All launcher pages live in the approved WebView.</summary>
internal sealed partial class MainForm : FramelessForm
{
    private LauncherConfig config=new();
    private readonly CancellationTokenSource lifetime=new();
    private CancellationTokenSource? validating;
    private string statusText="Готовлю лаунчер…";
    private bool launchFailureVisible;
    private string? adaptedStamp,lastStamp,lastRun;
    private bool knownGameRunning,busy,startAllowed,closing;
    private LaunchTrace? lastTrace;
    private readonly System.Windows.Forms.Timer watcher=new(){Interval=2000};
    private readonly System.Windows.Forms.Timer gameInputPoll=new(){Interval=400};
    private readonly PlayClock clock=new(Path.Combine(Workspace.Root,"playtime.r241"));
    private string? launchedPlayMode;
    private string PlayMode()=>launchedPlayMode=="coop"&&lastTrace?.Steps?.WorldConfirmed==true
        ?"coop-friend":launchedPlayMode??"external";

    private string SelectPlayMode(PreparedRun run) =>
        run.Plan.Coop is not null||run.Plan.Config.Enabled.HasFlag(Mods.Coop)&&launchSelection?.Transport!=LaunchTransport.Solo
        ?"coop":run.Plan.Config.Enabled.HasFlag(Mods.Reforged)?"err-solo":
        run.Plan.Config.Enabled.HasFlag(Mods.Voice)?"voice":run.Plan.Config.Enabled==Mods.None?"vanilla":"modded";
    private bool steamLanguagePending;
    private volatile string? lanHostInvite;
    private string? lanGuestInvite;
    private DateTime lanRuleRequest,lanRulesReceived;
    private Task? lanRulesPending;
    private ScopedLanFirewall? lanSyncFirewall;
    private string lanRulesStatus="LAN: пароль ещё не синхронизирован";
    private readonly System.Windows.Forms.Timer lanPoll=new(){Interval=500};
    private AutoLanDiscovery? lanDiscovery;
    private LanCoopProof? lanGuard;
    private ScopedLanFirewall? lanFirewall;
    private volatile LauncherConfig lanProofConfig=new();
    private long lanStarted,lanLastRetry;
    private string? lanTarget;
    private int lanAddressChanged;
    private bool networkArmed,lanEventsSubscribed,gameQuiet,launcherEco;
    private void OnLanInterfacesChanged(object? sender,EventArgs e)=>Interlocked.Exchange(ref lanAddressChanged,1);
    private AutoLaunchDecision? launchSelection;
    private readonly EasyTierPanel net;
    private readonly InGameOverlay overlay=new();
    private readonly GameFocusPriority gamePriority;
    private string backgroundEconomyStatus="Жду одиночный запуск; сетевые сессии не меняются.";
    private static readonly TimeSpan LanSearchWindow=TimeSpan.FromSeconds(4.5);

    public MainForm(PendingRoom? pending=null,string? startupWarning=null) {
        gamePriority=new GameFocusPriority(status=> {
            backgroundEconomyStatus=status;
            lastTrace?.Add("Приоритет: "+status);
            PublishWeb();
        });
        InitLauncherBranding();
        UseFramelessChrome();
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(1055,740);
        MinimumSize=new Size(370,340);
        StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(13,15,18);
        net=new EasyTierPanel(lifetime.Token,CurrentRoomConfig){Visible=false};
        Controls.Add(net); _=net.Handle;
        net.Changed+=RefreshSummary;
        InitQuestShare();
        lanPoll.Tick+=(_,_)=>UpdateAutoLan();
        gameInputPoll.Tick+=(_,_)=>{
            if(closing||!Visible||Form.ActiveForm!=this)return;
            knownGameRunning=GameActiveForInput();
        };
        Activated+=(_,_)=>{if(!closing){RefreshWebEconomy(forceResume:true);ApplyEnabled();}};
        Deactivate+=(_,_)=>RefreshWebEconomy();
        Resize+=(_,_)=>RefreshWebEconomy();
        VisibleChanged+=(_,_)=>RefreshWebEconomy();
        bool sampling=false;
        watcher.Tick+=async(_,_)=>{
            if(sampling||closing)return;
            sampling=true;
            var snapshot=config;
            try {
                if(gameQuiet){clock.Sample(GameLauncher.GameRunning(),PlayMode());RefreshWebEconomy();return;}
                bool active=GameLauncher.GameRunning();
                clock.Sample(active,PlayMode());
                bool wasRunning=knownGameRunning;
                ApplyEnabled(active);
                RefreshWebEconomy();
                if(wasRunning&&!active&&webReady)_=LoadWebCharacters();
                if(busy||active||validating is not null)return;
                if(steamLanguagePending&&!GameLauncher.SteamRunning()) {
                    await ApplySteamLanguage(snapshot.Game,lifetime.Token);
                    if(closing||busy||!ReferenceEquals(config,snapshot))return;
                }
                string stamp=await Task.Run(()=>Stamp(snapshot),lifetime.Token);
                if(!closing&&!busy&&validating is null&&ReferenceEquals(config,snapshot)&&lastStamp!=stamp) {
                    Fill();ValidateNow(quiet:launchFailureVisible);
                }
            }catch(OperationCanceledException){}
            catch(Exception e){if(!closing&&!launchFailureVisible)SetStatus(e.Message,true);}
            finally{sampling=false;}
        };

        Shown+=async(_,_)=>{
            ThemeControls.ClampToWorkArea(this);
            try {
                config=ConfigStore.Read();
                if(config.FilesMode==BuildFiles.Existing)config=config with {FilesMode=BuildFiles.Adapted};
            }catch(Exception e) when(ContentScan.Recoverable(e)){startupWarning="Не удалось прочитать настройки: "+e.Message;}
            overlay.Options(config);
            networkArmed=true;RefreshSummary();
            ApplyEnabled();gameInputPoll.Start();
            _=StartApprovedWeb();
            _=WatchLauncherUpdates();
            if(startupWarning is not null)SetStatus(startupWarning,true);
            var savedErr=config.Reforged;
            await RestoreErrAtStartup();
            try{await Task.Run(()=>ConfigBuilder.RecoverOldRuns(lifetime.Token),lifetime.Token);}
            catch(OperationCanceledException){}
            catch(Exception e) when(ContentScan.Recoverable(e)){SetStatus("Не удалось очистить старые профили: "+e.Message,true);}
            if(closing)return;
            await Scan(startup:true);
            if(!closing&&!SignatureIndex.Eq(savedErr,config.Reforged))await RestoreErrAtStartup();
            if(!closing)watcher.Start();
            if(pending!=null&&!closing){webTransport="tier";await net.Resume(pending);}
            autoUpdatesStartupComplete=true;
        };
        FormClosing+=(_,e)=>{
            if(busy&&(config.Enabled.HasFlag(Mods.Reforged)||GameLauncher.GameRunning())&&e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;SetStatus("Дождитесь выхода из игры, чтобы завершить сеанс.",false);return;
            }
            closing=true;EndOverlayQuestShare(dispose:true);watcher.Stop();gameInputPoll.Stop();lanPoll.Stop();DropLanGuard();lanDiscovery?.Dispose();lanDiscovery=null;
            clock.Sample(GameLauncher.GameRunning(),PlayMode());clock.Save();
            lifetime.Cancel();validating?.Cancel();net.StopOnClose();
        };
        FormClosed+=(_,_)=>{
            if(lanEventsSubscribed)System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged-=OnLanInterfacesChanged;
            StopApprovedWeb();gameInputPoll.Dispose();lanPoll.Dispose();watcher.Dispose();overlay.Dispose();gamePriority.Dispose();
        };
    }

    private void ApplyEnabled(bool? running=null)=>knownGameRunning=running??GameActiveForInput();
    private void Fill(ScanReport? report=null) {
        RefreshSummary();PublishWeb(force:true);
        if(webReady&&activeCharacterSlot is {} loaded&&loaded!=(CoopSaveImport.ActiveSlot(config)??"sl2"))
            _=LoadWebCharacters();
    }
    private void Commit(LauncherConfig value) {
        ConfigStore.Save(value);config=value;Fill();ValidateNow();
    }
    private void SetStatus(string text,bool red) {
        launchFailureVisible=false;
        statusText=red?"Ошибка: "+text:text;
    }

    private void SetMod(Mods mod,bool enabled) {
        if(WebLocked()||enabled==config.Enabled.HasFlag(mod))return;
        var mode=config.Mode;
        bool questHost=config.QuestPathSelected;
        if(enabled && mod==Mods.Quest && !ModScanner.Installed(config,Component.Quest,config.Quest) &&
            QuestPathImport.Installed(QuestPathImport.Target,compatible:true)!=null)questHost=true;
        if(enabled && (mod is Mods.Voice or Mods.Fps || questHost && mod==Mods.Quest ||
            mode==LaunchMode.Standard && (mod is Mods.Quest or Mods.Reforged ||
                mod==Mods.Coop&&(config.CoopManual||ModScanner.CoopDll(Disk.Child(config.Game,"SeamlessCoop"))==null))))
            mode=LaunchMode.ModEngine3;
        var next=config with{Enabled=enabled?config.Enabled|mod:config.Enabled&~mod,Mode=mode,QuestPathSelected=questHost};
        if(mod!=Mods.Voice||!enabled){Commit(next);return;}
        next=next with{SelectedVoiceEdition=next.SelectedVoiceEdition??ShimonDefault(next)??VoiceEdition.VoiceOver};
        VoiceAutoSave.Commit(next,ConfigStore.Save);
        config=next;Fill();SetStatus("Озвучка включена: режим сохранён.",false);ValidateNow(quiet:true);
    }

    private void SetLan(bool enabled,bool hosting) {
        if(WebLocked())return;
        var next=config with {LanDiscoveryEnabled=enabled,LanHosting=hosting};
        ConfigStore.Save(next);config=next;
        if(!hosting)lanHostInvite=null;
        if(!enabled||hosting)lanGuestInvite=null;
        DropLanGuard();UpdateAutoLan();RefreshSummary();
    }
    private async Task SwitchSolo() {
        if(WebLocked())return;
        var next=config with{Enabled=config.Enabled&~Mods.Coop,LanDiscoveryEnabled=false,LanHosting=false};
        ConfigStore.Save(next);config=next;
        lanHostInvite=null;lanGuestInvite=null;lanRulesReceived=default;
        lanRulesStatus="LAN отключён";
        Fill();
        await net.StopForSolo();
        if(!closing&&!config.Enabled.HasFlag(Mods.Coop)) {
            SetStatus("Соло-игра: Co-op, LAN и EasyTier Game отключены. Остальные моды сохранены.",false);
            ValidateNow(quiet:true);
        }
    }

    private static bool GameActiveForInput() {
        try{return GameLauncher.GameRunning();}
        catch(Exception e) when(e is System.ComponentModel.Win32Exception or InvalidOperationException){return true;}
    }

    private static int? OverlayFpsCap(Plan plan) {
        if(plan.Config.Enabled.HasFlag(Mods.Reforged)||plan.Fps is null)return 60;
        if(plan.Config.FilesMode!=BuildFiles.Original&&plan.Config.FpsCap is >=10 and <=1000)return plan.Config.FpsCap;
        if(plan.Fps.Ini is not string ini)return null;
        try {
            var raw=new IniDocument(ini).Get("FRAMERATE/target_framerate");
            return int.TryParse(raw,NumberStyles.Integer,CultureInfo.InvariantCulture,out int n)&&n is >=10 and <=1000?n:null;
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is System.Text.DecoderFallbackException){return null;}
    }

    private void SelectScreenFps(bool automatic) {
        if(busy||GameLauncher.GameRunning())return;
        try {
            var next=FpsPolicy.SelectDisplayPreset(config,automatic,
                automatic&&ModScanner.Installed(config,Component.Fps,config.Fps));
            if(automatic&&!next.Enabled.HasFlag(Mods.Reforged)&&next.Enabled.HasFlag(Mods.Fps)&&FpsPolicy.RefreshRate()>60)
                next=next with {Mode=LaunchMode.ModEngine3};
            Commit(next);
        }catch(Exception e){Error(e);}
    }

    private void RefreshSummary() {
        bool coopNeeded=networkArmed&&!closing&&config.Enabled.HasFlag(Mods.Coop);
        net.SetCoopEnabled(coopNeeded);
        bool lanNeeded=coopNeeded&&config.LanDiscoveryEnabled&&
            (!net.EasyTierSelected||launchSelection?.Transport==LaunchTransport.Lan)&&
            launchSelection?.Transport!=LaunchTransport.SteamCoop;
        if(lanEventsSubscribed!=lanNeeded){
            lanEventsSubscribed=lanNeeded;
            if(lanNeeded)System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged+=OnLanInterfacesChanged;
            else System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged-=OnLanInterfacesChanged;
        }
        lanPoll.Enabled=lanNeeded;
        UpdateAutoLan();
    }

    private static VoiceEdition? ShimonDefault(LauncherConfig c) {
        try{return ShimonVoice.Find(c.Voice) is ShimonPackage pack?ShimonVoice.Edition(c,pack):null;}
        catch(Exception e) when(ContentScan.Recoverable(e)){return null;}
    }

    private void VoiceEditionChanged(VoiceEdition edition) {
        if(WebLocked())return;
        try {
            var next=VoiceAutoSave.Select(config,edition);
            VoiceAutoSave.Commit(next,ConfigStore.Save);
            config=next;Fill();
            SetStatus(next.Voice is null
                ?VoiceEditions.Label(edition)+": режим сохранён. Папка этой озвучки пока не указана."
                :VoiceEditions.Label(edition)+": применится при следующем запуске.",false);
            ValidateNow(quiet:true);
        }catch(Exception e){Fill();Error(e);}
    }

    private static Mods Flag(Component c)=>c switch {
        Component.Coop=>Mods.Coop,Component.Reforged=>Mods.Reforged,Component.Voice=>Mods.Voice,
        Component.Fps=>Mods.Fps,Component.Quest=>Mods.Quest,_=>Mods.None};

    private static string? Field(LauncherConfig c,Component k)=>k switch {
        Component.Game=>c.Game,Component.Engine=>c.Engine,Component.Coop=>c.Coop,Component.Reforged=>c.Reforged,
        Component.Voice=>c.Voice,Component.Fps=>c.Fps,Component.Quest=>c.Quest,Component.Patches=>c.Patches,_=>null
    };

    private static LauncherConfig WithPath(LauncherConfig c,Component? component,string? path)=>component switch {
        null=>c with {Root=path},Component.Game=>c with {Game=path},Component.Engine=>c with {Engine=path},
        Component.Coop=>c with {Coop=path,CoopManual=path!=null},
        Component.Reforged=>c with {Reforged=path,Patch=null},Component.Voice=>c with {Voice=path,Patch=null,SelectedVoiceEdition=null},
        Component.Fps=>c with {Fps=path,FpsCap=null},Component.Quest=>c with {Quest=path},
        Component.Patches=>c with {Patches=path??Path.Combine(AppContext.BaseDirectory,"patches"),Patch=null},_=>c
    };

    private CancellationTokenSource? discoveryCancellation;
    private string? discoverySummary;

    private async Task Scan(bool startup=false,bool allLocalDrives=false) {
        if(startup) {
            var current=config;
            bool needed;
            try {needed=await Task.Run(()=>ModRecovery.StartupScanNeeded(current),lifetime.Token);}
            catch(OperationCanceledException){return;}
            if(!needed) {
                if(!closing){Fill();ValidateNow();}
                return;
            }
            if(closing||!ReferenceEquals(config,current))return;
        }
        await Exclusive("Ищу Elden Ring и моды на ПК…",async outer=>{
            using var cancel=CancellationTokenSource.CreateLinkedTokenSource(outer);
            discoveryCancellation=cancel;
            discoverySummary=null;
            PublishWeb(force:true);
            var ct=cancel.Token;
            var old=config;
            try {
                var outcome=await Task.Run(()=>{
                    var found=ModScanner.Scan(old,ct,allLocalDrives:startup||allLocalDrives,
                        timeBudget:TimeSpan.FromSeconds(75));
                    return (Report:found,Config:ModRecovery.Recover(old,found,ct));
                },ct);
                var recovered=outcome.Config with {Enabled=old.Enabled};
                var me=Disk.FileOk(old.Me3Executable)?old.Me3Executable:
                    await Task.Run(()=>AutoBuilder.FindEngine(recovered,false,ct),ct);
                var core=await Task.Run(()=>Components.Verified(Components.Tier,Path.Combine(TierBundle.DirectoryPath(AppContext.BaseDirectory),Components.Tier.Leaf),ct),ct);
                var next=recovered with {Me3Executable=me,Me3Manual=recovered.Me3Manual&&SignatureIndex.Eq(me,recovered.Me3Executable),EasyTierCore=core??recovered.EasyTierCore};
                var prepared=await Task.Run(()=>(
                    Payload:ConfigStore.PrepareSave(next,ct),
                    Count:ModRecovery.ModsList.Count(k=>ModRecovery.Field(next,k) is string p&&ModScanner.Installed(next,k,p)),
                    Game:ModScanner.Game(next.Game)),ct);
                ct.ThrowIfCancellationRequested();
                if(closing||!ReferenceEquals(config,old)||GameLauncher.GameRunning()) {
                    if(!closing)discoverySummary="Результаты не применены: настройки изменились или игра уже запущена.";
                    return;
                }
                ConfigStore.SavePrepared(prepared.Payload);config=next;
                var count=prepared.Count;
                discoverySummary=(prepared.Game?"Elden Ring найдена. ":"Elden Ring не найдена. ")+
                    $"Распознано модов: {count} из {ModRecovery.ModsList.Length}."+
                    (outcome.Report.Limited?" Достигнут лимит поиска. Для оставшихся модов укажите папку.":"")+
                    (outcome.Report.Found.Any(x=>x.Value.Count>1&&Field(next,x.Key)==null)?" Неоднозначные пути не изменены.":"");
                SetStatus(discoverySummary,false);
                Fill(outcome.Report);
            } catch(OperationCanceledException) when(ct.IsCancellationRequested) {
                if(!closing){discoverySummary="Поиск отменён. Пути не изменены.";SetStatus(discoverySummary,false);}
            } finally {
                discoveryCancellation=null;
            }
        },refresh:false);
        if(!closing){PublishWeb(force:true);ValidateNow(quiet:true);}
    }

    private static string Stamp(LauncherConfig c) {
        static string StampFile(string? f) {
            if(f is null)return "";
            try{var d=new FileInfo(f);return d.Exists?d.Length+":"+d.LastWriteTimeUtc.Ticks:"-";}catch{return "?";}
        }
        return string.Join("|", new[]{c.Me3Executable,c.VanillaMessages,c.Mode.ToString(),c.FilesMode.ToString(),c.Enabled.ToString(),c.Game,c.Engine,c.Coop,c.Reforged,c.ReforgedProfile,StampFile(c.ReforgedProfile),c.Voice,c.SelectedVoiceEdition?.ToString(),StampFile(ShimonVoice.Find(c.Voice)?.ModeFile),c.Patches,c.Fps,c.Quest,c.FpsCap?.ToString(),
            StampFile(OptionalMods.Find(Component.Fps,c.Fps)?.Dll),StampFile(OptionalMods.Find(Component.Fps,c.Fps)?.Ini),
            StampFile(OptionalMods.Find(Component.Quest,c.Quest)?.Dll),
            StampFile(ModScanner.CoopDll(ModScanner.EffectiveCoop(c))),
            StampFile(Disk.Child(c.Patches,"regulation.bin")),StampFile(Disk.Child(c.Patches,ConflictValidator.MetaName)),
            StampFile(Disk.Child(c.Game,"regulation.bin")),StampFile(Disk.Child(ModScanner.ErrData(c.Reforged),"regulation.bin")),
            StampFile(Disk.Child(ModScanner.VoiceData(c.Voice),"regulation.bin")),StampFile(Disk.Child(c.Coop,"ersc_settings.ini")),
            StampFile(Disk.Child(c.Game,"SeamlessCoop","ersc_settings.ini")),StampFile(Disk.Child(c.Game,"eldenring.exe")),
            StampFile(Disk.Child(c.Engine,"modengine2_launcher.exe"))});
    }

    private async void ValidateNow(bool quiet=false) {
        if(busy||closing)return;
        validating?.Cancel();
        var cts=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        validating=cts;
        var snapshot=config;
        lastStamp=Stamp(snapshot);
        startAllowed=false;if(!quiet)SetStatus("Проверяю выбранную сборку…",false);ApplyEnabled();
        try {
            if(snapshot.Mode==LaunchMode.ModEngine3&&snapshot.Enabled!=Mods.None&&ReforgedRecipe.For(snapshot)==null) {
                var me=await Task.Run(()=>AutoBuilder.FindEngine(snapshot,false,cts.Token),cts.Token);
                if(closing||cts.IsCancellationRequested||!ReferenceEquals(config,snapshot))return;
                if(me!=null&&me!=snapshot.Me3Executable) {
                    snapshot=snapshot with {Me3Executable=me,Me3Manual=false};ConfigStore.Save(snapshot);config=snapshot;lastStamp=Stamp(snapshot);
                }
            }
            var result=await Task.Run(()=>ConflictValidator.VerifySelection(snapshot,cts.Token),cts.Token);
            if(closing||cts.IsCancellationRequested||!ReferenceEquals(config,snapshot))return;
            GameLauncher.VerifyRoute(result);
            if(RequiresAdaptation(snapshot)&&adaptedStamp!=lastStamp&&!GameLauncher.GameRunning()) {
                if(!quiet)SetStatus("Проверяю совместимость и автоматически готовлю патчи…",false);
                var prepared=await Task.Run(()=>ConfigBuilder.Prepare(result,cts.Token),cts.Token);
                if(prepared.Toml!=null)ConfigBuilder.Cleanup(prepared.Folder);
                if(closing||cts.IsCancellationRequested||!ReferenceEquals(config,snapshot))return;
                adaptedStamp=lastStamp;
            }
            startAllowed=!RequiresAdaptation(snapshot)||adaptedStamp==lastStamp;
            if(result.Patch!=snapshot.Patch){config=snapshot with {Patch=result.Patch};ConfigStore.Save(config);}
            if(!quiet)SetStatus(startAllowed?"Проверка пройдена.":"Нажмите «Адаптировать и проверить», чтобы подготовить слияние.",false);
        }catch(OperationCanceledException){} catch(Exception e) {
            if(!closing&&!cts.IsCancellationRequested){startAllowed=false;if(!quiet)SetStatus(e.Message,true);}
        }finally{
            if(ReferenceEquals(validating,cts))validating=null;
            cts.Dispose();if(!closing)ApplyEnabled();
        }
    }

    private async Task Exclusive(string caption,Func<CancellationToken,Task> work,bool refresh=true) {
        if(busy||closing)return;
        validating?.Cancel();busy=true;SetStatus(caption,false);ApplyEnabled();
        try{await work(lifetime.Token);}
        catch(OperationCanceledException){}
        catch(Exception e){if(!closing)Error(e);}
        finally{
            if(launcherEco){LaunchResourcePolicy.SetEco(false);launcherEco=false;}
            if(gameQuiet){
                gamePriority.End();
                backgroundEconomyStatus="Сеанс завершён; фоновый приоритет больше не применяется.";
            }
            gameQuiet=false;watcher.Interval=2000;RefreshWebEconomy();
            busy=false;if(!closing){ApplyEnabled();if(refresh)ValidateNow();}
        }
    }

    private static async Task<LauncherConfig> RepairPlayInputs(LauncherConfig c,CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        if(!ModScanner.Game(c.Game)) {
            var steam=GameLauncher.SteamExe(c.Steam);
            var found=steam is null?null:ModScanner.SteamGames(steam).FirstOrDefault();
            if(found is null)throw new IOException("Не найдена Elden Ring. Укажите папку Game в «Настройки → Расположение компонентов».");
            c=c with {Game=found};
        }
        foreach(var id in ModRecovery.ModsList) {
            ct.ThrowIfCancellationRequested();
            if(!c.Enabled.HasFlag(Flag(id))||(id==Component.Fps&&!FpsPolicy.Resolve(c).Enabled.HasFlag(Mods.Fps)))continue;
            bool found=id==Component.Coop?ModScanner.CoopDll(ModScanner.EffectiveCoop(c))!=null:
                ModScanner.Installed(c,id,Field(c,id));
            if(!found&&id==Component.Quest){c=c with {Enabled=c.Enabled&~Mods.Quest};continue;}
            if(!found)throw new IOException("Не найден мод: "+id+". Укажите папку на вкладке «Моды».");
        }
        if(c.Enabled.HasFlag(Mods.Voice)&&ShimonVoice.Find(c.Voice) is {} shimon&&!SignatureIndex.Eq(c.Voice,shimon.Root))
            c=c with {Voice=shimon.Root};
        if(c.Enabled==Mods.None||ReforgedRecipe.For(c)!=null)return c;
        if(c.Mode==LaunchMode.ModEngine2&&!ModScanner.Engine(c.Engine))
            throw new IOException("Не найден Mod Engine 2. Укажите его папку в «Расположение компонентов».");
        if(c.Mode!=LaunchMode.ModEngine3)return c;
        var engine=await AutoBuilder.FindEngine(c,false,ct).ConfigureAwait(false)
            ??throw new IOException("Не удалось распаковать комплектный ME3. Переустановите лаунчер.");
        return SignatureIndex.Eq(engine,c.Me3Executable)&&!c.Me3Manual?c:c with {Me3Executable=engine,Me3Manual=false};
    }

    private async Task RestoreErrAtStartup() {
        if(busy||closing)return;
        busy=true;ApplyEnabled();
        var trace=new LaunchTrace();
        var snapshot=config;
        try {
            await Task.Run(()=>ErrSessionRecovery.ForConfig(snapshot,trace,lifetime.Token,deferIfActive:true),lifetime.Token);
        }catch(OperationCanceledException){}
        catch(Exception e) {
            trace.Add("Фоновое восстановление ERR: "+e.Message);
            lastTrace=trace;
        }finally{busy=false;if(!closing)ApplyEnabled();}
    }

    private async Task ApplySteamLanguage(string? game,CancellationToken ct,LaunchTrace? trace=null) {
        var result=await Task.Run(()=>SteamGameLanguage.Ensure(game),ct);
        if(closing)return;
        steamLanguagePending=result.Pending;
        trace?.Add(result.Summary);
        if(!launchFailureVisible)SetStatus(result.Summary,false);
    }

    private void DropLanGuard() {
        lanGuard?.Dispose();lanGuard=null;lanFirewall?.Dispose();lanFirewall=null;
        lanSyncFirewall?.Dispose();lanSyncFirewall=null;lanRulesReceived=default;
    }

    private void UpdateAutoLan() {
        lanProofConfig=config;
        bool enabled=networkArmed&&!closing&&config.LanDiscoveryEnabled&&config.Enabled.HasFlag(Mods.Coop)&&
            (!net.EasyTierSelected||launchSelection?.Transport==LaunchTransport.Lan)&&
            launchSelection?.Transport!=LaunchTransport.SteamCoop;
        var target=config.LanDirectPeer;
        if(!enabled) {
            DropLanGuard();lanDiscovery?.Dispose();lanDiscovery=null;lanTarget=null;lanStarted=0;return;
        }
        bool changed=Interlocked.Exchange(ref lanAddressChanged,0)!=0;
        bool restartSearch=lanDiscovery==null||!string.Equals(target,lanTarget,StringComparison.Ordinal)||changed;
        if(restartSearch||!lanDiscovery!.Snapshot().LocalAvailable&&
            System.Diagnostics.Stopwatch.GetElapsedTime(lanLastRetry)>=TimeSpan.FromSeconds(12)) {
            DropLanGuard();lanDiscovery?.Dispose();lanDiscovery=new AutoLanDiscovery(target);lanTarget=target;
            lanLastRetry=System.Diagnostics.Stopwatch.GetTimestamp();
            if(restartSearch||lanDiscovery.Snapshot().LocalAvailable)lanStarted=lanLastRetry;
        }
        var remote=launchSelection is {Transport:LaunchTransport.Lan,Peer:{} pinned}?pinned:lanDiscovery!.Snapshot().Peer;
        if(remote is null){DropLanGuard();return;}
        try {
            var local=LanStage.LocalFor(remote);
            if(local is null){DropLanGuard();return;}
            if(lanGuard?.Matches(local,remote)==true) {RequestLanRules();return;}
            DropLanGuard();
            lanGuard=new LanCoopProof(local,remote,()=>lanProofConfig,LanStage.InterfaceIndex(local),
                (source,stream,token)=>HostLanRules(local,source,stream,token)){ShareQuests=ServeLanQuests};
            if(Environment.ProcessPath is string exe) {
                var rules=new List<(int,int)>{(6,LanCoopProof.Port)};
                rules.AddRange(lanDiscovery!.LocalEndpoints().Where(x=>x.Address.Equals(local)).Select(x=>(17,x.Port)));
                lanFirewall=ScopedLanFirewall.Open(exe,local,remote,rules.ToArray());
                if(config.LanHosting&&lanHostInvite!=null&&LanStage.NetworkFor(remote) is {} network)
                    lanSyncFirewall=ScopedLanFirewall.OpenSync(exe,network.Address);
            }
            RequestLanRules();
        }catch(Exception e) when(e is System.Net.Sockets.SocketException or System.Net.NetworkInformation.NetworkInformationException or UnauthorizedAccessException) {
            DropLanGuard();
        }
    }

    private async Task HostLanRules(System.Net.IPAddress local,System.Net.IPAddress source,Stream stream,CancellationToken token) {
        var cfg=lanProofConfig;
        string? invite=lanHostInvite;
        if(!cfg.LanHosting||invite is null||!AutoLanDiscovery.Interfaces().Any(x=>x.Address.Address.Equals(local)&&x.Address.Peer(source))||
            !LanRuleSync.TryInvite(invite,out var key))return;
        byte[]? payload=null;
        try {
            payload=CoopRuleSync.Read(cfg,createPassword:false);
            await LanRuleSync.Host(stream,key,payload,token).ConfigureAwait(false);
        }finally{
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            if(payload is not null)System.Security.Cryptography.CryptographicOperations.ZeroMemory(payload);
        }
    }

    private void RequestLanRules() {
        if(config.LanHosting||lanGuestInvite is null||lanGuard is not {} guard||GameLauncher.GameRunning()||
           lanRulesPending is {IsCompleted:false}||DateTime.UtcNow-lanRuleRequest<TimeSpan.FromSeconds(4)||
           !LanRuleSync.TryInvite(lanGuestInvite,out var key))return;
        lanRuleRequest=DateTime.UtcNow;
        lanRulesPending=ReceiveLanRules(guard,lanGuestInvite,key);
    }

    private async Task ReceiveLanRules(LanCoopProof guard,string invite,byte[] key) {
        byte[]? data=null;
        try {
            data=await guard.FetchRules(key,lifetime.Token);
            if(closing||!ReferenceEquals(guard,lanGuard)||invite!=lanGuestInvite||config.LanHosting)return;
            CoopRuleSync.Apply(config,CoopRuleSync.Decode(data));
            lanRulesReceived=DateTime.UtcNow;
            lanRulesStatus="Пароль синхронизирован с хостом";
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is OperationCanceledException or System.Net.Sockets.SocketException) {
            if(!closing&&ReferenceEquals(guard,lanGuard))lanRulesStatus="LAN: ожидание подтверждённого хоста";
        }finally {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            if(data is not null)System.Security.Cryptography.CryptographicOperations.ZeroMemory(data);
        }
    }

    private async Task WaitLanRules(CancellationToken token) {
        if(config.LanHosting||lanGuestInvite is null)return;
        long began=System.Diagnostics.Stopwatch.GetTimestamp();
        while(DateTime.UtcNow-lanRulesReceived>TimeSpan.FromSeconds(12)) {
            RequestLanRules();
            if(System.Diagnostics.Stopwatch.GetElapsedTime(began)>TimeSpan.FromSeconds(12))
                throw new IOException("LAN: не удалось синхронизировать пароль. Проверьте приглашение и связь с указанным хостом.");
            await Task.Delay(150,token);
        }
    }

    private AutoLaunchDecision CurrentLaunch() {
        bool coop=config.Enabled.HasFlag(Mods.Coop);
        var room=net.RoomSignal;
        var seen=lanDiscovery?.Snapshot()??default;
        var lan=!config.LanDiscoveryEnabled||lanDiscovery is null?CardLanScan.Idle:
            seen.Count>0&&seen.Peer!=null?CardLanScan.Reachable:
            lanStarted!=0&&System.Diagnostics.Stopwatch.GetElapsedTime(lanStarted)<LanSearchWindow
                ?CardLanScan.Searching:CardLanScan.Missing;
        // Don't switch providers mid-game. Keep refreshing the counts for the provider in use.
        bool easyTier=launchSelection is {} pinned?pinned.Transport==LaunchTransport.EasyTier:net.EasyTierSelected;
        if(launchSelection is {Transport:LaunchTransport.SteamCoop} steam)return steam;
        return AutoLaunchDecision.Determine(coop,easyTier,room.Ready,room.Peers,room.Ping,lan,seen.Count,seen.Peer,config.LanHosting);
    }

    private LauncherConfig CurrentRoomConfig()=>AutoLaunchDecision.Determine(config.Enabled.HasFlag(Mods.Coop),true,
        false,0,null,CardLanScan.Idle,0,null).Apply(config,false);

    private async Task Play() {
        if(busy||closing)return;
        if(GameLauncher.GameRunning()){SetStatus("Закройте уже запущенную Elden Ring.",true);return;}
        var trace=new LaunchTrace{Steps=new LaunchSteps(config.Enabled.HasFlag(Mods.Coop))};lastTrace=trace;
        LaunchFailureView? failure=null;
        bool trade=false;
        await Exclusive("Запуск: определяю режим…",async ct=>{
            var saved=config;
            var snapshot=saved;
            var previous=lastRun;
            string? sessionRun=null;
            string stage="Определение режима";
            try {
                UpdateAutoLan();
                var decision=CurrentLaunch();
                var began=System.Diagnostics.Stopwatch.GetTimestamp();
                while(decision.WaitForLan&&System.Diagnostics.Stopwatch.GetElapsedTime(began)<LanSearchWindow) {
                    await Task.Delay(150,ct);
                    decision=CurrentLaunch();
                }
                ct.ThrowIfCancellationRequested();
                if(decision.WaitForLan)
                    decision=AutoLaunchDecision.Determine(true,false,false,0,null,CardLanScan.Missing,0,null);
                if(lanGuestInvite!=null&&saved.Enabled.HasFlag(Mods.Coop)&&decision.Transport==LaunchTransport.SteamCoop)
                    throw new IOException("LAN: хост из приглашения не обнаружен. Подключение через Steam не выполнялось.");
                launchSelection=decision;
                snapshot=decision.Apply(saved,trade);
                RefreshSummary();
                if(!snapshot.Enabled.HasFlag(Mods.Coop)) {
                    stage="Остановка сетевых служб для соло";
                    await net.StopForSolo();
                }
                trace.Add(decision.Transport switch {
                    LaunchTransport.Lan=>"Автовыбор: LAN; получен прямой ответ другого лаунчера, не проверка игрового лобби.",
                    LaunchTransport.EasyTier=>"Автовыбор: Co-op через активную комнату EasyTier Game.",
                    LaunchTransport.SteamCoop=>"Автовыбор: Co-op через Steam, активной комнаты EasyTier и ответа LAN нет.",
                    _=>"Автовыбор: одиночный запуск; сохранены включённые моды."
                });
                stage="Восстановление Reforged";
                await Task.Run(()=>ErrSessionRecovery.ForConfig(snapshot,trace,ct,deferIfActive:false),ct);
                stage="Проверка файлов игры и Steam";
                var repaired=await Task.Run(()=>RepairPlayInputs(snapshot,ct),ct);
                trace.MarkStep(1);
                if(!ReferenceEquals(config,saved))throw new IOException("Настройки изменились во время выбора компонентов. Повторите запуск.");
                if(!ReferenceEquals(repaired,snapshot)) {
                    snapshot=repaired;
                    if(decision.Transport!=LaunchTransport.Lan){
                        var persisted=repaired with {ExperimentalLan=false,ExperimentalTrade=false,LanPeer=null};
                        ConfigStore.Save(persisted);config=persisted;Fill();
                    }
                }
                if(snapshot.Enabled.HasFlag(Mods.Coop))
                    trace.Add(decision.Transport==LaunchTransport.EasyTier&&net.IsHost
                        ?"Откройте сессию предметом Tiny Great Pot."
                        :"После загрузки: хост открывает мир Tiny Great Pot, гость входит через Effigy of the Martyr.");
                if(snapshot.Enabled==Mods.None)GameLauncher.VerifyCleanGame(snapshot.Game!);
                if(!snapshot.ExperimentalLan) {
                    var steam=GameLauncher.SteamExe(snapshot.Steam);
                    // The normal Steam route respects the installation and Steam's stock launcher.
                    if(steam is null&&(!GameLauncher.SteamRunning()||snapshot.Enabled==Mods.None))
                        throw new IOException("Не найден steam.exe. Проверьте установку Steam.");
                    stage="Запуск Steam";
                    SetStatus("Запуск: ожидаю процесс Steam…",false);
                    bool coldSteam=!GameLauncher.SteamRunning();
                    await ApplySteamLanguage(snapshot.Game,ct,trace);
                    await GameLauncher.StartSteam(steam,ct,trace);
                    if(coldSteam)await ApplySteamLanguage(snapshot.Game,ct,trace);

                } else {
                    if(net.EasyTierSelected)throw new IOException("EasyTier Game включился во время подготовки LAN. Нажмите «Играть» снова для обновлённого режима.");
                    trace.Add("Экспериментальный LAN: Steam не запускается; требуется подтверждение подключения на двух ПК.");
                }
                stage="Синхронизация настроек кооператива";
                if(decision.Transport==LaunchTransport.EasyTier)await net.WaitForRules(ct);
                if(decision.Transport==LaunchTransport.Lan) {
                    if(snapshot.LanHosting) {
                        var rules=await Task.Run(()=>CoopRuleSync.Read(snapshot,true),ct);
                        System.Security.Cryptography.CryptographicOperations.ZeroMemory(rules);
                    }else await WaitLanRules(ct);
                }
                stage="Проверка изолированного сохранения";
                if(snapshot.SyncModSaves&&snapshot.MainHero is {} main&&CoopSaveImport.ActiveSlot(snapshot) is string syncSlot) {
                    try {
                        var automatic=await Task.Run(()=>{
                            var accounts=CharacterSaveStore.Accounts();
                            string? account=snapshot.ExperimentalLan?LanStage.CurrentAccount().ToString(CultureInfo.InvariantCulture):
                                LanStage.ActiveUser() is uint user&&user!=0?(76561197960265728UL+user).ToString(CultureInfo.InvariantCulture):
                                accounts.Length==1?accounts[0]:null;
                            return account!=null?PrincipalSaveSync.Pull(account,syncSlot,main,ct):null;
                        },ct);
                        if(automatic!=null) {
                            trace.Add("ГГ: "+automatic.Message);
                            if(automatic.Identity!=main&&config.MainHero==main&&config.SyncModSaves) {
                                var next=config with {MainHero=automatic.Identity};ConfigStore.Save(next);config=next;
                                snapshot=snapshot with {MainHero=automatic.Identity};
                            }
                        }
                    }catch(Exception e) when(ContentScan.Recoverable(e)){
                        trace.Add("ГГ: автоперенос остановлен. "+e.Message);
                    }
                }
                if(!await OfferEmptySlot(snapshot,ct))return;
                stage="Сборка профиля";
                SetStatus("Запуск: собираю профиль для включённых модов…",false);
                var ready=await Task.Run(()=>{
                    var plan=ConflictValidator.VerifySelection(snapshot,ct);
                    GameLauncher.VerifyRoute(plan);
                    return ConfigBuilder.Prepare(plan,ct);
                },ct);
                sessionRun=ready.Toml!=null?ready.Folder:null;
                {
                    var launchInfo=GameLauncher.StartInfo(ready);
                    if(ready.DirectStockMe3==null)trace.Bind(launchInfo,ready.Toml);
                    if(ready.DirectStockMe3==null&&(ready.Stock!=null||ready.Plan.Config.Mode==LaunchMode.Standard&&ready.Plan.Coop!=null)) {
                        stage="Предупреждение Windows";
                        var marked=await Task.Run(()=>ToolTrust.HasInternetMark(launchInfo.FileName),ct);
                        if(marked) {
                            trace.Add("Метка загрузки стороннего файла оставлена: "+launchInfo.FileName);
                            if(await AskWeb("Подготовка стороннего мода","Windows может спросить, доверяете ли вы файлу:\r\n\r\n"+
                                launchInfo.FileName+"\r\n\r\nЕсли источник неизвестен, отмените запуск. Метка скачивания не изменяется.")<0) {
                                SetStatus("Запуск стороннего мода отменён. Метка скачивания не изменена.",false);return;
                            }
                        }
                    }
                    stage="Self-Check";
                    SetStatus("Запуск: проверяю профиль через ME3…",false);
                    await Me3SelfCheck.Check(ready,trace,ct);
                    trace.MarkStep(2);
                    stage="Запись настроек модов";
                    if(ready.Stock is null&&ready.Plan.Config.FilesMode!=BuildFiles.Original)await Task.Run(()=>AutoBuilder.ApplySettings(ready.Plan,ct),ct);
                    if(snapshot.Enabled.HasFlag(Mods.Reforged))trace.Add("Reforged: штатные 60 FPS, внешний Unlock FPS не подключён.");
                    if(ready.Stock==null&&ready.Plan.Fps!=null&&ready.Plan.Config.FpsCap is >60)trace.Add("Целевой FPS: "+ready.Plan.Config.FpsCap);
                    if(ready.Stock==null&&ready.Plan.Coop!=null)trace.Add("Ожидаемый сейв Co-op: ER0000."+AutoBuilder.CoopSaveExtension(ready.Plan.Config));
                }
                LanIdentity? verifiedLan=null;
                if(snapshot.ExperimentalLan) {
                    stage="Сверка LAN";
                    SetStatus("LAN: сверяю пароль, SteamID64 и слот сохранения…",false);
                    UpdateAutoLan();
                    var guard=lanGuard??throw new IOException("LAN: не удалось открыть TCP 47596 на физическом IPv4. Проверьте другой запущенный лаунчер.");
                    if(lanFirewall?.Warning is string warning)trace.Add(warning);
                    if(lanDiscovery?.SelectedEndpoint() is {} endpoint)trace.Add("LAN: подтверждён порт обнаружения второго лаунчера "+endpoint.Port+". Порт игры 47584.");
                    var lanConfig=ready.Plan.Config;
                    var folder=ready.Plan.Coop??throw new IOException("LAN: не найдена активная папка Seamless Co-op.");
                    var id=await Task.Run(()=>LanIdentity.Read(lanConfig,folder),ct);
                    await guard.Validate(id,ct);
                    verifiedLan=id;
                    ready=ready with {Plan=ready.Plan with {Config=lanConfig with {CheckedLanAccount=id.Account}}};
                    trace.Add("LAN: пароль совпал, SteamID64 различаются, у обоих слот ."+id.Slot+". Игровой мир проверяется отдельно.");
                }
                lastRun=sessionRun;
                if(previous!=null&&previous!=lastRun)await Task.Run(()=>ConfigBuilder.Cleanup(previous));
                if(ready.Plan.Coop!=null&&!snapshot.ExperimentalLan)trace.Add(net.ConnectionSummary()+"; игровой матчмейкинг Steam проверяется отдельно.");
                stage="Запуск игры";
                string playMode=SelectPlayMode(ready);
                SetStatus(ready.DirectStockMe3!=null?"Запуск: проверяю прямой профиль в комплектном ME3 Reforged…":
                    GameLauncher.CommandLine(GameLauncher.StartInfo(ready)),false);
                overlay.Begin(OverlayFpsCap(ready.Plan),snapshot.ExperimentalLan,snapshot.LanPeer,
                    ready.Plan.Coop is null?null:net.OverlayLatency, OverlayQuestSampling.SelectSource(ready),
                    RemoteOverlayQuests);
                BeginOverlayQuestShare(ready.Plan.Config.ExperimentalLan,ready.Plan.Coop is not null);
                await Task.Run(()=>GameLauncher.Launch(ready,trace,ct,()=>ShowGameStarted(trace,playMode),reason=>{
                    if(!closing&&IsHandleCreated)BeginInvoke((Action)(()=>{if(!closing)SetStatus(reason,true);}));
                },async proof=>{
                    if(ready.Plan.Config.ExperimentalLan) {
                        if(verifiedLan==null||!CoopSessionProof.PasswordMatches(proof.Password,verifiedLan.Password))
                            throw new IOException("Пароль Co-op изменился после сверки LAN. Повторите запуск.");
                        return;
                    }
                    var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    if(closing||!IsHandleCreated)throw new OperationCanceledException(ct);
                    BeginInvoke((Action)(()=>{
                        try{
                            if(closing)throw new OperationCanceledException(ct);
                            if(ready.Plan.Config.Enabled.HasFlag(Mods.Reforged))net.RequireCoopProof(proof);
                            verifiedQuestPeer=net.ConfirmQuestPeer(proof);
                            net.PublishCompatibility(proof);done.TrySetResult();
                        }catch(Exception ex){if(!closing)net.SetCoopStatus(ex.Message,true);done.TrySetException(ex);}
                    }));
                    await done.Task.WaitAsync(ct);
                }),ct);
                if(trace.FallbackReason is {} reason)SetStatus("Сеанс завершён в резервном режиме. "+reason,true);
                else if(trace.AudioStatus is {} audio)SetStatus("Игра закрыта. "+audio,trace.AudioHookFailed&&!trace.AudioBankOpened);
                else SetStatus("Игра закрыта."+ (steamLanguagePending?" Русский язык Steam будет задан после выхода из Steam.":" Можно запустить снова."),false);
            } catch(OperationCanceledException){throw;}
            catch(Exception e) {
                failure=LaunchDiagnostics.PresentFailure(stage,e.Message);
                trace.Add("Остановка: "+LaunchDiagnostics.Redact(e.Message,[]));
                adaptedStamp=null;startAllowed=false;
                if(!closing){
                    if(snapshot.Enabled.HasFlag(Mods.Coop))net.SetCoopStatus(trace.CoopRuntimeIssue??failure.Summary,true);
                    SetLaunchFailure(failure);
                }
            } finally {
                trace.Steps?.End();
                if(!closing)EndOverlayQuestShare();
                launchSelection=null;
                launchedPlayMode=null;
                if(!closing){overlay.End();UpdateAutoLan();RefreshSummary();_=LoadWebCharacters();}
                if(!closing) {
                    if(sessionRun!=null&&!ct.IsCancellationRequested) {
                        if(lastRun==sessionRun)lastRun=null;
                        _=ConfigBuilder.QueueCleanup(sessionRun,e=>trace.Add("Очистка временного профиля: "+e.Message));
                    }
                    clock.Sample(false);
                }
            }
        },refresh:false);
        if(failure is not null&&!closing)NoticeWeb("Ошибка запуска Elden Ring",failure.Dialog,true);
    }

    private static bool RequiresAdaptation(LauncherConfig c)=>c.FilesMode!=BuildFiles.Original&&c.Enabled.HasFlag(Mods.Reforged)&&c.Enabled.HasFlag(Mods.Voice)&&ShimonVoice.Find(c.Voice)==null;

    private async Task Adapt() {
        adaptedStamp=null;
        startAllowed=false;
        await Exclusive("Проверяю ME3 и собираю профиль в рабочей папке…",async ct=>{
            if(GameLauncher.GameRunning())throw new IOException("Перед пересборкой закройте Elden Ring.");
            var selected=await Task.Run(()=>AutoBuilder.WithEngine(config,ct),ct);
            ConfigStore.Save(selected);config=selected;Fill();
            var trace=new LaunchTrace();lastTrace=trace;
            var prepared=await Task.Run(()=>{
                var plan=ConflictValidator.VerifySelection(selected,ct);
                GameLauncher.VerifyRoute(plan);
                return ConfigBuilder.Prepare(plan,ct);
            },ct);
            try {
                trace.Bind(GameLauncher.StartInfo(prepared),prepared.Toml);
                await Me3SelfCheck.Check(prepared,trace,ct);
                if(prepared.Stock is {} stock&&prepared.DirectStockMe3 is string engine) {
                    using var preview=await Task.Run(()=>ErrOfflineSession.Prepare(stock,prepared.Plan,trace,ct,directVoice:true),ct);
                    if(preview.DirectVoice is {} actual) {
                        trace.StockProfile(actual.Profile,Disk.ReadText(actual.Profile,128*1024));
                        await Me3SelfCheck.VerifyWithCli(engine,actual.Profile,trace,ct,pinnedVendor:true);
                    }
                }
            }catch{if(prepared.Toml!=null)ConfigBuilder.Cleanup(prepared.Folder);throw;}
            trace.Add("Адаптация и Self-Check пройдены. Игра и редактирование INI ещё не запускались.");
            if(lastRun!=null&&lastRun!=prepared.Folder)ConfigBuilder.Cleanup(lastRun);
            lastRun=prepared.Toml is null?null:prepared.Folder;
            adaptedStamp=lastStamp=Stamp(selected);
            startAllowed=true;
            SetStatus("Адаптация и Self-Check пройдены. Игра не запускалась.",false);
        },refresh:false);
    }

    private void ShowGameStarted(LaunchTrace trace,string playMode) {
        try {
            BeginInvoke((Action)(()=>{
                if(!closing&&busy&&ReferenceEquals(lastTrace,trace)&&GameLauncher.GameRunning()) {
                    trace.MarkStep(3);
                    launchedPlayMode=playMode;
                    if(!gameQuiet){
                        gameQuiet=true;watcher.Interval=10000;RefreshWebEconomy();
                        if(!config.Enabled.HasFlag(Mods.Coop))launcherEco=LaunchResourcePolicy.SetEco(true);
                        if(launcherEco)trace.Add("EcoQoS включён для лаунчера на время одиночной игры.");
                        gamePriority.Begin(trace.OwnedGame,config.Enabled.HasFlag(Mods.Coop),
                            config.BackgroundGameEconomy,config.HighGamePriority);
                        // Build buffers are local to the already finished preparation. Leave the reusable disk cache intact.
                        _=Task.Run(()=>GC.Collect(GC.MaxGeneration,GCCollectionMode.Optimized,blocking:false));
                    }
                    clock.Sample(true,PlayMode());if(trace.FallbackReason is {} reason)SetStatus("Elden Ring запущена без SHIMON. "+reason,true);
                    else SetStatus("Elden Ring запущена…",false);}
            }));
        }catch(InvalidOperationException){}
    }

    private void SetLaunchFailure(LaunchFailureView failure) {
        SetStatus(failure.Summary,true);
        launchFailureVisible=true;
    }

    private void Error(Exception e) {
        SetStatus(e.Message,true);
        if(approvedWeb is not null)NoticeWeb("Elden Ring Launcher",e.Message,true);
    }

    private static string SlotLabel(string slot)=>slot switch {
        "err"=>"Reforged: соло (.err)", "errlocal"=>"Co-op из папки Reforged (.errlocal)",
        "errcoop"=>"Reforged: внешний Co-op (.errcoop)", "co2"=>"Seamless Co-op без Reforged (.co2)",
        "voice"=>"Озвучка без Reforged (.voice)", _=>slot
    };


    private async Task<bool> OfferEmptySlot(LauncherConfig snapshot,CancellationToken ct) {
        if(CoopSaveImport.ActiveSlot(snapshot) is not string slot)return true;
        var sources=await Task.Run(()=>CoopSaveImport.MissingSlotSources(slot,LanStage.ActiveUser(),null).Take(100).ToArray(),ct);
        if(sources.Length==0)return true;
        int choice=await AskWeb("Пустой слот: "+SlotLabel(slot),
            "Выберите сохранение для копирования. Исходник останется без изменений. Если отменить, игра не запустится.",
            sources.Select(f=>Path.GetFileName(Path.GetDirectoryName(f))+" · "+Path.GetFileName(f)).ToArray());
        if(choice<0||choice>=sources.Length)return false;
        await Task.Run(()=>{
            CharacterSaveFormat.Read(sources[choice],verifyActive:true);
            CoopSaveImport.Copy(sources[choice],ct,targetExtension:slot);
        },ct);
        return true;
    }
}
