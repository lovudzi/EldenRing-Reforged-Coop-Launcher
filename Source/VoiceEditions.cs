using System.Text.RegularExpressions;

namespace EldenRingLauncher;

public enum VoiceEdition { VoiceOver, Dub }
internal sealed record VoiceEditionOption(VoiceEdition? Edition,string Path,string Evidence);

internal static class VoiceEditions
{
    private static readonly Regex VoiceOverName=new(@"(?:^|[^\p{L}\p{Nd}])(?:voice[ _-]*over|закадров(?:ый|ая|ое|ого|ой|ым)|за[ _-]*кадром)(?:$|[^\p{L}\p{Nd}])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    private static readonly Regex DubName=new(@"(?:^|[^\p{L}\p{Nd}])(?:dub(?:bed|bing)?|дубляж(?:а|ом|е)?|дублирован(?:ная|ный|ное))(?:$|[^\p{L}\p{Nd}])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    internal static string Label(VoiceEdition edition)=>edition switch {
        VoiceEdition.VoiceOver=>"Закадровый перевод", VoiceEdition.Dub=>"Русский дубляж",
        _=>throw new ArgumentOutOfRangeException(nameof(edition))
    };
    internal static string? MappedPath(LauncherConfig c,VoiceEdition edition)=>edition switch {
        VoiceEdition.VoiceOver=>c.VoiceOverPath,VoiceEdition.Dub=>c.VoiceDubPath,_=>throw new ArgumentOutOfRangeException(nameof(edition))
    };
    private static VoiceEdition? Hint(string root,string scope) {
        foreach(string? name in SignatureIndex.Parents(root).TakeWhile(p=>SignatureIndex.Below(p,scope)).Select(Path.GetFileName)) {
            if(string.IsNullOrEmpty(name))continue;
            bool vo=VoiceOverName.IsMatch(name),dub=DubName.IsMatch(name);
            if(vo&&dub)return null;
            if(vo)return VoiceEdition.VoiceOver;
            if(dub)return VoiceEdition.Dub;
        }
        return null;
    }
    internal static IReadOnlyList<VoiceEditionOption> Find(string folder,CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        string scope=Path.TrimEndingDirectorySeparator(Disk.Full(folder));Disk.Check(scope);
        if(!Directory.Exists(scope))return [];
        if(ShimonVoice.Find(scope) is ShimonPackage shimon)
            return [new(null,shimon.Root,"Штатный комплект SHIMON")];
        var scan=new ScanReport();
        var index=ContentScan.Walk([scope],scan,110000,ct,selectedVoiceAssets:true);
        var err=index.Layouts().Select(x=>x.Data).ToHashSet(SignatureIndex.Cmp);
        var results=new List<VoiceEditionOption>();
        foreach(string root in index.AudioRoots.Order(SignatureIndex.Cmp)) {
            ct.ThrowIfCancellationRequested();if(err.Contains(root)||ModScanner.Game(root)||!SignatureIndex.Below(root,scope)&&SignatureIndex.Eq(ContentScan.ErrAt(root)?.Data,root))continue;
            if(ShimonVoice.Find(root) is ShimonPackage pack){
                if(!results.Any(x=>SignatureIndex.Eq(x.Path,pack.Root)))results.Add(new(null,pack.Root,"Штатный комплект SHIMON"));
                continue;
            }
            ContentScan.LearnVoice(root,index.Anchors[root]);
            var hint=Hint(root,scope);
            results.Add(new(hint,root,hint is null?"Найдены звуковые файлы, тип не указан.":"По имени каталога: «"+Label(hint.Value)+"»."));
        }
        if(results.Count==0&&scan.Limited)throw new IOException("Поиск озвучки достиг предела. Выберите более узкую папку.");
        return results;
    }
    internal static LauncherConfig Bind(LauncherConfig c,VoiceEdition edition,string folder,CancellationToken ct) {
        _=Label(edition);
        string selected=Path.TrimEndingDirectorySeparator(Disk.Full(folder));
        var choices=Find(selected,ct);
        var option=choices.FirstOrDefault(x=>SignatureIndex.Eq(x.Path,selected))??(choices.Count==1?choices[0]:null);
        if(option is null)throw new IOException(choices.Count>1?"Выберите конкретную звуковую папку этой версии.":
            "В папке нет отдельного пакета со звуком (.wem/.bnk). Один текст не является озвучкой.");
        if(ShimonVoice.Find(option.Path) is ShimonPackage shimon) {
            _=ShimonVoice.Layers(shimon,edition);
            return c with {Voice=shimon.Root,SelectedVoiceEdition=edition,VoiceDubPath=shimon.Root,
                VoiceOverPath=shimon.Overlay is null?null:shimon.Root,Patch=null,Mode=c.Enabled.HasFlag(Mods.Voice)?LaunchMode.ModEngine3:c.Mode};
        }
        var other=edition==VoiceEdition.Dub?VoiceEdition.VoiceOver:VoiceEdition.Dub;
        if(SignatureIndex.Eq(MappedPath(c,other),option.Path))
            throw new IOException("Одна и та же папка уже указана для «"+Label(other)+"». Для другой версии нужна отдельная папка.");
        var next=c with {Voice=option.Path,SelectedVoiceEdition=edition,Patch=null,Mode=c.Enabled.HasFlag(Mods.Voice)?LaunchMode.ModEngine3:c.Mode};
        return edition==VoiceEdition.VoiceOver?next with {VoiceOverPath=option.Path}:next with {VoiceDubPath=option.Path};
    }
    internal static LauncherConfig Switch(LauncherConfig c,VoiceEdition edition,CancellationToken ct) {
        string? path=MappedPath(c,edition)??ShimonVoice.Find(c.Voice)?.Root;
        if(path is null||!Directory.Exists(path))throw new IOException("Укажи папку для «"+Label(edition)+"».");
        return Bind(c,edition,path,ct);
    }
    internal static LauncherConfig SyncRecovered(LauncherConfig old,LauncherConfig recovered) {
        if(old.SelectedVoiceEdition is not VoiceEdition edition||!SignatureIndex.Eq(MappedPath(old,edition),old.Voice)||
            recovered.Voice is not string path||SignatureIndex.Eq(path,old.Voice)||!Directory.Exists(path))return recovered;
        var other=edition==VoiceEdition.Dub?VoiceEdition.VoiceOver:VoiceEdition.Dub;
        if(SignatureIndex.Eq(MappedPath(old,other),path))return recovered with {SelectedVoiceEdition=null};
        return edition==VoiceEdition.VoiceOver?recovered with {VoiceOverPath=path}:recovered with {VoiceDubPath=path};
    }
}
