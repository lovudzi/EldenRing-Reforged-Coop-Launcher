using System.Security.Cryptography;
using System.Globalization;
using System.Net;
namespace EldenRingLauncher;

internal sealed partial class EasyTierPanel : Panel {
    private readonly TierWorker session=new();
    private readonly RoomChat traffic;
    private readonly CancellationToken ct;
    private readonly Func<LauncherConfig> config;
    private ECDsa? roomSigner;
    private byte[]? ruleChallenge;
    private DateTime lastRuleRequest,ruleReceived;
    private readonly Label rulesStatus=new(){AutoSize=true,Text="Пароль: ожидание комнаты"};
    private string easyTierSummary="EasyTier Game: Не подключено";
    private readonly Label tunnel=new(){AutoSize=true,Text="Туннель: отключён"};
    private readonly Label compatibility=new(){AutoSize=true,Text="Код совместимости: не проверен"};
    private readonly GameButton compare=new(){Text="Проверить и отправить код"};
    private readonly Label coopState=new(){AutoSize=true,Text="Co-op: проверка не запущена"};
    private readonly GameButton acceptKey=new(){Text="Применить пароль хоста",Visible=false};
    private readonly Dictionary<IPAddress,(CoopPreflight.Packet Packet,DateTime At)> pendingChecks=new();
    private readonly Dictionary<IPAddress,(CoopPreflight.Verdict Result,DateTime At,string Nick)> completedChecks=new();
    private CoopSessionProof? checkProof;
    private DateTime optInUntil;
    private RoomPeer? passwordSender;
    private readonly Dictionary<IPAddress,string> peerCodes=new();
    private string? localCode;
    private static readonly TimeSpan CompatibilityLifetime=TimeSpan.FromMinutes(2);
    private DateTime checkedAt;
    private readonly Label status=new(){AutoSize=true,Text="Создайте комнату или введите код друга."};
    private readonly TextBox nickname=new(){Dock=DockStyle.Top,MaxLength=30,PlaceholderText="Как вас увидят друзья"};
    private readonly TextBox invite=new(){Dock=DockStyle.Top,MaxLength=180,PlaceholderText="Вставьте код erroom:…",AccessibleName="Код комнаты"};
    private readonly GameButton create=new(){Text="Создать комнату",Primary=true,MinimumSize=new Size(0,42)};
    private readonly GameButton join=new(){Text="Войти в комнату",MinimumSize=new Size(0,42)};
    private readonly GameButton stop=new(){Text="Выйти из комнаты",Visible=false};
    private readonly GameButton copyCode=new(){Text="Скопировать код ещё раз",Visible=false};
    private readonly ListView roster=new(){View=View.Details,FullRowSelect=true,Height=118,Dock=DockStyle.Top,MultiSelect=false,HideSelection=false};
    private readonly RichTextBox log=new(){Dock=DockStyle.Top,Height=110,ReadOnly=true,DetectUrls=false};
    private readonly TextBox line=new(){Dock=DockStyle.Top,MaxLength=400,PlaceholderText="Сообщение комнате"};
    private readonly GameButton send=new(){Text="Отправить"};
    private readonly GameButton secret=new(){Text="Отправить пароль Seamless Co-op в чат"};
    private readonly GameButton receivedKey=new(){Text="Копировать полученный пароль",Visible=false};
    private readonly GameButton saveFriend=new(){Text="Добавить игрока в друзья"};
    private readonly TableLayoutPanel friends=ThemeControls.Stack();
    private readonly Label noFriends=new(){AutoSize=true,Tag="muted",Text="Выберите игрока в списке выше, чтобы сохранить его."};
    private readonly System.Windows.Forms.Timer timer=new(){Interval=2000};
    private readonly Dictionary<SavedFriend,(Label State,GameButton Join)> friendRows=new();
    private RoomPrefs prefs=new("",[]);
    private RoomCode? room;
    private readonly RoomConnection connection=new();
    private RoomSnapshot view=>connection.View;
    private string? latestPassword;
    private DateTime startedAt;
    private bool processing,checking,finished,chatReady,isHost,coopEnabled;
    private int modeRevision;
    private CancellationTokenSource? coopLifetime;
    private Task? workerStop;
    private readonly System.Windows.Forms.Timer wifiTimer=new(){Interval=3000};
    private int generation;

    private readonly TableLayoutPanel coopOptionsHost=ThemeControls.Stack();
    private readonly Label wifiAddress=new(){AutoSize=true,Text="Wi-Fi IPv4: проверяю…",Font=new Font("Segoe UI Semibold",12)};
    private readonly Label wifiState=new(){AutoSize=true,Text="Это проверка связи ноутбуков, а не LAN-режим игры."};
    private readonly TextBox wifiPeer=new(){Dock=DockStyle.Top,MaxLength=15,PlaceholderText="IPv4 второго ноутбука",AccessibleName="IPv4 второго ноутбука"};
    private readonly GameButton wifiHost=new(){Text="Ждать проверку (45 с)"};
    private readonly GameButton wifiCheck=new(){Text="Проверить связь"};
    private readonly GameButton wifiCopy=new(){Text="Скопировать мой IPv4"};
    private CancellationTokenSource? wifiTask;
    internal event Action? Changed;
    internal bool HasPeers=>!connection.Refreshing&&view.Peers.Count>0;
    internal OverlayPing OverlayLatency()=>view.Ready&&!connection.Refreshing
        ?new("EasyTier Game",view.Peers.Count,view.PersonalPing)
        :new(room is null?"":"EasyTier Game",0,null);
    internal string WebNickname=>nickname.Text;
    internal string WebRoomLink=>isHost?room?.Link??"":"";
    internal string WebStatus=>status.Text;
    internal string WebCompatibility=>compatibility.Text;
    internal string WebCoopStatus=>coopState.Text;
    internal Task WebCheckCompatibility(Func<Task<int>> confirm)=>PreviewCompatibility(confirm);
    internal Task WebCreate()=>TryStart(RoomCode.Create(),true);
    internal Task WebJoin(string link)=>TryJoin(link);
    internal Task WebDisconnect()=>Disconnect();
    internal void WebNicknameSet(string name) {
        if(!RoomCode.ValidNick(name))throw new IOException("Введите ник до 30 символов.");
        if(session.Active)throw new IOException("Изменить ник можно после выхода из комнаты.");
        nickname.Text=name;
        Persist(prefs with {Nick=name});
    }
    internal void FocusNickname()=>nickname.Focus();

    internal EasyTierPanel(CancellationToken token,Func<LauncherConfig> cfg) {
        ct=token;config=cfg;Dock=DockStyle.Fill;
        traffic=new((adapter,peer,message)=>{
            int active=System.Threading.Volatile.Read(ref generation);
            if(message.Type is QuestShareWire.Request or QuestShareWire.Reply&&
                !AllowIncomingQuestPacket(active,peer,message.Type))return;
            try {BeginInvoke((Action)(()=>{
                if(finished||generation!=active||!adapter.Equals(session.Adapter,StringComparison.OrdinalIgnoreCase)||!chatReady||!view.Peers.Any(x=>x.Ip.Equals(peer.Ip)))return;
                if(message.Type is 6 or 7){HandleRuleMessage(peer,message);return;}
                if(message.Type is QuestShareWire.Request or QuestShareWire.Reply) {
                    if(questPeer is {} fence&&QuestBindingAlive(fence)&&fence.Peer.Ip.Equals(peer.Ip)&&fence.Peer.Nick==peer.Nick)
                        QuestPacketReceived?.Invoke(fence,message);
                    return;
                }
                if(message.Type==2){
                    latestPassword=message.Text;passwordSender=peer;
                    string result="пароль получен; сравнение недоступно";
                    try {
                        if(AutoBuilder.CoopForEditor(config()) is string folder) {
                            string? current=new IniDocument(Path.Combine(folder,"ersc_settings.ini")).Get("PASSWORD/cooppassword");
                            if(IniDocument.PasswordOk(current))result=CoopSessionProof.PasswordMatches(current,message.Text)?"пароль совпадает":"пароли различаются";
                        }
                    }catch(Exception e) when(ContentScan.Recoverable(e)){}
                    Append(peer.Nick,result);Sync();
                }
                else if(message.Type==3) {
                    peerCodes[peer.Ip]=message.Text;ShowCompatibility();
                } else if(message.Type is 4 or 5)Try(()=>ReceivePreflight(peer,message));
                else Append(peer.Nick,message.Text);
            }));}catch(InvalidOperationException){}
        });
        var scroll=new Panel{AutoScroll=true,Padding=new Padding(12),Dock=DockStyle.Fill};
        var pane=ThemeControls.Stack();scroll.Controls.Add(pane);Controls.Add(scroll);

        var controls=Section(pane,"EasyTier Game");
        ThemeControls.AddRow(controls,rulesStatus);
        ThemeControls.AddRow(controls,new Label{AutoSize=true,Text="Ваш игровой ник"});
        ThemeControls.AddRow(controls,nickname);
        ThemeControls.AddRow(controls,ThemeControls.ActionRow(create,copyCode,stop));
        ThemeControls.AddRow(controls,invite);
        ThemeControls.AddRow(controls,ThemeControls.ActionRow(join));
        ThemeControls.AddRow(controls,status);ThemeControls.WrapLabel(scroll,status,68);

        ThemeControls.AddRow(controls,tunnel);
        ThemeControls.AddRow(controls,compatibility);ThemeControls.WrapLabel(scroll,compatibility,68);
        ThemeControls.AddRow(controls,ThemeControls.ActionRow(compare));
        ThemeControls.AddRow(controls,coopState);ThemeControls.WrapLabel(scroll,coopState,68);
        compare.Click+=async(_,_)=>await PreviewCompatibility();

        ThemeControls.AddRow(pane,coopOptionsHost);
        var wifi=Section(pane,"Диагностика локального Wi-Fi");
        ThemeControls.AddRow(wifi,wifiAddress);ThemeControls.WrapLabel(scroll,wifiAddress,68);
        ThemeControls.AddRow(wifi,wifiPeer);
        ThemeControls.AddRow(wifi,ThemeControls.ActionRow(wifiCopy,wifiHost,wifiCheck));
        ThemeControls.AddRow(wifi,wifiState);ThemeControls.WrapLabel(scroll,wifiState,68);
        wifiCopy.Click+=(_,_)=>Try(()=>{var local=WifiLanProbe.Find().FirstOrDefault()??throw new IOException("На Wi-Fi нет частного IPv4.");Clipboard.SetText(local.Address.ToString());wifiState.Text="IPv4 скопирован.";});
        wifiHost.Click+=async(_,_)=>await WifiTest(true);
        wifiCheck.Click+=async(_,_)=>await WifiTest(false);
        wifiTimer.Tick+=(_,_)=>RefreshWifi();
        VisibleChanged+=(_,_)=>{if(Visible&&coopEnabled){RefreshWifi();wifiTimer.Start();}else wifiTimer.Stop();};
        Disposed+=(_,_)=>wifiTimer.Dispose();
        wifiAddress.Text="Wi-Fi IPv4: Co-op выключен";

        var playerPane=Section(pane,"Игроки в комнате");
        roster.Columns.Add("Ник игрока");roster.Columns.Add("Тип соединения");roster.Columns.Add("Пинг, мс");
        roster.ClientSizeChanged+=(_,_)=>{
            int w=Math.Max(0,roster.ClientSize.Width-roster.LogicalToDeviceUnits(21));
            roster.Columns[0].Width=w*39/100;roster.Columns[1].Width=w*38/100;
            roster.Columns[2].Width=w-roster.Columns[0].Width-roster.Columns[1].Width;
        };
        ThemeControls.AddRow(playerPane,roster);
        ThemeControls.AddRow(playerPane,ThemeControls.ActionRow(saveFriend));
        var friendsPane=Section(pane,"Друзья");
        ThemeControls.AddRow(friendsPane,noFriends);ThemeControls.AddRow(friendsPane,friends);

        var chat=Section(pane,"Чат комнаты");
        ThemeControls.AddRow(chat,log);ThemeControls.AddRow(chat,line);
        ThemeControls.AddRow(chat,ThemeControls.ActionRow(send,secret,receivedKey,acceptKey));
        var tip=new ToolTip();
        tip.SetToolTip(secret,"Отправляет пароль всем видимым игрокам комнаты. Используйте только среди друзей.");
        Disposed+=(_,_)=>tip.Dispose();
        try {prefs=RoomVault.Load();nickname.Text=prefs.Nick;}
        catch(Exception){status.Text="Не удалось открыть список друзей для этой учётной записи Windows.";}
        nickname.Leave+=(_,_)=>Try(()=>{string n=nickname.Text.Trim();if(RoomCode.ValidNick(n)&&n!=prefs.Nick)Persist(prefs with {Nick=n});});
        create.Click+=async(_,_)=>await TryStart(RoomCode.Create(),true);
        join.Click+=async(_,_)=>{
            if(invite.TextLength==0)Try(()=>{if(Clipboard.ContainsText()) {var text=Clipboard.GetText().Trim();
                if(text.Length<=invite.MaxLength&&text.StartsWith("erroom:",StringComparison.Ordinal))invite.Text=text;}});
            await TryJoin(invite.Text);
        };
        invite.KeyDown+=async(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;await TryJoin(invite.Text);}};
        stop.Click+=async(_,_)=>await Disconnect();
        copyCode.Click+=(_,_)=>Try(CopyLink);
        send.Click+=(_,_)=>Try(SendText);
        line.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Try(SendText);}};
        secret.Click+=(_,_)=>Try(SendGamePassword);
        receivedKey.Click+=(_,_)=>Try(()=>{if(latestPassword!=null){Clipboard.SetText(latestPassword);status.Text="Пароль игры скопирован."; }});
        acceptKey.Click+=(_,_)=>Try(ApplyHostPassword);
        saveFriend.Click+=(_,_)=>Try(SaveFriend);
        roster.SelectedIndexChanged+=(_,_)=>Sync();
        timer.Tick+=async(_,_)=>await Poll();
        RebuildFriends();Sync();
    }

    private void RefreshWifi() {
        if(finished||!coopEnabled||!Visible)return;
        try {
            var addresses=WifiLanProbe.Find();
            wifiAddress.Text=addresses.Count==0?"Wi-Fi IPv4: не найден":
                "Wi-Fi IPv4: "+string.Join(" • ",addresses.Take(4).Select(x=>x.Address+"/"+x.Prefix+
                    (x.IsIphoneRange?" (подсеть как у точки доступа iPhone)":"")));
            wifiCopy.Enabled=addresses.Count!=0;
        }catch(System.Net.NetworkInformation.NetworkInformationException) {
            wifiAddress.Text="Wi-Fi IPv4: Windows не предоставила сведения об адаптере.";
            wifiCopy.Enabled=false;
        }
    }
    private async Task WifiTest(bool receiver) {
        if(receiver&&wifiTask is {} old){old.Cancel();return;}
        if(finished||!coopEnabled||wifiTask!=null)return;
        using var lease=CancellationTokenSource.CreateLinkedTokenSource(ct);
        wifiTask=lease;wifiCheck.Enabled=false;
        try {
            var candidates=WifiLanProbe.Find();
            if(receiver) {
                var local=candidates.FirstOrDefault()??throw new IOException("Нет активного Wi-Fi с локальным IPv4.");
                wifiHost.Text="Отменить ожидание";
                wifiState.Text="Жду 45 секунд на "+local.Address+". На втором ПК введи этот IP и нажми «Проверить связь».";
                var peer=await WifiLanProbe.Listen(local,lease.Token);
                if(!finished)wifiState.Text=peer==null?"Запрос не пришёл. Проверьте сеть и входящий UDP 47585; точка доступа может изолировать клиентов.":
                    "Запрос получен от "+peer+". Тестовый ответ отправлен. Это не проверка игры.";
            } else {
                if(!IPAddress.TryParse(wifiPeer.Text.Trim(),out var peer))throw new IOException("Введи IPv4, показанный на втором ПК.");
                var local=candidates.FirstOrDefault(x=>x.Peer(peer))??throw new IOException("Адрес не в локальной Wi-Fi подсети или совпадает с твоим.");
                wifiHost.Enabled=false;wifiState.Text="Проверяю прямой UDP до "+peer+"…";
                var ms=await WifiLanProbe.Check(local,peer,lease.Token);
                if(!finished)wifiState.Text=ms is double t?$"Прямой UDP доступен: {t:0.#} мс. Это не проверка игры.":
                    "Ответа нет. На втором ПК должно идти ожидание. Возможны изоляция клиентов или блокировка UDP брандмауэром.";
            }
        }catch(OperationCanceledException){if(!finished)wifiState.Text="Проверка отменена.";}
        catch(Exception e) when(e is IOException or System.Net.Sockets.SocketException or System.Net.NetworkInformation.NetworkInformationException){
            if(!finished)wifiState.Text="Проверка Wi-Fi: "+e.Message;
        }finally{
            wifiTask=null;if(!finished){wifiHost.Text="Ждать проверку (45 с)";Sync();}
        }
    }

    private static TableLayoutPanel Section(TableLayoutPanel pane,string heading) {
        var frame=new AccentFrame();var body=ThemeControls.Stack();frame.Controls.Add(body);
        ThemeControls.AddRow(body,new Label{Text=heading,AutoSize=true,Tag="accent",Font=new Font("Segoe UI Semibold",13)});
        ThemeControls.AddRow(pane,frame);return body;
    }
    private void Try(Action action) {
        try{action();}catch(Exception e){if(!finished)status.Text=e.Message;}
    }
    private void Persist(RoomPrefs next){RoomVault.Save(next);prefs=next;}
    private Task StopWorker()=>workerStop is {IsCompleted:false} pending?pending:(workerStop=session.StopAsync());
    internal void SetCoopEnabled(bool enabled) {
        if(finished||coopEnabled==enabled)return;
        coopEnabled=enabled;modeRevision++;
        if(enabled){
            coopLifetime=CancellationTokenSource.CreateLinkedTokenSource(ct);compare.Enabled=true;
            if(Visible){RefreshWifi();wifiTimer.Start();}
        }else{
            coopLifetime?.Cancel();coopLifetime?.Dispose();coopLifetime=null;
            wifiTask?.Cancel();wifiTimer.Stop();
            Reset();
            _=StopInBackground();
        }
        status.Text=coopEnabled?"Создайте комнату или введите код друга.":"Соло-игра: локальная сеть и EasyTier Game отключены.";
        if(!coopEnabled)wifiAddress.Text="Wi-Fi IPv4: Co-op выключен";
        Sync();
    }
    private async Task StopInBackground() {
        try {await StopForSolo();}
        catch(Exception e) when(ContentScan.Recoverable(e)) {
            if(!finished&&!coopEnabled)status.Text="EasyTier Game: "+e.Message;
        }
    }
    internal async Task StopForSolo() {
        if(coopEnabled||finished)return;
        await StopWorker();
        if(!finished)Sync();
    }
    internal async Task Resume(PendingRoom pending) {
        nickname.Text=pending.Nick;
        await TryStart(RoomCode.Parse(pending.Link),pending.Host);
    }
    private async Task TryJoin(string link) {
        try{await TryStart(RoomCode.Parse(link),false);}
        catch(Exception e){status.Text=e.Message;invite.Focus();}
    }
    private async Task TryStart(RoomCode target,bool host) {
        if(processing||finished||!coopEnabled)return;
        int mode=modeRevision;
        var token=coopLifetime!.Token;
        processing=true;Sync();
        ECDsa? signer=null;
        try {
            string nick=nickname.Text.Trim();
            if(!RoomCode.ValidNick(nick)){nickname.Focus();throw new IOException("Введите игровой ник: 1–30 символов (буквы, цифры, пробел, точка, дефис или подчёркивание).");}
            if(room==target&&session.Running){status.Text="Вы уже в этой комнате.";return;}
            if(host) {
                signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
                target=RoomCode.Create() with {HostKey=Convert.ToHexString(CoopRuleSync.PublicKey(signer)).ToLowerInvariant()};
                var cfg=config();
                var reply=await Task.Run(()=>CoopRuleSync.Read(cfg,createPassword:true),token);
                CryptographicOperations.ZeroMemory(reply);
                if(finished||!coopEnabled||mode!=modeRevision)return;
            }
            Persist(prefs with {Nick=nick,HomeLink=null});
            status.Text="Подготавливаю встроенный EasyTier Game…";
            string core=await Task.Run(()=>TierBundle.Default(token),token);
            if(finished||!coopEnabled||mode!=modeRevision)return;
            timer.Stop();
            if(session.Active)await StopWorker();
            if(finished||!coopEnabled||mode!=modeRevision)return;
            Reset();
            status.Text="Разрешите Windows запустить игровой адаптер.";
            session.Start(core,target,nick,host);
            room=target;isHost=host;startedAt=DateTime.UtcNow;
            roomSigner=signer;signer=null;
            rulesStatus.Text=host?"Пароль: раздача гостям":target.HostKey is null?"Пароль: приглашение старого формата":"Пароль: ожидание хоста";
            status.Text="Подключаю игровую комнату…";
            if(host)try{CopyLink();status.Text="Код скопирован. Подключаю игровую комнату…";}
                catch(System.Runtime.InteropServices.ExternalException){status.Text="Буфер обмена занят. Код можно скопировать кнопкой.";}
            UpdateHud();timer.Start();
        }catch(OperationCanceledException){}catch(Exception e) {
            if(!finished&&coopEnabled&&mode==modeRevision){if(!session.Active)Reset();else timer.Start();status.Text=e.Message;}
        }
        finally{signer?.Dispose();processing=false;if(!finished)Sync();}
    }
    private async Task Disconnect() {
        if(processing||finished||!session.Active)return;
        processing=true;timer.Stop();Sync();
        try {await StopWorker();if(!finished&&coopEnabled){Reset();status.Text="Вы вышли из комнаты.";}}
        catch(Exception e){if(!finished&&coopEnabled){status.Text=e.Message;if(session.Active)timer.Start();}}
        finally{processing=false;if(!finished)Sync();}
    }
    private async Task Poll() {
        if(checking||processing||finished||!coopEnabled||room is null)return;
        checking=true;
        var active=room;int revision=generation;
        try {
            if(!session.Running){
                processing=true;Sync();
                try {
                    var detail=session.Error;
                    await StopWorker();
                    if(finished||revision!=generation)return;
                    Reset();status.Text=detail??"Игровая сеть отключилась.";
                } finally {processing=false;if(!finished)Sync();}
                return;
            }
            var newest=await session.Probe(coopLifetime!.Token);
            if(finished||processing||generation!=revision||active!=room)return;
            var raw=newest.Snapshot;
            bool bound=raw.Local is IPAddress ip&&RoomChat.OnTunnel(ip,session.Adapter);
            connection.Update(bound?raw:RoomSnapshot.Offline);
            chatReady=traffic.Update(active,bound?raw:RoomSnapshot.Offline,session.Adapter);
            RevokeMissingQuestPeer();
            RequestRules();
            DrawPlayers();
            status.Text=RoomConnection.Status(view,connection.Refreshing,isHost,chatReady,
                DateTime.UtcNow-startedAt>TimeSpan.FromSeconds(35),
                raw.Ready&&!bound?"Windows не назначила IP комнаты адаптеру EasyTier Game.":newest.Issue);
            foreach(var address in peerCodes.Keys.Where(key=>!view.Peers.Any(p=>p.Ip.Equals(key))).ToArray())peerCodes.Remove(address);
            if(!connection.Refreshing) {
                foreach(var address in completedChecks.Keys.Where(ip=>!view.Peers.Any(p=>p.Ip.Equals(ip)&&p.Nick==completedChecks[ip].Nick)).ToArray())completedChecks.Remove(address);
                foreach(var address in pendingChecks.Keys.Where(ip=>!view.Peers.Any(p=>p.Ip.Equals(ip))).ToArray())pendingChecks.Remove(address);
            }
            ContinueChecks();ShowCompatibility();UpdateHud();UpdateFriends();Sync();
        }catch(OperationCanceledException){}catch(Exception e) {
            if(!finished&&generation==revision){connection.Reset();chatReady=false;RevokeMissingQuestPeer();traffic.Close();DrawPlayers();UpdateHud();UpdateFriends();Sync();status.Text="EasyTier Game: "+e.Message;}
        }finally{checking=false;}
    }
    private void RequestRules() {
        if(!chatReady||isHost||room?.HostKey is null||view.Peers.Count==0||GameLauncher.GameRunning())return;
        if(DateTime.UtcNow-lastRuleRequest<TimeSpan.FromSeconds(4))return;
        lastRuleRequest=DateTime.UtcNow;
        ruleChallenge=RandomNumberGenerator.GetBytes(16);
        traffic.Send(6,Convert.ToHexString(ruleChallenge));
    }
    private void HandleRuleMessage(RoomPeer peer,RoomMessage message) {
        try {
            if(message.Type==6&&isHost&&roomSigner is {} signer) {
                var payload=CoopRuleSync.Read(config(),!GameLauncher.GameRunning());
                try {traffic.SendTo(7,CoopRuleSync.Sign(signer,Convert.FromHexString(message.Text),payload),peer.Ip);}
                finally{CryptographicOperations.ZeroMemory(payload);}
                rulesStatus.Text="Пароль: раздача гостям";
            } else if(message.Type==7&&!isHost&&room?.HostKey is string pub&&ruleChallenge is byte[] pending&&!GameLauncher.GameRunning()) {
                var updates=CoopRuleSync.Verify(Convert.FromHexString(pub),pending,message.Text);
                if(updates is null)return;
                CoopRuleSync.Apply(config(),updates);
                ruleChallenge=null;
                ruleReceived=DateTime.UtcNow;
                rulesStatus.Text="Пароль синхронизирован с хостом";
            }
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is CryptographicException){
            rulesStatus.Text="Пароль: "+e.Message;
        }
    }
    internal async Task WaitForRules(CancellationToken token) {
        if(isHost||room?.HostKey is null)return;
        long began=System.Diagnostics.Stopwatch.GetTimestamp();
        while(DateTime.UtcNow-ruleReceived>TimeSpan.FromSeconds(12)) {
            if(System.Diagnostics.Stopwatch.GetElapsedTime(began)>TimeSpan.FromSeconds(12))
                throw new IOException("EasyTier: не получены подписанные правила. Проверьте, что хост в комнате и использует R258.");
            await Task.Delay(150,token);
        }
    }
    private async Task PreviewCompatibility(Func<Task<int>>? webConfirm=null) {
        if(finished||!coopEnabled||!compare.Enabled)return;
        var snapshot=config();int revision=generation;var token=coopLifetime!.Token;compare.Enabled=false;
        try {
            compatibility.Text="Код совместимости: сверяю файлы…";
            var proof=await Task.Run(()=>CoopSessionProof.Preview(snapshot,token),token);
            if(!finished&&revision==generation&&Equals(snapshot,config())) {
                PublishCompatibility(proof);
                if(snapshot.Enabled.HasFlag(Mods.Reforged)) {
                    if(room!=null&&chatReady&&HasPeers) {
                        if(webConfirm is null||await webConfirm()<0)return;
                        if(finished||generation!=revision||!Equals(snapshot,config())||GameLauncher.GameRunning())return;
                    }
                    ArmChecks(proof);
                }
            }
            else if(!finished)ShowCompatibility();
        }catch(OperationCanceledException){}
        catch(Exception e){if(!finished)compatibility.Text="Код не рассчитан: "+e.Message;}
        finally{if(!finished)compare.Enabled=coopEnabled;}
    }
    internal void PublishCompatibility(CoopSessionProof proof) {
        if(finished)return;
        localCode=proof.Code;checkedAt=DateTime.UtcNow;
        if(chatReady&&view.Peers.Count>0)try{traffic.Send(3,proof.Code);}catch(IOException){}
        ShowCompatibility();
    }
    private static CoopPreflight.Fingerprint Stamp(CoopSessionProof p)=>new(p.BuildDigest,p.Policy);
    private void ArmChecks(CoopSessionProof p) {
        if(room is null||!chatReady||!HasPeers){SetCoopStatus("для сверки откройте комнату и дождитесь друга",true);return;}
        if(!IniDocument.PasswordOk(p.Password)){SetCoopStatus("укажите пароль Seamless Co-op",true);return;}
        checkProof=p;pendingChecks.Clear();completedChecks.Clear();optInUntil=DateTime.UtcNow.AddSeconds(45);
        SetCoopStatus("ожидаю, что друзья тоже нажмут «Проверить и отправить код»",false);
        ContinueChecks();
    }
    private void ContinueChecks() {
        var proof=checkProof;
        if(!chatReady||room is null||proof?.Password is null||DateTime.UtcNow>optInUntil)return;
        foreach(var peer in view.Peers.Take(24)) {
            if(completedChecks.ContainsKey(peer.Ip))continue;
            if(!pendingChecks.TryGetValue(peer.Ip,out var check)) {
                check=(CoopPreflight.New(Stamp(proof)),DateTime.UtcNow);pendingChecks[peer.Ip]=check;
            }
            if(DateTime.UtcNow-check.At>TimeSpan.FromSeconds(45))continue;
            try{traffic.SendTo(CoopPreflight.Request,CoopPreflight.Wire(check.Packet),peer.Ip);}catch(IOException){}
        }
    }
    private void ReceivePreflight(RoomPeer peer,RoomMessage message) {
        var proof=checkProof;
        if(!chatReady||DateTime.UtcNow>optInUntil||room is null||proof?.Password is null||view.Local is not IPAddress local||
            CoopPreflight.Parse(message.Type,message.Text) is not {} packet)return;
        if(message.Type==CoopPreflight.Request) {
            var reply=CoopPreflight.Respond(room,proof.Password,peer.Ip,local,packet,Stamp(proof));
            traffic.SendTo(CoopPreflight.Reply,CoopPreflight.Wire(reply),peer.Ip);return;
        }
        if(!pendingChecks.TryGetValue(peer.Ip,out var check)||DateTime.UtcNow-check.At>TimeSpan.FromSeconds(45))return;
        var result=CoopPreflight.Check(room,proof.Password,local,peer.Ip,check.Packet,packet);
        if(result is null)return;
        pendingChecks.Remove(peer.Ip);completedChecks[peer.Ip]=(result,DateTime.UtcNow,peer.Nick);
        string? mismatch=Mismatch(result);
        SetCoopStatus(peer.Nick+": "+(mismatch??"файлы, настройки и пароль совпадают"),mismatch!=null);
    }
    private static string? Mismatch(CoopPreflight.Verdict v) {
        var reasons=new List<string>();
        if(!v.Version)reasons.Add("отличаются версия или файлы Elden Ring / Reforged / ersc.dll");
        if(!v.Settings)reasons.Add("отличаются параметры скалирования или геймплея INI");
        if(!v.Password)reasons.Add("пароль не совпал или не подтверждён");
        return reasons.Count>0?string.Join("; ",reasons):null;
    }
    internal void RequireCoopProof(CoopSessionProof proof) {
        if(room is null&&!session.Active){SetCoopStatus("без EasyTier Game: проверка друга недоступна",false);return;}
        if(!view.Ready||connection.Refreshing||!chatReady)throw new IOException("EasyTier Game: туннель или канал проверки Co-op не готов.");
        if(view.Peers.Count==0)throw new IOException("В комнате EasyTier Game нет других игроков.");
        if(checkProof is not {} previous||Stamp(previous)!=Stamp(proof)||!CoopSessionProof.PasswordMatches(previous.Password,proof.Password??""))
            throw new IOException("Файлы, настройки или пароль ещё не сверены. Нажмите «Проверить и отправить код» на обоих ПК.");
        foreach(var peer in view.Peers) {
            if(!completedChecks.TryGetValue(peer.Ip,out var result)||result.Nick!=peer.Nick||DateTime.UtcNow-result.At>TimeSpan.FromMinutes(3))
                throw new IOException(peer.Nick+": нет свежего ответа на проверку Co-op. Повторите проверку на обоих ПК.");
            if(Mismatch(result.Result) is string mismatch)throw new IOException(peer.Nick+": "+mismatch+".");
        }
        SetCoopStatus("файлы, параметры и пароль совпали; туннель готов",false);
    }
    internal void SetCoopStatus(string text,bool error) {
        if(finished)return;
        coopState.Text="Co-op: "+text;coopState.ForeColor=error?ThemeControls.Error:ThemeControls.Text;
    }
    private void ApplyHostPassword() {
        if(isHost||!chatReady||GameLauncher.GameRunning()||latestPassword is not string password||
            passwordSender is not {} sender||!view.Peers.Any(p=>p.Ip.Equals(sender.Ip)))
            throw new IOException("Пароль можно применить от видимого участника до запуска игры.");
        if(MessageBox.Show(this,"Применить пароль, полученный от «"+sender.Nick+"»? Убедись, что это хост комнаты.",
            "Пароль Seamless Co-op",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
        var cfg=config();
        if(!cfg.Enabled.HasFlag(Mods.Coop))throw new IOException("Сначала включите Seamless Co-op.");
        string folder=AutoBuilder.CoopForEditor(cfg)??throw new IOException("Не найдена активная папка Co-op.");
        var doc=new IniDocument(Path.Combine(folder,"ersc_settings.ini"));
        var updates=new Dictionary<string,string>{{"PASSWORD/cooppassword",password}};
        if(cfg.Enabled.HasFlag(Mods.Reforged))ErrCoopSettings.Sync(cfg,folder,updates,()=>{});
        else doc.Save(updates);
        checkProof=null;pendingChecks.Clear();completedChecks.Clear();latestPassword=null;passwordSender=null;Sync();
        SetCoopStatus("пароль записан; запустите сверку заново",false);
    }
    internal bool TransportActive=>processing||session.Active;
    internal bool EasyTierSelected=>room!=null||TransportActive;
    internal (bool Ready,int Peers,double? Ping) RoomSignal=>(view.Ready&&!connection.Refreshing,view.Peers.Count,view.PersonalPing);
    internal bool IsHost=>isHost;
    internal void SetCoopOptions(Control options)=>ThemeControls.AddRow(coopOptionsHost,options);
    internal string ConnectionSummary()=>tunnel.Text+"; "+easyTierSummary+
        (view.Peers.Count==0?"":"; "+string.Join(", ",view.Peers.Take(12).Select(p=>p.Nick+" "+(p.Latency is double ms?ms.ToString("0.#",CultureInfo.CurrentCulture)+" мс":"без RTT"))));
    private void ShowCompatibility() {
        var known=view.Peers.Where(p=>peerCodes.ContainsKey(p.Ip)).ToArray();
        bool fresh=localCode!=null&&DateTime.UtcNow-checkedAt<CompatibilityLifetime;
        string matches=known.Length==0?"": " · "+string.Join("; ",known.Take(6).Select(p=>p.Nick+": "+
            (!fresh?peerCodes[p.Ip]:peerCodes[p.Ip]==localCode?"совпадает":"различается")));
        compatibility.Text="Код совместимости: "+(fresh?localCode:"проверьте сборку")+matches;
    }
    private void DrawPlayers() {
        var selected=roster.SelectedItems.Count>0?roster.SelectedItems[0].Tag as RoomPeer:null;
        roster.BeginUpdate();
        try {
            roster.Items.Clear();
            foreach(var p in view.Peers) {
                var item=new ListViewItem(p.Nick){Tag=p};
                item.SubItems.Add(p.Direct?"Напрямую P2P":"Через узел");
                item.SubItems.Add(p.Latency?.ToString("0.#",CultureInfo.CurrentCulture)??"—");
                roster.Items.Add(item);
                if(p.Ip.Equals(selected?.Ip))item.Selected=true;
            }
        }finally{roster.EndUpdate();}
    }
    private void UpdateHud() {
        tunnel.Text=connection.Refreshing?"Туннель: повторная проверка":
            view.Ready&&view.Local!=null?"Туннель готов · IPv4 "+view.Local:
            room is null?"Туннель: отключён":"Туннель: ожидает IPv4";
        var ping=view.PersonalPing;
        string text=room is null?"Не подключено":connection.Refreshing?"Проверка соединения…":!view.Ready?"Подключение…":
            view.Peers.Count==0?"Адаптер готов • игроков пока нет":ping is double ms?$"В комнате • Ваш пинг: {ms:0.#} мс":"В комнате • Пинг пока недоступен";
        easyTierSummary="EasyTier Game: "+text;
        Changed?.Invoke();
    }
    private void SaveFriend() {
        if(room is null||roster.SelectedItems.Count==0||roster.SelectedItems[0].Tag is not RoomPeer p)return;
        PersistFriend(p, room);
    }
    private void PersistFriend(RoomPeer p, RoomCode currentRoom) {
        if(!RoomCode.ValidNick(p.Nick))throw new IOException("У участника нет допустимого ника.");
        var existing=prefs.Friends.FindIndex(f=>f.Link==currentRoom.Link&&f.Nick.Equals(p.Nick,StringComparison.OrdinalIgnoreCase));
        var list=new List<SavedFriend>(prefs.Friends);
        if(existing>=0)list[existing]=new(p.Nick,currentRoom.Link);
        else {if(list.Count>=64)throw new IOException("В списке уже 64 друга.");list.Add(new(p.Nick,currentRoom.Link));}
        Persist(prefs with {Friends=list});RebuildFriends();status.Text="Друг сохранён. Подключение откроет его последнюю известную комнату.";
    }
    private void RebuildFriends() {
        foreach(Control old in friends.Controls.Cast<Control>().ToArray())old.Dispose();
        friends.RowStyles.Clear();friends.RowCount=0;friendRows.Clear();
        foreach(var f in prefs.Friends.Distinct()) {
            var state=new Label{AutoSize=true,Margin=new Padding(4,9,7,0)};
            var attach=new GameButton{Text="Подключиться",AccessibleName="Подключиться: "+f.Nick};
            var remove=new GameButton{Text="Удалить",AccessibleName="Удалить: "+f.Nick};
            attach.Click+=async(_,_)=>await TryJoin(f.Link);
            remove.Click+=(_,_)=>Try(()=>{Persist(prefs with {Friends=prefs.Friends.Where(x=>x!=f).ToList()});RebuildFriends();});
            var action=ThemeControls.ActionRow(state,attach,remove);
            ThemeControls.AddRow(friends,action);ThemeControls.Style(action);friendRows[f]=(state,attach);
        }
        noFriends.Visible=prefs.Friends.Count==0;UpdateFriends();Sync();
    }
    private void UpdateFriends() {
        foreach(var (f,row) in friendRows) {
            bool online=!connection.Refreshing&&view.Ready&&room?.Link==f.Link&&view.Peers.Any(x=>x.Nick.Equals(f.Nick,StringComparison.OrdinalIgnoreCase));
            row.State.Text=f.Nick+"  •  "+(online?"в комнате":!connection.Refreshing&&room?.Link==f.Link&&view.Ready?"нет в комнате":"не проверен");
            row.State.ForeColor=online?ThemeControls.EnabledGreen:ThemeControls.Muted;
        }
    }
    private void CopyLink() {
        if(room is null)return;
        Clipboard.SetText(room.Link);status.Text="Код скопирован.";
    }
    private void SendText() {
        string msg=line.Text.Trim();if(msg.Length==0)return;
        traffic.Send(1,msg);Append("Вы",msg);line.Clear();
    }
    internal void SendGamePassword() {
        var cfg=config();
        if(view.Peers.Count==0||!chatReady)throw new IOException("В комнате нет доступных участников.");
        if(cfg.Enabled.HasFlag(Mods.Reforged)&&!isHost)throw new IOException("В ERR пароль комнаты отправляет хост.");
        if(!cfg.Enabled.HasFlag(Mods.Coop))throw new IOException("Сначала включите Seamless Co-op в разделе «Моды».");
        string folder=AutoBuilder.CoopForEditor(cfg)??throw new IOException("Не найдена активная папка Seamless Co-op.");
        var doc=new IniDocument(ConflictValidator.InputIni(cfg,folder));
        var password=doc.Get("PASSWORD/cooppassword");
        if(!IniDocument.PasswordOk(password)||!ChatCodec.TextOk(password!))throw new IOException("В настройках нет допустимого пароля Co-op.");
        int sent=traffic.Send(2,password!);
        Append("Вы",$"отправили пароль Seamless Co-op • адресатов: {sent} • UDP не подтверждает доставку");
    }
    private void Append(string nick,string msg) {
        if(log.TextLength>20000)log.Clear();
        log.AppendText($"[{DateTime.Now:HH:mm}] {nick}: {msg}{Environment.NewLine}");
        log.SelectionStart=log.TextLength;log.ScrollToCaret();
    }
    private void Sync() {
        if(finished)return;
        create.Enabled=join.Enabled=coopEnabled&&!processing;
        nickname.Enabled=invite.Enabled=coopEnabled&&!processing;
        coopOptionsHost.Enabled=coopEnabled;
        wifiPeer.Enabled=coopEnabled;
        if(!coopEnabled){compare.Enabled=false;wifiCopy.Enabled=false;}
        wifiHost.Enabled=coopEnabled&&(wifiTask is null||wifiHost.Text=="Отменить ожидание");
        wifiCheck.Enabled=coopEnabled&&wifiTask is null;
        foreach(var (_,button) in friendRows.Values)button.Enabled=coopEnabled&&!processing;
        stop.Visible=session.Active;stop.Enabled=!processing;
        copyCode.Visible=room!=null&&isHost;copyCode.Enabled=!processing;
        line.Enabled=send.Enabled=!processing&&chatReady&&view.Peers.Count>0;
        secret.Enabled=send.Enabled&&(isHost||!config().Enabled.HasFlag(Mods.Reforged));
        acceptKey.Visible=latestPassword!=null&&!isHost;receivedKey.Visible=latestPassword!=null;saveFriend.Enabled=!processing&&!connection.Refreshing&&roster.SelectedItems.Count>0&&room!=null;
    }
    private void Reset() {
        generation++;timer.Stop();traffic.Close();room=null;
        roomSigner?.Dispose();roomSigner=null;ruleChallenge=null;lastRuleRequest=ruleReceived=default;
        rulesStatus.Text="Пароль: ожидание комнаты";connection.Reset();chatReady=false;latestPassword=null;isHost=false;
        roster.Items.Clear();log.Clear();peerCodes.Clear();pendingChecks.Clear();completedChecks.Clear();checkProof=null;passwordSender=null;SetCoopStatus("проверка не запущена",false);localCode=null;ShowCompatibility();UpdateHud();UpdateFriends();Sync();
    }
    internal void StopOnClose() {
        finished=true;roomSigner?.Dispose();roomSigner=null;coopLifetime?.Cancel();coopLifetime?.Dispose();coopLifetime=null;wifiTask?.Cancel();wifiTimer.Stop();timer.Stop();timer.Dispose();traffic.Dispose();session.Dispose();
    }
}
