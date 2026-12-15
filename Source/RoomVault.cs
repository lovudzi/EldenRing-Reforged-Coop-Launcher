using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace EldenRingLauncher;

internal sealed record SavedFriend(string Nick,string Link);
internal sealed record RoomPrefs(string Nick,List<SavedFriend> Friends,string? HomeLink=null);
internal sealed record PendingRoom(string Link,string Nick,bool Host,long Expires);
internal sealed record TierTicket(string Link,string Nick,bool Host,long Expires,int Parent,long Started,int Port,string Core);
internal static class RoomVault {
    private static readonly byte[] Scope="EldenRingLauncher.Rooms.R237"u8.ToArray();
    private static string Root=>Path.Combine(ProfileBuilder.DataRoot,"rooms");
    private static string Settings=>Path.Combine(Root,"friends.dpapi");
    internal static bool IsAdmin {
        get { using var identity=WindowsIdentity.GetCurrent();
              return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator); }
    }
    private static T? Read<T>(string file) {
        if(!Disk.FileOk(file))return default;
        var bytes=Convert.FromBase64String(Disk.ReadText(file,262144));
        var plain=ProtectedData.Unprotect(bytes,Scope,DataProtectionScope.CurrentUser);
        try{return JsonSerializer.Deserialize<T>(plain,ConfigStore.Json);}
        finally{CryptographicOperations.ZeroMemory(plain);}
    }
    private static void Save<T>(string file,T state) {
        var plain=JsonSerializer.SerializeToUtf8Bytes(state,ConfigStore.Json);
        try{Disk.Write(file,Convert.ToBase64String(ProtectedData.Protect(plain,Scope,DataProtectionScope.CurrentUser)));}
        finally{CryptographicOperations.ZeroMemory(plain);}
    }
    internal static RoomPrefs Load() {
        var saved=Read<RoomPrefs>(Settings);
        if(saved==null||saved.Friends is null)return new("",[]);
        var friends=new List<SavedFriend>();
        foreach(var f in saved.Friends.Take(64))try {
            if(f!=null&&f.Link is not null&&RoomCode.ValidNick(f.Nick))friends.Add(f with {Link=RoomCode.Parse(f.Link).Link});
        }catch(IOException){}
        string? home=null;
        if(saved.HomeLink is string old)try {home=RoomCode.Parse(old).Link;}catch(IOException){}
        return new(RoomCode.ValidNick(saved.Nick)?saved.Nick:"",friends,home);
    }
    internal static void Save(RoomPrefs prefs)=>Save(Settings,prefs);
    internal static string WorkerFile(Guid id,string suffix)=>Path.Combine(Root,"tier-"+id.ToString("N")+suffix);
    internal static void Issue(Guid id,TierTicket ticket)=>Save(WorkerFile(id,".dpapi"),ticket);
    internal static TierTicket ReadTicket(Guid id) {
        string path=WorkerFile(id,".dpapi");
        Disk.Check(path);
        try {
            var data=Read<TierTicket>(path)??throw new IOException("Не удалось открыть запрос игровой комнаты для этой учётной записи Windows.");
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if(data.Expires<now||data.Expires>now+180||data.Parent<=0||data.Port is <1024 or >65535||!RoomCode.ValidNick(data.Nick))
                throw new IOException("Запрос игровой комнаты истёк или недействителен.");
            return data;
        }finally{if(File.Exists(path))File.Delete(path);}
    }
    internal static PendingRoom? Take(string key) {
        if(!Guid.TryParseExact(key,"N",out var id)||!IsAdmin)return null;
        string path=Path.Combine(Root,"start-"+id.ToString("N")+".dpapi");
        Disk.Check(path);
        try {
            var pending=Read<PendingRoom>(path);
            if(pending==null||pending.Expires<DateTimeOffset.UtcNow.ToUnixTimeSeconds()||!RoomCode.ValidNick(pending.Nick))return null;
            _=RoomCode.Parse(pending.Link);return pending;
        }finally{if(File.Exists(path))File.Delete(path);}
    }
}
