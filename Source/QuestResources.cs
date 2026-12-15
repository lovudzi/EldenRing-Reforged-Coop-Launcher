namespace EldenRingLauncher;

internal static class QuestResources {
    internal static bool IsResource(string rel)=>rel.StartsWith("script/",StringComparison.OrdinalIgnoreCase)
        ? new[]{".esd",".esd.dcx",".talkesdbnd.dcx",".luabnd.dcx",".emevd",".emevd.dcx"}.Any(s=>rel.EndsWith(s,StringComparison.OrdinalIgnoreCase))
        : rel.StartsWith("msg/",StringComparison.OrdinalIgnoreCase)&&
            (rel.EndsWith(".msgbnd.dcx",StringComparison.OrdinalIgnoreCase)||rel.EndsWith(".fmg",StringComparison.OrdinalIgnoreCase));
    internal static string? Find(string? input,CancellationToken ct=default) {
        if(string.IsNullOrWhiteSpace(input)||!Directory.Exists(input))return null;
        var q=new Queue<string>();q.Enqueue(input);
        var opts=new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true};int seen=0;
        var hits=new List<string>();
        while(q.TryDequeue(out var dir)&&++seen<=1600) {
            ct.ThrowIfCancellationRequested();
            try {
                Disk.Check(dir);
                if(Directory.Exists(Path.Combine(dir,"script"))&&Directory.Exists(Path.Combine(dir,"msg"))&&
                    Index(dir,ct).Keys.Select(x=>x.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count()==2) {
                    if(SignatureIndex.Eq(dir,input))return Disk.Full(dir);
                    if(hits.Count>0)return null;
                    hits.Add(Disk.Full(dir));continue;
                }
                foreach(var child in Directory.EnumerateDirectories(dir,"*",opts).Take(1600))
                    if(!Path.GetFileName(child).StartsWith('.')&&q.Count<1600)q.Enqueue(child);
            }catch(Exception e) when(ContentScan.Recoverable(e)){}
        }
        return hits.SingleOrDefault();
    }
    internal static Dictionary<string,string> Index(string? root,CancellationToken ct) {
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if(root is null)return result;
        foreach(var label in new[]{"msg","script"}) {
            string path=Path.Combine(root,label);
            if(!Directory.Exists(path))continue;
            foreach(var pair in ConflictValidator.Assets(path,ct)) {
                string key=label+"/"+pair.Key;
                if(IsResource(key)&&Disk.FileOk(pair.Value))result.Add(key,pair.Value);
            }
        }
        return result;
    }
    internal static void Copy(string source,string dir,CancellationToken ct) {
        foreach(var (rel,path) in Index(source,ct))Disk.Copy(path,Path.Combine(dir,rel.Replace('/',Path.DirectorySeparatorChar)),ct);
    }
}
