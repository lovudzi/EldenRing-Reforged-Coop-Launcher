using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace EldenRingLauncher;

internal sealed record ToolPack(string Id,string Uri,string Sha,string Leaf,string[] Files);
internal static class Components {
    internal static readonly ToolPack Me3=new("me3-0.13.0",
        "https://github.com/garyttierney/me3/releases/download/v0.13.0/me3-windows-amd64.zip",
        "A8B693C574106F20532AB1E8B58B2452F37370679B938A884FE75F87F9B68C2B","me3.exe",["me3_mod_host.dll","me3-launcher.exe"]);
    internal static readonly ToolPack Tier=new("easytier-2.6.4",
        "https://github.com/EasyTier/EasyTier/releases/download/v2.6.4/easytier-windows-x86_64-v2.6.4.zip",
        "27AF91E270E554709B048BD32327FEFD2DFCE5062AE1E8701AF7550C6F525F84","easytier-core.exe",
        ["easytier-cli.exe","wintun.dll","WinDivert64.sys","Packet.dll"]);
    internal static readonly ToolPack TierGame=new("easytier-game-1.5.5",
        "https://github.com/EasyTier/EasytierGame/releases/download/1.5.5/easytier-game_windows_x86_64_1.5.5.zip",
        "C7FAF47AAB61742A1469A1462CB510711FDB43006806F7E93D3CAF92FCDB32A3",Tier.Leaf,Tier.Files);
    // Derived from the GitHub-published ZIP digests after checking the exact release assets.
    private static readonly (string Name,string Sha)[] Me3Files=[
        ("me3.exe","203a726ab40ecac6ee9deaba1aa96f741d87e12def549cdeb48f99e5fe16d52d"),
        ("me3-launcher.exe","4195535ac8448d20e620bc911772a18fc75462e4c36668968164842d787d0011"),
        ("me3_mod_host.dll","e08af3dd9d7be2655e2f245fa2bfc316aa8c6af74a3f2dc7cb0598f96c769317")];
    private static readonly (string Name,string Sha)[] TierFiles=[
        ("easytier-core.exe","da7eb2d24b5416f3d3407636949e964a0750e3f9dc53a828cb6799a57ead445d"),
        ("easytier-cli.exe","d8783e851e944b44a9b71b39fd02f227ec0a2a82b3165c55ead5dd32dcde53a1"),
        ("wintun.dll","e5da8447dc2c320edc0fc52fa01885c103de8c118481f683643cacc3220dafce"),
        ("WinDivert64.sys","8da085332782708d8767bcace5327a6ec7283c17cfb85e40b03cd2323a90ddc2"),
        ("Packet.dll","c7c03a87eac7243ccbe331554624b18803010b740e311fc8cfddb573096eacac")];

    internal static string? Verified(ToolPack pack,string? path,CancellationToken ct,bool requireLocal=true) {
        var files=ReferenceEquals(pack,Me3)?Me3Files:(ReferenceEquals(pack,Tier)||ReferenceEquals(pack,TierGame))?TierFiles:null;
        if(files is null||Check(pack,path) is not string executable)return null;
        var folder=Path.GetDirectoryName(executable)!;
        try {
            if(requireLocal&&Directory.EnumerateFiles(folder).Any(file=>
                (Path.GetExtension(file).ToLowerInvariant() is ".exe" or ".dll" or ".sys" or ".bat" or ".cmd")&&
                !files.Any(row=>SignatureIndex.Cmp.Equals(row.Name,Path.GetFileName(file)))))return null;
            foreach(var (name,sha) in files) {
                ct.ThrowIfCancellationRequested();
                string file=Path.Combine(folder,name);
                if(!ConflictValidator.Match(sha,ConflictValidator.Hash(file,ct))||requireLocal&&ToolTrust.HasInternetMark(file))return null;
            }
            return executable;
        }catch(Exception e) when(ContentScan.Recoverable(e)){return null;}
    }
    internal static string ArchiveName(ToolPack pack)=>new Uri(pack.Uri).Segments[^1];

    private static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromMinutes(3)};
    private static string Cache=>Workspace.Tools;
    private static readonly SemaphoreSlim Gate=new(1,1);
    internal static string? Check(ToolPack pack,string? path) {
        try {
            if(path is null||!Disk.FileOk(path)||!Path.GetFileName(path).Equals(pack.Leaf,StringComparison.OrdinalIgnoreCase))return null;
            Disk.Pe64(path);var folder=Path.GetDirectoryName(path)!;
            foreach(string k in pack.Files) {
                string f=Path.Combine(folder,k);
                if(!Disk.FileOk(f))return null;
                Disk.Pe64(f,requireDll:k.EndsWith(".dll",StringComparison.OrdinalIgnoreCase));
            }
            return path;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){return null;}
    }
    private static IEnumerable<string> Roots(ToolPack pack,string? game) {
        var app=AppContext.BaseDirectory;
        string tool=pack==Me3?"me3":"easytier";
        foreach(var r in new[]{Path.Combine(app,"tools",tool),Path.Combine(app,"net",tool),Path.Combine(app,"net"),app,
            Path.Combine(Cache,pack.Id),Path.Combine(Cache,"me3",pack.Id),Path.Combine(Cache,"easytier",pack.Id),game,game is null?null:Path.GetDirectoryName(game),
            Disk.Child(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs",tool),
            Disk.Child(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),tool),
            Disk.Child(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),tool),
            Disk.Child(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".cargo","bin")})
            if(!string.IsNullOrEmpty(r)&&Path.IsPathFullyQualified(r))yield return r;
    }
    internal static string? Find(ToolPack pack,string? saved,string? game,CancellationToken ct) {
        var result=Verified(pack,saved,ct);if(result!=null)return result;
        foreach(var r in Roots(pack,game).Distinct(StringComparer.OrdinalIgnoreCase)) {
            if(!Directory.Exists(r))continue;
            try {
                Disk.Check(r);
                var side=Verified(pack,Path.Combine(r,pack.Leaf),ct);if(side!=null)return side;
                foreach(string nested in new[]{"bin","easytier","easytier-windows-x86_64","me3"})
                    if(Verified(pack,Path.Combine(r,nested,pack.Leaf),ct) is string file)return file;
                if(r.StartsWith(AppContext.BaseDirectory,StringComparison.OrdinalIgnoreCase)) {
                    var opts=new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=4,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
                    foreach(var f in Directory.EnumerateFiles(r,pack.Leaf,opts).Take(50))
                        if(Verified(pack,f,ct) is string found)return found;
                }
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){}
        }
        foreach(var r in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries))
            if(Path.IsPathFullyQualified(r)&&Verified(pack,Path.Combine(r,pack.Leaf),ct) is string p)return p;
        return null;
    }
    internal static async Task<string?> Ensure(ToolPack pack,string? saved,string? game,bool download,CancellationToken ct,bool preferPortable=false,bool workspaceMe3=false) {
        await Gate.WaitAsync(ct);
        try {
            if(!preferPortable&&Find(pack,saved,game,ct) is string installed)return installed;
            string tool=pack==Me3?"me3":"easytier";
            string fallback=Path.Combine(Cache,tool,pack.Id);
            string self=Path.Combine(AppContext.BaseDirectory,"tools",tool,pack.Id);
            if(download&&!CanWriteBesideApp(Path.GetDirectoryName(self)!))self=fallback;
            if(Verified(pack,Path.Combine(self,pack.Leaf),ct) is string have)return have;
            var roots=new[]{AppContext.BaseDirectory,Path.Combine(AppContext.BaseDirectory,"tools"),
                Path.Combine(AppContext.BaseDirectory,"net"),Path.Combine(AppContext.BaseDirectory,"tools","me3"),
                Path.Combine(AppContext.BaseDirectory,"net","easytier"),Path.Combine(AppContext.BaseDirectory,"tools","easytier"),
                Path.Combine(Cache,"me3"),Path.Combine(Cache,"easytier")};
            foreach(var root in roots.Where(Directory.Exists)){
                Disk.Check(root);
                foreach(var file in Directory.EnumerateFiles(root,"*.zip").Take(120)){
                    ct.ThrowIfCancellationRequested();
                    if(!Fits(pack,Path.GetFileName(file)))continue;
                    try {return Install(pack,file,ct,self);}
                    catch(UnauthorizedAccessException) when(!SignatureIndex.Eq(self,fallback)){return Install(pack,file,ct,fallback);}
                    catch(Exception e) when(e is IOException or ArgumentException or InvalidDataException or UnauthorizedAccessException){}
                }
            }
            if(!download)return null;
            Disk.Check(Cache);Directory.CreateDirectory(Cache);
            var temp=Path.Combine(Cache,"download-"+Guid.NewGuid().ToString("N")+".zip");
            try {
                using var downloadLimit=CancellationTokenSource.CreateLinkedTokenSource(ct);
                downloadLimit.CancelAfter(TimeSpan.FromMinutes(3));var transfer=downloadLimit.Token;
                using var response=await DependencyBootstrap.OfficialDownload(Http,pack.Uri,transfer);
                response.EnsureSuccessStatusCode();
                if(response.Content.Headers.ContentLength is >80_000_000)throw new IOException("Архив компонента слишком большой.");
                await using(var target=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                await using(var src=await response.Content.ReadAsStreamAsync(transfer)) {
                    byte[] buf=new byte[65536];int n;long count=0;
                    while((n=await src.ReadAsync(buf,transfer))>0) {
                        count+=n;if(count>80_000_000)throw new IOException("Архив компонента слишком большой.");
                        await target.WriteAsync(buf.AsMemory(0,n),transfer);
                    }
                }
                return Install(pack,temp,ct,self);
            }catch(OperationCanceledException) when(!ct.IsCancellationRequested){
                throw new IOException("Официальный сервер не завершил загрузку компонента вовремя.");
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }finally{Gate.Release();}
    }
    private static bool CanWriteBesideApp(string folder) {
        string probe=Path.Combine(folder,".write-test-"+Guid.NewGuid().ToString("N"));
        try {
            Disk.Check(folder);Directory.CreateDirectory(folder);
            using(var f=new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None,
                256,FileOptions.DeleteOnClose)){}
            return true;
        }catch(Exception e) when(ContentScan.Recoverable(e)){return false;}
    }
    private static bool Fits(ToolPack pack,string name)=>name.StartsWith(pack==Me3?"me3":"easytier",StringComparison.OrdinalIgnoreCase);
    internal static string Install(ToolPack pack,string zip,CancellationToken ct,string? destination=null,bool replaceExisting=false) {
        Disk.Check(zip);
        using var open=new FileStream(zip,FileMode.Open,FileAccess.Read,FileShare.Read);
        return Install(pack,open,ct,destination,replaceExisting);
    }
    // Both colocated and embedded archives are authenticated on the very stream used by the extractor.
    internal static string Install(ToolPack pack,Stream open,CancellationToken ct,string? destination=null,bool replaceExisting=false) {
        if(!open.CanSeek||open.Length>80_000_000)throw new IOException("Архив компонента слишком большой или недоступен.");
        var target=destination??Path.Combine(Cache,pack.Id);
        ct.ThrowIfCancellationRequested();
        open.Position=0;
        string digest=Convert.ToHexString(SHA256.HashData(open));
        ct.ThrowIfCancellationRequested();
        if(!ConflictValidator.Match(pack.Sha,digest))
            throw new IOException("SHA-256 архива "+pack.Id+" не совпал с официальным релизом.");
        open.Position=0;
        if(!replaceExisting&&Verified(pack,Path.Combine(target,pack.Leaf),ct) is string existing)return existing;
        var id=Guid.NewGuid().ToString("N");var stage=target+".stage-"+id;
        Disk.Check(target);Disk.Check(stage);
        Directory.CreateDirectory(stage);
        try {
            using var archive=new ZipArchive(open,ZipArchiveMode.Read,true);
            if(archive.Entries.Count>512||archive.Entries.Any(e=>!SafeEntry(e)))
                throw new IOException("В ZIP есть недопустимые или небезопасные пути.");
            var bases=archive.Entries.Where(e=>Path.GetFileName(e.FullName).Equals(pack.Leaf,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(bases.Length!=1)throw new IOException("В ZIP нет одного подходящего комплекта.");
            string prefix=bases[0].FullName[..^bases[0].Name.Length];
            foreach(string name in pack.Files.Prepend(pack.Leaf)) {
                ct.ThrowIfCancellationRequested();
                var matches=archive.Entries.Where(e=>e.FullName.Equals(prefix+name,StringComparison.OrdinalIgnoreCase)).ToArray();
                if(matches.Length!=1||matches[0].Length is <=0 or >48_000_000)throw new IOException("В комплекте не хватает "+name);
                using var source=matches[0].Open();using var output=new FileStream(Path.Combine(stage,name),FileMode.CreateNew);
                long left=matches[0].Length;byte[] buf=new byte[65536];
                while(left>0){ct.ThrowIfCancellationRequested();int n=source.Read(buf,0,(int)Math.Min(left,buf.Length));if(n==0)throw new IOException("Неполный ZIP.");output.Write(buf,0,n);left-=n;}
                if(source.ReadByte()!=-1)throw new IOException("Неверная длина записи в ZIP.");
            }
            if(Check(pack,Path.Combine(stage,pack.Leaf)) is null)throw new IOException("Компоненты ZIP не являются подходящими Windows x64 файлами.");
            if((ReferenceEquals(pack,Me3)||ReferenceEquals(pack,Tier)||ReferenceEquals(pack,TierGame))&&Verified(pack,Path.Combine(stage,pack.Leaf),ct)==null)
                throw new IOException("Извлечённые файлы "+pack.Id+" не прошли проверку официальных SHA-256.");
            string? old=null;
            if(Directory.Exists(target)){old=target+".old-"+id;Directory.Move(target,old);}
            try{Directory.Move(stage,target);}
            catch{if(old!=null&&!Directory.Exists(target))Directory.Move(old,target);throw;}
            return Path.Combine(target,pack.Leaf);
        }finally {if(Directory.Exists(stage))Directory.Delete(stage,true);}
    }
    private static bool SafeEntry(ZipArchiveEntry e) {
        string n=e.FullName;if(n.Length==0||n.Length>250||n[0]=='/'||n.Contains(':')||n.Contains('\\')||n.Any(char.IsControl))return false;
        if(n.TrimEnd('/').Split('/').Any(s=>s.Length==0||s is "." or ".."))return false;
        return ((e.ExternalAttributes>>16)&0xf000)!=0xa000&&(e.ExternalAttributes&0x0400)==0;
    }
}
