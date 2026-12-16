using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EldenRingLauncher;

/// <summary>Best-effort solo-only priority changes for one proven process; no FPS or thread hooks.</summary>
internal sealed class GameFocusPriority : IDisposable {
    private readonly System.Windows.Forms.Timer tick=new(){Interval=500};
    private readonly Action<string> report;
    private Process? game;
    private OwnedGameIdentity? identity;
    private ProcessPriorityClass initial,foreground;
    private ProcessPriorityClass? applied;
    private bool economy,seenForeground;
    private long lostAt;
    internal GameFocusPriority(Action<string> status) { report=status;tick.Tick+=(_,_)=>Update(); }

    internal void Begin(OwnedGameIdentity? proof,bool isCoop,bool eco,bool high) {
        End();
        if(!eco&&!high){report("Фоновая экономия игры выключена.");return;}
        if(isCoop){report("Кооп: приоритет игры не меняется.");return;}
        if(proof is null){report("Без изменений: не удалось подтвердить, что игру запустил этот лаунчер.");return;}
        Process? p=null;
        try {
            p=Process.GetProcessById(proof.Pid);
            if(!Matches(p,proof)){report("Без изменений: исходный процесс игры уже завершён.");return;}
            var before=p.PriorityClass;
            if(before==ProcessPriorityClass.RealTime){report("Без изменений: для игры уже задан приоритет Realtime.");return;}
            initial=before;
            foreground=high?ProcessPriorityClass.High:before;
            identity=proof;game=p;p=null;economy=eco;
            if(high&&foreground!=initial)SetDesired(foreground);
            if(game==null)return;
            if(economy){tick.Start();Update();}
            if(game!=null&&applied!=ProcessPriorityClass.BelowNormal)report(economy?
                "Готово: фоновая экономия сработает после Alt+Tab в этой соло-сессии.":
                "Приоритет подтверждённой одиночной игры повышен.");
        }catch(Exception e) when(OwnedGameProcess.Unavailable(e)) {
            End();
            report("Windows не разрешила подтвердить или изменить приоритет игры.");
        }finally{p?.Dispose();}
    }

    internal static bool Matches(Process p,OwnedGameIdentity id) => !p.HasExited && p.Id==id.Pid &&
        p.StartTime.ToUniversalTime().Ticks==id.StartUtcTicks;

    private void Update() {
        if(game is not {} p||identity is not {} id){tick.Stop();return;}
        try {
            if(!Matches(p,id)){End();return;}
            uint active=ForegroundPid();
            if(active==id.Pid) {
                seenForeground=true;lostAt=0;
                if(applied==ProcessPriorityClass.BelowNormal&&foreground!=ProcessPriorityClass.BelowNormal) {
                    SetDesired(foreground);
                    if(game!=null)report("Игра в фокусе: восстановлен игровой приоритет.");
                }
            } else if(active!=0 && seenForeground) {
                long now=Environment.TickCount64;
                if(lostAt==0){lostAt=now;return;}
                if(now-lostAt>=1000 && initial!=ProcessPriorityClass.Idle && applied!=ProcessPriorityClass.BelowNormal &&
                    foreground!=ProcessPriorityClass.BelowNormal) {
                    SetDesired(ProcessPriorityClass.BelowNormal);
                    if(game!=null)report("Игра в фоне: BelowNormal. Ограничение FPS не менялось.");
                }
            }
        }catch(Exception e) when(OwnedGameProcess.Unavailable(e)) {
            End();
            report("Windows не разрешила применить фоновый приоритет.");
        }
    }

    private void SetDesired(ProcessPriorityClass target) {
        if(game is not {} p||identity is not {} id)return;
        if(!Matches(p,id)){End();return;}
        p.Refresh();
        var current=p.PriorityClass;
        if(current!=(applied??initial)) {
            // Another program or the player owns this change. Do not overwrite it.
            Detach();
            report("Приоритет изменён вне лаунчера. Автоматическая настройка прекращена.");
            return;
        }
        if(current==target)return;
        p.PriorityClass=target;
        applied=target;
    }

    private void Detach() {
        tick.Stop();game?.Dispose();game=null;identity=null;applied=null;lostAt=0;
        seenForeground=false;economy=false;
    }

    internal void End() {
        try {
            if(game is {} p&&identity is {} id&&applied is {} ours&&Matches(p,id)) {
                p.Refresh();
                if(p.PriorityClass==ours&&ours!=initial)p.PriorityClass=initial;
            }
        }catch(Exception e) when(OwnedGameProcess.Unavailable(e)){}
        finally{Detach();}
    }

    public void Dispose(){End();tick.Dispose();}
    private static uint ForegroundPid() {
        var window=GetForegroundWindow();
        if(window==0)return 0;
        _=GetWindowThreadProcessId(window,out uint pid);return pid;
    }
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
}
