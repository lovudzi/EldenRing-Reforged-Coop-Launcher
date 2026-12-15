using System.Diagnostics;
using System.Text;
using Tomlyn;
using Tomlyn.Model;

namespace EldenRingLauncher;

internal sealed record ErrVoiceDirectRun(string Profile,string Logs,string Root,string Staged,ShimonNativeProfile? Authored,string? Bridge,IReadOnlyDictionary<string,string> Expected,string? EffectiveRegulation=null,string? CoopRuntime=null)
{
    internal ProcessStartInfo Command(string verifiedEngine,string game) {
        var info=new ProcessStartInfo(verifiedEngine){WorkingDirectory=Root,UseShellExecute=false};
        string binaryDir=Path.GetDirectoryName(verifiedEngine)!;
        // The same game selector and Windows binary directory as the stock ERR launcher.
        foreach(var arg in new[]{"--windows-binaries-dir",binaryDir,"--log-dir",Logs,"--crash-reporting=false",
            "launch","-g","eldenring","-e",Path.Combine(game,"eldenring.exe"),"-p",Profile})
            info.ArgumentList.Add(arg);
        // Keep debug logging limited to asset routing so it doesn't flood the entire game log.
        info.Environment["RUST_LOG"]="info,me3_mod_host_assets=debug";
        info.Environment.Remove("ME3_ATTACH_CONFIG"); // The pinned host sets the real value inside the game.
        return info;
    }

    internal void Capture(LaunchTrace trace,bool final) {
        try {
            var files=Directory.EnumerateFiles(Logs,"*.log",new EnumerationOptions{RecurseSubdirectories=true,
                MaxRecursionDepth=2,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true})
                .Where(Disk.FileOk).OrderByDescending(File.GetLastWriteTimeUtc).Take(4).ToArray();
            if(files.Length==0&&final&&Authored!=null)trace.VoiceEvidence("ME3 не записал журнал этой сессии.");
            foreach(var file in files) {
                try {
                    string text=LaunchDiagnostics.Tail(file);
                    trace.StockLog(file,text);
                    if(Authored is null)continue;
                    var proof=ShimonRuntimeProof.Inspect(file,Expected);
                    if(proof.HookFailed||RefStockAudit.HookUnavailable(text))
                        trace.AudioHookFailed=true;
                    if(proof.Opened!=null) {
                        trace.AudioBankOpened=true;
                        trace.VoiceEvidence(proof.Opened);
                    }
                }
                catch(Exception e) when(ContentScan.Recoverable(e)||e is System.Text.RegularExpressions.RegexMatchTimeoutException) {
                    trace.Add("Не удалось прочитать журнал сессии ME3: "+e.Message);
                }
            }
        }catch(Exception e) when(ContentScan.Recoverable(e)){trace.Add("Не удалось найти журнал сессии ME3: "+e.Message);}
        if(final&&Authored!=null) {
            trace.AudioStatus=trace.AudioBankOpened?"ME3 подтвердил открытие банка SHIMON.":
                trace.AudioHookFailed?"ME3 сообщил об ошибке подключения Wwise.":
                "В журнале ME3 нет подтверждения открытия банка SHIMON.";
            trace.VoiceEvidence(trace.AudioStatus);
        }
    }
}

internal static class ErrVoiceDirect
{
    internal static readonly string[] Core=["reforged.dll","Scripts-Data-Exposer-FS.dll","ertransmogrify.dll","ermaterialparamexposer.dll"];
    private static readonly string[] Start=["UltrawideFix.dll","UltrawideFixNoDelay.dll","AdjustTheFov.dll","CameraFix.dll",
        "IncreaseAnimationDistance.dll","RemoveChromaticAberration.dll","RemoveVignette.dll","ERSS.dll","ERSS-FG.dll"];
    private static readonly string[] End=["PostureBarMod.dll","souls_vision.dll"];
    private static readonly string[] Exclude=["Scripts-Data-Exposer-FS.dll","eldenring_alt_saves.dll","elden_ring_seamless_coop.dll",
        "ermaterialparamexposer.dll","ersc.dll","reforged.dll","ertransmogrify.dll"];

    internal static string? VerifiedEngine(ErrStockLaunch stock,Plan plan,CancellationToken ct) {
        try{return Me3Runtime.RequireErrAttachBuild(stock.Root,ct);}
        catch(Exception e) when(ContentScan.Recoverable(e)){
            throw new IOException("Для изолированного режима нужен проверенный комплектный ME3 Reforged. Автопоиск коопа штатным лаунчером отключён. "+e.Message,e);
        }
    }

    internal static ErrVoiceDirectRun Build(ErrStockLaunch stock,Plan plan,ShimonNativeProfile? authored,string staging,LaunchTrace trace,CancellationToken ct,string? metaRoot=null,string? coopRuntime=null) {
        var root=stock.Root;
        bool originals=plan.Config.FilesMode==BuildFiles.Original;
        string? quest=(QuestPathImport.IsQuest(plan.Quest?.Dll)||plan.Config.FilesMode!=BuildFiles.Existing)?plan.Quest?.Dll:null;
        var meta=Path.Combine(metaRoot??staging,".launcher-"+Guid.NewGuid().ToString("N"));
        Disk.Check(meta);Directory.CreateDirectory(meta);
        var profile=new ErrVoiceDirectRun(Path.Combine(meta,authored is null?"err-questpath-offline.me3":"err-shimon-offline.me3"),Path.Combine(meta,"me3-logs"),root,staging,authored,null,new Dictionary<string,string>(),CoopRuntime:coopRuntime);
        var settings=ErrSettings.Read(root).Model;

        var nativeRoot=Path.Combine(root,"internals","modengine","dll");
        var offline=Path.Combine(root,"dll","offline");
        bool IsPre(string f)=>Start.Contains(Path.GetFileName(f),SignatureIndex.Cmp);
        bool IsLate(string f)=>End.Contains(Path.GetFileName(f),SignatureIndex.Cmp);
        var otherDlls=Directory.Exists(offline)?Directory.EnumerateFiles(offline,"*.dll").Where(file=>
            !Exclude.Contains(Path.GetFileName(file),SignatureIndex.Cmp)&&!Coop203.IsSameBinary(file,ct)&&!OptionalMods.IsUnlocker(file)&&!QuestPathImport.IsQuest(file)&&
            (!originals||plan.Quest is null||!OptionalMods.IsCandidateName(Component.Quest,Path.GetFileName(file)))&&
            (quest is null||!OptionalMods.IsCandidateName(Component.Quest,Path.GetFileName(file)))).ToArray():[];
        var natives=new List<string>{Path.Combine(nativeRoot,Core[0])};
        natives.AddRange(otherDlls.Where(IsPre));
        natives.AddRange(Core.Skip(1).Select(name=>Path.Combine(nativeRoot,name)));
        if(plan.Coop is not null)natives.Add(Path.Combine(coopRuntime??offline,"ersc.dll"));
        natives.AddRange(otherDlls.Where(file=>!IsPre(file)&&!IsLate(file)));
        natives.AddRange(otherDlls.Where(IsLate));
        if(quest!=null)natives.Add(quest);
        foreach(string native in natives) {ct.ThrowIfCancellationRequested();Disk.Pe64(native,requireDll:true);}
        if(natives.Select(Path.GetFileName).Distinct(SignatureIndex.Cmp).Count()!=natives.Count)
            throw new IOException("В прямом профиле ERR повторяется имя DLL.");

        var layers=ErrResourceLayers.Read(stock,plan,settings.GetValueOrDefault("center_status_bars") is true,trace,ct);
        const string bridgeId="shimon-wwise-fix";
        if(layers.Any(layer=>SignatureIndex.Cmp.Equals(layer.Name,bridgeId))||
            authored?.Layers.Any(layer=>SignatureIndex.Cmp.Equals(layer.Id,bridgeId))==true)
            throw new IOException("Имя пакета "+bridgeId+" зарезервировано для автоматической звуковой подмены.");
        if(authored!=null&&!originals) {
            var planBridge=ShimonWwiseCompatibility.Build(authored,staging,layers.Select(x=>x.Path),Path.Combine(meta,"wwise-priority"),ct);
            profile=profile with {Bridge=planBridge.Bridge,
                Expected=planBridge.Verified.ToDictionary(pair=>ShimonRuntimeProof.Normalize(pair.Key),pair=>pair.Value,SignatureIndex.Cmp)};
            trace.VoiceEvidence("Проверяемый ресурс Wwise: "+planBridge.Example+"; исправлено коллизий путей: "+planBridge.Count+".");
        }
        var b=new StringBuilder("profileVersion = \"v1\"\nstart_online = false\ndisable_arxan = true\n");
        if(plan.Coop is null)b.AppendLine("savefile = \"ER0000.err\"");
        if(settings.GetValueOrDefault("disable_mem_patch") is true)b.AppendLine("mem_patch = false");
        b.AppendLine("\n[[supports]]\ngame = \"elden-ring\"");
        foreach(string native in natives) {
            b.AppendLine("\n[[natives]]").Append("path = ").AppendLine(QuotePath(native));
            if(Path.GetFileName(native).Equals("ersc.dll",StringComparison.OrdinalIgnoreCase)) {
                b.AppendLine("load_early = false");
                b.Append("load_after = [").AppendJoin(", ",Core.Select(name=>"{ id = "+ConfigBuilder.QuoteToml(name)+", optional = false }")).AppendLine("]");
            }
            if(QuestPathImport.IsQuest(native)) {
                b.AppendLine("load_early = false");
                if(QuestPathImport.AfterToml(natives) is string after)b.AppendLine(after);
                trace.Add("QuestPath: поздняя загрузка; после "+string.Join(", ",QuestPathImport.After(natives))+".");
            }
            if(IsLate(native))b.AppendLine("initializer.delay.ms = 5000");
            if(SignatureIndex.Cmp.Equals(Path.GetFileName(native),"ERSS.dll"))b.AppendLine("load_early = true");
        }
        var packageRows=new TomlTableArray();
        var adaptive=AdaptedBuild.Prepare(plan,layers,ct);
        if(adaptive!=null)foreach(string item in adaptive.Notes)trace.Add(item);
        else if(plan.QuestData!=null)trace.Add("Журнал: пакет script/msg из "+plan.QuestData);
        foreach(string native in natives)trace.Add("Профиль native: "+native);
        string? anchor=null;
        foreach(var layer in layers) {
            Disk.Check(layer.Path);
            if(!Directory.Exists(layer.Path))throw new IOException("Не найден слой прямого ME3: "+layer.Path);
            if(authored?.Layers.Any(x=>SignatureIndex.Cmp.Equals(x.Id,layer.Name))==true)
                throw new IOException("ID пакета SHIMON совпадает с ID Reforged: "+layer.Name);
            var row=new TomlTable{{"id",layer.Name},{"path",PathToml(layer.Path)}};
            if(anchor!=null)row["load_after"]=new TomlArray{ShimonNativeProfile.Edge(anchor)};
            packageRows.Add(row);
            anchor=layer.Name;
        }
        if(authored!=null) {
            var predecessors=new Dictionary<string,string>(StringComparer.Ordinal);
            string previous=anchor!;
            foreach(var layer in authored.Ordered){predecessors[layer.Id]=previous;previous=layer.Id;}
            foreach(var layer in authored.Layers)
                packageRows.Add(authored.ProjectRow(layer,staging,predecessors.GetValueOrDefault(layer.Id,anchor!)));
            trace.VoiceEvidence("Хвост пакетов ERR: "+anchor+"; все активные пакеты SHIMON загружаются после него.");
            if(profile.Bridge is string bridge) {
                var afterAll=new TomlArray();
                foreach(var layer in authored.Ordered)afterAll.Add(ShimonNativeProfile.Edge(layer.Id));
                packageRows.Add(new TomlTable{{"id",bridgeId},{"path",PathToml(bridge)},{"load_after",afterAll}});
            }
        }
        if(authored is null&&plan.VoiceData is string genericVoice) {
            const string rawId="voice-original";
            if(packageRows.Any(x=>Equals(x.GetValueOrDefault("id"),rawId)))throw new IOException("ID voice-original занят в профиле.");
            var row=new TomlTable{{"id",rawId},{"path",PathToml(genericVoice)}};
            if(anchor!=null)row["load_after"]=new TomlArray{ShimonNativeProfile.Edge(anchor)};
            packageRows.Add(row);
        }
        if(adaptive!=null||plan.QuestData!=null) {
            string rootOverlay=adaptive?.Folder??plan.QuestData!;
            if(adaptive is null&&!originals) {
                rootOverlay=Path.Combine(meta,"quest-resources");
                QuestResources.Copy(plan.QuestData!,rootOverlay,ct);
            }
            const string id="launcher-adapted";
            if(packageRows.Any(x=>Equals(x.GetValueOrDefault("id"),id)))throw new IOException("ID launcher-adapted занят в профиле.");
            var deps=new TomlArray();
            foreach(var row in packageRows)if(row.GetValueOrDefault("enabled") is not false&&row.GetValueOrDefault("id") is string k)
                deps.Add(ShimonNativeProfile.Edge(k));
            packageRows.Add(new TomlTable{{"id",id},{"path",PathToml(rootOverlay)},{"load_after",deps}});
        }
        if(plan.Config.ExperimentalTrade) {
            if(plan.Coop is null)throw new IOException("Экспериментальный обмен разрешён только в кооп-профиле .errcoop.");
            var effective=CoopSessionProof.LastRegulation(packageRows)??throw new IOException("Не найден эффективный regulation.bin Co-op.");
            var dir=Path.Combine(Workspace.Root,"_coop_trade");
            RegulationMerger.InitGameCodec(plan.Game);
            string patched=CoopTradePatch.Build(effective,dir,trace.Add,ct);
            const string tradeId="launcher-experimental-coop-trade";
            if(packageRows.Any(x=>Equals(x.GetValueOrDefault("id"),tradeId)))throw new IOException("ID пакета обмена зарезервирован.");
            var deps=new TomlArray();
            foreach(var row in packageRows)if(row.GetValueOrDefault("enabled") is not false&&row.GetValueOrDefault("id") is string k)
                deps.Add(ShimonNativeProfile.Edge(k));
            var overlay=Path.Combine(meta,"coop-trade");
            Disk.Copy(patched,Path.Combine(overlay,"regulation.bin"),ct);
            packageRows.Add(new TomlTable{{"id",tradeId},{"path",PathToml(overlay)},{"load_after",deps}});
            trace.Add("Экспериментальный обмен: отдельный слой regulation.bin только для .errcoop; ограничения движка не проверены.");
        }
        b.AppendLine();
        b.AppendLine(Toml.FromModel(new TomlTable{{"packages",packageRows}}));
        b.AppendLine("\n[debug_properties]\nMenuMan.MenuOpenPadBlockTime = 0");
        var text=b.ToString();
        VerifyMapping(profile,text,trace,ct);
        Disk.Write(profile.Profile,text,createOnly:true);
        Directory.CreateDirectory(profile.Logs);
        return profile with {EffectiveRegulation=CoopSessionProof.LastRegulation(packageRows)};
    }

    private static string PathToml(string path)=>Disk.Full(path).Replace('\\','/');
    private static string QuotePath(string path)=>ConfigBuilder.QuoteToml(PathToml(path));

    internal static void VerifyMapping(ErrVoiceDirectRun run,string text,LaunchTrace trace,CancellationToken ct) {
        var parsed=Toml.ToModel(text);
        var natives=(parsed.GetValueOrDefault("natives") as TomlTableArray??new()).ToArray();
        var paths=natives.Select(x=>x.GetValueOrDefault("path") as string??"").ToArray();
        var coop=natives.Where(n=>string.Equals(Path.GetFileName(n.GetValueOrDefault("path") as string),"ersc.dll",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(parsed.GetValueOrDefault("start_online") is not false||
            (coop.Length!=0?parsed.ContainsKey("savefile")||parsed.ContainsKey("savefile_exts"):
                !Equals(parsed.GetValueOrDefault("savefile"),"ER0000.err")))
            throw new IOException("Прямой профиль ERR: нужен Offline и отдельный слот без двойного перенаправления сейва.");
        if(coop.Length>1||coop.Length==1&&(coop[0].GetValueOrDefault("load_early") is not false||
            !Core.All(name=>ShimonNativeProfile.Tables(coop[0],"load_after").Any(edge=>
                Equals(edge.GetValueOrDefault("id"),name)&&edge.GetValueOrDefault("optional") is false))))
            throw new IOException("В профиле должна быть ровно одна поздняя ersc.dll после обязательных DLL Reforged.");
        if(paths.Any(QuestPathImport.IsQuest)) {
            var quest=natives.Single(n=>QuestPathImport.IsQuest(n.GetValueOrDefault("path") as string));
            var required=QuestPathImport.After(paths);
            if(required.All(x=>!SignatureIndex.Cmp.Equals(x,"reforged.dll"))||quest.GetValueOrDefault("load_early") is not false||
                !required.All(name=>ShimonNativeProfile.Tables(quest,"load_after").Any(x=>
                    Equals(x.GetValueOrDefault("id"),name)&&x.GetValueOrDefault("optional") is false)))
                throw new IOException("ME3: профиль QuestPath не подтверждает позднюю загрузку после активных DLL ERR и Co-op.");
        }
        var packages=(parsed.GetValueOrDefault("packages") as TomlTableArray??new()).ToArray();
        var rows=packages.ToDictionary(x=>x.GetValueOrDefault("id") as string??"",StringComparer.Ordinal);
        if(run.Authored is null)return;
        foreach(var layer in run.Authored.Layers) {
            ct.ThrowIfCancellationRequested();
            if(!rows.TryGetValue(layer.Id,out var row)||!Equals(row.GetValueOrDefault("path")??row.GetValueOrDefault("source"),PathToml(layer.At(run.Staged)))||
                !Equals(row.GetValueOrDefault("enabled"),layer.Definition.GetValueOrDefault("enabled")))
                throw new IOException("Не подтверждён родной пакет SHIMON: "+layer.Id);
            foreach(string key in new[]{"load_after","load_before"})
                foreach(var original in ShimonNativeProfile.Tables(layer.Definition,key))
                    if(!ShimonNativeProfile.Tables(row,key).Any(x=>Equals(x.GetValueOrDefault("id"),original.GetValueOrDefault("id"))&&
                        Equals(x.GetValueOrDefault("optional"),original.GetValueOrDefault("optional"))))
                        throw new IOException("Не подтверждён родной приоритет пакета SHIMON: "+layer.Id);
            if(!Directory.Exists(layer.At(run.Staged)))throw new IOException("Не найден слой SHIMON: "+layer.At(run.Staged));
        }
        trace.VoiceEvidence("ME3: проверены id, пути, enabled и зависимости родных пакетов SHIMON для режима "+VoiceEditions.Label(run.Authored.Edition)+".");
    }
}
