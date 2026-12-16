using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EldenRingLauncher;

internal sealed record RoomCode(string Token,string? HostKey=null) {
    internal const string LegacyPrefix="erroom:v1:";
    internal const string Prefix="erroom:v2:";
    internal const string AuthPrefix="erroom:v3:";
    internal const string Relay="tcp://public.easytier.top:11010";
    internal bool Legacy=>Token.Length==64;
    internal static RoomCode Create()=>new(Convert.ToHexString(RandomNumberGenerator.GetBytes(18)).ToLowerInvariant());
    private static string Short(byte[] bytes)=>Convert.ToBase64String(bytes).Replace('+','-').Replace('/','_');
    internal static RoomCode Parse(string value) {
        var text=value.Trim();
        if(text.StartsWith(AuthPrefix,StringComparison.Ordinal)&&text.Length==AuthPrefix.Length+24+1+128&&text[AuthPrefix.Length+24]=='.') {
            var legacy=Parse(Prefix+text.Substring(AuthPrefix.Length,24));
            string pub=text[(AuthPrefix.Length+25)..];
            if(pub.All(Uri.IsHexDigit)&&CoopRuleSync.KeyValid(Convert.FromHexString(pub)))
                return legacy with {HostKey=pub.ToLowerInvariant()};
            throw new IOException("Недопустимый ключ хоста комнаты.");
        }
        if(text.StartsWith(LegacyPrefix,StringComparison.Ordinal)&&text.Length==LegacyPrefix.Length+64&&
            text.AsSpan(LegacyPrefix.Length).ToArray().All(Uri.IsHexDigit))return new(text[LegacyPrefix.Length..].ToLowerInvariant());
        if(text.StartsWith(Prefix,StringComparison.Ordinal)&&text.Length==Prefix.Length+24) {
            string body=text[Prefix.Length..];
            if(body.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_')) {
                var bytes=Convert.FromBase64String(body.Replace('-','+').Replace('_','/'));
                if(bytes.Length==18&&Short(bytes)==body)return new(Convert.ToHexString(bytes).ToLowerInvariant());
            }
        }
        throw new IOException("Нужна полная ссылка вида erroom:…");
    }
    private byte[] Derive(string purpose)=>HMACSHA256.HashData(Convert.FromHexString(Token),
        Encoding.ASCII.GetBytes((Legacy?"elden-ring-r237/":"elden-ring-r247/")+purpose));
    internal string Link=>Legacy?LegacyPrefix+Token:HostKey is null?Prefix+Short(Convert.FromHexString(Token)):AuthPrefix+Short(Convert.FromHexString(Token))+"."+HostKey;
    internal string NetworkName=>"elden-"+Convert.ToHexString(Derive("room-name").AsSpan(0,12)).ToLowerInvariant();
    internal string Secret=>Convert.ToHexString(Derive("network-secret")).ToLowerInvariant();
    internal byte[] ChatKey=>Derive("chat-v1");
    internal static bool ValidNick(string? s)=>s is {Length:>=1 and <=30}&&s==s.Trim()&&
         s.Any(char.IsLetterOrDigit)&&s.All(c=>char.IsLetterOrDigit(c)||c is ' ' or '-' or '_' or '.');
    internal string Toml(string nick,bool host,Guid id,bool windows) {
        if(!ValidNick(nick))throw new IOException("Введите ник (до 30 символов: буквы, цифры, пробел, точка, дефис или подчёркивание).");
        var q=ConfigBuilder.QuoteToml;
        return $"instance_name = {q("EldenRing-"+id.ToString("N")[..8])}\ninstance_id = {q(id.ToString())}\nhostname = {q(nick)}\n"+
            (Legacy&&host?"ipv4 = \"10.144.144.1/24\"\ndhcp = false\n":"dhcp = true\n")+
            (Legacy?"listeners = []\n":"listeners = [\"tcp://0.0.0.0:0\", \"udp://0.0.0.0:0\"]\n")+"exit_nodes = []\n"+
            $"\n[network_identity]\nnetwork_name = {q(NetworkName)}\nnetwork_secret = {q(Secret)}\n"+
            $"\n[[peer]]\nuri = {q(Relay)}\n"+(Legacy?"":"\n[[peer]]\nuri = \"udp://public.easytier.top:11010\"\n")+
            $"\n[flags]\ndev_name = {q("ELDR-"+id.ToString("N")[..8])}\nenable_encryption = true\nenable_exit_node = false\nno_tun = false\ndisable_upnp = false\nforeign_network_whitelist = \"\"\n"+
            (windows?"enable_udp_broadcast_relay = true\n":"");
    }
}
internal sealed record RoomPeer(IPAddress Ip,string Nick,bool Local,bool Direct,double? Latency);
internal sealed record RoomSnapshot(bool Ready,IPAddress? Local,IReadOnlyList<RoomPeer> Peers) {
    internal double? PersonalPing {
        get {var r=Peers.Where(p=>p.Latency.HasValue).Select(p=>p.Latency!.Value).Order().ToArray();
             return r.Length==0?null:(r[(r.Length-1)/2]+r[r.Length/2])/2;}
    }
    internal static RoomSnapshot Offline=>new(false,null,[]);
}
internal static class PeerJson {
    internal static bool Inside(IPAddress a) {
        var b=a.GetAddressBytes();return b.Length==4&&b[0]==10&&((b[1]==144&&b[2]==144)||(b[1]==126&&b[2]==126))&&b[3] is >0 and <255;
    }
    internal static RoomSnapshot Read(string text) {
        using var doc=JsonDocument.Parse(text);
        if(doc.RootElement.ValueKind!=JsonValueKind.Array)throw new IOException("EasyTier вернул неподдерживаемый список участников.");
        string ReadField(JsonElement row,string k)=>row.TryGetProperty(k,out var v)?v.ToString():"";
        var peers=new List<RoomPeer>();IPAddress? local=null;
        foreach(var row in doc.RootElement.EnumerateArray().Take(300)) {
            if(row.ValueKind!=JsonValueKind.Object||!IPAddress.TryParse(ReadField(row,"ipv4"),out var ip)||!Inside(ip))continue;
            var nick=ReadField(row,"hostname");if(!RoomCode.ValidNick(nick))nick="Участник "+ip;
            var cost=ReadField(row,"cost");
            if(cost.Equals("local",StringComparison.OrdinalIgnoreCase)){local=ip;continue;}
            if(peers.Any(x=>x.Ip.Equals(ip)))continue;
            double? ms=double.TryParse(ReadField(row,"lat_ms"),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out double t)&&t>=0&&t<=60000?t:null;
            peers.Add(new(ip,nick,false,cost.Equals("p2p",StringComparison.OrdinalIgnoreCase),ms));
        }
        // Peer JSON can also include relay nodes and routes outside the address of this tunnel.
        if(local is null)return RoomSnapshot.Offline;
        var subnet=local.GetAddressBytes();
        return new(true,local,peers.Where(p=>p.Ip.GetAddressBytes().AsSpan(0,3).SequenceEqual(subnet.AsSpan(0,3))&&!p.Ip.Equals(local)).ToArray());
    }
}
internal sealed record RoomMessage(byte Type,string Text);
internal sealed class ChatCodec : IDisposable {
    private static readonly byte[] Aad="ER-Room-Chat-v1"u8.ToArray();
    private readonly AesGcm aes;
    private readonly Dictionary<string,long> seen=new();
    private readonly object gate=new();
    internal ChatCodec(RoomCode room) {
        var key=room.ChatKey;
        try{aes=new(key,16);}finally{CryptographicOperations.ZeroMemory(key);}
    }
    internal static bool TextOk(string s)=>s.Length is >=1 and <=400&&!s.Any(char.IsControl)&&Encoding.UTF8.GetByteCount(s)<=1024;
    private static bool Valid(byte type,string value)=>type switch {
        6=>CoopRuleSync.Challenge(value),
        7=>value.Length is >=112 and <=8400&&value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '+' or '/' or '='),
        1 or 2=>TextOk(value),
        3=>CoopSessionProof.Valid(value),
        4 or 5=>TextOk(value)&&CoopPreflight.Parse(type,value)!=null,
        QuestShareWire.Request or QuestShareWire.Reply=>QuestShareWire.ValidText(type,value),
        _=>false
    };
    internal byte[] Encode(byte type,string value,IPAddress sender,DateTimeOffset now) {
        if(!Valid(type,value)||!PeerJson.Inside(sender))throw new IOException("Недопустимое сообщение комнаты.");
        byte[] body=Encoding.UTF8.GetBytes(value),plain=new byte[13+body.Length];
        plain[0]=type;System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(plain.AsSpan(1),now.ToUnixTimeSeconds());
        sender.GetAddressBytes().CopyTo(plain,9);body.CopyTo(plain,13);
        byte[] packet=new byte[29+plain.Length];
        packet[0]=1;RandomNumberGenerator.Fill(packet.AsSpan(1,12));
        try { lock(gate)aes.Encrypt(packet.AsSpan(1,12),plain,packet.AsSpan(29),packet.AsSpan(13,16),Aad);return packet; }
        finally{CryptographicOperations.ZeroMemory(plain);CryptographicOperations.ZeroMemory(body);}
    }
    internal RoomMessage? Decode(byte[] packet,IPAddress from,DateTimeOffset now) {
        if(packet.Length is <43 or >8442||packet[0]!=1||!PeerJson.Inside(from))return null;
        lock(gate) {
            var nonce=Convert.ToHexString(packet.AsSpan(1,12));
            if(seen.ContainsKey(nonce))return null;
            byte[] plain=new byte[packet.Length-29];
            try {
                aes.Decrypt(packet.AsSpan(1,12),packet.AsSpan(29),packet.AsSpan(13,16),plain,Aad);
                long seconds=System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(plain.AsSpan(1));
                long current=now.ToUnixTimeSeconds();
                if(seconds<current-120||seconds>current+30||
                   !plain.AsSpan(9,4).SequenceEqual(from.GetAddressBytes()))return null;
                string msg=Disk.Utf8.GetString(plain.AsSpan(13));
                if(!Valid(plain[0],msg))return null;
                foreach(var k in seen.Where(x=>x.Value<current-150).Select(x=>x.Key).ToArray())seen.Remove(k);
                if(seen.Count>=4096)return null;
                seen.Add(nonce,seconds);return new(plain[0],msg);
            } catch(Exception e) when(e is CryptographicException or DecoderFallbackException) {return null;}
            finally{CryptographicOperations.ZeroMemory(plain);}
        }
    }
    public void Dispose(){lock(gate)aes.Dispose();}
}
