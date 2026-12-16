namespace EldenRingLauncher;

internal sealed partial class MainForm {
    private DependencyState webDependencies=new("checking",[],"Проверяю установленные компоненты…",false);
    private bool dependencyProbeStarted;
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

    private async Task WebInstallDependencies() {
        if(busy||closing||GameLauncher.GameRunning())return;
        if(await AskWeb("Установить игровые компоненты?",
            "Будут проверены WebView2, EasyTier Game, адаптер офлайн-LAN и UnlockTheFps. Отсутствующие компоненты загружаются из официальных источников. UnlockTheFps автоматически не включается. "+
            "Если Npcap не установлен, откроется официальный установщик с обычным запросом Windows. "+
            "Подтвердите установку драйвера только в его окне. Оригинальные файлы игры не меняются.")<0)return;
        await Exclusive("Проверяю и устанавливаю игровые компоненты…",async ct=>{
            var progress=new Progress<DependencyState>(state=> {
                if(closing)return;
                webDependencies=state;
                PublishWeb(force:true);
            });
            var snapshot=config;
            webDependencies=await Task.Run(()=>DependencyBootstrap.InstallAsync(snapshot,state=>((IProgress<DependencyState>)progress).Report(state),ct),ct);
            if(!closing&&webDependencies.InstalledFpsPath is string fps&&OptionalMods.Find(Component.Fps,config.Fps)==null) {
                var next=config with {Fps=fps};
                ConfigStore.Save(next);config=next;
            }
            if(!closing)PublishWeb(force:true);
        },refresh:false);
    }
}
