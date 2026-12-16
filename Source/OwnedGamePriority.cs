using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace EldenRingLauncher;

internal sealed record OwnedGameIdentity(int Pid,long StartUtcTicks,string Executable);

/// <summary>Confirms parentage of our launched native process; never changes unowned games by name alone.</summary>
internal static class OwnedGameProcess {
    private const uint SnapshotProcesses=2;

    internal static OwnedGameIdentity? Find(Process loader,DateTime loaderStartedUtc,int loaderSession,string executable) {
        if(!OperatingSystem.IsWindows())return null;
        try {
            string target=Path.GetFullPath(executable);
            if(!Path.GetFileName(target).Equals("eldenring.exe",StringComparison.OrdinalIgnoreCase))return null;
            var parents=ParentSnapshot();
            if(parents.Count==0)return null;
            OwnedGameIdentity? result=null;
            var candidates=Process.GetProcessesByName("eldenring");
            try {
                foreach(var candidate in candidates) {
                    DateTime start;string path;
                    try {
                        if(candidate.HasExited||candidate.SessionId!=loaderSession||
                            candidate.MainModule?.FileName is not string image||!SignatureIndex.Eq(target,image))continue;
                        start=candidate.StartTime.ToUniversalTime();
                        if(start<loaderStartedUtc)continue;
                        path=image;
                    }catch(Exception e) when(Unavailable(e)){continue;}
                    var identity=new OwnedGameIdentity(candidate.Id,start.Ticks,path);
                    if(!OwnsParentChain(loader.Id,loaderStartedUtc.Ticks,candidate.Id,start.Ticks,parents,
                        id=>StartOf(id,loaderSession)))continue;
                    if(result is not null)return null; // Reject ambiguous concurrent starts.
                    result=identity;
                }
            }finally{foreach(var p in candidates)p.Dispose();}
            return result;
        }catch(Exception e) when(Unavailable(e)){return null;}
    }

    internal static bool OwnsParentChain(int loader,long loaderTicks,int child,long childTicks,
        IReadOnlyDictionary<int,int> parents,Func<int,long?> startOf) {
        if(loader<=0||child<=0||loaderTicks<=0||childTicks<loaderTicks)return false;
        if(child==loader)return childTicks==loaderTicks;
        int current=child;
        long newer=childTicks;
        var seen=new HashSet<int>{child};
        for(int hops=0;hops<10;hops++) {
            if(!parents.TryGetValue(current,out int ancestor)||ancestor<=0||!seen.Add(ancestor))return false;
            if(ancestor==loader)return newer>=loaderTicks;
            // Each intermediate PID must still name a process born between our
            // loader and its child. A recycled or departed PID is not evidence.
            if(startOf(ancestor) is not long ticks||ticks<loaderTicks||ticks>newer)return false;
            current=ancestor;newer=ticks;
        }
        return false;
    }

    private static long? StartOf(int id,int session) {
        try {
            using var p=Process.GetProcessById(id);
            if(p.HasExited||p.SessionId!=session)return null;
            return p.StartTime.ToUniversalTime().Ticks;
        }catch(Exception e) when(Unavailable(e)){return null;}
    }

    internal static bool Unavailable(Exception e)=>e is ArgumentException or IOException or
        Win32Exception or InvalidOperationException or NotSupportedException;

    private static Dictionary<int,int> ParentSnapshot() {
        var parents=new Dictionary<int,int>();
        using var snapshot=CreateToolhelp32Snapshot(SnapshotProcesses,0);
        if(snapshot.IsInvalid)return parents;
        var info=new ProcessEntry{Size=(uint)Marshal.SizeOf<ProcessEntry>()};
        if(!Process32First(snapshot,ref info))return parents;
        do {
            if(info.Pid<=int.MaxValue&&info.Parent<=int.MaxValue)
                parents[(int)info.Pid]=(int)info.Parent;
            info.Size=(uint)Marshal.SizeOf<ProcessEntry>();
        }while(parents.Count<65_536&&Process32Next(snapshot,ref info));
        return parents;
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct ProcessEntry {
        internal uint Size,Usage,Pid;
        internal nuint Heap;
        internal uint Module,ThreadCount,Parent;
        internal int BasePriority;
        internal uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] internal string Name;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",EntryPoint="Process32FirstW",SetLastError=true,CharSet=CharSet.Unicode,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)] private static extern bool Process32First(SafeFileHandle snapshot,ref ProcessEntry entry);
    [DllImport("kernel32.dll",EntryPoint="Process32NextW",SetLastError=true,CharSet=CharSet.Unicode,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)] private static extern bool Process32Next(SafeFileHandle snapshot,ref ProcessEntry entry);
}
