using System.Runtime.InteropServices;

namespace EldenRingLauncher;

internal static class VoiceProjection
{
    [DllImport("kernel32.dll",EntryPoint="CreateHardLinkW",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newFile,string existing,IntPtr security);

    [DllImport("libc",EntryPoint="link",SetLastError=true)]
    private static extern int UnixLink([MarshalAs(UnmanagedType.LPUTF8Str)] string existing,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string newFile);

    internal static bool Link(string dest,string source) =>
        OperatingSystem.IsWindows()?CreateHardLink(dest,source,IntPtr.Zero):OperatingSystem.IsLinux()&&UnixLink(source,dest)==0;

    // Projects only the folders requested for the combined preset. Hard links don't duplicate
    // audio files, and the launcher never writes to the links or any SHIMON file through them.
    internal static (string Label,string Folder)[]? TryBuild(ShimonPackage voice,VoiceEdition edition,
        string run,CancellationToken ct) {
        string anchor=Path.Combine(run,"shimon_filtered");
        Disk.Check(anchor);
        Directory.CreateDirectory(anchor);
        bool successful=false;
        try {
            var layers=new List<(string,string)>();
            foreach(var (label,original) in ShimonVoice.Layers(voice,edition)) {
                string cover=Path.Combine(anchor,label);int count=0;
                foreach(string content in new[]{"sd","msg","sound"}) {
                    string input=Path.Combine(original,content);
                    if(!Directory.Exists(input))continue;
                    foreach(var (relative,file) in ConflictValidator.Assets(input,ct)) {
                        ct.ThrowIfCancellationRequested();
                        if(Path.GetFileName(file).Equals("regulation.bin",StringComparison.OrdinalIgnoreCase))continue;
                        string dest=Path.Combine(cover,content,relative);
                        Disk.Check(dest);
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        bool linked=Link(dest,file);
                        if(!linked)return null; // Cross-volume, FAT/exFAT or insufficient permissions.
                        count++;
                    }
                }
                if(count>0)layers.Add((label,cover));
            }
            if(layers.Count==0)return null;
            successful=true;
            return layers.ToArray();
        }finally{
            if(!successful)Directory.Delete(anchor,true);
        }
    }
}
