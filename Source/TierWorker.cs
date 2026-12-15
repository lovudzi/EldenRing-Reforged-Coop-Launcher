using System.ComponentModel;
using System.Diagnostics;
namespace EldenRingLauncher;

// Only EasyTier needs administrative privileges for WinTUN/WinDivert. The game,
// Steam, the launcher window and its profile editor remain in the original process.
internal sealed class TierWorker : IDisposable {
    private Process? worker;
    private Guid id;
    private int port;
    private string? path;
    internal string Adapter=>TierSession.Adapter(id);
    internal bool Active=>worker!=null;
    internal bool Running {get {try{return worker is {HasExited:false};}catch(SystemException){return false;}}}
    internal string? Error {
        get {
            if(!Active)return null;
            var log=RoomVault.WorkerFile(id,".error");
            try{return Disk.FileOk(log)?Disk.ReadText(log,1024):!Running?"EasyTier Game остановился. Проверьте драйвер Windows и доступ в Интернет.":null;}
            catch(IOException){return null;}
        }
    }

    internal void Start(string core,RoomCode room,string nick,bool host) {
        if(Active)throw new IOException("Сначала выйдите из текущей комнаты.");
        id=Guid.NewGuid();port=TierSession.PickPort();path=core;
        using var parent=Process.GetCurrentProcess();
        var ticket=new TierTicket(room.Link,nick,host,DateTimeOffset.UtcNow.AddSeconds(150).ToUnixTimeSeconds(),
            parent.Id,parent.StartTime.ToUniversalTime().Ticks,port,core);
        RoomVault.Issue(id,ticket);
        try {
            var exe=Environment.ProcessPath??throw new IOException("Не найден путь лаунчера.");
            var info=new ProcessStartInfo(exe){UseShellExecute=true,WorkingDirectory=AppContext.BaseDirectory,WindowStyle=ProcessWindowStyle.Hidden};
            if(!RoomVault.IsAdmin)info.Verb="runas";
            info.ArgumentList.Add("--easytier-room-worker");
            info.ArgumentList.Add(id.ToString("N"));
            worker=Process.Start(info)??throw new IOException("Windows не запустила EasyTier.");
        }catch(Win32Exception ex) when(ex.NativeErrorCode==1223) {
            Remove(".dpapi");throw new IOException("Подключение отменено: для адаптера EasyTier Game нужно разрешение Windows (UAC).");
        }catch{Remove(".dpapi");throw;}
    }
    internal async Task<TierProbe> Probe(CancellationToken ct) =>
        Running&&path is string core&&Disk.FileOk(RoomVault.WorkerFile(id,".ready"))?await TierSession.Probe(core,port,ct):TierProbe.Pending;
    private void Remove(string suffix) {
        try{var file=RoomVault.WorkerFile(id,suffix);Disk.Check(file);File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal async Task StopAsync() {
        var p=worker;if(p==null)return;
        Signal();
        using var timeout=new CancellationTokenSource(6500);
        try {await p.WaitForExitAsync(timeout.Token);}
        catch(OperationCanceledException){throw new IOException("EasyTier Game ещё отключается. Повторите после его остановки.");}
        catch(InvalidOperationException) when(!Running){}
        if(ReferenceEquals(worker,p))Clear(p);
    }
    private void Signal()=>Disk.Write(RoomVault.WorkerFile(id,".stop"),"1\n");
    private void Clear(Process p){worker=null;path=null;p.Dispose();foreach(string s in new[]{".dpapi",".ready",".error",".stop"})Remove(s);}
    public void Dispose() {
        if(worker is not Process p)return;
        // Worker also stops if this exact parent process ends or crashes.
        try{Signal();}catch(IOException){}catch(UnauthorizedAccessException){}
        p.Dispose();worker=null;path=null;
    }

    internal static int Run(Guid id) {
        if(!RoomVault.IsAdmin)return 1;
        string stemReady=RoomVault.WorkerFile(id,".ready"), stop=RoomVault.WorkerFile(id,".stop");
        try {
            var ticket=RoomVault.ReadTicket(id);
            using var parent=Process.GetProcessById(ticket.Parent);
            bool ParentAlive()=>!parent.HasExited&&parent.StartTime.ToUniversalTime().Ticks==ticket.Started;
            if(!ParentAlive()||Disk.FileOk(stop))return 0;
            var room=RoomCode.Parse(ticket.Link);
            // Never execute a path received from a room code or config. Only the two
            // verified, compiled-in installation locations may be used.
            var core=ticket.Core;
            var here=Path.Combine(TierBundle.DirectoryPath(AppContext.BaseDirectory),Components.Tier.Leaf);
            var fallback=Path.Combine(TierBundle.DirectoryPath(Workspace.Root),Components.Tier.Leaf);
            if(!SignatureIndex.Eq(core,here)&&!SignatureIndex.Eq(core,fallback))
                throw new IOException("Не найден разрешённый путь к комплектному EasyTier.");
            var session=new TierSession();
            using var firewall=new RoomFirewall(id);
            try {
                session.Start(core,room,ticket.Nick,ticket.Host,id,ticket.Port);
                Disk.Write(stemReady,"1\n");
                while(session.Running&&ParentAlive()&&!Disk.FileOk(stop)) {
                    firewall.Update(TierSession.Adapter(id));
                    Thread.Sleep(250);
                }
                if(session.ExitCode is int code)
                    throw new IOException($"EasyTier Game остановился (код {code}). "+
                        (session.LastIssue??"Проверьте драйвер Windows и доступ к сети."));
            }finally{session.Stop();}
            return 0;
        }catch(Exception e) {
            try{Disk.Write(RoomVault.WorkerFile(id,".error"),e.Message[..Math.Min(e.Message.Length,380)]);}
            catch(IOException){}catch(UnauthorizedAccessException){}
            return 1;
        }
        finally{try {Disk.Check(stemReady);File.Delete(stemReady);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}
