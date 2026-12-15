namespace EldenRingLauncher;

internal sealed record WwisePlan(string? Bridge,int Count,string Example,IReadOnlyDictionary<string,string> Verified);

internal static class ShimonWwiseCompatibility
{
    // Match Wwise's order in the shipped ME3 revision. A package dependency
    // can supersede an equal VFS key, never a different, earlier prefix.
    private static readonly string[] Prefix=["sd/","sd/enus/","sd/ja/"];
    internal static string[] Candidates(string key) {
        if(key.EndsWith(".wem",StringComparison.OrdinalIgnoreCase)) {
            var leaf=Path.GetFileName(key);
            if(leaf.Length<3)return [];
            return Prefix.Select(x=>x+"wem/"+leaf).Concat(Prefix.Select(x=>x+"wem/"+leaf[..2]+"/"+leaf)).ToArray();
        }
        return Prefix.Select(x=>x+key).ToArray();
    }
    private static string? Key(string relative) {
        if(!relative.StartsWith("sd/",StringComparison.OrdinalIgnoreCase))return null;
        string asset=relative[3..];
        if(asset.StartsWith("enus/",StringComparison.OrdinalIgnoreCase))asset=asset[5..];
        else if(asset.StartsWith("ja/",StringComparison.OrdinalIgnoreCase))asset=asset[3..];
        if(asset.EndsWith(".bnk",StringComparison.OrdinalIgnoreCase))return asset;
        return asset.StartsWith("wem/",StringComparison.OrdinalIgnoreCase)&&asset.EndsWith(".wem",StringComparison.OrdinalIgnoreCase)
            ?Path.GetFileName(asset):null;
    }

    private sealed record SourceFile(string Path);

    internal static WwisePlan Build(ShimonNativeProfile selection,string staged,
        IEnumerable<string> earlier,string bridge,CancellationToken ct) {
        var native=new Dictionary<string,SourceFile>(SignatureIndex.Cmp);
        var authoredVoice=new Dictionary<string,SourceFile>(SignatureIndex.Cmp);
        var verified=new Dictionary<string,string>(SignatureIndex.Cmp);
        string? example=null;int count=0;
        foreach(var layer in selection.Ordered) {
            ct.ThrowIfCancellationRequested();
            bool preferred=selection.Edition==VoiceEdition.VoiceOver&&
                SignatureIndex.Cmp.Equals(Path.GetFileName(layer.Source),"mod_voiceover");
            foreach(var (relative,full) in ConflictValidator.Assets(layer.At(staged),ct))
                if(Key(relative)!=null) {
                    var item=new SourceFile(full);
                    native[relative]=item;
                    if(preferred&&new FileInfo(full).Length>0)authoredVoice[relative]=item;
                }
        }

        string[] earlierPaths=earlier.ToArray();
        foreach(var key in native.Keys.Select(Key).OfType<string>().Distinct(SignatureIndex.Cmp)) {
            ct.ThrowIfCancellationRequested();
            var candidates=Candidates(key);
            int authoredIndex=Array.FindIndex(candidates,k=>authoredVoice.ContainsKey(k));
            int nativeIndex=Array.FindIndex(candidates,k=>native.ContainsKey(k));
            if(nativeIndex<0)continue;
            var expected=authoredIndex>=0?authoredVoice[candidates[authoredIndex]]:native[candidates[nativeIndex]];
            if(new FileInfo(expected.Path).Length==0)continue;

            // Pick the first path Wwise would open in the combined VFS, and the
            // latest provider of that one path. Project only if it is not the wanted file.
            foreach(string virtualPath in candidates) {
                bool foundNative=native.TryGetValue(virtualPath,out var nativeSource);
                if(!foundNative&&!earlierPaths.Any(path=>Disk.FileOk(Path.Combine(path,virtualPath))))continue;
                string physical;
                if(nativeSource?.Path==expected.Path)physical=expected.Path;
                else {
                    physical=Path.Combine(bridge,virtualPath);
                    if(!Disk.FileOk(physical)){ShimonNativeProfile.Link(physical,expected.Path);count++;}
                }
                // A VoiceOver proof must be an actual authored overlay bank, not a menu bank in its base.
                if(selection.Edition==VoiceEdition.Dub||authoredIndex>=0)verified.TryAdd(physical,expected.Path);
                example??=expected.Path;
                break;
            }
        }
        if(example==null)throw new IOException("У активных пакетов SHIMON нет звукового банка по путям, которые распознаёт Wwise.");
        if(verified.Count==0&&selection.Edition==VoiceEdition.VoiceOver)
            throw new IOException("В родном профиле закадровой озвучки нет распознаваемых Wwise-файлов из mod_voiceover.");
        return new(count==0?null:bridge,count,example,verified);
    }
}
