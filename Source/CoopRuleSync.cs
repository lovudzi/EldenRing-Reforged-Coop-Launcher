using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EldenRingLauncher;

internal static class CoopRuleSync {
    internal const int MaxPayload=6144;
    internal const string PasswordKey="PASSWORD/cooppassword";
    private static readonly string[] Keys=[PasswordKey,..Coop203.Baseline.Keys];
    internal static string Generate()=> "ERR-"+Convert.ToHexString(RandomNumberGenerator.GetBytes(10));
    internal static string Folder(LauncherConfig c)=>c.Enabled.HasFlag(Mods.Coop)&&AutoBuilder.CoopForEditor(c) is string folder?folder:
        throw new IOException("Сначала подключите Seamless Co-op.");
    internal static byte[] Read(LauncherConfig c,bool createPassword) {
        string folder=Folder(c);
        var doc=new IniDocument(ConflictValidator.InputIni(c,folder));
        var settings=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var key in Keys)if(doc.Get(key) is string value)settings[key]=value;
        if(!IniDocument.PasswordOk(settings.GetValueOrDefault(PasswordKey))) {
            if(!createPassword)throw new IOException("У активной сессии нет сохранённого пароля.");
            settings[PasswordKey]=Generate();
            Apply(c,new Dictionary<string,string>{{PasswordKey,settings[PasswordKey]}});
        }
        if(c.Enabled.HasFlag(Mods.Reforged))settings["GAMEPLAY/allow_invaders"]="0";
        foreach(var key in Keys)
            if(!settings.TryGetValue(key,out var value)||!ErrCoopSettings.Valid(key,value))
                throw new IOException("Не удалось прочитать правило Co-op: "+key);
        var data=JsonSerializer.SerializeToUtf8Bytes(Keys.Select(k=>settings[k]).ToArray(),new JsonSerializerOptions {
            Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        if(data.Length>MaxPayload)throw new IOException("Настройки комнаты слишком велики.");
        return data;
    }
    internal static Dictionary<string,string> Decode(ReadOnlySpan<byte> payload) {
        if(payload.Length is <2 or >MaxPayload)throw new IOException("Недопустимый размер правил Co-op.");
        string[] entries;
        try{entries=JsonSerializer.Deserialize<string[]>(payload)??[];}
        catch(JsonException){throw new IOException("Формат правил Co-op не распознан.");}
        if(entries.Length!=Keys.Length)throw new IOException("Неполные правила Co-op.");
        var updates=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<Keys.Length;i++){
            if(entries[i] is not string value||!ErrCoopSettings.Valid(Keys[i],value))
                throw new IOException("Не принято правило Co-op: "+Keys[i]);
            updates.Add(Keys[i],value);
        }
        return updates;
    }
    internal static void Apply(LauncherConfig c,IReadOnlyDictionary<string,string> updates) {
        if(GameLauncher.GameRunning())throw new IOException("Правила изменятся только после выхода из игры.");
        string folder=Folder(c);
        if(c.Enabled.HasFlag(Mods.Reforged))ErrCoopSettings.Sync(c,folder,updates,()=>{});
        else {
            var ini=new IniDocument(ConflictValidator.InputIni(c,folder));ini.Save(updates);
        }
    }
    internal static byte[] PublicKey(ECDsa key) {
        var p=key.ExportParameters(false);
        return [..p.Q.X!,..p.Q.Y!];
    }
    internal static bool KeyValid(byte[] publicKey) {
        try{using var key=Verifier(publicKey);return true;}
        catch(CryptographicException){return false;}catch(ArgumentException){return false;}
    }
    private static ECDsa Verifier(byte[] pub) {
        if(pub.Length!=64)throw new CryptographicException();
        return ECDsa.Create(new ECParameters{Curve=ECCurve.NamedCurves.nistP256,Q=new ECPoint{X=pub[..32],Y=pub[32..]}});
    }
    private static readonly byte[] Domain="ER-R258/EasyTier/rules"u8.ToArray();
    internal static string Sign(ECDsa key,byte[] challenge,byte[] rules) {
        if(challenge.Length!=16||rules.Length>MaxPayload)throw new IOException("Недопустимый запрос правил.");
        byte[] data=[..Domain,..challenge,..rules];
        var sig=key.SignData(data,HashAlgorithmName.SHA256);
        return Convert.ToBase64String([..challenge,..sig,..rules]);
    }
    internal static Dictionary<string,string>? Verify(byte[] publicKey,byte[] challenge,string message) {
        if(challenge.Length!=16||message.Length>8400)return null;
        try {
            var raw=Convert.FromBase64String(message);
            if(raw.Length is <82 or >MaxPayload+80||!CryptographicOperations.FixedTimeEquals(challenge,raw.AsSpan(0,16)))return null;
            using var key=Verifier(publicKey);
            byte[] data=[..Domain,..challenge,..raw.AsSpan(80)];
            return key.VerifyData(data,raw.AsSpan(16,64),HashAlgorithmName.SHA256)?Decode(raw.AsSpan(80)):null;
        }catch(Exception e) when(e is CryptographicException or FormatException or IOException or ArgumentException){return null;}
    }
    internal static bool Challenge(string s)=>s.Length==32&&s.All(Uri.IsHexDigit);
}
