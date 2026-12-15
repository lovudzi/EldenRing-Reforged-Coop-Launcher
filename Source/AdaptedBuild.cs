using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SoulsFormats;
using SoulsFormats.Cryptography;

namespace EldenRingLauncher;

internal sealed record AdaptiveResult(string Folder,string[] Notes);

internal static class AdaptedBuild {
    private const string Recipe="r249-param-row-fmg-script-v1";
    private const string Marker="adaptation.json";
    private sealed record Manifest(string Key,Dictionary<string,string> Outputs,string[] Notes);
    private sealed record Input(string Name,string Path,string Sha);
    private static readonly StringComparer Cmp=StringComparer.OrdinalIgnoreCase;
    private static readonly object CacheGate=new();
    private static string Leaf(string name)=>Path.GetFileName(name.Replace('\\','/'));
    private static bool Same(byte[] a,byte[] b)=>a.AsSpan().SequenceEqual(b);

    internal static void MergeRegulation(string clean,string err,IReadOnlyList<string> donors,string output,List<string> log,CancellationToken ct) {
        var core=RegulationDecryptor.DecryptERRegulation(err);
        BND4 pristine;
        try {pristine=RegulationDecryptor.DecryptERRegulation(clean);}
        catch(Exception e) when(e is IOException or InvalidDataException or ArgumentException or FormatException or CryptographicException or NotSupportedException) {
            log.Add("Ванильная база не читается. Оставлен исходный ERR: "+err+" • "+e.Message);
            Disk.Copy(err,output,ct);return;
        }
        log.Add($"База баланса: {err} | Calibrations/BND: {core.Version} | ваниль: {pristine.Version}");
        if(pristine.Version!=core.Version) {
            log.Add("Версия ванильных таблиц отличается от ERR; перенос строк пропущен, оставлена база ERR.");
            Disk.Copy(err,output,ct);return;
        }
        var stable=core.Files.ToDictionary(f=>Leaf(f.Name),Cmp);
        var baseline=pristine.Files.ToDictionary(f=>Leaf(f.Name),Cmp);
        int allChanged=0;
        foreach(var donor in donors) {
            ct.ThrowIfCancellationRequested();
            try {
                var added=RegulationDecryptor.DecryptERRegulation(donor);
                if(added.Version!=core.Version) {
                    log.Add($"regulation пропущен: {donor} | {added.Version} != {core.Version}");continue;
                }
                if(added.Files.Select(f=>Leaf(f.Name)).Distinct(Cmp).Count()!=added.Files.Count) {
                    log.Add("regulation пропущен: неуникальные имена таблиц в "+donor);continue;
                }
                int conflicts=0,applied=0,rejected=0;
                foreach(var f in added.Files.Where(x=>Leaf(x.Name).EndsWith(".param",StringComparison.OrdinalIgnoreCase))) {
                    var name=Leaf(f.Name);
                    if(!baseline.TryGetValue(name,out var old)||!stable.TryGetValue(name,out var current)){rejected++;continue;}
                    if(Same(old.Bytes,f.Bytes)||Same(current.Bytes,f.Bytes))continue;
                    try {
                        var merged=MergeRows(old.Bytes,current.Bytes,f.Bytes,ct);
                        if(merged.Applied>0) {
                            current.Bytes=merged.Bytes;applied+=merged.Applied;
                            log.Add($"{name}: перенесено строк {merged.Applied}; конфликтов/новых строк {merged.Skipped}.");
                        }
                        conflicts+=merged.Skipped;
                    }catch(Exception e) when(e is IOException or InvalidDataException or InvalidOperationException or ArgumentException or FormatException or NotSupportedException or OverflowException) {
                        rejected++;if(rejected<=12)log.Add(name+": пропущено, схема строк не совпала.");
                    }
                }
                allChanged+=applied;
                log.Add($"Донор: {donor} | строк перенесено {applied}; оставлено ERR {conflicts}; таблиц пропущено {rejected}.");
            }catch(Exception e) when(e is IOException or InvalidDataException or InvalidOperationException or ArgumentException or FormatException or System.Security.Cryptography.CryptographicException or NotSupportedException) {
                log.Add("Донор не прочитан; сохранена база ERR: "+donor+" • "+e.Message);
            }
        }
        if(allChanged==0){Disk.Copy(err,output,ct);return;}
        RegulationDecryptor.EncryptERRegulation(output,core);
        var result=RegulationDecryptor.DecryptERRegulation(output);
        if(result.Version!=core.Version||result.Files.Count!=core.Files.Count||
            !result.Files.Zip(core.Files).All(z=>z.First.Name==z.Second.Name&&z.First.ID==z.Second.ID&&Same(z.First.Bytes,z.Second.Bytes)))
            throw new IOException("Выходной regulation не прошёл обратную проверку.");
    }

    internal static (byte[] Bytes,int Applied,int Skipped) MergeRows(byte[] clean,byte[] current,byte[] incoming,CancellationToken ct) {
        var b=PARAM.Read(clean);var e=PARAM.Read(current);var d=PARAM.Read(incoming);
        bool Compatible(PARAM x)=>x.ParamType==b.ParamType&&x.ParamdefDataVersion==b.ParamdefDataVersion&&
            x.ParamdefFormatVersion==b.ParamdefFormatVersion&&x.BigEndian==b.BigEndian&&
            x.Format2D==b.Format2D&&x.Format2E==b.Format2E&&x.DetectedSize==b.DetectedSize;
        if(!Compatible(e)||!Compatible(d))throw new FormatException("Несовместимые тип или размер PARAM.");
        var bm=b.StrictPackedRowOffsets(clean.Length);var em=e.StrictPackedRowOffsets(current.Length);
        var dm=d.StrictPackedRowOffsets(incoming.Length);
        int width=checked((int)b.DetectedSize);int n=0,c=0;byte[] result=(byte[])current.Clone();
        foreach(var (id,source) in dm) {
            ct.ThrowIfCancellationRequested();
            if(!bm.TryGetValue(id,out var prior)){c++;continue;}
            var donor=incoming.AsSpan(source,width);var old=clean.AsSpan(prior,width);
            if(donor.SequenceEqual(old))continue;
            if(!em.TryGetValue(id,out int dest)){c++;continue;}
            var target=current.AsSpan(dest,width);
            if(target.SequenceEqual(donor))continue;
            if(!target.SequenceEqual(old)){c++;continue;}
            donor.CopyTo(result.AsSpan(dest,width));n++;
        }
        return (result,n,c);
    }

    internal static void MergeMessages(string clean,string current,IEnumerable<string> donors,string output,List<string> log,CancellationToken ct) {
        var pristine=BND4.Read(clean);var result=BND4.Read(current);
        var pb=pristine.Files.ToDictionary(x=>x.ID);
        var db=result.Files.ToDictionary(x=>x.ID);
        foreach(var source in donors) {
            var donor=BND4.Read(source);
            int edits=0,conflicts=0;
            foreach(var item in donor.Files) {
                ct.ThrowIfCancellationRequested();
                if(!item.Name.EndsWith(".fmg",StringComparison.OrdinalIgnoreCase)||!pb.TryGetValue(item.ID,out var prior)||
                    !db.TryGetValue(item.ID,out var dest)||!Cmp.Equals(Leaf(prior.Name),Leaf(item.Name))||!Cmp.Equals(Leaf(dest.Name),Leaf(item.Name))) {
                    conflicts++;continue;
                }
                if(Same(prior.Bytes,item.Bytes)||Same(dest.Bytes,item.Bytes))continue;
                var b=FMG.Read(prior.Bytes);var e=FMG.Read(dest.Bytes);var d=FMG.Read(item.Bytes);
                if(b.Version!=e.Version||b.Version!=d.Version){conflicts++;continue;}
                var bm=b.Entries.ToDictionary(x=>x.ID);var em=e.Entries.ToDictionary(x=>x.ID);
                int local=0,skip=0;
                foreach(var row in d.Entries) {
                    bm.TryGetValue(row.ID,out var old);em.TryGetValue(row.ID,out var target);
                    if(old is not null&&old.Text==row.Text||target is not null&&target.Text==row.Text)continue;
                    if((old is null)!=(target is null)||old?.Text!=target?.Text){skip++;continue;}
                    if(target is null) {target=new FMG.Entry(row.ID,row.Text);e.Entries.Add(target);em.Add(row.ID,target);}
                    else target.Text=row.Text;
                    local++;
                }
                if(local>0){dest.Bytes=e.Write();log.Add($"{Leaf(item.Name)}: текстов {local}; сохранено при конфликте {skip}.");}
                edits+=local;conflicts+=skip;
            }
            log.Add($"FMG {Path.GetFileName(source)}: перенесено {edits}; пропущено {conflicts}.");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        result.Write(output);
        var verify=BND4.Read(output);
        if(result.Files.Count!=verify.Files.Count||!result.Files.Zip(verify.Files).All(x=>x.First.ID==x.Second.ID&&
            x.First.Name==x.Second.Name&&Same(x.First.Bytes,x.Second.Bytes)))throw new IOException("Проверка выходного FMG не прошла.");
    }

    internal static AdaptiveResult? Prepare(Plan p,IReadOnlyList<(string Name,string Path)> errLayers,CancellationToken ct,string? workspace=null) {
        if(p.Config.FilesMode!=BuildFiles.Adapted||p.ErrData==null)return null;
        var quest=QuestResources.Index(p.QuestData,ct);
        var err=new Dictionary<string,string>(Cmp);
        foreach(var layer in errLayers)foreach(var row in QuestResources.Index(layer.Path,ct))err[row.Key]=row.Value;
        var orderedVoice=p.Shimon is {} voice?ShimonNativeProfile.Read(voice,p.ShimonEdition!.Value,ct).Ordered.Select(l=>l.Source).ToArray():
            p.VoiceData is null?[]:new[]{p.VoiceData};
        var spoken=new Dictionary<string,string>(Cmp);
        foreach(var layer in orderedVoice)foreach(var row in QuestResources.Index(layer,ct))spoken[row.Key]=row.Value;
        string original=Path.Combine(p.ErrData,"regulation.bin"),game=Path.Combine(p.Game,"regulation.bin");
        var regulationDonors=orderedVoice.Append(p.QuestData).Where(x=>x!=null)
            .Select(x=>Path.Combine(x!,"regulation.bin")).Where(Disk.FileOk).Distinct(Cmp).ToArray();
        var resources=quest.Keys.Concat(spoken.Keys.Where(err.ContainsKey)).Distinct(Cmp).Order(Cmp).ToArray();
        var input=new List<Input>();
        void Stamp(string name,string path) {if(Disk.FileOk(path))input.Add(new(name,path,ConflictValidator.Hash(path,ct)));}
        Stamp("ERR",original);Stamp("calibrations",game);Stamp("game.exe",Path.Combine(p.Game,"eldenring.exe"));
        foreach(var r in regulationDonors)Stamp("donor regulation",r);
        var vanillaFolder=p.Config.VanillaMessages??p.Game;
        foreach(var k in resources) {
            if(err.TryGetValue(k,out var e))Stamp("err/"+k,e);
            if(spoken.TryGetValue(k,out var v))Stamp("shimon/"+k,v);
            if(quest.TryGetValue(k,out var q))Stamp("quest/"+k,q);
            Stamp("vanilla/"+k,Path.Combine(vanillaFolder,k.Replace('/',Path.DirectorySeparatorChar)));
        }
        var archives=new List<string>();
        foreach(var n in new[]{"Data0","Data1","Data2","Data3","DLC"})
            foreach(var ext in new[]{".bhd",".bdt"}) {
                var m=new FileInfo(Path.Combine(p.Game,n+ext));
                if(m.Exists)archives.Add(n+ext+":"+m.Length+":"+m.LastWriteTimeUtc.Ticks);
            }
        string serialized=JsonSerializer.Serialize(input)+JsonSerializer.Serialize(archives);
        string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Recipe+serialized)));
        string cache=Path.Combine(workspace??Workspace.Root,"_adapted_build");
        string target=Path.Combine(cache,key);
        Disk.Check(target);
        lock(CacheGate) {
            Directory.CreateDirectory(cache);
            var lockFile=Path.Combine(cache,".build.lock");Disk.Check(lockFile);
            using var ownership=new FileStream(lockFile,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            if(ReadVerified(target,key,ct) is {} prior)return new(target,prior.Notes.Prepend("Адаптация: проверенный кэш SHA-256.").ToArray());
            string stage=target+".stage-"+Guid.NewGuid().ToString("N");var log=new List<string>();
            Directory.CreateDirectory(stage);
            try {
                RegulationMerger.InitGameCodec(p.Game);
                var outReg=Path.Combine(stage,"regulation.bin");
                if(regulationDonors.Length>0&&Disk.FileOk(game))MergeRegulation(game,original,regulationDonors,outReg,log,ct);
                else {Disk.Copy(original,outReg,ct);log.Add("База regulation: "+original+"; доноров с совместимой ванильной базой нет.");}
                var missing=resources.Where(k=>ConflictValidator.IsMessage(k)&&
                    (err.ContainsKey(k)?spoken.ContainsKey(k)||quest.ContainsKey(k):spoken.ContainsKey(k)&&quest.ContainsKey(k))&&
                    !Disk.FileOk(Path.Combine(vanillaFolder,k.Replace('/',Path.DirectorySeparatorChar)))).ToArray();
                var extracted=new Dictionary<string,string>(Cmp);
                var scratch=Path.Combine(stage,".baseline");
                try {extracted=VanillaArchives.ReadMessages(p.Game,missing,scratch,ct);}
                catch(Exception e) when(ContentScan.Recoverable(e)||e is InvalidDataException or InvalidOperationException) {log.Add("Ванильные msg из архивов недоступны: "+e.Message);}
                foreach(string k in resources) {
                    ct.ThrowIfCancellationRequested();
                    err.TryGetValue(k,out var current);spoken.TryGetValue(k,out var sh);quest.TryGetValue(k,out var q);
                    var rel=k.Replace('/',Path.DirectorySeparatorChar);var output=Path.Combine(stage,rel);
                    if(current==null&&sh==null) {if(q!=null)Disk.Copy(q,output,ct);continue;}
                    var strongest=current??sh!;
                    var others=new[]{current==null?null:sh,q}.OfType<string>().Where(x=>!SignatureIndex.Eq(x,strongest)).ToArray();
                    var baseline=Path.Combine(vanillaFolder,rel);
                    if(!Disk.FileOk(baseline)&&extracted.TryGetValue(k,out var unpacked))baseline=unpacked;
                    if(others.Length==0)continue;
                    if(ConflictValidator.IsMessage(k)&&Disk.FileOk(baseline)) {
                        try {MergeMessages(baseline,strongest,others,output,log,ct);continue;}
                        catch(Exception e) when(ContentScan.Recoverable(e)||e is InvalidDataException or InvalidOperationException or FormatException or NotSupportedException) {
                            if(File.Exists(output))File.Delete(output);
                            log.Add(k+": безопасное слияние не подтверждено; сохранён приоритетный ресурс.");
                        }
                    } else if(k.StartsWith("script/",StringComparison.OrdinalIgnoreCase)&&q!=null&&Disk.FileOk(baseline)&&
                        ConflictValidator.Match(ConflictValidator.Hash(strongest,ct),ConflictValidator.Hash(baseline,ct))) {
                        Disk.Copy(q,output,ct);log.Add(k+": применён скрипт Quest; приоритетный файл совпадал с ванилью.");continue;
                    } else if(others.Any(other=>!ConflictValidator.Match(ConflictValidator.Hash(strongest,ct),ConflictValidator.Hash(other,ct))))
                        log.Add(k+": конфликт или нет ванильной базы; оставлен прежний ресурс, скрипт не переписан.");
                    // Keep the existing ERR/SHIMON winner. Quest must not silently overwrite it.
                }
                if(Directory.Exists(scratch))Directory.Delete(scratch,true);
                foreach(var i in input)
                    if(!ConflictValidator.Match(i.Sha,ConflictValidator.Hash(i.Path,ct)))throw new IOException("Исходник изменился при адаптации: "+i.Path);
                var outputs=ConflictValidator.Assets(stage,ct).ToDictionary(x=>x.Key,x=>ConflictValidator.Hash(x.Value,ct),Cmp);
                var report=new Manifest(key,outputs,log.Take(350).ToArray());
                Disk.Write(Path.Combine(stage,Marker),JsonSerializer.Serialize(report,ConfigStore.Json));
                if(Directory.Exists(target))Directory.Move(target,target+".invalid-"+Guid.NewGuid().ToString("N"));
                Directory.Move(stage,target);
                return new(target,report.Notes.Prepend("Адаптация: новый кэш SHA-256.").ToArray());
            }finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
        }
    }

    private static Manifest? ReadVerified(string target,string key,CancellationToken ct) {
        try {
            string marker=Path.Combine(target,Marker);
            if(!Disk.FileOk(marker))return null;
            var saved=JsonSerializer.Deserialize<Manifest>(Disk.ReadText(marker,2*1024*1024),ConfigStore.Json);
            if(saved is null||saved.Key!=key||!saved.Outputs.ContainsKey("regulation.bin"))return null;
            var assets=ConflictValidator.Assets(target,ct);
            if(assets.Count!=saved.Outputs.Count+1)return null;
            return saved.Outputs.All(x=>assets.TryGetValue(x.Key,out var path)&&ConflictValidator.Match(x.Value,ConflictValidator.Hash(path,ct)))?saved:null;
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is JsonException or NullReferenceException) {return null;}
    }
}
