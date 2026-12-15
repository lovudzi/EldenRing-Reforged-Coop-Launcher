using System.Text;
using System.Text.RegularExpressions;
namespace EldenRingLauncher;

internal static class QuestPathImport {
    internal const string DllName="QuestPath.dll";
    internal const string IniName="QuestPath.ini";
    private const int IniLimit=65536;
    internal static string Target=>Path.Combine(Workspace.Root,"mods","questpath");
    internal static bool IsQuest(string? path)=>SignatureIndex.Cmp.Equals(Path.GetFileName(path),DllName);

    internal static string[] After(IEnumerable<string> active)=>active.Select(Path.GetFileName)
        .OfType<string>().Where(n=>SignatureIndex.Cmp.Equals(n,"reforged.dll")||SignatureIndex.Cmp.Equals(n,"ersc.dll"))
        .Distinct(SignatureIndex.Cmp).ToArray();
    internal static string? AfterToml(IEnumerable<string> active) {
        var edges=After(active);
        return edges.Length==0?null:"load_after = ["+string.Join(", ",edges.Select(n=>"{ id = "+ConfigBuilder.QuoteToml(n)+", optional = false }"))+"]";
    }
    internal static Addon? Installed(string target,bool compatible=false) {
        try {
            var dll=Path.Combine(target,DllName);
            var ini=Path.Combine(target,IniName);
            if(!Disk.FileOk(dll)||!Disk.FileOk(ini))return null;
            Disk.Pe64(dll,true);
            if(compatible) {
                var old=Disk.ReadText(ini,IniLimit);
                if(WindowIni(old)!=old)return null;
            }
            return new(dll,ini);
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is DecoderFallbackException){return null;}
    }
    private static string? Match(string dir,string name,bool folder) {
        if(!Directory.Exists(dir))return null;
        var matches=Directory.EnumerateFileSystemEntries(dir).Where(e=>SignatureIndex.Cmp.Equals(Path.GetFileName(e),name)).Take(2).ToArray();
        if(matches.Length>1)throw new IOException("В папке повторяется "+name+".");
        if(matches.Length==0)return null;
        Disk.Check(matches[0]);
        return (folder?Directory.Exists(matches[0]):File.Exists(matches[0]))?matches[0]:null;
    }
    internal static string Locate(string selected,CancellationToken ct) {
        var root=Path.TrimEndingDirectorySeparator(Disk.Full(selected));
        Disk.Check(root);
        if(!Directory.Exists(root))throw new IOException("Выберите распакованную папку QuestPath.");
        var queue=new Queue<string>();queue.Enqueue(root);var matches=new List<string>();
        var opts=new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=true};
        int count=0;
        while(queue.TryDequeue(out var dir)) {
            ct.ThrowIfCancellationRequested();
            if(++count>30000)throw new IOException("Папка слишком широкая для поиска. Выберите распакованный архив QuestPath.");
            try {
                string? dll=Match(dir,DllName,false),ini=Match(dir,IniName,false);
                if(dll!=null&&ini!=null&&ModScanner.Native(dll)) {
                    if(SignatureIndex.Eq(dir,root))return dir;
                    matches.Add(dir);
                    if(matches.Count>1)throw new IOException("Найдено несколько копий QuestPath. Выберите папку одной копии: "+string.Join("; ",matches));
                    continue;
                }
                foreach(var child in Directory.EnumerateDirectories(dir,"*",opts))queue.Enqueue(child);
            }catch(UnauthorizedAccessException) when(!SignatureIndex.Eq(dir,root)){}
        }
        return matches.SingleOrDefault()??throw new IOException("Не найдена пара QuestPath.dll (Windows x64) и QuestPath.ini. Папки script/msg не импортируются.");
    }
    internal static string WindowIni(string text) {
        var lines=Regex.Split(text,@"(\r\n|\n|\r)");
        string nl=lines.Length>1?lines[1]:"\r\n";string section="";
        int header=-1,key=-1,end=lines.Length;
        for(int i=0;i<lines.Length;i+=2) {
            var plain=lines[i].Trim();
            if(plain.Length==0||plain[0] is ';' or '#')continue;
            var h=Regex.Match(plain,@"^\[([^\]]+)\]\s*(?:[;#].*)?$");
            if(h.Success) {
                if(section.Equals("overlay_render",StringComparison.OrdinalIgnoreCase))end=i;
                section=h.Groups[1].Value.Trim();
                if(section.Equals("overlay_render",StringComparison.OrdinalIgnoreCase)) {
                    if(header>=0)throw new IOException("В QuestPath.ini повторяется секция [overlay_render].");
                    header=i;
                }
                continue;
            }
            if(!section.Equals("overlay_render",StringComparison.OrdinalIgnoreCase))continue;
            var v=Regex.Match(lines[i],@"^(\s*renderer\s*=\s*)([^;#]*?)(\s*(?:[;#].*)?)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            if(!v.Success)continue;
            if(key>=0)throw new IOException("В QuestPath.ini повторяется параметр renderer.");
            key=i;
            lines[i]=v.Groups[1].Value+"window"+v.Groups[3].Value;
        }
        if(key>=0)return string.Concat(lines);
        if(header<0)return text+(text.EndsWith('\n')||text.EndsWith('\r')?"":nl)+nl+"[overlay_render]"+nl+"renderer = window"+nl;
        return end<lines.Length?string.Concat(lines.Take(end))+"renderer = window"+nl+string.Concat(lines.Skip(end)):
            text+(text.EndsWith('\n')||text.EndsWith('\r')?"":nl)+"renderer = window"+nl;
    }
    private static void Configure(string ini) {
        byte[] raw=Disk.ReadBytes(ini,IniLimit);bool bom=raw.AsSpan().StartsWith(new byte[]{239,187,191});
        var old=Disk.Utf8.GetString(raw.AsSpan(bom?3:0));var next=WindowIni(old);
        if(old!=next)Disk.Write(ini,next,raw,bom);
        else if(!File.Exists(ini+".bak"))Disk.Copy(ini,ini+".bak",CancellationToken.None);
    }
    private static void CopyVerified(string src,string dst,CancellationToken ct) {
        Disk.Copy(src,dst,ct);
        if(!ConflictValidator.Match(ConflictValidator.Hash(src,ct),ConflictValidator.Hash(dst,ct)))
            throw new IOException("Не удалось сверить файл QuestPath: "+Path.GetFileName(src));
        if(OperatingSystem.IsWindows())ToolTrust.CopyZone(src,dst);
    }
    internal static string Import(string chosen,string target,Action save,CancellationToken ct) {
        var src=Locate(chosen,ct);
        target=Path.TrimEndingDirectorySeparator(Disk.Full(target));
        Disk.Check(target);
        if(SignatureIndex.Eq(src,target)) {Configure(Path.Combine(target,IniName));save();return target;}
        if(SignatureIndex.Below(target,src)||SignatureIndex.Below(src,target))
            throw new IOException("Выберите исходную папку отдельно от рабочей папки QuestPath.");
        var parent=Path.GetDirectoryName(target)!;Directory.CreateDirectory(parent);
        var lockPath=Path.Combine(parent,"questpath-import.lock");Disk.Check(lockPath);
        using var importLock=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        if(File.Exists(target)||(Directory.Exists(target)&&Directory.EnumerateFileSystemEntries(target).Any()))
            throw new IOException("В рабочей папке уже есть QuestPath. Чтобы не перезаписать установленную версию и её настройки, выберите эту папку или сначала перенесите её отдельно.");
        var mark=Guid.NewGuid().ToString("N");
        string stage=target+".stage-"+mark,hold=Path.Combine(src,".questpath-import-"+mark);
        string dll=Match(src,DllName,false)!,ini=Match(src,IniName,false)!,lang=Match(src,"lang",true)??"";
        var entries=new List<(string Original,string Name,bool Dir)>{(dll,DllName,false),(ini,IniName,false)};
        if(lang.Length>0)entries.Add((lang,"lang",true));
        var copies=new List<(string Rel,string Sha)>();
        var moved=new List<(string Original,string Backup,bool Dir)>();
        bool promoted=false,committed=false,rollbackSafe=true;
        try {
            Disk.Check(stage);Disk.Check(hold);
            Directory.CreateDirectory(stage);
            foreach(var (orig,label,isDir) in entries) {
                if(!isDir) {CopyVerified(orig,Path.Combine(stage,label),ct);copies.Add((label,ConflictValidator.Hash(orig,ct)));continue;}
                Directory.CreateDirectory(Path.Combine(stage,label));
                var folders=new Stack<string>();folders.Push(orig);
                while(folders.TryPop(out var folder)) {
                    ct.ThrowIfCancellationRequested();Disk.Check(folder);
                    foreach(var item in Directory.EnumerateFileSystemEntries(folder)) {
                        Disk.Check(item);string relative=Path.Combine(label,Path.GetRelativePath(orig,item));string dst=Path.Combine(stage,relative);
                        if(Directory.Exists(item)){Directory.CreateDirectory(dst);folders.Push(item);}
                        else {
                            if(copies.Count>=4096)throw new IOException("Слишком много файлов локализации QuestPath.");
                            CopyVerified(item,dst,ct);copies.Add((relative,ConflictValidator.Hash(item,ct)));
                        }
                    }
                }
            }
            Configure(Path.Combine(stage,IniName));
            if(Installed(stage,compatible:true)==null)throw new IOException("Подготовленная копия QuestPath не прошла проверку x64 и INI.");
            ct.ThrowIfCancellationRequested();Directory.CreateDirectory(hold);
            foreach(var (orig,label,isDir) in entries) {
                var backup=Path.Combine(hold,label);
                if(isDir)Directory.Move(orig,backup);else File.Move(orig,backup);
                moved.Add((orig,backup,isDir));
            }
            foreach(var (rel,sha) in copies)
                if(!ConflictValidator.Match(sha,ConflictValidator.Hash(Path.Combine(hold,rel),ct)))
                    throw new IOException("Исходные файлы изменились во время импорта QuestPath.");
            if(lang.Length>0&&Directory.EnumerateFiles(Path.Combine(hold,"lang"),"*",SearchOption.AllDirectories).Count()!=copies.Count-2)
                throw new IOException("Состав lang изменился во время импорта QuestPath.");
            if(Directory.Exists(target))Directory.Delete(target,false);
            Directory.Move(stage,target);promoted=true;
            save();committed=true;
        }catch {
            foreach(var (original,backup,dir) in moved.AsEnumerable().Reverse()) {
                try{if(dir)Directory.Move(backup,original);else File.Move(backup,original);}
                catch(Exception e) when(ContentScan.Recoverable(e)){rollbackSafe=false;}
            }
            if(!rollbackSafe)throw new IOException("Не всё удалось вернуть автоматически. Оригиналы сохранены в "+hold+".");
            throw;
        }finally {
            try {
                if(Directory.Exists(stage))Directory.Delete(stage,true);
                if(!committed&&promoted&&rollbackSafe)Directory.Delete(target,true);
                if(Directory.Exists(hold)&&(committed||rollbackSafe))Directory.Delete(hold,committed);
            }catch(Exception e) when(ContentScan.Recoverable(e)){/* Do not claim or force deletion of inaccessible recovery files. */}
        }
        var stop=Path.TrimEndingDirectorySeparator(Disk.Full(chosen));
        for(string? dir=src;dir!=null&&!SignatureIndex.Eq(dir,stop)&&SignatureIndex.Below(dir,stop);dir=Path.GetDirectoryName(dir)) {
            try {Disk.Check(dir);Directory.Delete(dir,false);}
            catch(Exception e) when(ContentScan.Recoverable(e)){break;}
        }
        return target;
    }
}
