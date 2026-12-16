namespace EldenRingLauncher;

internal sealed partial class MainForm {
    private DependencyState webDependencies=new("checking",[],"Проверяю установленные компоненты…",false);
    private bool dependencyProbeStarted;
    private CancellationTokenSource? dependencyCancellation;
    private async Task WebCheckDependencies() {
        var configSnapshot=config;
        try {
            webDependencies=await Task.Run(()=>DependencyBootstrap.Probe(configSnapshot,lifetime.Token),lifetime.Token);
        }catch(OperationCanceledException){return;}
        catch(Exception e) when(ContentScan.Recoverable(e)) {
            webDependencies=new("error",[],"Не удалось проверить компоненты: "+e.Message,true);
        }
        if(!closing)PublishWeb(force:true);
    }

    private async Task WebInstallDependencies(string scope) {
        if(busy||closing||GameLauncher.GameRunning())return;
        if(scope.Length==0)scope="core";
        if(scope is not ("core" or "npcap" or "gbe" or "fps" or "all"))return;
        string details=scope switch {
            "gbe"=>"Будет проверен официальный архив gbe_fork. Он нужен только для экспериментального офлайн-LAN; файлы игры не заменяются.",
            "fps"=>"Будет проверен официальный архив UnlockTheFps. Мод не будет включён автоматически.",
            "npcap"=>"Откроется установщик Npcap с обычным запросом Windows. Подтвердите драйвер только в официальном окне установки.",
            "all"=>"Включает загрузку дополнительных офлайн-LAN и UnlockTheFps. При необходимости Windows отдельно запросит подтверждение установки Npcap.",
            _=>"Будут проверены WebView2, EasyTier Game и Npcap. Офлайн-LAN и FPS здесь не скачиваются. Windows может запросить подтверждение установки драйвера."
        };
        if(await AskWeb("Установить выбранные компоненты?",details)<0)return;
        await Exclusive("Проверяю выбранные компоненты…",async outer=>{
            using var cancel=CancellationTokenSource.CreateLinkedTokenSource(outer);
            dependencyCancellation=cancel;
            var ct=cancel.Token;
            webDependencies=webDependencies with {Phase="installing",Message="Проверяю выбранные компоненты…",Offer=false};
            PublishWeb(force:true);
            try {
                var progress=new Progress<DependencyState>(state=> {
                    if(closing||ct.IsCancellationRequested||!ReferenceEquals(dependencyCancellation,cancel))return;
                    webDependencies=state;
                    PublishWeb(force:true);
                });
                var snapshot=config;
                webDependencies=await Task.Run(()=>DependencyBootstrap.InstallAsync(snapshot,scope,state=>((IProgress<DependencyState>)progress).Report(state),ct),ct);
                if(!closing&&webDependencies.InstalledFpsPath is string fps&&OptionalMods.Find(Component.Fps,config.Fps)==null) {
                    var next=config with {Fps=fps};
                    ConfigStore.Save(next);config=next;
                }
                if(!closing)SetStatus(webDependencies.Message,webDependencies.Phase=="error");
            }catch(OperationCanceledException) when(ct.IsCancellationRequested) {
                if(!closing) {
                    await WebCheckDependencies();
                    webDependencies=webDependencies with {Phase="cancelled",Message="Подготовка отменена. Уже установленные компоненты сохранены."};
                    SetStatus(webDependencies.Message,false);
                }
            }finally{
                dependencyCancellation=null;
                if(!closing)PublishWeb(force:true);
            }
        },refresh:false);
    }
}
