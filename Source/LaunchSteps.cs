namespace EldenRingLauncher;

internal sealed class LaunchSteps {
    private static readonly string[] Names=["Файлы найдены","Профиль проверен","Игра запущена","Кооп в мире подтверждён"];
    private readonly object gate=new();
    private int count;
    private bool live;
    internal bool Coop { get; }
    internal LaunchSteps(bool coop) => Coop=coop;
    internal bool Advance(int step) {
        lock(gate) {
            if(step!=count+1||step is <1 or >4||(step==4&&(!Coop||!live)))return false;
            count=step;
            if(step==3)live=true;
            return true;
        }
    }
    internal void End(){lock(gate)live=false;}
    internal bool WorldConfirmed {get{lock(gate)return live&&Coop&&count==4;}}
    internal bool CanConfirm {get{lock(gate)return live&&Coop&&count==3;}}
    internal readonly record struct Row(string Label,string State);
    internal Row[] Read() {
        lock(gate) return Names.Select((name,i)=>new Row(name,i<count?(i==3?"Подтверждено игроком":"Да"):
            i==3&&!Coop?"Не требуется в соло":i==3?"Не подтверждено":"Не достигнут")).ToArray();
    }
}
