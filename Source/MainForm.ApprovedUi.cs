using System.Globalization;
using System.Net;
using System.Text.Json;

namespace EldenRingLauncher;

internal sealed partial class MainForm {
    private static readonly string[] ApprovedCommands=[
        "components-status","components-install","components-cancel",
        "init","play","skip-intro-logos","stop","mod","build","source","transport","solo","overlay","net-create","net-join","net-leave",
        "net-nickname","net-copy","lan-auto","lan-role","lan-ip","sync","diagnostics","confirm-coop-world","quest-share","character-slots","character-stats","stat.apply","quest-catalog","quest-progress","main-hero","save-sync","mod-folder","fps-preset","ui-tap","ui-hover","ui-tab","ui-modal","ui-startup","ui-volume","ui-sound-pack","ui-preview","panel-opacity","wallpaper-opacity","theme","theme-photo","theme-photo-clear","desktop-shortcut","start-shortcut","taskbar-pin",
        "voice-edition","minimize","maximize","window-drag","close","paths","pick-path","open-path","browse-path","set-path","choose-path","scan-mods","scan-cancel",
        "lan-copy","lan-invite","net-check","ui-pref","coop-password","save-delete-character","hero.transfer","save-transfer","save-history","save-restore","confirm-answer","notice-copy","adapt","tray-start","background-economy","update-local","update-github","update-auto","update-full"
    ];
    private ApprovedWebHost? approvedWeb;
    private static readonly Lazy<bool> WebUpdatePin=new(()=>LauncherUpdate.Availability);
    private readonly System.Windows.Forms.Timer webStateTimer=new(){Interval=550};
    private string? lastWebState,webTransport;
    private object? webHero;
    private RecognizedBosses.Result? webBossStats;
    private string? activeCharacterSlot;
    private bool confirmedMainHero;
    private (string Account,string Slot,int Index,string Token)? webStatEdit;
    private object[] webSlots=[];
    private bool buildingWebSlots;
    private bool webReady;
    private bool startupCuePlayed;

    private async Task StartApprovedWeb() {
        var host=new ApprovedWebHost(ApprovedCommands){Dock=DockStyle.Fill};
        approvedWeb=host;
        host.CommandReceived+=(action,payload)=>_ = DispatchWebCommand(action,payload.Clone());
        host.HostFailed+=e=>{if(!closing)WebFailure(host,e);};
        try {
            foreach(Control old in Controls)old.Visible=false;
            Controls.Add(host);host.BringToFront();
            LoadThemePhoto(host);
            await host.InitializeAsync();
            if(closing||host.IsDisposed||!ReferenceEquals(approvedWeb,host))return;
            MinimumSize=new Size(LogicalToDeviceUnits(370),LogicalToDeviceUnits(340));
            webStateTimer.Tick+=(_,_)=>PublishWeb();
            webStateTimer.Start();
            webReady=true;
            RefreshWebEconomy();
            _=LoadWebCharacters();
            PublishWeb(force:true);
            host.Focus();
        }catch(Exception e) {
            if(!closing)WebFailure(host,e.Message);
        }
    }

    private void WebFailure(ApprovedWebHost host,string error) {
        if(!ReferenceEquals(approvedWeb,host))return;
        webStateTimer.Stop();webReady=false;
        approvedWeb=null;
        Controls.Remove(host);host.Dispose();
        var surface=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty,
            BackColor=Color.FromArgb(13,15,18)};
        surface.RowStyles.Add(new(SizeType.Absolute,LogicalToDeviceUnits(46)));
        surface.RowStyles.Add(new(SizeType.Percent,100));
        var title=new Label{Dock=DockStyle.Fill,Text=Text,TextAlign=ContentAlignment.MiddleLeft,
            Padding=new Padding(LogicalToDeviceUnits(14),0,0,0),ForeColor=Color.FromArgb(234,227,210)};
        title.MouseDown+=(_,e)=>ThemeControls.Drag(this,e);
        title.DoubleClick+=(_,_)=>ToggleWindowMaximize();
        var caption=new TableLayoutPanel{ColumnCount=3,RowCount=1,Dock=DockStyle.Fill,
            Margin=Padding.Empty,BackColor=Color.FromArgb(21,24,30)};
        caption.ColumnStyles.Add(new(SizeType.Percent,100));
        caption.ColumnStyles.Add(new(SizeType.Absolute,LogicalToDeviceUnits(46)));
        caption.ColumnStyles.Add(new(SizeType.Absolute,LogicalToDeviceUnits(46)));
        GameButton ActionButton(string content,string name,Action fire) {
            var button=new GameButton{Dock=DockStyle.Fill,Text=content,AccessibleName=name,Margin=Padding.Empty};
            button.Click+=(_,_)=>fire();return button;
        }
        caption.Controls.Add(title,0,0);
        caption.Controls.Add(ActionButton("−","Свернуть",()=>WindowState=FormWindowState.Minimized),1,0);
        var exit=ActionButton("×","Закрыть",Close);
        caption.Controls.Add(exit,2,0);
        var failed=new Label{Dock=DockStyle.Fill,Padding=new Padding(28),TextAlign=ContentAlignment.MiddleCenter,
            ForeColor=Color.FromArgb(234,227,210),BackColor=Color.FromArgb(13,15,18),
            Text="Не удалось открыть интерфейс. Установите Microsoft Edge WebView2 Runtime x64 и перезапустите лаунчер.\n\n"+error};
        surface.Controls.Add(caption,0,0);surface.Controls.Add(failed,0,1);
        Controls.Add(surface);surface.BringToFront();exit.Focus();
    }
    private void StopApprovedWeb() {
        webStateTimer.Stop();webStateTimer.Dispose();webReady=false;
        approvedWeb=null;
    }

    private async Task LoadWebCharacters() {
        if(closing||buildingWebSlots||approvedWeb==null)return;
        buildingWebSlots=true;
        var snapshot=config;
        try {
            var data=await Task.Run(()=>{
                uint active=LanStage.ActiveUser();
                var accounts=CharacterSaveStore.Accounts();
                string? id=active!=0?(76561197960265728UL+active).ToString(CultureInfo.InvariantCulture):
                    accounts.Length==1?accounts[0]:null;
                if(id is null||!accounts.Contains(id,StringComparer.Ordinal))return (Slots:Array.Empty<object>(),Hero:(object?)null,ActiveSlot:(string?)null,ConfirmedMain:false,BossStats:(RecognizedBosses.Result?)null);
                var preferred=CoopSaveImport.ActiveSlot(snapshot)??"sl2";
                var slots=new List<object>();object? chosen=null,marked=null;
                RecognizedBosses.Result? bossStats=null;
                var history=CharacterProvenance.Load(id);
                foreach(var slot in CharacterSaveStore.Inventory(id)) {
                    lifetime.Token.ThrowIfCancellationRequested();
                    CharacterSaveFormat.Entry[] entries=[];
                    string? note=null;
                    if(slot.Changed.HasValue)try{entries=CharacterSaveFormat.Read(slot.Path);}
                    catch(Exception e) when(ContentScan.Recoverable(e)){note="Сохранение не распознано. Этот файл не изменён.";}
                    var heroes=entries.Where(x=>x.Active).Select(x=>{
                        string? className=null,digest=null;
                        bool mainHero=false;
                        try{
                            var details=CharacterStatPreview.Read(slot.Path,x.Index);
                            mainHero=CharacterProvenance.IsMain(snapshot.MainHero,id,slot.Slot,details,entries);
                            if(slot.Slot is "sl2" or "co2" or "voice")className=new VanillaStatBudget(details).ClassName;
                        }catch(Exception e) when(ContentScan.Recoverable(e)){}
                        if(history.Length>0)try{digest=CharacterProvenance.VerifiedDigest(slot.Path,x.Index);}
                        catch(Exception e) when(ContentScan.Recoverable(e)){}
                        var source=CharacterProvenance.Describe(history,slot.Slot,digest);
                        string transferHint=slot.Slot is "err" or "errcoop" or "errlocal"
                            ?"Для обычных режимов предметы и классы ERR не конвертируются."
                            :"Совместимость проверяется перед записью.";
                        var displayed=new {slot=slot.Slot,index=x.Index,name=x.Name,level=x.Level,seconds=x.Seconds,className,mainHero,
                            originLabel=source.OriginLabel,historyLabels=source.HistoryLabels,transferHint,
                            time=$"{x.Seconds/3600} ч {x.Seconds%3600/60:00} мин"};
                        if(mainHero&&slot.Slot==snapshot.MainHero?.Slot)marked=displayed;
                        return displayed;
                    }).ToArray();
                    string[] transferTargets=CharacterSaveStore.Slots.Where(target=>CharacterSaveStore.CanTransferHero(slot.Slot,target)).ToArray();
                    slots.Add(new{slot=slot.Slot,name=CharacterSaveStore.Title(slot.Slot),changed=slot.Changed?.ToLocalTime().ToString("g",CultureInfo.CurrentCulture),heroes,note,transferTargets});
                    if(slot.Slot==preferred){
                        if(heroes.FirstOrDefault() is {} hero)chosen=hero;
                        bossStats=RecognizedBosses.Read(slot.Path,slot.Slot,entries);
                    }
                }
                return (Slots:slots.ToArray(),Hero:snapshot.SyncModSaves?marked??chosen:chosen,ActiveSlot:(string?)preferred,ConfirmedMain:marked is not null,BossStats:bossStats);
            },lifetime.Token);
            if(!closing&&approvedWeb is not null){webSlots=data.Slots;webHero=data.Hero;activeCharacterSlot=data.ActiveSlot;confirmedMainHero=data.ConfirmedMain;webBossStats=data.BossStats;PublishWeb(force:true);}
        }catch(OperationCanceledException){}
        catch(Exception e) when(ContentScan.Recoverable(e)) {
            if(!closing)approvedWeb?.Publish("toast","Не удалось прочитать список сохранений.");
        }finally{buildingWebSlots=false;}
    }

    private bool Has(Mods mod)=>config.Enabled.HasFlag(mod);
    private void PublishWeb(bool force=false) {
        if(closing||!webReady||approvedWeb is not {IsDisposed:false,Visible:true,EconomyPaused:false} host)return;
        var d=CurrentLaunch();
        var room=net.RoomSignal;
        var seen=lanDiscovery?.Snapshot()??default;
        CheckConnectionSound(Has(Mods.Coop)&&((d.Transport==LaunchTransport.EasyTier&&room.Ready)||
            (d.Transport==LaunchTransport.Lan&&seen.Count>0)));
        string? actual=net.EasyTierSelected?"tier":d.Transport==LaunchTransport.Lan?"lan":null;
        var currentScene=ThemeState();
        var edge=EdgeColor(currentScene);
        if(BackColor!=edge)BackColor=edge;
        var state=new {
            components=webDependencies,discovering=discoveryCancellation!=null,discoverySummary,
            mods=new{err=Has(Mods.Reforged),coop=Has(Mods.Coop),voice=Has(Mods.Voice),quest=Has(Mods.Quest),fps=Has(Mods.Fps)},
            build=config.FilesMode==BuildFiles.Original?"original":"adapted",
            source=config.ErrCoopSource switch{ErrCoopSource.InsideReforged=>"err",ErrCoopSource.External=>"ext",_=>"auto"},
            backgroundEconomy=config.BackgroundGameEconomy,backgroundEconomyStatus,skipIntroLogos=config.SkipIntroLogos,
            bossStats=webBossStats,
            running=knownGameRunning,busy,maximized=WindowState==FormWindowState.Maximized,transport=actual??webTransport??"tier",
            network=d.Network.Tone switch{CardNetworkTone.Connected=>"ready",CardNetworkTone.Waiting=>"search",CardNetworkTone.Missing=>"missing",_=>"idle"},
            questShareConsent,launchSteps=lastTrace?.Steps?.Read().Select(row=>new{label=row.Label,state=row.State}).ToArray(),
            canConfirmCoopWorld=lastTrace?.Steps?.CanConfirm==true&&knownGameRunning,
            status=statusText,netStatus=d.Network.Text,netDetail=net.WebStatus,
            compatibility=net.WebCompatibility,coopStatus=net.WebCoopStatus,moon=config.AshTheme,hints=config.WebHints,compact=config.WebCompact,
            voiceEdition=(config.SelectedVoiceEdition??ShimonDefault(config)) switch {VoiceEdition.Dub=>"dub",VoiceEdition.VoiceOver=>"voiceover",_=>null},
            fpsPreset=config.FpsCap switch{0=>"auto",60=>"60",_=>null},playTime=clock.Display,playStats=clock.Snapshot(),
            peerCount=d.Transport==LaunchTransport.EasyTier?room.Peers:d.Transport==LaunchTransport.Lan?seen.Count:0,
            ping=d.Transport==LaunchTransport.EasyTier?room.Ping:null,
            nickname=net.WebNickname,roomLink=net.WebRoomLink,networkFriends=net.WebFriends,networkPlayers=net.WebFriendCandidates,
            lanDiscoveryEnabled=config.LanDiscoveryEnabled,lanHosting=config.LanHosting,lanDirectPeer=config.LanDirectPeer,
            hero=webHero,characterSlots=webSlots,activeCharacterSlot,saveSync=config.SyncModSaves,
            widgetCaps=new{fps=true,ping=true,quests=true},
            overlay=config.OverlayEnabled,overlayKey=config.OverlayUseInsert?"Insert":"Shift + F2",
            overlayRight=config.OverlayRight,overlayOpacity=config.OverlayOpacity,overlayQuests=config.OverlayQuests,assetCapability="local",
            theme=ThemeMode,themeState=currentScene,themePhotoUri,startupAnimation=config.StartupAnimation,
            panelOpacity=AppearancePolicy.PanelOpacity(config.PanelOpacity),wallpaperOpacity=AppearancePolicy.WallpaperOpacity(config.WallpaperOpacity),
            uiSounds=config.UiSounds,uiSoundVolume=InterfaceAudioPcm.Volume(config.UiSoundVolume),uiSoundPack=InterfaceAudio.NormalizePack(config.UiSoundPack),
            questProgressEnabled=true,mainHeroStatus=PrincipalSaveSync.Status(config.SyncModSaves,config.MainHero,confirmedMainHero),
            paths=WebPaths(),updatesAvailable=WebUpdatePin.Value,autoLauncherUpdates=config.AutoLauncherUpdates,
            availableLauncherUpdate=availableLauncherUpdate?.ToString(3),autoUpdateStatus,fullLauncherInstallerAvailable=fullLauncherInstaller is not null,buildVersion=LauncherUpdate.CurrentVersion.ToString(3),revision=LauncherUpdate.CurrentVersion.Major,lanRulesStatus
        };
        string sig=JsonSerializer.Serialize(state);
        if(force||sig!=lastWebState){lastWebState=sig;host.Publish("state",state);}
    }

    private bool WebLocked()=>closing||busy||GameActiveForInput();
    private async Task DispatchWebCommand(string action,JsonElement message) {
        if(closing)return;
        string String(string key,int max=180){
            if(message.ValueKind!=JsonValueKind.Object||!message.TryGetProperty(key,out var x)||x.ValueKind!=JsonValueKind.String)return "";
            string val=x.GetString()??"";
            return val.Length<=max&&!val.Any(char.IsControl)?val:"";
        }
        bool Boolean(string key,out bool val){
            val=false;
            if(message.ValueKind!=JsonValueKind.Object||!message.TryGetProperty(key,out var x)||x.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return false;
            val=x.GetBoolean();return true;
        }
        string a=String("arg"),value=String("value",action is "browse-path" or "set-path" or "choose-path" or "update-local"?4096:180);
        try {
            if(action=="scan-cancel"){discoveryCancellation?.Cancel();return;}
            if(action is "ui-tap" or "ui-hover" or "ui-tab" or "ui-modal") {
                PlayInterfaceSound(action switch {
                    "ui-hover"=>InterfaceCue.Hover,"ui-tab"=>InterfaceCue.Tab,"ui-modal"=>InterfaceCue.Modal,_=>InterfaceCue.Tap
                });
                return;
            }
            if(action=="ui-startup") {
                if(webReady&&config.StartupAnimation&&!startupCuePlayed) {
                    startupCuePlayed=true;
                    PlayInterfaceSound(InterfaceCue.Startup);
                }
                return;
            }
            if(action is "components-status"){await WebCheckDependencies();return;}
            if(action is "components-cancel"){dependencyCancellation?.Cancel();return;}
            if(action is "components-install"){await WebInstallDependencies(a);return;}
            if(action is "init"){if(!dependencyProbeStarted){dependencyProbeStarted=true;_ = WebCheckDependencies();}PublishWeb(force:true);if(webPromptDisplay is {} prompt)approvedWeb?.Publish("confirm",prompt);return;}
            if(action=="confirm-answer") {
                int candidate=0;
                if(message.TryGetProperty("value",out var opt)&&opt.ValueKind==JsonValueKind.Number&&!opt.TryGetInt32(out candidate))return;
                webPrompt?.TrySetResult(a=="accept"&&candidate is >=0 and <100?candidate:-1);return;
            }
            if(webPrompt!=null&&action is not ("close" or "minimize" or "maximize" or "window-drag"))return;
            if(action=="paths"){approvedWeb?.Publish("paths",WebPaths());return;}
            if(action=="notice-copy"){if(webNotice is {Length:>0} notice)Clipboard.SetText(notice);return;}
            if(action is "minimize"){WindowState=FormWindowState.Minimized;return;}
            if(action is "maximize"){ToggleWindowMaximize();PublishWeb(force:true);return;}
            if(action is "window-drag"){if(webReady)DragWindowFromWeb(config.WebCompact||a=="showcase");return;}
            if(action is "close"){Close();return;}
            if(action=="quest-share"){if(Boolean("value",out bool questShare))SetQuestShare(questShare);return;}
            if(action is "confirm-coop-world"){
                if(lastTrace?.Steps?.CanConfirm==true&&GameLauncher.GameRunning()){
                    lastTrace.MarkStep(4);
                    clock.Sample(true,PlayMode());
                }
                return;
            }
            if(action is "diagnostics"){
                var c=config;var trace=lastTrace;
                var report=await Task.Run(()=>LaunchDiagnostics.Report(c,trace,lifetime.Token),lifetime.Token);
                NoticeWeb("Диагностика запуска",report,true);return;
            }
            if(action is "save-history"){await WebSaveHistory();return;}
            if(action is "character-slots"){await LoadWebCharacters();return;}
            if(action is "quest-catalog"){
                var book=await Task.Run(QuestLogReference.Read,lifetime.Token);
                if(!closing)approvedWeb?.Publish("quest-catalog",book.Select(q=>new{title=q.Title,stages=q.Stages.Select(x=>new{title=x.Title,details=x.Details}).ToArray()}).ToArray());
                return;
            }
            if(action is "quest-progress"&&message.TryGetProperty("value",out var stageIndex)&&stageIndex.ValueKind==JsonValueKind.Number&&
                stageIndex.TryGetInt32(out int chosenIndex)&&chosenIndex is >=1 and <=10){
                await ShowWebQuestProgress(a,chosenIndex);return;
            }
            if(action is "character-stats"&&message.TryGetProperty("value",out var number)&&number.ValueKind==JsonValueKind.Number&&
                number.TryGetInt32(out int index)&&index is >=1 and <=10){
                await ShowWebCharacterStats(a,index);return;
            }
            if(action is "net-copy") {
                if(net.WebRoomLink is {Length:>0} link){Clipboard.SetText(link);approvedWeb?.Publish("toast","Приглашение скопировано.");}
                return;
            }
            if(action is "stop"){approvedWeb?.Publish("toast","Закройте Elden Ring через меню игры.");return;}
            if(WebLocked()){approvedWeb?.Publish("toast",GameActiveForInput()?LauncherShortcuts.GameBlocked:LauncherShortcuts.BusyBlocked);return;}
            switch(action){
                case "open-path":WebOpenPath(a);break;
                case "theme":SelectTheme(value);break;
                case "skip-intro-logos" when Boolean("value",out bool skipIntro):
                    Commit(config with{SkipIntroLogos=skipIntro});break;
                case "ui-sound-pack":
                    if((value is InterfaceAudio.Relic or InterfaceAudio.Parchment)&&value!=config.UiSoundPack){
                        var audioConfig=config with {UiSoundPack=value};
                        ConfigStore.Save(audioConfig);config=audioConfig;
                        interfaceAudio.Stop();
                    }
                    break;
                case "ui-volume":
                    if(message.TryGetProperty("value",out var gain)&&gain.ValueKind==JsonValueKind.Number&&
                       gain.TryGetInt32(out int volume)&&volume is >=0 and <=100) {
                        var volumeConfig=config with {UiSoundVolume=volume};
                        ConfigStore.Save(volumeConfig);config=volumeConfig;
                        interfaceAudio.Stop();
                    }
                    break;
                case "panel-opacity":
                    if(message.TryGetProperty("value",out var glass)&&glass.ValueKind==JsonValueKind.Number&&
                       glass.TryGetInt32(out int opacity)&&AppearancePolicy.IsPanelOpacity(opacity)&&opacity!=config.PanelOpacity){
                        var appearance=config with {PanelOpacity=opacity};
                        ConfigStore.Save(appearance);config=appearance;
                    }
                    break;
                case "wallpaper-opacity":
                    if(message.TryGetProperty("value",out var wallpaperOpacity)&&wallpaperOpacity.ValueKind==JsonValueKind.Number&&
                       wallpaperOpacity.TryGetInt32(out int wallpaper)&&AppearancePolicy.IsWallpaperOpacity(wallpaper)&&wallpaper!=config.WallpaperOpacity) {
                        var appearance=config with {WallpaperOpacity=wallpaper};
                        ConfigStore.Save(appearance);config=appearance;
                    }
                    break;
                case "ui-preview":
                    var cue=a switch {
                        "tap"=>InterfaceCue.Tap,"startup"=>InterfaceCue.Startup,"confirm"=>InterfaceCue.Confirm,
                        "hover"=>InterfaceCue.Hover,"tab"=>InterfaceCue.Tab,"modal"=>InterfaceCue.Modal,_=>(InterfaceCue?)null
                    };
                    if(cue is {} sample)PlayInterfaceSound(sample);
                    break;
                case "theme-photo":await ChooseThemePhoto();break;
                case "theme-photo-clear":ClearThemePhoto();break;
                case "desktop-shortcut":approvedWeb?.Publish("toast",LauncherShellShortcuts.CreateDesktop());break;
                case "start-shortcut":approvedWeb?.Publish("toast",LauncherShellShortcuts.CreateStart());break;
                case "taskbar-pin":approvedWeb?.Publish("toast",LauncherShellShortcuts.ShowTaskbarPinInstructions(this));break;
                case "pick-path":
                    if(PathKey(a))await WebBrowsePath(a,WebPaths().GetValueOrDefault(a) is string w&&Directory.Exists(w)?w:"");
                    break;
                case "browse-path":await WebBrowsePath(a,value);break;
                case "set-path":await WebChoosePath(a,value);break;
                case "choose-path":await WebChoosePath(a,value,true);break;
                case "scan-mods":await Scan(allLocalDrives:true);approvedWeb?.Publish("paths",WebPaths());break;
                case "adapt":await Adapt();break;
                case "tray-start":if(!GameLauncher.GameRunning())LauncherTray.Start();break;
                case "update-local":await WebUpdate(false,value);break;
                case "update-github":await WebUpdate(true,"");break;
                case "update-full":OpenFullLauncherInstaller();break;
                case "background-economy" when Boolean("value",out bool lower)&&!WebLocked():
                    var nextEconomy=config with {BackgroundGameEconomy=lower};
                    ConfigStore.Save(nextEconomy);config=nextEconomy;
                    backgroundEconomyStatus=lower?"Включено для подтверждённого одиночного запуска.":"Выключено.";
                    break;
                case "update-auto" when Boolean("value",out bool automatic):SetLauncherAutoUpdate(automatic);break;
                case "lan-copy":WebLanInvite(true,"");break;
                case "lan-invite":
                    if(net.EasyTierSelected)await net.WebDisconnect();
                    WebLanInvite(false,value);break;
                case "save-transfer":await WebTransfer(a,value);break;
                case "stat.apply":
                    if(message.TryGetProperty("index",out var statIndex)&&statIndex.TryGetInt32(out int editedIndex)&&
                       message.TryGetProperty("values",out var values)&&values.ValueKind==JsonValueKind.Array)
                        await WebApplyStats(String("source",16),editedIndex,String("token",64),values.EnumerateArray().Select(v=>v.GetInt32()).ToArray());
                    break;
                case "main-hero":
                    if(message.TryGetProperty("value",out var favorite)&&favorite.ValueKind==JsonValueKind.Number&&
                       favorite.TryGetInt32(out int favoriteIndex)&&favoriteIndex is >=1 and <=10)
                        await WebMainHero(a,favoriteIndex);
                    break;
                case "hero.transfer":
                    if(message.TryGetProperty("index",out var selected)&&selected.ValueKind==JsonValueKind.Number&&
                       selected.TryGetInt32(out int heroIndex)&&heroIndex is >=1 and <=10)
                        await WebTransferHero(String("source",16),String("target",16),heroIndex);
                    break;
                case "save-restore":
                    if(message.TryGetProperty("value",out var bi)&&bi.ValueKind==JsonValueKind.Number&&bi.TryGetInt32(out int backupIndex))
                        await WebRestore(a,backupIndex);
                    break;
                case "play":
                    if(webTransport=="lan"&&Has(Mods.Coop)&&CurrentLaunch().Transport!=LaunchTransport.Lan)
                        throw new IOException("Офлайн LAN: второй ПК пока не подтверждён. Подключитесь в разделе «Сеть и кооп». Переход на Steam не выполнен.");
                    await Play();break;
                case "solo":await SwitchSolo();break;
                case "mod" when Boolean("value",out bool on):
                    var flag=a switch{"err"=>Mods.Reforged,"coop"=>Mods.Coop,"voice"=>Mods.Voice,"quest"=>Mods.Quest,"fps"=>Mods.Fps,_=>Mods.None};
                    if(flag!=Mods.None)SetMod(flag,on);
                    break;
                case "build" when value is "adapted" or "original":
                    Commit(config with {FilesMode=value=="adapted"?BuildFiles.Adapted:BuildFiles.Original});break;
                case "ui-pref" when Boolean("value",out bool preference):
                    var next=a switch{"moon"=>config with {AshTheme=preference},"hints"=>config with {WebHints=preference},
                        "compact"=>config with {WebCompact=preference},"startup"=>config with {StartupAnimation=preference},"sounds"=>config with {UiSounds=preference},_=>config};
                    if(!ReferenceEquals(next,config)){ConfigStore.Save(next);config=next;if(!config.UiSounds)interfaceAudio.Stop();}
                    break;
                case "coop-password":await WebCoopPassword(value,a=="generate");break;
                case "net-check":
                    await net.WebCheckCompatibility(()=>AskWeb("Проверить сборку Co-op",
                        "Сверить файлы и подтверждение пароля с текущими участниками? Подтверждение передаётся по защищённому служебному каналу EasyTier Game.") );
                    break;
                case "save-delete-character":
                    if(message.TryGetProperty("value",out var row)&&row.ValueKind==JsonValueKind.Number&&row.TryGetInt32(out int characterIndex))
                        await WebDeleteCharacter(a,characterIndex);
                    break;
                case "source":
                    if(value is "ext" or "err" or "auto")
                        Commit(config with{ErrCoopSource=value=="err"?ErrCoopSource.InsideReforged:value=="ext"?ErrCoopSource.External:ErrCoopSource.Automatic});
                    break;
                case "transport":
                    if(value is not ("lan" or "tier"))break;
                    webTransport=value;
                    if(value=="lan") {
                        if(net.EasyTierSelected)await net.WebDisconnect();
                        if(!config.LanDiscoveryEnabled)SetLan(true,config.LanHosting);
                    }
                    else if(config.LanDiscoveryEnabled)SetLan(false,false);
                    break;
                case "net-create":webTransport="tier";await net.WebCreate();break;
                case "net-join" when value.Length>0:webTransport="tier";await net.WebJoin(value);break;
                case "friend-save" when Has(Mods.Coop)&&webTransport!="lan":
                    net.WebSaveFriend(a);break;
                case "friend-remove" when Has(Mods.Coop)&&webTransport!="lan":
                    net.WebRemoveFriend(a);break;
                case "friend-join" when Has(Mods.Coop)&&webTransport!="lan":
                    await net.WebJoinFriend(a);break;
                case "net-leave":await net.WebDisconnect();break;
                case "net-nickname" when value.Length>0:net.WebNicknameSet(value);break;
                case "lan-auto" when Boolean("value",out bool scan):SetLan(scan,config.LanHosting);break;
                case "lan-role" when value is "host" or "guest":SetLan(config.LanDiscoveryEnabled,value=="host");break;
                case "lan-ip":
                    if(value.Length>0&&(!IPAddress.TryParse(value,out var ip)||!WifiLanProbe.Private(ip)))
                        throw new IOException("Укажите частный IPv4 второго ПК.");
                    lanGuestInvite=null;lanRulesReceived=default;
                    Commit(config with{LanDirectPeer=value.Length==0?null:value});
                    break;
                case "sync":net.SendGamePassword();break;
                case "overlay":SaveWebOverlay(a,message,value);break;
                case "save-sync" when Boolean("value",out bool unified):
                    if(unified&&await AskWeb("Единый герой во всех режимах",
                        "Синхронизировать только назначенного героя в связанных .co2/.voice, если другая копия новее? Остальные ячейки и Steam не меняются. Перед записью создаётся бэкап.")<0)break;
                    if(!WebLocked()){Commit(config with{SyncModSaves=unified});await LoadWebCharacters();}break;
                case "mod-folder":
                    if(PathKey(a))await WebBrowsePath(a,WebPaths().GetValueOrDefault(a) is string m&&Directory.Exists(m)?m:"");
                    break;
                case "fps-preset" when value is "auto" or "60":SelectScreenFps(value=="auto");break;
                case "voice-edition" when value is "dub" or "voiceover":VoiceEditionChanged(value=="dub"?VoiceEdition.Dub:VoiceEdition.VoiceOver);break;
            }
        }catch(OperationCanceledException){}
        catch(Exception e) when(ContentScan.Recoverable(e)||e is InvalidOperationException or System.ComponentModel.Win32Exception or InvalidDataException or System.Net.Http.HttpRequestException or System.Security.Cryptography.CryptographicException or JsonException or KeyNotFoundException) {
            if(!closing)approvedWeb?.Publish("toast",e.Message);
        }finally{PublishWeb(force:true);}
    }
    private async Task ShowWebQuestProgress(string slot,int index) {
        if(!CharacterSaveStore.Slots.Contains(slot,StringComparer.Ordinal))return;
        var id=WebAccount();
        var path=CharacterSaveStore.Inventory(id).Single(x=>x.Slot==slot).Path;
        var report=await Task.Run(()=>{
            try{return CharacterQuestProgress.Inspect(path,index,slot);}
            catch(Exception e) when(ContentScan.Recoverable(e)){
                return new CharacterQuestProgress.ReadResult(CharacterQuestProgress.Reference(),"unverified-layout",
                    "Нет подтверждённых флагов прогресса. Ниже справочник, а не прогресс героя.");
            }
        },lifetime.Token);
        if(!closing)approvedWeb?.Publish("quest-progress",new{slot,index,quests=report.Quests,evidence=report.Evidence,reason=report.Reason});
    }
    private async Task ShowWebCharacterStats(string slot,int index) {
        if(!CharacterSaveStore.Slots.Contains(slot,StringComparer.Ordinal))return;
        string id=WebAccount();
        var data=await Task.Run(()=>{
            var file=CharacterSaveStore.Inventory(id).Single(x=>x.Slot==slot);
            var hero=CharacterStatPreview.Read(file.Path,index);
            var caps=CharacterStatCapabilities.From(slot,hero);
            string? token=null;
            string reason=caps.Reason;
            if(slot is "co2" or "voice"&&caps.Minimum!=null) {
                try{
                    token=CharacterSaveStore.StatEditToken(id,slot,hero);
                    reason="Пять характеристик доступны для записи. Жизненная сила, Интеллект и Стойкость защищены: пересчёт HP, FP и выносливости пока не подтверждён.";
                }catch(Exception e) when(ContentScan.Recoverable(e)){
                    reason="Только просмотр: "+e.Message;
                }
            }
            return new{slot,index,name=hero.Name,level=hero.Level,archetype=hero.Archetype,values=hero.Values,
                minimum=caps.Minimum,className=caps.ClassName,writable=token!=null,token,
                editableIndices=token!=null?new[]{3,4,5,6,7}:Array.Empty<int>(),reason};
        },lifetime.Token);
        if(!closing){
            webStatEdit=data.token is {} current?(id,slot,index,current):null;
            approvedWeb?.Publish("character-stats",data);
        }
    }
    private async Task WebApplyStats(string slot,int index,string token,int[] desired) {
        string id=WebAccount();
        if(webStatEdit!=(id,slot,index,token)||WebLocked())
            throw new IOException("Сначала обновите характеристики выбранного героя.");
        webStatEdit=null;
        await Exclusive("Сохраняю характеристики и создаю бэкап…",async ct=>{
            var preferred=config.SyncModSaves?config.MainHero:null;
            var saved=await Task.Run(()=>{
                string? before=null,path=null;
                CharacterSaveFormat.Entry? entry=null;
                if(preferred is not null&&preferred.Account==id&&PrincipalSaveSync.Supports(slot)&&
                    (preferred.Slot==slot?preferred.Index:preferred.Links?.GetValueOrDefault(slot))==index){
                    try{
                        path=CharacterSaveStore.Inventory(id).Single(x=>x.Slot==slot).Path;
                        var rows=CharacterSaveFormat.Read(path,verifyActive:true);
                        var selected=rows[index-1];
                        var details=CharacterStatPreview.Read(path,index);
                        if(selected.Active&&CharacterProvenance.IsMain(preferred,id,slot,details,rows)) {
                            entry=selected;before=CharacterProvenance.VerifiedDigest(path,index);
                        }
                    }catch(Exception e) when(ContentScan.Recoverable(e)){}
                }
                var result=CharacterSaveStore.SaveStats(id,slot,index,token,desired,ct);
                if(entry is not null&&before==result.Before&&result.Before is {} original&&result.After is {} after) {
                    var marked=PrincipalSaveSync.MarkStatEdit(preferred!,id,slot,index,entry.Seconds,original,after);
                    return (Message:result.Message,Hero:marked==preferred?null:marked);
                }
                return (Message:result.Message,Hero:(PrincipalCharacter?)null);
            },ct);
            string result=saved.Message;
            if(!closing&&saved.Hero is {} updated&&config.SyncModSaves&&config.MainHero==preferred) {
                try{
                    var next=config with{MainHero=updated};ConfigStore.Save(next);config=next;
                    result+=" Правка ГГ подхватится в связанном режиме, если его сейв не менялся.";
                }catch(Exception e) when(ContentScan.Recoverable(e)){result+=" Метку синхронизации сохранить не удалось.";}
            }
            approvedWeb?.Publish("toast",result);
            PlayInterfaceSound(InterfaceCue.Confirm);
            await LoadWebCharacters();
            await ShowWebCharacterStats(slot,index);
        },refresh:false);
    }
    private void SaveWebOverlay(string key,JsonElement message,string text){
        var next=config;
        if(key=="enabled"&&message.TryGetProperty("value",out var a)&&a.ValueKind is JsonValueKind.True or JsonValueKind.False)
            next=next with{OverlayEnabled=a.GetBoolean()};
        if(key=="quests"&&message.TryGetProperty("value",out var q)&&q.ValueKind is JsonValueKind.True or JsonValueKind.False)
            next=next with{OverlayQuests=q.GetBoolean()};
        if(key=="right"&&message.TryGetProperty("value",out var b)&&b.ValueKind is JsonValueKind.True or JsonValueKind.False)
            next=next with{OverlayRight=b.GetBoolean()};
        if(key=="key"&&text is "Shift + F2" or "Insert")next=next with{OverlayUseInsert=text=="Insert"};
        if(key=="opacity"&&message.TryGetProperty("value",out var c)&&c.ValueKind==JsonValueKind.Number&&c.TryGetInt32(out int n)&&n is >=35 and <=100)
            next=next with{OverlayOpacity=n};
        if(next==config)return;
        ConfigStore.Save(next);config=next;overlay.Options(config);
    }
}
