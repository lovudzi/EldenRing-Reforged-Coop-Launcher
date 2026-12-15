using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SoulsFormats;
using SoulsFormats.Cryptography;

namespace EldenRingLauncher;

internal static class RegulationMerger
{
    internal static readonly string[] Fields =
        ["msgId","voiceId","msgId_female","voiceId_female","lipSyncStart","lipSyncTime","timeout"];
    private const string Recipe="R234-talk-3way-1";
    private sealed record Manifest(string Recipe,string Game,string Err,string Voice,string Def,string Output);
    internal static Stream OpenDefinition()=>typeof(RegulationMerger).Assembly.GetManifestResourceStream("EldenRingLauncher.TalkParam.xml")
        ??throw new IOException("Во встроенных ресурсах отсутствует схема TalkParam.");
    private static string Leaf(string name)=>Path.GetFileName(name.Replace('\\','/'));
    private static readonly object CodecGate=new();
    private static string? oodleLocation;
    internal static void InitGameCodec(string gameFolder) {
        if(!OperatingSystem.IsWindows())return;
        var dll=Path.Combine(gameFolder,"oo2core_6_win64.dll");
        if(!Disk.FileOk(dll))return;
        Disk.Pe64(dll);
        lock(CodecGate) {
            if(oodleLocation==dll)return;
            if(oodleLocation!=null)throw new IOException("Перезапустите лаунчер после смены папки игры для выбора другой версии Oodle.");
            Oodle.Oodle6Ptr=System.Runtime.InteropServices.NativeLibrary.Load(dll);
            oodleLocation=dll;
        }
    }
    internal static T Choose<T>(T baseline,T current,T incoming,string key) {
        var compare=EqualityComparer<T>.Default;
        if(compare.Equals(incoming,baseline)||compare.Equals(incoming,current))return current;
        if(compare.Equals(current,baseline))return incoming;
        throw new IOException("Обе версии изменили "+key+" по-разному. Нужен проверенный патч.");
    }
    private static TFile Single<TFile>(IEnumerable<TFile> matches,string context) {
        var all=matches.Take(2).ToArray();
        if(all.Length!=1)throw new IOException("Ожидался один "+context+", найдено "+all.Length+".");
        return all[0];
    }
    internal static string Build(string game,string err,string voice,string cache,CancellationToken ct) {
        var source=new[]{game,err,voice};
        using var schema=OpenDefinition();
        var stamp=source.Select(x=>ConflictValidator.Hash(x,ct)).Append(Convert.ToHexString(SHA256.HashData(schema))).ToArray();
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Recipe+string.Join("|",stamp))));
        var dir=Path.Combine(cache,"talk-"+key);
        Disk.Check(dir);Directory.CreateDirectory(dir);
        var file=Path.Combine(dir,"regulation.bin");
        var meta=Path.Combine(dir,"patch_meta.json");
        var wanted=new Manifest(Recipe,stamp[0],stamp[1],stamp[2],stamp[3],"");
        Disk.Check(file);Disk.Check(meta);
        if(Disk.FileOk(file)&&Disk.FileOk(meta))try {
            var saved=JsonSerializer.Deserialize<Manifest>(Disk.ReadText(meta,32_768),ConfigStore.Json);
            if(saved is not null&&(saved with {Output=""})==wanted&&
                ConflictValidator.Match(saved.Output,ConflictValidator.Hash(file,ct)))return file;
        }catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException){}
        var tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            Merge(game,err,voice,tmp,ct);
            if(!source.Select(x=>ConflictValidator.Hash(x,ct)).SequenceEqual(stamp.Take(3)))
                throw new IOException("Исходники изменились во время адаптации. Повторите проверку.");
            var complete=wanted with {Output=ConflictValidator.Hash(tmp,ct)};
            ct.ThrowIfCancellationRequested();
            File.Move(tmp,file,true);
            Disk.Write(meta,JsonSerializer.Serialize(complete,ConfigStore.Json));
            return file;
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }

    internal static void Merge(string game,string err,string voice,string output,CancellationToken ct) {
        Disk.Check(output);if(File.Exists(output))throw new IOException("Выход должен быть новым файлом.");
        foreach(string s in new[]{game,err,voice})Disk.Check(s);
        var originals=new[]{game,err,voice}.Select(RegulationDecryptor.DecryptERRegulation).ToArray();
        if(originals.Select(x=>x.Version).Distinct().Count()!=1)
            throw new IOException("Версии BND4 игры, ERR и озвучки разные. Автоматический перенос не выполнен.");
        var bind=originals.Select(x=>Single(x.Files.Where(f=>Leaf(f.Name).Equals("TalkParam.param",StringComparison.OrdinalIgnoreCase)),"TalkParam.param")).ToArray();
        var talk=bind.Select(x=>PARAM.Read(x.Bytes)).ToArray();
        using var schema=OpenDefinition();
        var def=PARAMDEF.XmlDeserialize(schema);
        if(talk.Any(p=>!p.ApplyParamdefCarefully(def)))throw new IOException("Схема TalkParam не подходит к этой версии игры.");
        var rows=talk.Select(t=>t.Rows.ToDictionary(r=>r.ID)).ToArray();
        foreach(var v in rows[2]) {
            ct.ThrowIfCancellationRequested();
            if(!rows[0].TryGetValue(v.Key,out var baseline)) {
                if(!rows[1].TryGetValue(v.Key,out var added)||Fields.Any(f=>!Equals(added[f].Value,v.Value[f].Value)))
                    throw new IOException("Озвучка добавляет неизвестный TalkParam ID "+v.Key+". Нужен проверенный патч.");
                continue;
            }
            foreach(string field in Fields) {
                var old=baseline[field].Value;var edit=v.Value[field].Value;
                if(Equals(old,edit))continue;
                if(!rows[1].TryGetValue(v.Key,out var target))
                    throw new IOException("Строка TalkParam "+v.Key+" была удалена ERR.");
                target[field].Value=Choose(old,target[field].Value,edit,$"TalkParam {v.Key}/{field}");
            }
        }
        byte[] expected=talk[1].Write();
        bind[1].Bytes=expected;
        RegulationDecryptor.EncryptERRegulation(output,originals[1]);
        var read=RegulationDecryptor.DecryptERRegulation(output);
        if(read.Version!=originals[1].Version||read.Files.Count!=originals[1].Files.Count||
            !read.Files.Zip(originals[1].Files).All(v=>v.First.ID==v.Second.ID&&v.First.Name==v.Second.Name&&v.First.Bytes.AsSpan().SequenceEqual(v.Second.Bytes)))
            throw new IOException("Проверка выходного regulation.bin выявила изменение состава ERR.");
    }

    private static Dictionary<int,FMG.Entry> Index(FMG f)=>f.Entries.ToDictionary(x=>x.ID);
    internal static void MergeStrings(string vanilla,string target,string incoming,string output,CancellationToken ct) {
        foreach(string s in new[]{vanilla,target,incoming,output})Disk.Check(s);
        if(File.Exists(output))throw new IOException("Выход локализации должен быть новым файлом.");
        var g=BND4.Read(vanilla);var e=BND4.Read(target);var v=BND4.Read(incoming);
        // Keep the ERR container layout; never silently insert a foreign internal archive member.
        var gm=g.Files.ToDictionary(x=>x.ID);
        var em=e.Files.ToDictionary(x=>x.ID);
        foreach(var vf in v.Files) {
            ct.ThrowIfCancellationRequested();
            if(!em.TryGetValue(vf.ID,out var ef)||!gm.TryGetValue(vf.ID,out var gf)
                ||!Leaf(vf.Name).Equals(Leaf(ef.Name),StringComparison.OrdinalIgnoreCase)
                ||!Leaf(vf.Name).Equals(Leaf(gf.Name),StringComparison.OrdinalIgnoreCase))
                throw new IOException("Разный состав msgbnd, внутренний файл: "+vf.Name);
            if(vf.Bytes.AsSpan().SequenceEqual(gf.Bytes)||vf.Bytes.AsSpan().SequenceEqual(ef.Bytes))continue;
            if(!vf.Name.EndsWith(".fmg",StringComparison.OrdinalIgnoreCase))
                throw new IOException("В msgbnd изменился неизвестный ресурс: "+vf.Name);
            var baseline=FMG.Read(gf.Bytes);var current=FMG.Read(ef.Bytes);var donor=FMG.Read(vf.Bytes);
            if(current.Version!=donor.Version||current.Version!=baseline.Version)
                throw new IOException("Разные версии FMG: "+vf.Name);
            var original=Index(baseline);var currentMap=Index(current);var donorIndex=Index(donor);
            foreach(var pair in donorIndex) {
                ct.ThrowIfCancellationRequested();
                original.TryGetValue(pair.Key,out var baselineEntry);currentMap.TryGetValue(pair.Key,out var destEntry);
                var b=(baselineEntry is not null,baselineEntry?.Text);
                var d=(destEntry is not null,destEntry?.Text);
                var n=(true,pair.Value.Text);
                var merged=Choose(b,d,n,$"{Leaf(vf.Name)} ID={pair.Key}");
                if(merged==d)continue;
                if(destEntry is null)current.Entries.Add(new FMG.Entry(pair.Key,merged.Item2));
                else destEntry.Text=merged.Item2;
            }
            ef.Bytes=current.Write();
        }
        e.Write(output);
        var read=BND4.Read(output);
        if(read.Files.Count!=e.Files.Count||
            !read.Files.Zip(e.Files).All(x=>x.First.ID==x.Second.ID&&x.First.Bytes.AsSpan().SequenceEqual(x.Second.Bytes)))
            throw new IOException("Проверка готового msgbnd не прошла.");
    }
}
