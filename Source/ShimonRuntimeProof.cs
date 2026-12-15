using System.Text;
using System.Text.RegularExpressions;

namespace EldenRingLauncher;

internal static class ShimonRuntimeProof
{
    private static readonly Regex Override=new(
        """(?i)\boverride\s*=\s*(?:"(?<path>[^"\r\n]+)"|(?<path>[^\r\n]*?\.(?:bnk|wem)))(?=\s|$)""",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));

    internal static string Normalize(string path) {
        string p=path.Replace('\\','/');
        while(p.Contains("//",StringComparison.Ordinal))p=p.Replace("//","/");
        if(p.StartsWith("/?/",StringComparison.Ordinal))p=p[3..];
        return p;
    }

    internal static (string? Opened,bool HookFailed) Inspect(string file,IReadOnlyDictionary<string,string> exact) {
        Disk.Check(file);
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        using var reader=new StreamReader(stream,Encoding.UTF8,true);
        const long limit=32*1024*1024;
        bool failed=false;string? opened=null;
        while(stream.Position<limit&&reader.ReadLine() is string line) {
            if(line.Length>8000)continue;
            failed|=RefStockAudit.HookUnavailable(line);
            if(opened!=null)continue;
            var m=Override.Match(line);
            if(m.Success&&line.AsSpan(0,m.Index).Contains("wwise",StringComparison.OrdinalIgnoreCase)&&
                exact.TryGetValue(Normalize(m.Groups["path"].Value),out string? source))
                opened="ME3 открыл банк SHIMON: "+source+" (подмена: "+m.Groups["path"].Value+").";
        }
        return (opened,failed);
    }

    internal static void Save(LaunchTrace trace,string? workspace=null) {
        try {
            string root=Path.Combine(workspace??Workspace.Root,"diagnostics");
            Disk.Check(root);Directory.CreateDirectory(root);
            var file=Path.Combine(root,"last-shimon.txt");
            var lines=new[]{"Запуск SHIMON "+trace.BeganUtc.ToString("u"),trace.AudioStatus??"Нет подтверждения открытия банка в журнале."}
                .Concat(trace.VoiceEvidence());
            Disk.Write(file,LaunchDiagnostics.Redact(string.Join(Environment.NewLine,lines),[]));
            trace.Add("Краткий результат проверки SHIMON сохранён локально: "+file);
        }catch(Exception e) when(ContentScan.Recoverable(e)){trace.Add("Не удалось сохранить результат проверки SHIMON: "+e.Message);}
    }
}
