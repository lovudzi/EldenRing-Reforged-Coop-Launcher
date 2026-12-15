using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace EldenRingLauncher;

internal sealed record Addon(string Dll,string? Ini);
internal static class OptionalMods {
    internal static readonly string[] FpsNames=["UnlockTheFps.dll","FPSUnlocker.dll","FPS Unlocker.dll"];
    internal static readonly string[] QuestNames=["erquestlog.dll"];
    internal static bool IsCandidateName(Component kind,string name) {
        if(!name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))return false;
        string stem=string.Concat(Path.GetFileNameWithoutExtension(name).Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return kind switch {Component.Fps=>stem.Contains("fps"),Component.Quest=>stem.Contains("questlog")||stem=="questpath",_=>false};
    }
    internal static bool IsFpsIniName(string name)=>name.EndsWith(".ini",StringComparison.OrdinalIgnoreCase)&&
        name.Contains("fps",StringComparison.OrdinalIgnoreCase);
    internal static bool RecognizedFpsConfig(string? file) {
        try{return Disk.FileOk(file)&&FpsIni(file)!=null;}
        catch(Exception e) when(ContentScan.Recoverable(e)||e is DecoderFallbackException){return false;}
    }
    internal static Addon? Find(Component k,string? path) {
        if(k is not (Component.Fps or Component.Quest)||string.IsNullOrEmpty(path))return null;
        string? dll=null;
        if(File.Exists(path)) {
            if(IsCandidateName(k,Path.GetFileName(path)))dll=path;
        } else if(Directory.Exists(path)) {
            try {
                Disk.Check(path);
                var hits=Directory.EnumerateFiles(path,"*.dll",new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint,
                    IgnoreInaccessible=true,MatchCasing=MatchCasing.CaseInsensitive})
                    .Where(x=>IsCandidateName(k,Path.GetFileName(x))).Select(x=>Find(k,x)).OfType<Addon>().Take(2).ToArray();
                return hits.Length==1?hits[0]:null;
            }catch(Exception e) when(ContentScan.Recoverable(e)){return null;}
        }
        if(!ModScanner.Native(dll))return null;
        string ini=Path.ChangeExtension(dll!,".ini");
        if(k==Component.Fps&&!Disk.FileOk(ini))ini=Path.Combine(Path.GetDirectoryName(dll!)!,"UnlockTheFps.ini");
        // Generic "fps" in a DLL name is not enough (overlays and hooks use
        // it too). Require an unlocker/cap name or the recognized cap schema.
        if(k==Component.Fps) {
            string stem=Path.GetFileNameWithoutExtension(dll!);
            bool indicative=stem.Contains("unlock",StringComparison.OrdinalIgnoreCase)||
                stem.Contains("cap",StringComparison.OrdinalIgnoreCase)||stem.Contains("unlimit",StringComparison.OrdinalIgnoreCase);
            if(!indicative&&!RecognizedFpsConfig(ini))return null;
        }
        return new(dll!,Disk.FileOk(ini)?ini:null);
    }
    internal static bool IsUnlocker(string file)=>FpsNames.Contains(Path.GetFileName(file),StringComparer.OrdinalIgnoreCase)||Find(Component.Fps,file)!=null;
    // Current Rust UnlockTheFps requires an explicit ME3 initializer. Older DLLs
    // use DllMain instead; never call an initializer which this binary does not export.
    internal static bool HasFpsInitializer(string path) {
        try {
            Disk.Check(path);
            using var stream=File.OpenRead(path);
            using var pe=new System.Reflection.PortableExecutable.PEReader(stream);
            if(pe.PEHeaders.PEHeader?.ExportTableDirectory.RelativeVirtualAddress is not int rva||rva==0)return false;
            var table=pe.GetSectionData(rva).GetReader();
            if(table.Length<40)return false;
            table.Offset=24;
            int names=table.ReadInt32();
            table.Offset=32;
            int namesRva=table.ReadInt32();
            if(names is <=0 or >10000||namesRva<=0)return false;
            var list=pe.GetSectionData(namesRva).GetReader();
            if(list.Length<names*4)return false;
            foreach(int _ in Enumerable.Range(0,names)) {
                int nameRva=list.ReadInt32();
                if(nameRva<=0)continue;
                var name=pe.GetSectionData(nameRva).GetReader();
                var expected="unlock_the_fps_init\0"u8;
                if(name.Length>=expected.Length&&name.ReadBytes(expected.Length).AsSpan().SequenceEqual(expected))return true;
            }
        } catch(Exception e) when(e is IOException or BadImageFormatException or ArgumentException or InvalidOperationException or UnauthorizedAccessException) {}
        return false;
    }
    internal static bool LegacyQuest(string? root) {
        if(string.IsNullOrWhiteSpace(root)||!Directory.Exists(root))return false;
        try {
            Disk.Check(root);
            var scan=new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=3,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
            return Directory.EnumerateDirectories(root,"*",scan).Take(1000).Any(x=>
                Path.GetFileName(x).Equals("script",StringComparison.OrdinalIgnoreCase)||
                Path.GetFileName(x).Equals("msg",StringComparison.OrdinalIgnoreCase));
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
    }
    internal static readonly (string Section,string Key,int Min,int Max)[] Schemas=[
        ("FRAMERATE","target_framerate",10,1000)];
    internal static (string Text,bool Bom, int Min,int Max)? FpsIni(string? file,int? cap=null) {
        if(file is null)return null;
        var bytes=Disk.ReadBytes(file,1024*1024);
        bool bom=bytes.AsSpan().StartsWith(new byte[]{239,187,191});
        string s=Disk.Utf8.GetString(bytes.AsSpan(bom?3:0));
        var lines=Regex.Split(s,@"(\r\n|\n|\r)");
        string section="";
        int hits=0,min=0,max=0;
        for(int i=0;i<lines.Length;i+=2) {
            var raw=lines[i];var clean=raw.Trim();
            if(clean.Length==0||clean[0] is ';' or '#')continue;
            var header=Regex.Match(clean,@"^\[([^\]]+)\]\s*(?:[;#].*)?$");
            if(header.Success){section=header.Groups[1].Value.Trim();continue;}
            var field=Regex.Match(raw,@"^(\s*[^=]+?\s*=\s*)([^;#]*?)(\s*(?:[;#].*)?)$");
            if(!field.Success)continue;
            string key=field.Groups[1].Value.Split('=')[0].Trim();
            foreach(var schema in Schemas) {
                if(!schema.Section.Equals(section,StringComparison.OrdinalIgnoreCase)||
                   !schema.Key.Equals(key,StringComparison.OrdinalIgnoreCase))continue;
                hits++;min=schema.Min;max=schema.Max;
                if(cap is int n) {
                    if(n<min||n>max)throw new IOException($"Лимит FPS должен быть от {min} до {max}.");
                    lines[i]=field.Groups[1].Value+n.ToString(CultureInfo.InvariantCulture)+field.Groups[3].Value;
                }
            }
        }
        return hits==1?(string.Concat(lines),bom,min,max):null;
    }
    internal static void SetFps(Addon addon,int cap) {
        var path=addon.Ini??throw new IOException("У FPS Unlocker нет распознанного INI.");
        var before=Disk.ReadBytes(path,1024*1024);
        var ini=FpsIni(path,cap)??throw new IOException("У FPS Unlocker нет распознанного ключа INI.");
        string old=Disk.Utf8.GetString(before.AsSpan(ini.Bom?3:0));
        if(!string.Equals(old,ini.Text,StringComparison.Ordinal))
            Disk.Write(path,ini.Text,before,bom:ini.Bom);
    }
}
