using System.Runtime.InteropServices;

namespace EldenRingLauncher;

internal static class ToolTrust
{
    internal const string ZoneStream=":Zone.Identifier";
    internal enum SignatureState { Valid, Unsigned, Untrusted, Unavailable }
    internal readonly record struct SignatureResult(SignatureState State,uint Code);

    internal static SignatureResult InterpretSignature(uint status) => new(status switch {
        0=>SignatureState.Valid,0x800B0100=>SignatureState.Unsigned,_=>SignatureState.Untrusted
    },status);

    internal static bool InternetZone(string text) => text.Split('\n').Any(line=>{
        var row=line.Trim();
        const string key="ZoneId=";
        return row.StartsWith(key,StringComparison.OrdinalIgnoreCase)&&
            int.TryParse(row.AsSpan(key.Length),out int id)&&id>=3;
    });

    internal static byte[]? ReadZone(string path) {
        if(!OperatingSystem.IsWindows())return null;
        Disk.Check(path);
        try {
            using var stream=new FileStream(path+ZoneStream,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(stream.Length>16384)throw new IOException("Слишком большой поток Zone.Identifier: "+path);
            using var output=new MemoryStream();
            var buffer=new byte[4096];
            int n;
            while((n=stream.Read(buffer))>0) {
                if(output.Length+n>16384)throw new IOException("Слишком большой поток Zone.Identifier: "+path);
                output.Write(buffer,0,n);
            }
            return output.ToArray();
        }catch(IOException e) when((e.HResult&0xffff) is 2 or 3 or 50 or 123 or 1) {return null;}
    }

    internal static bool HasInternetMark(string file) {
        var zone=ReadZone(file);
        if(zone is null)return false;
        using var reader=new StreamReader(new MemoryStream(zone));
        return InternetZone(reader.ReadToEnd());
    }

    internal static void CopyZone(string source,string destination) {
        if(ReadZone(source) is byte[] data) {
            Disk.Check(destination);
            using var stream=new FileStream(destination+ZoneStream,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            stream.Write(data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative {
        internal uint Size;
        internal IntPtr Name,Handle,KnownSubject;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData {
        internal uint Size;
        internal IntPtr Callback,Client;
        internal uint Ui,Revocation,Choice;
        internal IntPtr File;
        internal uint Action;
        internal IntPtr State,Url;
        internal uint Flags,UiContext;
        internal IntPtr SignatureSettings;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    private static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref TrustData data);

    internal static SignatureResult VerifySignature(string path) {
        if(!OperatingSystem.IsWindows())return new(SignatureState.Unavailable,0);
        Disk.Check(path);
        var name=Marshal.StringToCoTaskMemUni(path);
        var ptr=IntPtr.Zero;
        try {
            ptr=Marshal.AllocCoTaskMem(Marshal.SizeOf<FileInfoNative>());
            Marshal.StructureToPtr(new FileInfoNative{Size=(uint)Marshal.SizeOf<FileInfoNative>(),Name=name},ptr,false);
            var guid=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // Authenticode
            var data=new TrustData{Size=(uint)Marshal.SizeOf<TrustData>(),Ui=2,Revocation=1,Choice=1,File=ptr,
                Action=1,Flags=0x1000|0x80}; // cache only; revocation check excludes the root
            try {
                uint status=unchecked((uint)WinVerifyTrust(new IntPtr(-1),ref guid,ref data));
                return InterpretSignature(status);
            }finally{if(data.State!=IntPtr.Zero){data.Action=2;_=WinVerifyTrust(new IntPtr(-1),ref guid,ref data);}}
        }finally{if(ptr!=IntPtr.Zero)Marshal.FreeCoTaskMem(ptr);Marshal.FreeCoTaskMem(name);}
    }
}
