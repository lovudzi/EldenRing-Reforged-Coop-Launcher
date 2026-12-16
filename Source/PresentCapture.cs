using System.Diagnostics;
using System.Security.Cryptography;

namespace EldenRingLauncher;

internal sealed class PresentCapture : IDisposable
{
    internal const string Sha256="364e5d98d4d134bd54dd25c22ed2ca2f4883f8bc3ed6502bee0c151e3436d30c";
    private readonly CancellationTokenSource stop=new();
    private readonly object sync=new();
    private readonly Task run;
    private int disposed;
    private OverlayFrames? frames;
    private long updated;
    private string? issue;
    private static readonly object Deployment=new();

    internal PresentCapture(int pid) => run=Task.Run(()=>Capture(pid,stop.Token));
    internal Task Completion => run;
    internal (OverlayFrames? Frames,string? Issue) Snapshot() {
        lock(sync)return (updated!=0&&Stopwatch.GetElapsedTime(updated).TotalSeconds<3?frames:null,issue);
    }
    private static string EnsureTool() {
        lock(Deployment) {
            var dir=Path.Combine(Workspace.Root,"tools","presentmon-"+Sha256[..12]);
            Directory.CreateDirectory(dir);Disk.Check(dir);
            var target=Path.Combine(dir,"PresentMon-x64.exe");
            Disk.Check(target);
            if(File.Exists(target)) {
                using var existing=File.OpenRead(target);
                if(existing.Length==421312&&Convert.ToHexString(SHA256.HashData(existing)).Equals(Sha256,StringComparison.OrdinalIgnoreCase))return target;
                throw new IOException("Изменён файл встроенного PresentMon.");
            }
            using var resource=typeof(PresentCapture).Assembly.GetManifestResourceStream("EldenRingLauncher.Tools.PresentMon.exe")??
                throw new IOException("Встроенный PresentMon не найден.");
            using var copy=new MemoryStream();resource.CopyTo(copy);
            var bytes=copy.ToArray();
            if(bytes.Length!=421312||!Convert.ToHexString(SHA256.HashData(bytes)).Equals(Sha256,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Неверная подпись контрольной суммы PresentMon.");
            string temp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
            try {
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    output.Write(bytes);output.Flush(flushToDisk:true);
                }
                try{File.Move(temp,target);}
                catch(IOException) when(File.Exists(target)){
                    using var existing=File.OpenRead(target);
                    if(existing.Length!=421312||!Convert.ToHexString(SHA256.HashData(existing)).Equals(Sha256,StringComparison.OrdinalIgnoreCase))throw;
                }
            }finally{if(File.Exists(temp))File.Delete(temp);}
            return target;
        }
    }

    private async Task Capture(int pid,CancellationToken ct) {
        Process? p=null;
        string? binary=null;
        string session="EldenHUD-"+Environment.ProcessId+"-"+Guid.NewGuid().ToString("N");
        using var drain=CancellationTokenSource.CreateLinkedTokenSource(ct);
        bool reading=false;
        var stderr=Task.CompletedTask;
        string? detail=null;
        try {
            binary=EnsureTool();ct.ThrowIfCancellationRequested();
            var psi=new ProcessStartInfo(binary){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,
                WorkingDirectory=Path.GetDirectoryName(binary)!};
            foreach(var arg in new[]{"--process_id",pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--output_stdout","--no_console_stats","--v1_metrics","--no_track_input","--no_track_gpu","--no_track_display",
                "--terminate_on_proc_exit","--session_name",session})psi.ArgumentList.Add(arg);
            p=Process.Start(psi)??throw new IOException("Не удалось запустить PresentMon.");
            using var firstFrame=CancellationTokenSource.CreateLinkedTokenSource(ct);
            firstFrame.CancelAfter(TimeSpan.FromSeconds(15));
            stderr=DrainError(p.StandardError,drain.Token,msg=>detail=msg);
            var csv=new PresentCsv();
            while(await p.StandardOutput.ReadLineAsync(reading?ct:firstFrame.Token).ConfigureAwait(false) is string line) {
                if(csv.Feed(line,pid,Stopwatch.GetTimestamp()) is {} f) {
                    lock(sync){frames=f;updated=Stopwatch.GetTimestamp();issue=null;}
                    reading=true;
                }
            }
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
            await stderr.ConfigureAwait(false);
            lock(sync)issue=p.ExitCode==0?"Захват кадров завершён":"ETW недоступен: код "+p.ExitCode+(string.IsNullOrEmpty(detail)?"":" · "+detail);
        }catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(OperationCanceledException){lock(sync)issue="Нет кадров ETW · проверьте доступ Windows к трассировке";}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException){
            lock(sync)issue=ex.Message;
        }finally{
            drain.Cancel();
            if(p!=null) {
                try{if(!p.HasExited){p.Kill();await ClearSession(binary!,session).ConfigureAwait(false);}}
                catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
                p.Dispose();
            }
            try{await stderr.ConfigureAwait(false);}catch(Exception e) when(e is IOException or OperationCanceledException or ObjectDisposedException){}
        }
    }
    private static async Task ClearSession(string binary,string session) {
        try {
            var psi=new ProcessStartInfo(binary){CreateNoWindow=true,UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true,
                WorkingDirectory=Path.GetDirectoryName(binary)!};
            foreach(var arg in new[]{"--session_name",session,"--terminate_existing_session","--no_console_stats"})psi.ArgumentList.Add(arg);
            using var p=Process.Start(psi);
            if(p==null)return;
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var stdout=p.StandardOutput.ReadToEndAsync(deadline.Token);var stderr=p.StandardError.ReadToEndAsync(deadline.Token);
            try{await Task.WhenAll(p.WaitForExitAsync(deadline.Token),stdout,stderr).ConfigureAwait(false);}
            catch(OperationCanceledException){if(!p.HasExited)p.Kill();}
        }catch(Exception e) when(e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){}
    }
    private static async Task DrainError(StreamReader reader,CancellationToken ct,Action<string> save) {
        while(await reader.ReadLineAsync(ct).ConfigureAwait(false) is string s) {
            string clean=new(s.Where(c=>!char.IsControl(c)).Take(110).ToArray());
            if(!string.IsNullOrWhiteSpace(clean))save(clean);
        }
    }
    public void Dispose() {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        stop.Cancel();
        _=run.ContinueWith(t=>{_=t.Exception;stop.Dispose();},TaskScheduler.Default);
    }
}
