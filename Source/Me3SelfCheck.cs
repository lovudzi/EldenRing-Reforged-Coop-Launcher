using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace EldenRingLauncher;

internal static class Me3SelfCheck
{
    internal sealed record CliOutput(int Exit,string Stdout,string Stderr);

    internal static async Task<CliOutput> Run(string exe,string cwd,CancellationToken ct,params string[] args) {
        var info=new ProcessStartInfo(exe){WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        // Keep the command an inspection: it must never start Elden Ring or inject a DLL.
        info.Environment["NO_COLOR"]="1";
        using var child=Process.Start(info)??throw new IOException("Не удалось запустить проверку me3.exe.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        static async Task<string> Read(StreamReader reader,CancellationToken token) {
            var output=new StringBuilder();var buffer=new char[4096];int n;
            while((n=await reader.ReadAsync(buffer.AsMemory(),token))!=0) {
                if(output.Length+n>512*1024)throw new IOException("Вывод проверки ME3 превысил 512 КиБ на поток.");
                output.Append(buffer,0,n);
            }
            return output.ToString();
        }
        try {
            var stdout=Read(child.StandardOutput,timeout.Token);
            var stderr=Read(child.StandardError,timeout.Token);
            await Task.WhenAll(stdout,stderr,child.WaitForExitAsync(timeout.Token));
            return new(child.ExitCode,await stdout,await stderr);
        }catch(OperationCanceledException) when(!ct.IsCancellationRequested) {
            throw new IOException("ME3 не закончил проверку за 30 секунд. Игра не запускалась.");
        }finally {
            try{if(!child.HasExited)child.Kill(entireProcessTree:true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
    }

    private static void Record(LaunchTrace trace,string phase,CliOutput result) {
        trace.RecordCli(phase,result.Stdout,result.Stderr);
        if(result.Exit==0)return;
        var excerpt=string.IsNullOrWhiteSpace(result.Stderr)?result.Stdout:result.Stderr;
        excerpt=LaunchDiagnostics.Redact(excerpt,[]).Trim();
        if(excerpt.Length>2500)excerpt=excerpt[^2500..];
        throw new IOException("ME3: "+phase+" завершилась с ошибкой (код "+result.Exit+")."+
            (excerpt.Length>0?Environment.NewLine+excerpt:" Загрузчик не прислал текст ошибки.")+
            trace.NativeErrorHint(excerpt));
    }

    internal static async Task Check(PreparedRun run,LaunchTrace trace,CancellationToken ct) {
        foreach(var line in run.BuildNotes??[])trace.Add(line);
        if(run.Plan.DllNote is string dllNote)trace.Add(dllNote);
        if(VerifiedAddons.Explain(run.Plan) is string bundle)trace.Add(bundle);
        ShimonVoice.VerifyMe3(run,trace,ct);
        if(run.Stock is {} stock) {
            ErrOfflineSession.Verify(stock,run.Plan,ct);
            if(run.DirectStockMe3!=null) {
                _=Me3Runtime.RequireErrAttachBuild(stock.Root,ct);
                trace.Add("Self-Check: подтверждён комплектный ME3 Reforged; прямой профиль будет проверен до старта игры.");
            }
            if(run.Plan.Shimon is {} voice) {
                string sample=ShimonVoice.OverlayBank(voice,run.Plan.ShimonEdition!.Value);
                trace.VoiceEvidence("SHIMON: найден источник "+sample+"; жёсткие ссылки проверяются перед запуском.");
            }
            if(run.DirectStockMe3==null)trace.Add("Self-Check: проверен штатный ReforgedLauncher.exe --offline. Состав и запуск игры через него проверяются самим ERR.");
            return;
        }
        if(run.Recipe is {} recipe) {
            trace.Add("Штатный источник Reforged: "+recipe.Source);
            if(run.Plan.Shimon!=null)trace.Add(System.IO.Directory.Exists(Path.Combine(run.Folder,"shimon_filtered"))?
                "SHIMON: подключены только папки звука и текста, без regulation.bin и без копирования ресурсов.":
                "SHIMON: для этого тома не создан фильтрующий слой; при конфликте используется защитный слой regulation.bin Reforged.");
        }
        if(run.Plan.Config.Mode!=LaunchMode.ModEngine3) {
            if(run.Plan.Config.Enabled==Mods.None)GameLauncher.VerifyCleanGame(run.Plan.Game);
            trace.Add("Self-Check: этот режим не использует ME3.");
            return;
        }
        string exe=run.ReforgedMe3??run.Plan.Engine??throw new IOException("Не найден комплектный me3.exe.");
        string profile=run.Toml??throw new IOException("Не найден сгенерированный профиль ME3.");
        if(run.ReforgedMe3!=null) {
            Me3Runtime.RequireErrAttachBuild(run.Recipe!.Directory,ct);
            trace.Add("Self-Check: используется штатная сборка ME3 для ME3_ATTACH_CONFIG, а не общий ME3 0.13.0.");
            await VerifyWithCli(exe,profile,trace,ct);
        } else await CheckProfile(exe,profile,trace,ct);
    }

    internal static async Task CheckProfile(string exe,string profile,LaunchTrace trace,CancellationToken ct,bool custom=false) {
        Me3Runtime.RequireCompatible(exe,ct);
        await VerifyWithCli(exe,profile,trace,ct,custom);
    }

    internal static async Task VerifyWithCli(string exe,string profile,LaunchTrace trace,CancellationToken ct,bool custom=false,bool pinnedVendor=false) {
        var cwd=Path.GetDirectoryName(Disk.Full(exe))!;
        var version=await Run(exe,cwd,ct,"--version");
        Record(trace,"проверка версии",version);
        var match=Regex.Match(version.Stdout.Trim(),@"^me3\s+(?<v>[0-9]+\.[0-9]+\.[0-9]+)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        if(!pinnedVendor&&(!match.Success||!Version.TryParse(match.Groups["v"].Value,out var actual)||actual<Me3Runtime.Minimum))
            throw new IOException("Требуется ME3 0.13.0 или новее. Ответ me3 --version: "+version.Stdout.Trim());
        trace.Add("Self-Check: запускаю только profile show --file (без игры).");
        foreach(var entry in LaunchDiagnostics.InspectProfile(profile,ct,trace,custom))trace.Add(entry);
        var show=await Run(exe,cwd,ct,"profile","show","--file",Disk.Full(profile));
        Record(trace,"проверка профиля",show);
        trace.Add("Self-Check: ME3 прочитал профиль, все объявленные папки и DLL проверены.");
    }
}
