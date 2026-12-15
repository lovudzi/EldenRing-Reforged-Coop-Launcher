using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
namespace EldenRingLauncher;

internal sealed class TierSession {
    private Process? core;
    private string? configPath,cli;
    private int port;
    private FileStream? ownership;
    private volatile string? lastIssue;
    internal string? LastIssue=>lastIssue;
    internal bool Running {get { try{return core is {HasExited:false};}catch(InvalidOperationException){return false;} }}
    internal int? ExitCode=>core is {HasExited:true}?core.ExitCode:null;
    internal static string Adapter(Guid id)=>"ELDR-"+id.ToString("N")[..8];
    internal static int PickPort() {
        var listener=new TcpListener(IPAddress.Loopback,0);
        try{listener.Start();return ((IPEndPoint)listener.LocalEndpoint).Port;}
        finally{listener.Stop();}
    }
    internal static void RequirePort(int port) {
        var listener=new TcpListener(IPAddress.Loopback,port);
        try{listener.Start();}
        catch(SocketException){throw new IOException("Локальный канал EasyTier занят. Откройте комнату снова.");}
        finally{listener.Stop();}
    }
    internal void Start(string target,RoomCode room,string nick,bool host,Guid id,int rpcPort) {
        if(Running)throw new IOException("EasyTier уже запущен этим лаунчером.");
        Stop();
        lastIssue=null;
        string exe=Components.Verified(Components.Tier,target,CancellationToken.None)
            ??throw new IOException("EasyTier или его драйверы не прошли проверку официальных SHA-256.");
        cli=Path.Combine(Path.GetDirectoryName(exe)!,"easytier-cli.exe");
        port=rpcPort;
        var cfg=room.Toml(nick,host,id,OperatingSystem.IsWindows());
        string dir=Path.Combine(ProfileBuilder.DataRoot,"network");
        try {
            string lockFile=Path.Combine(dir,"instance.lock");
            Disk.Check(lockFile);
            Directory.CreateDirectory(dir);
            try{ownership=new FileStream(lockFile,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException){throw new IOException("Лаунчер уже запускает или завершает другую комнату EasyTier.");}
            // The Windows image name is shared with the generic EasyTier client.
            // Only our worker lease and exact loopback RPC port belong to this room.
            RequirePort(port);
            // Remove stale launcher configs only while holding its room lock.
            foreach(var file in Directory.EnumerateFiles(dir,"*.toml").Take(512))
                if(Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"N",out _)) {Disk.Check(file);File.Delete(file);}
            configPath=Path.Combine(dir,id.ToString("N")+".toml");
            Disk.Write(configPath,cfg);
            var args=new List<string>{"-c",configPath,"--rpc-portal","127.0.0.1:"+port,"--hostname",nick,"--dev-name",Adapter(id)};
            var info=Info(exe,args.ToArray());
            // Environment-based EasyTier knobs must not silently change the room or disable the VPN.
            foreach(string k in info.Environment.Keys.Where(k=>k.StartsWith("ET_",StringComparison.OrdinalIgnoreCase)).ToArray())info.Environment.Remove(k);
            var p=new Process{StartInfo=info};
            void Record(string? line){if(RoomConnection.Explain(line) is string issue)lastIssue=issue;}
            p.OutputDataReceived+=(_,e)=>{if(e.Data?.Contains("error",StringComparison.OrdinalIgnoreCase)==true)Record(e.Data);};
            p.ErrorDataReceived+=(_,e)=>Record(e.Data);
            core=p;
            if(!p.Start())throw new IOException("EasyTier Game Core не запустился.");
            p.BeginOutputReadLine();p.BeginErrorReadLine();
        }catch{Stop();throw;}
    }
    private static ProcessStartInfo Info(string exe,params string[] args) {
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(exe)!,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        foreach(var a in args)info.ArgumentList.Add(a);
        return info;
    }
    internal static async Task<TierProbe> Probe(string corePath,int port,CancellationToken ct) {
        string cli=Path.Combine(Path.GetDirectoryName(corePath)!,"easytier-cli.exe");
        Disk.Check(cli);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(1850));
        using var p=Process.Start(Info(cli,"-p","127.0.0.1:"+port,"-o","json","peer"));
        if(p is null)return TierProbe.Pending;
        var stdout=p.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr=p.StandardError.ReadToEndAsync(timeout.Token);
        try {
            await p.WaitForExitAsync(timeout.Token);await Task.WhenAll(stdout,stderr);
            if(p.ExitCode!=0)return new(RoomSnapshot.Offline,RoomConnection.Explain(stderr.Result)??"EasyTier Game CLI не ответил (код "+p.ExitCode+").");
            if(stdout.Result.Length is 0 or >=524288)return new(RoomSnapshot.Offline,"EasyTier Game вернул пустой или слишком большой список игроков.");
            try{return new(PeerJson.Read(stdout.Result));}
            catch(System.Text.Json.JsonException){return new(RoomSnapshot.Offline,"EasyTier Game вернул некорректный список игроков.");}
            catch(IOException){return new(RoomSnapshot.Offline,"EasyTier Game вернул неподдерживаемый список игроков.");}
        }
        catch(OperationCanceledException) {
            try{if(!p.HasExited)p.Kill(true);}catch(InvalidOperationException){}
            ct.ThrowIfCancellationRequested();
            return new(RoomSnapshot.Offline,"EasyTier Game CLI не ответил вовремя. Проверка повторится автоматически.");
        }
    }
    internal void Stop() {
        if(core is not null) {
            try {
                if(!core.HasExited){core.Kill(true);if(!core.WaitForExit(3000))throw new IOException("Остановка EasyTier не подтверждена.");}
            }catch(InvalidOperationException){}
            core.Dispose();core=null;
        }
        try{if(configPath is not null){Disk.Check(configPath);File.Delete(configPath);configPath=null;}}
        finally{ownership?.Dispose();ownership=null;}
    }
}
