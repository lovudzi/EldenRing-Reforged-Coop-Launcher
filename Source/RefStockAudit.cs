using Tomlyn;
using Tomlyn.Model;

namespace EldenRingLauncher;

internal static class RefStockAudit
{
    internal static string ProfilePath(string root)=>Path.Combine(root,"internals","modengine","err_offline.me3");

    internal static string[] LogFolders(string root,string localData)=>new[]{
        Path.Combine(localData,"garyttierney","me3","data","logs","err_offline"),
        Path.Combine(localData,"garyttierney","me3","logs","err_offline"),
        Path.Combine(root,"me3-logs","err_offline"),
        Path.Combine(root,"logs","err_offline"),
        Path.Combine(root,"internals","modengine","logs","err_offline")
    };

    internal static (bool Found,bool Ordered,string[] Natives) Inspect(string profile,string text,string root) {
        var doc=Toml.ToModel(text);
        var paths=(doc.GetValueOrDefault("packages") as TomlTableArray??new())
            .Select(r=>r.GetValueOrDefault("path") as string).Where(s=>!string.IsNullOrEmpty(s))
            .Select(path=>Path.GetFullPath(path!,Path.GetDirectoryName(profile)!)).ToArray();
        int main=Array.FindIndex(paths,p=>SignatureIndex.Eq(p,Path.Combine(root,"mod")));
        int addon=Array.FindIndex(paths,p=>SignatureIndex.Eq(p,Path.Combine(root,"addons",ErrOfflineSession.AddonName)));
        var natives=(doc.GetValueOrDefault("natives") as TomlTableArray??new())
            .Select(r=>r.GetValueOrDefault("path") as string).OfType<string>().ToArray();
        return (addon>=0, main>=0&&addon>main,natives);
    }

    internal static string[] FreshLogs(string root,string localData,DateTime beganUtc) {
        var files=new List<string>();
        foreach(string folder in LogFolders(root,localData).Distinct(SignatureIndex.Cmp)) {
            try {
                if(!Directory.Exists(folder))continue;
                Disk.Check(folder);
                files.AddRange(Directory.EnumerateFiles(folder,"*.log").Take(100).Where(file=>
                    Disk.FileOk(file)&&File.GetLastWriteTimeUtc(file)>=beganUtc));
            }catch(Exception e) when(ContentScan.Recoverable(e)){}
        }
        return files.OrderByDescending(File.GetLastWriteTimeUtc).Take(3).ToArray();
    }

    internal static void ExplainDirectRoute(string root,LaunchTrace trace) {
        string profile=ProfilePath(root);
        try {
            if(Disk.FileOk(profile)) {
                string text=Disk.ReadText(profile,128*1024);
                var stock=Inspect(profile,text,root);
                trace.VoiceEvidence(stock.Found&&stock.Ordered
                    ?"Предыдущий штатный профиль перечислял один общий аддон. Для проверки двух пакетов выбран прямой ME3."
                    :"Предыдущий штатный профиль не подтвердил SHIMON после ERR. Выбран прямой ME3.");
            } else trace.VoiceEvidence("Нет проверяемого штатного профиля с двумя слоями SHIMON. Выбран прямой ME3 до запуска игры.");
            var logs=FreshLogs(root,Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),trace.BeganUtc.AddDays(-1));
            if(logs.FirstOrDefault() is string previous) {
                var old=LaunchDiagnostics.Tail(previous);
                if(HookUnavailable(old))trace.VoiceEvidence("Предыдущий лог штатного ME3 сообщал о недоступном Wwise; результат этой сессии проверяется отдельно.");
            }
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is TomlException or InvalidOperationException) {
            trace.VoiceEvidence("Старый штатный профиль или лог не удалось проверить. Выбран проверяемый прямой профиль: "+e.Message);
        }
    }

    internal static bool HookUnavailable(string log) =>
        log.Contains("skipping Wwise hook",StringComparison.OrdinalIgnoreCase)||
        log.Contains("WwiseOpenFileByName not found",StringComparison.OrdinalIgnoreCase)||
        log.Contains("failed to attach asset override hooks",StringComparison.OrdinalIgnoreCase);

    internal static void Capture(string root,LaunchTrace trace,bool final) {
        string profile=ProfilePath(root);
        try {
            if(Disk.FileOk(profile)&&File.GetLastWriteTimeUtc(profile)>=trace.BeganUtc) {
                var text=Disk.ReadText(profile,128*1024);
                trace.StockProfile(profile,text);
                var info=Inspect(profile,text,root);
                trace.VoiceEvidence(info.Found
                    ?info.Ordered?"Свежий err_offline.me3: штатный ERR перед дополнением SHIMON."
                        :"Свежий err_offline.me3 включает SHIMON, но не подтверждён порядок после mod Reforged."
                    :"В свежем err_offline.me3 нет пакета SHIMON.");
                foreach(var dll in info.Natives)trace.VoiceEvidence("Штатная DLL в err_offline.me3: "+dll);
            } else if(final)trace.VoiceEvidence("Нет свежего err_offline.me3: регистрация SHIMON штатным загрузчиком не подтверждена.");
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is TomlException or InvalidOperationException) {
            trace.VoiceEvidence("Не удалось разобрать штатный err_offline.me3: "+e.Message);
        }
        foreach(string file in FreshLogs(root,Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),trace.BeganUtc)) {
            try{trace.StockLog(file,LaunchDiagnostics.Tail(file));}
            catch(Exception e) when(ContentScan.Recoverable(e)){trace.Add("Не удалось прочитать журнал ME3: "+e.Message);}
        }
    }
}
