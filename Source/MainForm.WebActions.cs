using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace EldenRingLauncher;

internal sealed partial class MainForm {
    private TaskCompletionSource<int>? webPrompt;
    private object? webPromptDisplay;
    private string? webNotice;
    private CharacterSaveStore.History[] webBackups=[];
    private string? webBackupAccount;
    private static Component? WebComponent(string key)=>key switch {
        "game"=>Component.Game,"err"=>Component.Reforged,"coop"=>Component.Coop,
        "voice"=>Component.Voice,"quest"=>Component.Quest,"fps"=>Component.Fps,_=>null
    };
    private static bool PathKey(string key)=>key=="mods"||WebComponent(key)!=null;
    private IEnumerable<DriveInfo> WebDrives()=>DriveInfo.GetDrives().Where(x=>x.DriveType is DriveType.Fixed or DriveType.Removable);
    private Dictionary<string,string?> WebPaths()=>new(StringComparer.Ordinal) {
        ["game"]=config.Game,["mods"]=config.Root,["err"]=config.Reforged,
        ["coop"]=ModScanner.EffectiveCoop(config)??config.Coop,["voice"]=config.Voice,
        ["quest"]=config.QuestPathSelected?QuestPathImport.Target:config.Quest,["fps"]=config.Fps,
        ["adaptation"]=Path.Combine(Workspace.Root,"_adapted_build"),["saves"]=CoopSaveImport.SavesRoot
    };
    private void WebOpenPath(string key) {
        if(key is not ("game" or "mods" or "adaptation" or "saves"))return;
        if(!WebPaths().TryGetValue(key,out var path)||path is null)
            throw new IOException("Сначала укажите папку в параметрах.");
        Disk.Check(path);
        if(!Directory.Exists(path))throw new IOException("Папка ещё не создана или недоступна: "+path);
        Process.Start(new ProcessStartInfo {FileName=path,UseShellExecute=true})?.Dispose();
    }
    private async Task WebBrowsePath(string key,string requested) {
        if(!PathKey(key))return;
        var response=await Task.Run(()=>{
            if(requested.Length==0){
                var drives=WebDrives().Select(d=>new{name=d.Name,path=d.RootDirectory.FullName}).ToArray();
                return new {key,current="",parent=(string?)null,items=drives,truncated=false};
            }
            string path=Disk.Full(requested);
            Disk.Check(path);
            if(!Directory.Exists(path))throw new IOException("Папка не найдена: "+path);
            var results=Directory.EnumerateDirectories(path,"*",new EnumerationOptions {
                AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.System,IgnoreInaccessible=true
            }).Take(301).Select(x=>new{name=Path.GetFileName(x),path=x}).OrderBy(x=>x.name,StringComparer.CurrentCultureIgnoreCase).ToArray();
            return new {key,current=path,parent=(string?)(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path))??""),items=results.Take(300).ToArray(),truncated=results.Length>300};
        },lifetime.Token);
        if(!closing)approvedWeb?.Publish("path-picker",response);
    }
    private async Task WebChoosePath(string key,string raw,bool exactChoice=false) {
        if(!PathKey(key)||raw.Length==0)return;
        var path=Disk.Full(raw);
        Disk.Check(path);
        if(!Directory.Exists(path))throw new IOException("Папка не найдена: "+path);
        if(key=="mods") {
            Commit(config with {Root=path});
            await Scan();
            approvedWeb?.Publish("paths",WebPaths());
            approvedWeb?.Publish("path-saved",new{key,path});
            return;
        }
        var component=WebComponent(key)!.Value;
        await Exclusive("Проверяю папку…",async ct=>{
            var old=config;
            var options=await Task.Run(()=>{
                if(component==Component.Game) {
                    var game=ModScanner.Resolve(component,path,ct);
                    if(game is null)throw new IOException("Не найдена папка Game с eldenring.exe.");
                    return (IReadOnlyList<string>)[game];
                }
                if(component==Component.Voice) {
                    var voices=VoiceEditions.Find(path,ct);
                    if(voices.Count==0)throw new IOException("Озвучка не найдена: нужен звуковой пакет .wem/.bnk, не только текст.");
                    return (IReadOnlyList<string>)voices.Select(x=>x.Path).ToArray();
                }
                return AutoBuilder.ReadOptions(component,path,ct);
            },ct);
            if(options.Count!=1) {
                approvedWeb?.Publish("path-candidates",new{key,root=path,items=options.Take(100).Select(p=>new{name=Path.GetRelativePath(path,p),path=p}).ToArray()});
                return;
            }
            if(exactChoice&&!SignatureIndex.Eq(path,options[0]))throw new IOException("Выбранная папка больше не соответствует найденному варианту.");
            string chosen=options[0];
            var next=await Task.Run(()=>{
                var value=component==Component.Voice?
                    VoiceEditions.Bind(old,old.SelectedVoiceEdition??ShimonDefault(old)??VoiceEdition.Dub,chosen,ct):
                    WithPath(old,component,chosen);
                if(component==Component.Quest)value=value with {QuestPathSelected=false};
                if(component==Component.Coop&&value.Enabled.HasFlag(Mods.Coop)&&value.Mode==LaunchMode.Standard&&
                    !SignatureIndex.Eq(Disk.Child(value.Game,"SeamlessCoop"),chosen))value=value with {Mode=LaunchMode.ModEngine3};
                return ModRecovery.Record(value,ct,component,true);
            },ct);
            if(component==Component.Voice) {
                VoiceAutoSave.Commit(next,ConfigStore.Save);config=next;Fill();
            }else Commit(next);
            approvedWeb?.Publish("paths",WebPaths());
            approvedWeb?.Publish("path-saved",new{key,path=chosen});
            approvedWeb?.Publish("toast","Папка распознана и сохранена.");
        });
    }
    private string WebAccount() {
        var list=CharacterSaveStore.Accounts();
        uint steam=LanStage.ActiveUser();
        string? id=steam!=0?(76561197960265728UL+steam).ToString(CultureInfo.InvariantCulture):
            list.Length==1?list[0]:null;
        if(id is null||!list.Contains(id,StringComparer.Ordinal))
            throw new IOException("Не удалось однозначно определить профиль Steam. Используйте нужный аккаунт в Steam.");
        return id;
    }
    private void NoticeWeb(string title,string text,bool copy=false) {
        webNotice=text;
        approvedWeb?.Publish("notice",new{title,text,copy});
    }
    private async Task<int> AskWeb(string title,string text,string[]? options=null) {
        if(approvedWeb is not {IsDisposed:false} host||closing)return -1;
        if(webPrompt!=null)throw new IOException("Сначала ответьте на открытый вопрос.");
        var prompt=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        webPrompt=prompt;
        var info=new {title,text,options=options??[]};webPromptDisplay=info;
        host.Publish("confirm",info);
        try{return await prompt.Task.WaitAsync(lifetime.Token);}
        finally{webPromptDisplay=null;webPrompt=null;}
    }
    private async Task WebTransfer(string source,string target) {
        if(!CoopSaveImport.AllowedSource(source,target))throw new IOException("Выберите отдельный модовый слот. Steam .sl2 только читается.");
        var id=WebAccount();
        var input=CharacterSaveStore.Inventory(id).Single(x=>x.Slot==source).Path;
        var warning=CoopSaveImport.DropsErrContent(source,target)
            ?"Уникальные предметы Reforged не конвертируются. Снимите их в игре до переноса; совместимость не гарантируется."
            :"Содержимое персонажей и стартовые классы не изменяются.";
        if(await AskWeb("Перенос сохранения",
            $"Скопировать весь .{source} в пустой .{target}? Исходник останется на месте, будет создана резервная копия. {warning}")<0)return;
        if(WebLocked())return;
        await Exclusive("Резервирую и копирую сохранение…",async ct=>{
            await Task.Run(()=>CharacterSaveFormat.Read(input,verifyActive:true),ct);
            var result=await Task.Run(()=>CoopSaveImport.Copy(input,ct,targetExtension:target),ct);
            approvedWeb?.Publish("toast",result.AlreadyCopied?"Идентичный слот уже существует.":"Сохранение импортировано. Исходник сохранён.");PlayInterfaceSound(InterfaceCue.Confirm);
            await LoadWebCharacters();
        },refresh:false);
    }
    private async Task WebMainHero(string slot,int index) {
        if(!config.SyncModSaves)throw new IOException("Включите тумблер ГГ для автопереноса между режимами.");
        if(!CharacterSaveStore.Slots.Skip(1).Contains(slot,StringComparer.Ordinal))
            throw new IOException("Steam .sl2 защищён от записи. Выберите модовое сохранение.");
        string id=WebAccount();
        string path=CharacterSaveStore.Inventory(id).Single(x=>x.Slot==slot).Path;
        var selection=await Task.Run(()=>{
            var entries=CharacterSaveFormat.Read(path,verifyActive:true);
            var entry=entries[index-1];
            if(!entry.Active||entries.Count(e=>e.Active&&e.Name==entry.Name)!=1)
                throw new IOException("Выберите занятую ячейку с уникальным именем в этом сохранении.");
            var hero=CharacterStatPreview.Read(path,index);
            return new PrincipalCharacter(id,slot,index,hero.Name,hero.Archetype,MinSeconds:new(){[slot]=entry.Seconds});
        },lifetime.Token);
        if(closing||WebLocked()||!config.SyncModSaves||id!=WebAccount())return;
        Commit(config with {MainHero=selection});
        await LoadWebCharacters();
        approvedWeb?.Publish("toast","Назначен главный герой: "+selection.Name+". Выбор «Продолжить» остаётся за игрой.");PlayInterfaceSound(InterfaceCue.Confirm);
    }
    private async Task WebTransferHero(string source,string target,int index) {
        if(!CharacterSaveStore.CanTransferHero(source,target))
            throw new IOException("Этот перенос героя не подтверждён для выбранных режимов. Steam .sl2 защищён от записи.");
        string id=WebAccount();
        var input=CharacterSaveStore.Inventory(id).Single(x=>x.Slot==source).Path;
        var character=await Task.Run(()=>CharacterSaveFormat.Read(input,verifyActive:true).Single(e=>e.Index==index),lifetime.Token);
        if(!character.Active)throw new IOException("Выбранная ячейка пуста.");
        if(WebLocked())return;
        await Exclusive("Проверяю совместимость и копирую героя…",async ct=>{
            var result=await Task.Run(()=>CharacterSaveStore.TransferHero(id,source,target,character,0,ct),ct);
            string status=result.Message;
            try{
                await Task.Run(()=>CharacterProvenance.Record(id,result.Digest,source,target));
                if(config.SyncModSaves&&config.MainHero is {} preferred&&preferred.Account==id&&
                   preferred.Name==character.Name&&(source==preferred.Slot?preferred.Index:preferred.Links?.GetValueOrDefault(source))==index&&
                   (preferred.Links?.GetValueOrDefault(target)??0)==0&&PrincipalSaveSync.Supports(target)) {
                    var applied=PrincipalSaveSync.Link(preferred,target,result.DestinationIndex,character.Seconds);
                    var next=config with {MainHero=applied};ConfigStore.Save(next);config=next;
                }
            }
            catch(Exception e) when(ContentScan.Recoverable(e)){status+=" История переноса не сохранилась.";}
            approvedWeb?.Publish("toast",status);PlayInterfaceSound(InterfaceCue.Confirm);
            await LoadWebCharacters();
        },refresh:false);
    }
    private async Task WebDeleteCharacter(string slot,int index) {
        if(slot is not ("co2" or "voice")||index is <1 or >10)
            throw new IOException("Удаление доступно только в поддерживаемых обычных .co2/.voice, не в Steam или Reforged.");
        string id=WebAccount();
        string path=CharacterSaveStore.Inventory(id).Single(x=>x.Slot==slot).Path;
        var character=await Task.Run(()=>CharacterSaveFormat.Read(path,verifyActive:true).Single(e=>e.Index==index),lifetime.Token);
        if(!character.Active)throw new IOException("Ячейка уже пуста.");
        if(await AskWeb("Удалить персонажа?",
            $"Удалить «{character.Name}» из ячейки {index} в .{slot}? Остальные персонажи останутся. Перед удалением будет создана резервная копия.")<0||WebLocked())return;
        await Exclusive("Проверяю сохранение и создаю бэкап…",async ct=>{
            var result=await Task.Run(()=>CharacterSaveStore.DeleteCharacter(id,slot,character,ct),ct);
            approvedWeb?.Publish("toast",result);PlayInterfaceSound(InterfaceCue.Confirm);
            await LoadWebCharacters();
        },refresh:false);
    }
    private async Task WebSaveHistory() {
        var id=WebAccount();
        var found=await Task.Run(()=>CharacterSaveStore.Backups(id),lifetime.Token);
        webBackups=found;webBackupAccount=id;
        approvedWeb?.Publish("save-history",found.Select((x,i)=>new{label=x.Label,slots=x.Slots,index=i}).ToArray());
    }
    private async Task WebRestore(string slot,int index) {
        var id=WebAccount();
        if(id!=webBackupAccount||index<0||index>=webBackups.Length||slot=="sl2"||!webBackups[index].Slots.Contains(slot,StringComparer.Ordinal))
            throw new IOException("Выберите резервную копию модового сейва из этого профиля.");
        string archive=webBackups[index].Archive;
        if(await AskWeb("Восстановление сохранения",
            $"Восстановить весь .{slot}? Текущий модовый файл сначала попадёт в резервную копию.")<0||WebLocked())return;
        await Exclusive("Восстанавливаю копию…",async ct=>{
            await Task.Run(()=>CharacterSaveFormat.Read(Path.Combine(archive,"ER0000."+slot),verifyActive:true),ct);
            string result=await Task.Run(()=>CharacterSaveStore.Restore(id,slot,archive,ct),ct);
            approvedWeb?.Publish("toast",result);PlayInterfaceSound(InterfaceCue.Confirm);
            await LoadWebCharacters();await WebSaveHistory();
        },refresh:false);
    }
    private void WebLanInvite(bool create,string invitation) {
        if(!config.Enabled.HasFlag(Mods.Coop))throw new IOException("Сначала включите Seamless Co-op.");
        if(create) {
            if(!config.LanHosting||!config.LanDiscoveryEnabled)throw new IOException("Включите локальный поиск и роль хоста LAN.");
            var peer=lanDiscovery?.Snapshot().Peer;
            var adapter=peer is null?null:LanStage.NetworkFor(peer);
            var ip=adapter?.Address.Address??AutoLanDiscovery.Interfaces().Select(x=>x.Address.Address).FirstOrDefault()??
                throw new IOException("Не найден физический Wi-Fi/Ethernet.");
            var rules=CoopRuleSync.Read(config,true);
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(rules);
            lanHostInvite??=LanRuleSync.NewInvite();
            Clipboard.SetText("erlan:"+ip+":"+lanHostInvite);
            lanRulesStatus="Пароль: раздача гостям с приглашением";
            approvedWeb?.Publish("toast","LAN-приглашение скопировано.");
        }else {
            var pieces=invitation.Split(':');
            if(pieces.Length!=3||pieces[0]!="erlan"||!System.Net.IPAddress.TryParse(pieces[1],out var ip)||
                LanStage.NetworkFor(ip)==null||!LanRuleSync.TryInvite(pieces[2],out var check))
                throw new IOException("Нужно LAN-приглашение формата erlan:IPv4:ключ для вашей локальной подсети.");
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(check);
            var next=config with{LanDirectPeer=ip.ToString(),LanDiscoveryEnabled=true,LanHosting=false};
            ConfigStore.Save(next);config=next;
            lanGuestInvite=pieces[2];lanHostInvite=null;lanRuleRequest=default;
            lanRulesStatus="LAN: ожидание хоста";
            webTransport="lan";
        }
        DropLanGuard();UpdateAutoLan();RefreshSummary();
    }
    private async Task WebCoopPassword(string requested,bool generate) {
        if(!config.Enabled.HasFlag(Mods.Coop))throw new IOException("Сначала включите Seamless Co-op.");
        if(!generate&&!IniDocument.PasswordOk(requested))throw new IOException("Укажите пароль Seamless Co-op. Не используйте основной пароль учётной записи.");
        await Exclusive("Записываю пароль Co-op в активный INI…",async ct=>{
            var selected=config;
            var folder=AutoBuilder.CoopForEditor(selected)??throw new IOException("Сначала укажите папку Seamless Co-op.");
            var password=generate?"ERR-"+Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(10)):requested;
            var updates=new Dictionary<string,string>{{"PASSWORD/cooppassword",password}};
            await Task.Run(()=>{
                ct.ThrowIfCancellationRequested();
                if(GameLauncher.GameRunning())throw new IOException("Сначала закройте Elden Ring.");
                if(selected.Enabled.HasFlag(Mods.Reforged))ErrCoopSettings.Sync(selected,folder,updates,()=>{});
                else new IniDocument(Path.Combine(folder,"ersc_settings.ini")).Save(updates);
            },ct);
            if(generate)Clipboard.SetText(password);
            approvedWeb?.Publish("toast",generate?"Пароль создан, сохранён и скопирован.":"Пароль сохранён. Повторите проверку сборки на обоих ПК.");PlayInterfaceSound(InterfaceCue.Confirm);
        },refresh:false);
    }

    private async Task WebUpdate(bool fromGitHub,string path) {
        if(manualLauncherUpdate||WebLocked())return;
        manualLauncherUpdate=true;
        try{await WebUpdateCore(fromGitHub,path);}
        finally{manualLauncherUpdate=false;}
    }

    private async Task WebUpdateCore(bool fromGitHub,string path) {
        if(!WebUpdatePin.Value) {
            string reason="Эта сборка не содержит закреплённого ключа издателя. Автоматическая установка отключена.";
            if(fromGitHub) {
                await Exclusive("Проверяю GitHub Releases…",async ct=>{
                    Version? latest=await LauncherUpdate.LatestVersionAsync(ct);
                    string repoText=latest switch {
                        null=>"В репозитории пока нет опубликованных релизов.",
                        Version n when n>LauncherUpdate.CurrentVersion=>$"На GitHub есть R{n.ToString(3)}.",
                        Version n=>$"Новых ревизий на GitHub нет. Последняя: R{n.ToString(3)}."
                    };
                    NoticeWeb("Обновление лаунчера",repoText+" "+reason);
                },refresh:false);
            }else NoticeWeb("Обновление лаунчера",reason);
            return;
        }
        string? download=null;
        try {
            if(fromGitHub) {
                await Exclusive("Проверяю GitHub Releases…",async ct=>{
                    try{download=await LauncherUpdate.DownloadLatestAsync(ct);}
                    catch(UpdateBaseMismatchException failure){PresentUpdateBaseMismatch(failure);}
                },refresh:false);
                if(download is null)return;
                path=download;
            }else if(path.Length==0)return;
            var details=await Task.Run(()=>LauncherUpdate.InspectLocal(path),lifetime.Token);
            if(await AskWeb("Подписанное обновление",
                $"Версия {details.TargetVersion}. Будет заменён только EXE лаунчера, игра и сохранения не затрагиваются. Лаунчер перезапустится.")<0||WebLocked())return;
            bool prepared=false;
            await Exclusive("Проверяю пакет и передаю его помощнику обновления…",async ct=>{
                await Task.Run(()=>LauncherUpdate.StartWorker(path),ct);
                prepared=true;
            },refresh:false);
            if(prepared&&!closing)Close();
        }catch(UpdateBaseMismatchException failure) {
            string brief=failure.Message+" Этот патч не будет применён. Для полного установщика проверьте обновления на GitHub.";
            NoticeWeb("Нужен полный установщик",brief);
        }finally{
            if(download is not null)try{File.Delete(download);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

}
