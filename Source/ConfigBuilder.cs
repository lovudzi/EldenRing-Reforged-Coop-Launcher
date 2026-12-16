using System.Text;

namespace EldenRingLauncher;

internal sealed class IniDocument
{
    private readonly string path;
    private readonly byte[] snapshot;
    private readonly string[] lines;
    private readonly string[] separators;
    private readonly bool bom;
    private readonly Dictionary<string,(int Line,int EqualsAt,string Value)> keys=new(StringComparer.OrdinalIgnoreCase);

    public static readonly string[] CoopKeys = {
      "PASSWORD/cooppassword","GAMEPLAY/allow_invaders","GAMEPLAY/death_debuffs",
      "SCALING/enemy_health_scaling","SCALING/enemy_damage_scaling","SCALING/enemy_posture_scaling",
      "SCALING/boss_health_scaling","SCALING/boss_damage_scaling","SCALING/boss_posture_scaling","SAVE/save_file_extension"
    };

    public IniDocument(string path) {
        this.path=path;
        snapshot=Disk.ReadBytes(path,1024*1024);
        bom=snapshot.AsSpan().StartsWith(new byte[]{239,187,191});
        string text=Disk.Utf8.GetString(snapshot.AsSpan(bom?3:0));
        if(text.Contains('\0'))throw new IOException("Файл INI содержит нулевые символы.");
        var parsed=new List<string>();var endings=new List<string>();
        for(int p=0;p<text.Length;) {
            int begin=p;
            while(p<text.Length&&text[p] is not ('\r' or '\n'))p++;
            parsed.Add(text[begin..p]);int after=p;
            if(p<text.Length&&text[p]=='\r')p++;
            if(p<text.Length&&text[p]=='\n')p++;
            endings.Add(text[after..p]);
        }
        lines=parsed.ToArray();separators=endings.ToArray();
        string section="";
        for(int i=0;i<lines.Length;i++) {
            var s=lines[i].Trim();
            if(s.Length==0||s.StartsWith(';')||s.StartsWith('#'))continue;
            if(s.StartsWith('[')&&s.EndsWith(']')){section=s[1..^1].Trim();continue;}
            int eq=lines[i].IndexOf('=');
            if(eq<1)continue;
            var key=section+"/"+lines[i][..eq].Trim();
            if(!keys.TryAdd(key,(i,eq,lines[i][(eq+1)..].Trim())))
                throw new IOException("Повторяющийся ключ в INI: "+key);
        }
    }

    internal string Pathname => path;
    public IReadOnlyDictionary<string,string> Values => keys.ToDictionary(x=>x.Key,x=>x.Value.Value,StringComparer.OrdinalIgnoreCase);
    public string? Get(string key)=> keys.TryGetValue(key,out var row)?row.Value:null;
    public void Save(IReadOnlyDictionary<string,string> updates)=>SaveCore(updates,false);
    internal void SaveStagedCoop(IReadOnlyDictionary<string,string> updates)=>SaveCore(updates,true);
    private void SaveCore(IReadOnlyDictionary<string,string> updates,bool stagedCoop) {
        var copy=(string[])lines.Clone();
        string? addedLocale=null;
        foreach(var pair in updates) {
            if(pair.Value.Any(char.IsControl)||pair.Value!=pair.Value.Trim())throw new IOException("Недопустимое значение "+pair.Key);
            if(!keys.TryGetValue(pair.Key,out var entry)) {
                if(stagedCoop&&pair.Key.Equals("LANGUAGE/mod_language_override",StringComparison.OrdinalIgnoreCase)){
                    addedLocale=pair.Value;
                    continue;
                }
                throw new IOException("Параметр отсутствует: "+pair.Key);
            }
            if(entry.Value!=pair.Value)copy[entry.Line]=copy[entry.Line][..(entry.EqualsAt+1)]+" "+pair.Value;
        }
        if(addedLocale is null&&copy.SequenceEqual(lines))return;
        var output=new StringBuilder();
        var nl=separators.FirstOrDefault(x=>x.Length!=0)??"\r\n";
        int languageSection=addedLocale is null?-1:Array.FindLastIndex(copy,x=>x.Trim().Equals("[LANGUAGE]",StringComparison.OrdinalIgnoreCase));
        for(int i=0;i<copy.Length;i++) {
            output.Append(copy[i]).Append(separators[i]);
            if(i==languageSection) {
                if(separators[i].Length==0)output.Append(nl);
                output.Append("mod_language_override = ").Append(addedLocale).Append(nl);
            }
        }
        if(addedLocale is not null&&languageSection<0) {
            if(copy.Length!=0&&separators[^1].Length==0)output.Append(nl);
            output.Append("[LANGUAGE]").Append(nl).Append("mod_language_override = ").Append(addedLocale).Append(nl);
        }
        Disk.Write(path,output.ToString(),snapshot,bom);
    }
    public static bool PasswordOk(string? value) =>
        !string.IsNullOrEmpty(value)&&value.Length<=1024&&value==value.Trim()&&!value.Any(char.IsControl);
    public static bool SaveExtensionOk(string? value) =>
        !string.IsNullOrEmpty(value)&&value.Length<=120&&value.All(char.IsAsciiLetterOrDigit)&&!value.Equals("sl2",StringComparison.OrdinalIgnoreCase);
    public static void ValidateForLaunch(string ini) {
        var doc=new IniDocument(ini);
        if(!PasswordOk(doc.Get("PASSWORD/cooppassword")))throw new IOException("Укажите общий пароль в «Параметры Co-op».");
        if(!SaveExtensionOk(doc.Get("SAVE/save_file_extension")))throw new IOException("Нет безопасного расширения сейвов Co-op. Сохранения не изменены.");
    }
}

internal sealed record PreparedRun(Plan Plan,string Folder,string? Toml,string? TomlSha256,ReforgedRecipe? Recipe=null,ErrStockLaunch? Stock=null,string? GuardHash=null,string? GuardFile=null,string? ReforgedMe3=null,string? DirectStockMe3=null,string[]? BuildNotes=null,string? EffectiveRegulation=null,CleanCoopRuntime? CoopRuntime=null,bool IntroLogosSupported=false);
internal static class ConfigBuilder
{
    public static string QuoteToml(string value) {
        if(value.Any(char.IsControl))throw new IOException("Управляющий символ в TOML.");
        return "\""+value.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";
    }
    internal static string MakeToml(IEnumerable<string> dlls,IEnumerable<(string Label,string Folder)> mods) {
        var result=new StringBuilder("[modengine]\r\ndebug = false\r\nexternal_dlls = [");
        result.AppendJoin(", ",dlls.Select(QuoteToml)).Append("]\r\n\r\n[extension.mod_loader]\r\nenabled = true\r\nloose_params = false\r\nmods = [\r\n");
        result.AppendJoin(",\r\n",mods.Select(p=>"  { enabled = true, name = "+QuoteToml(p.Label)+", path = "+QuoteToml(p.Folder)+" }"));
        result.Append("\r\n]\r\n\r\n[extension.scylla_hide]\r\nenabled = false\r\n");
        return result.ToString();
    }
    public static string RunRoot=>Workspace.Active;
    internal static PreparedRun Prepare(Plan p,CancellationToken ct) {
        CleanCoopRuntime.VerifyNoErr(p);
        if(ReforgedRecipe.Stock(p) is {} stock) {
            ErrOfflineSession.Verify(stock,p,ct);
            return new(p,p.Game,null,null,Stock:stock,DirectStockMe3:ErrVoiceDirect.VerifiedEngine(stock,p,ct));
        }
        if(p.Config.Mode==LaunchMode.Standard)return new(p,p.Game,null,null);
        ReforgedRecipe? recipe;
        try {recipe=ReforgedRecipe.Find(p,ct);}
        catch(IOException e) when(p.ErrData!=null) {
            throw new IOException("Не найден internals/launcher/ReforgedLauncher.exe. Восстановите файл из доверенного архива Reforged (проверьте журнал Защитника Windows). Резервный запуск требует полный совместимый офлайн-профиль. "+e.Message,e);
        }
        string? vendorEngine=recipe!=null&&recipe.Natives.Any(n=>Me3Runtime.UsesErrAttachConfig(n.File))?
            Me3Runtime.RequireErrAttachBuild(recipe.Directory,ct):null;
        var run=Path.Combine(RunRoot,"run-"+Guid.NewGuid().ToString("N"));
        Disk.Check(run); Directory.CreateDirectory(run);
        try {
            var dlls=new List<string>();
            var layers=new List<(string,string)>();
            string combined=Path.Combine(run,"active_profile");
            string? guardHash=null,guardFile=null;
            var errLayers=recipe?.Layers.Select(x=>(x.Id,x.Folder)).ToArray()??
                (p.ErrData==null?[]:new[]{("err",p.ErrData)});
            var adaptive=AdaptedBuild.Prepare(p,errLayers,ct);
            if(adaptive!=null)layers.Add(("launcher-adapted",adaptive.Folder));
            else if(p.QuestData is string questRoot) {
                if(p.Config.FilesMode==BuildFiles.Original)layers.Add(("quest-resources",questRoot));
                else {
                    string overlay=Path.Combine(run,"quest-resources");
                    QuestResources.Copy(questRoot,overlay,ct);layers.Add(("quest-resources",overlay));
                }
            }
            if(p.Shimon is ShimonPackage originalVoice&&p.Config.FilesMode==BuildFiles.Original) {
                layers.AddRange(ShimonVoice.Layers(originalVoice,p.ShimonEdition!.Value).Reverse());
            }else if(p.Shimon is ShimonPackage shimon) {
                var filtered=recipe==null?null:VoiceProjection.TryBuild(shimon,p.ShimonEdition!.Value,run,ct);
                if(filtered!=null)layers.AddRange(filtered.Reverse());
                else {
                    string? provider=recipe?.Layers.Select(x=>x.Folder).LastOrDefault(x=>Disk.FileOk(Path.Combine(x,"regulation.bin")))??p.ErrData;
                    guardHash=recipe==null?p.ShimonErrSha:ShimonVoice.ErrRegulationGuard(shimon,p.ShimonEdition!.Value,provider,ct);
                    if(guardHash is string expected) {
                        guardFile=Path.Combine(provider!,"regulation.bin");
                        // The pinned ME3 mapping chooses the last occurrence. Pin only ERR's original
                        // regulation file above SHIMON; do not copy any audio or merge PARAM here.
                        var dest=Path.Combine(combined,"regulation.bin");
                        Disk.Copy(guardFile,dest,ct);
                        if(!ConflictValidator.Match(expected,ConflictValidator.Hash(dest,ct)))
                            throw new IOException("regulation.bin Reforged изменился при подготовке профиля.");
                        layers.Add(("reforged-regulation",combined));
                    }
                    layers.AddRange(ShimonVoice.Layers(shimon,p.ShimonEdition!.Value).Reverse());
                }
            } else {
                if(p.Config.FilesMode==BuildFiles.Existing)ProfileBuilder.PrepareOverlay(p,combined,ct);
                if(Directory.Exists(combined))layers.Add(("compat",combined));
                if(p.VoiceData!=null)layers.Add(("russian-voice",p.VoiceData));
            }
            if(recipe!=null)layers.AddRange(recipe.Layers.Reverse());
            else if(p.ErrData!=null)layers.Add(("reforged",p.ErrData));
            CleanCoopRuntime? coopRuntime=null;
            if(CleanCoopRuntime.Applies(p)) {
                if(p.Config.Enabled==Mods.Coop&&layers.Count!=0)
                    throw new IOException("Чистый Co-op получил лишний пакет ресурсов. Игра не запускалась.");
                coopRuntime=CleanCoopRuntime.Prepare(p,Path.Combine(run,"SeamlessCoop"),ct);
                dlls.Add(coopRuntime.Dll);
            } else if(p.Coop!=null)
                dlls.Add(ModScanner.CoopDll(p.Coop)??throw new IOException("DLL Co-op изменилась после проверки."));
            // Only the chosen ERSC is registered. Vendored ERSC DLLs under ERR are not registered.
            if(recipe==null)dlls.AddRange(p.ErrDlls.Where(x=>!Path.GetFileName(x).Equals("ersc.dll",StringComparison.OrdinalIgnoreCase)&&!QuestPathImport.IsQuest(x)));
            if(p.Fps!=null)dlls.Add(p.Fps.Dll);
            if(p.Quest!=null)dlls.Add(p.Quest.Dll);
            bool me3=p.Config.Mode==LaunchMode.ModEngine3;
            var config=Path.Combine(run,me3?"active_profile.me3":"config_eldenring.toml");
            Disk.Write(config,me3?ProfileBuilder.MakeMe3(dlls,layers,p.Config.Enabled,p.Shimon!=null,recipe):MakeToml(dlls,layers));
            bool introLogosSupported=me3&&(vendorEngine??p.Engine) is string engine&&
                Me3Runtime.SupportsIntroLogos(engine,verifiedErrFork:vendorEngine!=null,ct);
            return new(p,run,config,ConflictValidator.Hash(config,ct),recipe,GuardHash:guardHash,GuardFile:guardFile,ReforgedMe3:vendorEngine,BuildNotes:adaptive?.Notes??(p.QuestData==null?null:new[]{"Журнал квестов: пакет script/msg без DLL."}),
                EffectiveRegulation:layers.Select(x=>Path.Combine(x.Item2,"regulation.bin")).FirstOrDefault(Disk.FileOk),CoopRuntime:coopRuntime,IntroLogosSupported:introLogosSupported);
        } catch { Cleanup(run);throw; }
    }
    internal static int RecoverOldRuns(CancellationToken ct,string? root=null,Func<bool>? active=null,DateTime? now=null) {
        root??=RunRoot;active??=()=>GameLauncher.GameRunning()||GameLauncher.ReforgedBootstrapRunning();
        if(active()||!Directory.Exists(root))return 0;
        Disk.Check(root);
        int removed=0;
        foreach(var run in Directory.EnumerateDirectories(root,"run-*",new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint})) {
            ct.ThrowIfCancellationRequested();
            string name=Path.GetFileName(run);
            if(name.Length!=36||!Guid.TryParseExact(name[4..],"N",out _)||
                ((now??DateTime.UtcNow)-Directory.GetLastWriteTimeUtc(run)).TotalHours<24||
                (!Disk.FileOk(Path.Combine(run,"active_profile.me3"))&&!Disk.FileOk(Path.Combine(run,"config_eldenring.toml"))))continue;
            if(active())break;
            if(CheckedCleanup(run,root))removed++;
        }
        return removed;
    }

    internal static Task QueueCleanup(string run,Action<Exception> onError,Action<string>? clean=null) =>
        Task.Run(()=>{
            try {(clean??Cleanup)(run);}
            catch(Exception e){onError(e);}
        });
    public static void Cleanup(string run)=>CheckedCleanup(run,RunRoot);
    private static bool CheckedCleanup(string run,string root) {
        if(!Path.GetFileName(run).StartsWith("run-",StringComparison.Ordinal)||
           !string.Equals(Path.GetDirectoryName(run),root,StringComparison.OrdinalIgnoreCase)||!Directory.Exists(run))return false;
        try {
            Disk.Check(run);
            var queue=new Stack<string>();queue.Push(run);
            while(queue.TryPop(out string? folder)) {
                Disk.Check(folder);
                foreach(var child in Directory.EnumerateFileSystemEntries(folder)) {
                    Disk.Check(child);
                    if(Directory.Exists(child))queue.Push(child);
                }
            }
            Directory.Delete(run,true);return true;
        } catch(IOException){return false;} catch(UnauthorizedAccessException){return false;}
    }
}
