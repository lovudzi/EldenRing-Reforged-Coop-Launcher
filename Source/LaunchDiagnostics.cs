using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace EldenRingLauncher;

internal sealed class LaunchTrace
{
    internal DateTime BeganUtc { get; }=DateTime.UtcNow;
    internal OwnedGameIdentity? OwnedGame {get;set;}
    internal LaunchSteps? Steps {get;init;}
    internal void MarkStep(int step) {
        if(Steps is {} steps&&steps.Advance(step)) {
            var row=steps.Read()[step-1];
            Add(row.Label+": "+row.State+".");
        }
    }
    private readonly Queue<string> lines=new();
    private readonly object gate=new();
    private readonly Dictionary<string,string> nativeMap=new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> cliOutput=[];
    private readonly List<string> voiceEvidence=[];
    private (string Path,string Text)? stockProfile;
    private readonly Dictionary<string,string> stockLogs=new(StringComparer.OrdinalIgnoreCase);
    internal void StockProfile(string path,string text) {lock(gate)stockProfile=(path,text);}
    internal (string Path,string Text)? StockProfile() {lock(gate)return stockProfile;}
    internal void StockLog(string path,string text) {
        if(TrackCoop)foreach(var row in text.Split('\n'))if(Coop203.KnownRuntimeIssue(row) is string issue)coopRuntimeIssue=issue;
        lock(gate) {
            var first=stockLogs.GetValueOrDefault(path);
            if(first is null)stockLogs[path]=text;
            else if(first!=text)stockLogs[path]=string.Join(Environment.NewLine,
                first.Split('\n').Concat(text.Split('\n')).Select(s=>s.TrimEnd('\r')).Distinct().Take(100));
        }
    }
    internal KeyValuePair<string,string>[] StockLogs() {lock(gate)return stockLogs.ToArray();}

    internal void VoiceEvidence(string row) { lock(gate) if(!voiceEvidence.Contains(row))voiceEvidence.Add(row); }
    internal string[] VoiceEvidence() {lock(gate)return voiceEvidence.ToArray();}
    internal string? FallbackReason {get;set;}
    internal bool AudioBankOpened {get;set;}
    internal bool AudioHookFailed {get;set;}
    internal string? AudioStatus {get;set;}
    internal bool CoopInProfile {get;set;}
    internal bool TrackCoop {get;set;}
    private volatile string? coopRuntimeIssue;
    internal string? CoopRuntimeIssue=>coopRuntimeIssue;
    internal void Native(string alias,string path){lock(gate)nativeMap[alias]=path;}
    internal string[] NativeMappings(){lock(gate)return nativeMap.Select(x=>x.Key+" = "+x.Value).ToArray();}
    internal string NativeErrorHint(string error) {
        lock(gate) {
            if(nativeMap.Count==0)return "";
            var matched=nativeMap.Where(x=>Regex.IsMatch(error,@"(?<![\w.-])"+Regex.Escape(x.Key)+@"(?![\w.-])",
                RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(100))).ToArray();
            if(matched.Length!=0)return Environment.NewLine+string.Join(Environment.NewLine,matched.Select(x=>x.Key+" = "+x.Value));
            return "";
        }
    }
    internal void RecordCli(string phase,string stdout,string stderr) {
        lock(gate)cliOutput.Add(phase+Environment.NewLine+"stdout:"+Environment.NewLine+stdout+
            Environment.NewLine+"stderr:"+Environment.NewLine+stderr);
    }
    internal string[] FullCli(){lock(gate)return cliOutput.ToArray();}
    internal string? Profile {get;private set;}
    internal string? ProfileSnapshot {get;private set;}
    internal string? Image {get;private set;}
    internal string? Directory {get;private set;}
    internal string[] Arguments {get;private set;}=[];
    internal void Bind(ProcessStartInfo info,string? profile) {
        Profile=profile;Image=info.FileName;Directory=info.WorkingDirectory;Arguments=info.ArgumentList.ToArray();
        if(profile!=null&&profile.StartsWith(ConfigBuilder.RunRoot+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&Disk.FileOk(profile))
            ProfileSnapshot=Disk.ReadText(profile,128*1024);
    }
    internal void Add(string line) {
        if(TrackCoop&&Coop203.KnownRuntimeIssue(line) is string issue)coopRuntimeIssue=issue;
        if(line.Length>4000)line=line[..4000];
        lock(gate) {
            if(lines.Count>=150)lines.Dequeue();
            lines.Enqueue(DateTime.UtcNow.ToString("HH:mm:ss.fff")+"Z  "+line);
        }
    }
    internal string[] Lines(){lock(gate)return lines.ToArray();}
}

internal sealed record LaunchFailureView(string Summary,string Dialog);

internal static class LaunchDiagnostics
{
    private static readonly Regex ErrorLine=new(
        @"(?i)\b(?:error|fatal|exception|panic|failed|ошибка|не удалось)\b|\berror\s*=",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));

    internal static bool IsErrorLine(string line)=>ErrorLine.IsMatch(line);

    internal static LaunchFailureView PresentFailure(string stage,string message) {
        static string Clip(string line,int length)=>line.Length<=length?line:line[..(length-1)]+"…";
        static bool Heading(string line)=>line is "stderr:" or "stdout:" or "Журнал штатного Reforged:";
        var lines=Redact(message,[]).Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries)
            .Select(x=>new string(x.Where(c=>!char.IsControl(c)||c=='\t').ToArray()).Trim())
            .Where(x=>x.Length!=0).ToArray();
        string cause=lines.FirstOrDefault(x=>!Heading(x))??"Загрузчик не сообщил причину.";
        var details=lines.Skip(1).Where(x=>!Heading(x)&&!string.Equals(x,cause,StringComparison.Ordinal)).ToArray();
        string? detail=details.LastOrDefault(IsErrorLine)??details.LastOrDefault();
        string summary=Clip(cause,240)+(detail is null?"":" · "+Clip(detail,240));
        var body=stage+": "+Clip(cause,600);
        if(detail is not null)body+=Environment.NewLine+Environment.NewLine+Clip(detail,800);
        return new(summary,body);
    }

    private static readonly Regex Credentials=new(
        @"(?im)(\b(?:cooppassword|session[_ -]?password|password|steam[_ -]?token|access[_ -]?key)\b)[ \t]*[:=][^\r\n]*",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(300));

    internal static string Redact(string report,IEnumerable<string> passwords) {
        foreach(string secret in passwords.Where(x=>!string.IsNullOrEmpty(x)).Distinct().OrderByDescending(x=>x.Length))
            if(secret.Length>=3) report=report.Replace(secret,"[скрыто]",StringComparison.Ordinal);
        return Credentials.Replace(report,"$1 = [скрыто]");
    }
    private static readonly string[] Names=["modengine2.log","modengine.log","ersc.log","ersc_launcher.log","seamlesscoop.log"];
    private static bool IsFolderLog(string file) {
        var name=Path.GetFileName(file);
        return Names.Any(s=>name.Equals(s,StringComparison.OrdinalIgnoreCase))||
            (Path.GetExtension(file).Equals(".log",StringComparison.OrdinalIgnoreCase)&&
             new[]{"modengine","ersc","seamless","me3","reforged"}.Any(s=>name.Contains(s,StringComparison.OrdinalIgnoreCase)));
    }
    internal static string[] LogPaths(IEnumerable<string?> roots) {
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var root in roots.Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)) {
            try {
                string folder=root!;
                foreach(var dir in new[]{folder,Path.Combine(folder,"logs"),Path.Combine(folder,"log"),Path.Combine(folder,"modengine2","logs")}) {
                    if(!Directory.Exists(dir))continue;
                    Disk.Check(dir);
                    foreach(var f in Directory.EnumerateFiles(dir).Take(1000))
                        if(IsFolderLog(f)&&Disk.FileOk(f))files.Add(f);
                }
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){}
        }
        return files.OrderByDescending(File.GetLastWriteTimeUtc).Take(10).ToArray();
    }
    internal static string[] ReforgedLogs(string? root)=>root is null?[]:LogPaths([
        Path.Combine(root,"internals","modengine","dll","logs","reforged")]);

    internal static string? RecentReforgedAttachError(string? root,DateTime beganUtc) {
        try {
            var matching=ReforgedLogs(root).FirstOrDefault(f=>File.GetLastWriteTimeUtc(f)>=beganUtc&&
                Tail(f).Contains("Could not locate ME3 attach config",StringComparison.Ordinal));
            return matching is null?null:"Reforged не получил служебный ME3_ATTACH_CONFIG (Could not locate ME3 attach config). Журнал: "+matching;
        }catch(Exception e) when(ContentScan.Recoverable(e)){return null;}
    }

    internal static string? RecentReforgedLauncherLog(string root,DateTime beganUtc) {
        try {
            var file=Path.Combine(root,"internals","launcher","output.log");
            if(!Disk.FileOk(file)||File.GetLastWriteTimeUtc(file)<beganUtc)return null;
            var text=Redact(string.Join(Environment.NewLine,Tail(file).Split('\n')
                .Where(x=>!string.IsNullOrWhiteSpace(x)).TakeLast(14)),[]);
            if(text.Length>2200)text=text[^2200..];
            return "Журнал штатного Reforged:"+Environment.NewLine+text;
        }catch(Exception e) when(ContentScan.Recoverable(e)){return null;}
    }

    internal static string Tail(string path) {
        Disk.Check(path);
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        var length=stream.Length;
        var probe=new byte[3];int probeLength=stream.Read(probe);
        var encoding=probeLength>=2&&probe[0]==255&&probe[1]==254?Encoding.Unicode:
            probeLength>=2&&probe[0]==254&&probe[1]==255?Encoding.BigEndianUnicode:Encoding.UTF8;
        var start=Math.Max(0,length-28000);
        if(encoding!=Encoding.UTF8)start-=start%2;
        stream.Position=start;
        using var reader=new BinaryReader(stream,encoding,leaveOpen:true);
        string text=encoding.GetString(reader.ReadBytes((int)(length-start))).TrimStart('\ufeff');
        return string.Join(Environment.NewLine,text.Replace("\r\n","\n").Split('\n').Skip(start>0?1:0).TakeLast(45));
    }

    private static readonly Regex ProfilePath = new(
        """^(?:path|source)[ \t]*=[ \t]*(?<value>"(?:[^"\\]|\\.)*"|'[^']*')[ \t]*(?:#.*)?$""",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(300));

    private sealed record ProfileRow(string Table,string RealId,string Alias,string FullPath,bool Early,bool Enabled,bool Exists,string Body);
    internal static string[] InspectProfile(string profile,CancellationToken ct,LaunchTrace? trace=null,bool custom=false) {
        var entries=new List<string>();
        var missing=new List<string>();
        var rows=new List<ProfileRow>();
        var block=new List<string>();
        string table="";
        bool elden=false,offline=false,declaresSavefile=false;
        var root=Path.GetDirectoryName(Disk.Full(profile))!;
        var option=RegexOptions.CultureInvariant;
        var timeout=TimeSpan.FromMilliseconds(300);
        bool Meta(string key,string value) => block.Any(x=>Regex.IsMatch(x,@"^"+key+@"\s*=\s*"+value+@"\s*(?:#.*)?$",option,timeout));
        void Flush() {
            if(table is not ("[[packages]]" or "[[natives]]"))return;
            bool native=table=="[[natives]]";
            var matches=block.Select(x=>ProfilePath.Match(x)).Where(x=>x.Success).ToArray();
            if(matches.Length!=1)throw new IOException("В "+table+" нужен один распознаваемый путь path.");
            var literal=matches[0].Groups["value"].Value;
            string declared=literal[0]=='"'?System.Text.Json.JsonSerializer.Deserialize<string>(literal)!:literal[1..^1];
            string actual=Disk.Full(Path.GetFullPath(declared,root));Disk.Check(actual);
            string basename=Path.GetFileName(Path.TrimEndingDirectorySeparator(actual));
            string? id=block.Select(x=>Regex.Match(x,"""^id\s*=\s*["'](?<id>[^"']+)["']""",option,timeout))
                .FirstOrDefault(x=>x.Success)?.Groups["id"].Value;
            string alias=native?"native"+(1+rows.Count(x=>x.Table=="[[natives]]")):id??basename;
            string real=native?basename:id??basename;
            bool exists=native?Disk.FileOk(actual):System.IO.Directory.Exists(actual);
            if(native) {trace?.Native(alias,actual);trace?.Native(real,actual);if(id!=null)trace?.Native(id,actual);}
            rows.Add(new(table,real,alias,actual,Meta("load_early","true"),!Meta("enabled","false"),exists,string.Join("\n",block)));
            entries.Add(native?alias+" = "+real+" → "+actual+(exists?" [есть]":" [не найдено]"):
                table+" "+real+" → "+actual+(exists?" [есть]":" [не найдено]"));
            if(!exists)missing.Add(alias+" = "+actual);
            else if(native)Disk.Pe64(actual,requireDll:true);
        }
        foreach(var raw in Disk.ReadText(profile,128*1024).Split('\n')) {
            ct.ThrowIfCancellationRequested();
            string line=raw.Trim();
            if(Regex.IsMatch(line,@"^\[\[?[^\]]+\]\]?(?:\s*#.*)?$",option,timeout)) {
                Flush();block.Clear();table=line.Split('#')[0].Trim();continue;
            }
            if(table==""&&Regex.IsMatch(line,@"^savefile\s*=",option,timeout))declaresSavefile=true;
            if(table==""&&Regex.IsMatch(line,@"^start_online\s*=\s*false\s*(?:#.*)?$",option,timeout))offline=true;
            if(table=="[[supports]]"&&Regex.IsMatch(line,"""^game\s*=\s*["']elden-?ring["']\s*(?:#.*)?$""",option,timeout))elden=true;
            block.Add(line);
        }
        Flush();
        if(!elden||!offline)throw new IOException("Нужен профиль Elden Ring с явно указанным start_online = false. Оригинал не изменён.");
        if(entries.Count==0)throw new IOException("В профиле ME3 нет распознанных путей пакетов и DLL.");
        if(missing.Count>0)throw new IOException("Не найдены компоненты профиля ME3: "+string.Join("; ",missing.Take(8)));
        foreach(var collection in rows.GroupBy(row=>row.Table)) {
            var ids=new Dictionary<string,ProfileRow>(StringComparer.Ordinal);
            var uniqueNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var row in collection){
                if(!uniqueNames.Add(row.RealId))throw new IOException("Повторяющийся ID ME3 «"+row.RealId+"»: "+row.FullPath);
                ids.Add(row.RealId,row);
            }
            var edges=ids.Keys.ToDictionary(k=>k,_=>new List<string>(),StringComparer.Ordinal);
            foreach(var row in ids.Values)
            foreach(Match array in Regex.Matches(row.Body,@"(?m)^load_(?<order>after|before)\s*=\s*\[(?<items>[^\]]*)\]",option,timeout))
            foreach(Match dep in Regex.Matches(array.Groups["items"].Value,@"\{(?<obj>[^}]+)\}",option,timeout)) {
                var body=dep.Groups["obj"].Value;
                var key=Regex.Match(body,"""\bid\s*=\s*["'](?<id>[^"']+)["']""",option,timeout);
                if(!key.Success)continue; // ME3's parser reports unsupported syntax.
                var id=key.Groups["id"].Value;
                if(!ids.TryGetValue(id,out var target)||!target.Enabled) {
                    if(Regex.IsMatch(body,@"\boptional\s*=\s*true\b",option,timeout))continue;
                    throw new IOException("ME3: для "+row.RealId+" недоступна зависимость «"+id+"». "+row.FullPath+
                        trace?.NativeErrorHint(id));
                }
                bool after=array.Groups["order"].Value=="after";
                var first=after?target:row;var second=after?row:target;
                if(second.Early&&!first.Early)throw new IOException("ME3: DLL ранней загрузки "+second.RealId+" не может зависеть от поздней DLL "+first.RealId+".");
                edges[first.RealId].Add(second.RealId);
            }
            var visiting=new HashSet<string>(StringComparer.Ordinal);
            var visited=new HashSet<string>(StringComparer.Ordinal);
            void Visit(string id) {
                if(visited.Contains(id))return;
                if(!visiting.Add(id))throw new IOException("ME3: цикл зависимостей у "+id+".");
                foreach(var next in edges[id])Visit(next);
                visiting.Remove(id);visited.Add(id);
            }
            foreach(var id in ids.Keys)Visit(id);
        }
        foreach(var native in rows.Where(row=>row.Table=="[[natives]]"&&row.Enabled&&row.RealId.Equals("ersc.dll",StringComparison.OrdinalIgnoreCase))) {
            if(trace!=null)trace.CoopInProfile=true;
            var folder=Path.GetDirectoryName(native.FullPath)!;
            var ini=Path.Combine(folder,"ersc_settings.ini");
            var locale=Path.Combine(folder,"locale");
            Disk.Check(locale);
            if(!Disk.FileOk(ini))throw new IOException(native.Alias+" = "+native.FullPath+"; рядом не найден "+ini);
            if(!System.IO.Directory.Exists(locale)||!System.IO.Directory.EnumerateFiles(locale,"*.json").Any(Disk.FileOk))
                throw new IOException(native.Alias+" = "+native.FullPath+"; не найдены JSON-файлы локализации в "+locale+". Выберите полностью распакованный Seamless Co-op.");
            var crashpad=Path.Combine(folder,"crashpad","crashpad_handler.exe");
            if(!Disk.FileOk(crashpad))entries.Add("Предупреждение: в выбранной копии Co-op не найден "+crashpad);
            if(custom) {
                if(declaresSavefile)throw new IOException("В готовом профиле Co-op уберите конфликтующее поле savefile: отдельный слот задаёт только ersc_settings.ini.");
                var ext=new IniDocument(ini).Get("SAVE/save_file_extension");
                if(!"co2".Equals(ext,StringComparison.OrdinalIgnoreCase)&&!"errcoop".Equals(ext,StringComparison.OrdinalIgnoreCase)&&!"errco2".Equals(ext,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("В готовом профиле задайте отдельный слот .co2 либо .errcoop в "+ini+". Исходный INI не изменён.");
            }
        }
        foreach(var native in rows.Where(row=>row.Table=="[[natives]]"&&row.RealId.Equals("reforged.dll",StringComparison.OrdinalIgnoreCase))) {
            var parent=Path.GetDirectoryName(native.FullPath)!;
            var config=Path.Combine(parent,"reforged.toml");
            entries.Add("Reforged оставлен в своём каталоге: "+parent+"; соседний reforged.toml "+
                (Disk.FileOk(config)?"найден: "+config:"не найден (сверьте со штатным архивом ERR)."));
        }
        return entries.ToArray();
    }

    internal static string Report(LauncherConfig c,LaunchTrace? trace,CancellationToken ct) {
        var b=new StringBuilder("ELDEN RING • ДИАГНОСТИКА ЗАПУСКА R"+typeof(LaunchTrace).Assembly.GetName().Version!.ToString(3)+"\r\n");
        var passwords=new List<string>();
        var recent=trace?.Lines()??[];
        void Line(string name,string? value)=>b.Append(name).Append(": ").AppendLine(value??"(не найдено / не задано)");
        void FileEntry(string name,string? file) {
            if(file is null){Line(name,null);return;}
            if(!Disk.FileOk(file)){Line(name,file+" [нет или нет доступа]");return;}
            var i=new FileInfo(file);
            string? version=i.Extension.Equals(".exe",StringComparison.OrdinalIgnoreCase)||i.Extension.Equals(".dll",StringComparison.OrdinalIgnoreCase)
                ?FileVersionInfo.GetVersionInfo(file).FileVersion:null;
            Line(name,$"{file} | {i.Length} байт | {i.LastWriteTimeUtc:u}"+(string.IsNullOrEmpty(version)?"":" | "+version));
        }
        void Section(string title,Action work) {
            b.AppendLine().AppendLine("=== "+title+" ===");
            try{ct.ThrowIfCancellationRequested();work();}
            catch(Exception e) when(e is not OperationCanceledException){Line("Ошибка чтения",e.Message);}
        }
        Section("Текущая конфигурация (без секретов)",()=>{
            Line("UTC",DateTime.UtcNow.ToString("u"));
            FileEntry("launcher_config.json",ConfigStore.Pathname);
            try {
                var disk=ConfigStore.Read();
                Line("Состояние на диске",$"{disk.Mode}; {disk.Enabled}; Game={disk.Game}; ME2={disk.Engine}; Coop={disk.Coop}; ERR={disk.Reforged}; Voice={disk.Voice}");
                Line("Патч из JSON",disk.Patch?.PatchSha256);
            } catch(Exception e){Line("Ошибка JSON",e.Message);}
            Line("Текущие переключатели",$"{c.Mode}; {c.Enabled}");
            Line("Корень сканирования",c.Root);
            Line("Steam / игра",$"{GameLauncher.SteamRunning()} / {GameLauncher.GameRunning()}");
            FileEntry("Steam",c.Steam);
            FileEntry("Игра",Disk.Child(c.Game,"eldenring.exe"));
            FileEntry("dinput8.dll рядом с игрой",Disk.Child(c.Game,"dinput8.dll"));
            FileEntry("ME2 EXE",Disk.Child(c.Engine,"modengine2_launcher.exe"));
            FileEntry("ME2 DLL",Disk.Child(c.Engine,"modengine2","bin","modengine2.dll"));
            FileEntry("Исходный TOML",Disk.Child(c.Engine,"config_eldenring.toml"));
            FileEntry("Сохранённый ME3 EXE",c.Me3Executable);
            FileEntry("Сохранённый ME3 профиль",c.Me3Profile);
            FileEntry("Штатный профиль ERR",c.ReforgedProfile);
        });
        Section("Реальные файлы модов",()=>{
            foreach(var dir in new[]{c.Coop,Disk.Child(c.Game,"SeamlessCoop"),Disk.Child(trace?.Profile is null?null:Path.GetDirectoryName(trace.Profile),"SeamlessCoop")}
                .Where(x=>x!=null).Distinct(StringComparer.OrdinalIgnoreCase)) {
                FileEntry("Co-op DLL",ModScanner.CoopDll(dir));
                var ini=Path.Combine(dir!,"ersc_settings.ini");
                FileEntry("Co-op INI",ini);
                if(!Disk.FileOk(ini))continue;
                try {
                    var doc=new IniDocument(ini);
                    var secret=doc.Get("PASSWORD/cooppassword");
                    if(secret is not null)passwords.Add(secret);
                    Line("Пароль сессии",IniDocument.PasswordOk(secret)?"задан (не выводится)":"отсутствует или не подходит");
                    Line("Расширение сейва",doc.Get("SAVE/save_file_extension"));
                    foreach(var key in IniDocument.CoopKeys.Skip(1))Line(key,doc.Get(key));
                }catch(Exception e){Line("Ошибка INI",e.Message);}
            }
            FileEntry("DLL в Game/SeamlessCoop (отдельно от INI)",Disk.Child(c.Game,"SeamlessCoop","ersc.dll"));
            FileEntry("INI из редактора Co-op",c.LastCoopSettingsIni);
            Line("Co-op выбран для тумблера",c.Enabled.HasFlag(Mods.Coop)?ModScanner.EffectiveCoop(c):"выключен");
            FileEntry("Unlock FPS DLL",OptionalMods.Find(Component.Fps,c.Fps)?.Dll);
            FileEntry("Quest Log DLL",OptionalMods.Find(Component.Quest,c.Quest)?.Dll);
            Line("Лимит FPS",c.FpsCap?.ToString()??"Как в INI");
            Line("Корень ERR",c.Reforged);
            var identified=ModScanner.ErrEvidence(c.Reforged).ToArray();
            foreach(var f in identified)FileEntry("ERR: обнаруженный кандидат DLL (не обязательно загружается)",f);
            if(identified.Length==0)Line("ERR DLL",null);
            FileEntry("ERR regulation.bin",Disk.Child(ModScanner.ErrData(c.Reforged),"regulation.bin"));
            var voice=ModScanner.VoiceData(c.Voice);
            Line("Корень озвучки",voice??c.Voice);
            if(voice!=null)foreach(string kind in new[]{"sd","sound","msg"}) {
                var dir=Path.Combine(voice,kind);
                if(!System.IO.Directory.Exists(dir)){Line(kind,"нет");continue;}
                Disk.Check(dir);
                var options=new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=8,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
                Line(kind,string.Join(", ",System.IO.Directory.EnumerateFiles(dir,"*",options).Take(8).Select(f=>Path.GetRelativePath(voice,f))));
            }
            FileEntry("Озвучка regulation.bin",Disk.Child(voice,"regulation.bin"));
            FileEntry("Патч regulation.bin",Disk.Child(c.Patches,"regulation.bin"));
            FileEntry("patch_meta.json",Disk.Child(c.Patches,"patch_meta.json"));
        });
        Section("Проверка выбранной комбинации",()=>{
            var plan=ConflictValidator.VerifySelection(c,ct);
            if(trace?.Profile is null&&c.Mode==LaunchMode.ModEngine2) {
                var native=new List<string>();
                if(ModScanner.CoopDll(plan.Coop) is string coopDll)native.Add(coopDll);
                native.AddRange(plan.ErrDlls);
                var layers=new List<(string,string)>();
                if(plan.MergedRegulation!=null)layers.Add(("путь патча до подготовки",c.Patches));
                if(plan.VoiceData!=null)layers.Add(("russian-voice",plan.VoiceData));
                if(plan.ErrData!=null)layers.Add(("reforged",plan.ErrData));
                b.AppendLine("Предпросмотр TOML, не использованный при запуске:");
                b.AppendLine(ConfigBuilder.MakeToml(native,layers));
            }
            Line("Результат",plan.Patch is null?"базовая проверка файлов пройдена; результат адаптации см. в последней попытке":"подтверждены контрольные суммы ручного патча");
            if(c.Enabled.HasFlag(Mods.Voice)&&c.Mode==LaunchMode.ModEngine2)
                Line("Звук","Штатный ME2 2.1 нельзя считать поддерживающим замену звука. Используйте подтверждённый профиль ME3.");
        });
        Section("Этапы запуска",()=>{
            if(trace?.Steps is not {} steps){b.AppendLine("Нет попытки запуска в этом окне.");return;}
            foreach(var step in steps.Read())Line(step.Label,step.State);
            if(steps.Coop) b.AppendLine("Поиск ПК, готовность адаптера и совпадение настроек не подтверждают вход в мир.");
        });
        Section("Последняя попытка и использованный профиль",()=>{
            if(trace is null){b.AppendLine("Нет попытки запуска в этом окне.");return;}
            Line("Начало UTC",trace.BeganUtc.ToString("u"));
            Line("Запущенный EXE",trace.Image);
            Line("WorkingDirectory",trace.Directory);
            for(int i=0;i<trace.Arguments.Length;i++)Line("argv["+i+"]",trace.Arguments[i]);
            FileEntry("Профиль",trace.Profile);
            if(trace.Profile is string staged&&Path.GetExtension(staged).Equals(".toml",StringComparison.OrdinalIgnoreCase)&&Disk.FileOk(staged))
                b.AppendLine(Disk.ReadText(staged,128*1024));
            if(trace.Profile is string stagedMe3&&Path.GetExtension(stagedMe3).Equals(".me3",StringComparison.OrdinalIgnoreCase)&&
                Disk.FileOk(stagedMe3)&&stagedMe3.StartsWith(ConfigBuilder.RunRoot+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                b.AppendLine(Disk.ReadText(stagedMe3,128*1024));
            if(trace.ProfileSnapshot is {} snapshot&&!Disk.FileOk(trace.Profile))b.AppendLine(snapshot);
            foreach(var item in trace.NativeMappings())Line("DLL профиля",item);
            foreach(var item in trace.VoiceEvidence())Line("Озвучка",item);
            if(trace.StockProfile() is {} stock) {
                Line("Фактический профиль Reforged / ME3",stock.Path);
                b.AppendLine(stock.Text);
            }
            foreach(var log in trace.StockLogs()) {
                Line("Свежий журнал ME3",log.Key);
                b.AppendLine(log.Value);
            }
            foreach(string message in recent)b.AppendLine(message);
            foreach(var full in trace.FullCli())b.AppendLine(full);
        });
        Section("Найденные журналы (конец файла)",()=>{
            var paths=LogPaths(new[]{c.Game,c.Engine,c.Coop,c.Reforged,Disk.Child(c.Reforged,"internals","launcher"),Disk.Child(c.Reforged,"internals","modengine"),
                Disk.Child(c.Game,"SeamlessCoop"),trace?.Directory,
                trace?.Profile is null?null:Path.GetDirectoryName(trace.Profile)})
                .Concat(ReforgedLogs(ContentScan.ErrAt(c.Reforged)?.Root)).Distinct(SignatureIndex.Cmp).ToArray();
            if(paths.Length==0)b.AppendLine("Журнал ME2 / Co-op не найден в проверенных каталогах. См. stdout/stderr выше.");
            foreach(var f in paths) {
                ct.ThrowIfCancellationRequested();
                try {
                    var time=File.GetLastWriteTimeUtc(f);
                    FileEntry(trace!=null&&time<trace.BeganUtc?"Старый журнал (не от этой попытки)":"Журнал",f);
                    b.AppendLine(Tail(f));
                }catch(Exception e) when(e is IOException or UnauthorizedAccessException){Line("Ошибка журнала",e.Message);}
            }
        });
        return Redact(b.ToString(),passwords);
    }
}
