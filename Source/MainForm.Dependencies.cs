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
            "Будут скачаны проверенные версии EasyTier Game и экспериментального адаптера офлайн-LAN. "+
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
            if(!closing)PublishWeb(force:true);
        },refresh:false);
    }
}
