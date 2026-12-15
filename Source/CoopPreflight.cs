using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;

namespace EldenRingLauncher;

internal static class CoopPreflight
{
    internal const byte Request=4, Reply=5;
    internal sealed record Fingerprint(string Version,string Settings);
    internal sealed record Packet(string Nonce,Fingerprint Build,string? Tag=null);
    internal sealed record Verdict(bool Version,bool Settings,bool Password);
    private static readonly HashSet<string> Keys=new(StringComparer.OrdinalIgnoreCase) {
        "GAMEPLAY/allow_invaders","GAMEPLAY/death_debuffs","GAMEPLAY/allow_summons","GAMEPLAY/max_players"
    };
    internal static Fingerprint Build(Plan plan,string? effectiveRegulation,CancellationToken ct) {
        var dll=ModScanner.CoopDll(plan.Coop)??throw new IOException("Не найдена активная DLL Co-op.");
        var doc=new IniDocument(Path.Combine(plan.Coop!,"ersc_settings.ini"));
        return new(Version(plan.Game,effectiveRegulation,dll,plan.ErrDlls,ct),Settings(doc.Values));
    }
    private static string Digest(IEnumerable<string> fields) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(string.Concat(fields.Select(x=>x.Length.ToString(CultureInfo.InvariantCulture)+":"+x)))));
    private static string Version(string game,string? regulation,string coop,IEnumerable<string> err,CancellationToken ct) {
        var files=new[] {Path.Combine(game,"eldenring.exe"),regulation??Path.Combine(game,"regulation.bin"),coop};
        return Digest(files.Select(f=>ConflictValidator.Hash(f,ct)).Concat(err.OrderBy(Path.GetFileName,StringComparer.OrdinalIgnoreCase)
            .Select(f=>Path.GetFileName(f).ToLowerInvariant()+":"+ConflictValidator.Hash(f,ct))));
    }
    internal static string Settings(IEnumerable<KeyValuePair<string,string>> values) => Digest(values
        .Where(x=>x.Key.StartsWith("SCALING/",StringComparison.OrdinalIgnoreCase)||Keys.Contains(x.Key))
        .OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).SelectMany(x=>new[]{x.Key.ToLowerInvariant(),
            decimal.TryParse(x.Value.Trim(),NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var num)
                ?num.ToString("G29",CultureInfo.InvariantCulture):x.Value.Trim()}));
    internal static Packet New(Fingerprint local) => new(Convert.ToHexString(RandomNumberGenerator.GetBytes(24)),local);
    private static bool Hex(string x,int length)=>x.Length==length&&x.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    internal static Packet? Parse(byte kind,string wire) {
        if(wire.Length>250)return null;
        var p=wire.Split(':');
        if((kind==Request?p.Length!=4:kind!=Reply||p.Length!=5)||p[0]!="ER251"||
           !Hex(p[1],48)||!Hex(p[2],64)||!Hex(p[3],64)||kind==Reply&&!Hex(p[4],64))return null;
        return new(p[1],new(p[2],p[3]),kind==Reply?p[4]:null);
    }
    internal static string Wire(Packet x) => "ER251:"+x.Nonce+":"+x.Build.Version+":"+x.Build.Settings+(x.Tag is null?"":":"+x.Tag);
    private static byte[] Tag(RoomCode room,string password,IPAddress requester,IPAddress responder,Packet request,Fingerprint reply) {
        if(!IniDocument.PasswordOk(password)||!PeerJson.Inside(requester)||!PeerJson.Inside(responder)||requester.Equals(responder))
            throw new IOException("Укажите пароль и действующего участника комнаты.");
        var secret=room.ChatKey;
        var pass=Encoding.UTF8.GetBytes(password);
        byte[]? key=null;
        try {
            key=HMACSHA256.HashData(secret,pass);
            return HMACSHA256.HashData(key,Encoding.ASCII.GetBytes("ER251-preflight-v1:"+requester+":"+responder+":"+
                Wire(request)+":"+reply.Version+":"+reply.Settings));
        } finally {
            CryptographicOperations.ZeroMemory(secret);CryptographicOperations.ZeroMemory(pass);
            if(key!=null)CryptographicOperations.ZeroMemory(key);
        }
    }
    internal static Packet Respond(RoomCode room,string password,IPAddress requester,IPAddress responder,Packet request,Fingerprint local) {
        if(request.Tag!=null)throw new IOException("Ожидался запрос проверки.");
        var tag=Tag(room,password,requester,responder,request,local);
        try{return new(request.Nonce,local,Convert.ToHexString(tag));}
        finally{CryptographicOperations.ZeroMemory(tag);}
    }
    internal static Verdict? Check(RoomCode room,string password,IPAddress requester,IPAddress responder,Packet request,Packet reply) {
        if(request.Tag!=null||request.Nonce!=reply.Nonce||reply.Tag is null||!Hex(reply.Tag,64))return null;
        var got=Convert.FromHexString(reply.Tag);
        var expected=Tag(room,password,requester,responder,request,reply.Build);
        try{return new(reply.Build.Version==request.Build.Version,reply.Build.Settings==request.Build.Settings,
            CryptographicOperations.FixedTimeEquals(got,expected));}
        finally{CryptographicOperations.ZeroMemory(got);CryptographicOperations.ZeroMemory(expected);}
    }
}
