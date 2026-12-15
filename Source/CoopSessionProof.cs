using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Tomlyn;
using Tomlyn.Model;

namespace EldenRingLauncher;

internal sealed record CoopSessionProof(string Code,string Regulation,string CoopHash="",string Policy="",string? Password=null,string BuildDigest="") {
    internal const string Prefix="ER250-";
    internal static bool Valid(string? code)=>code is {Length:26}&&code.StartsWith(Prefix,StringComparison.Ordinal)&&
        code.Skip(Prefix.Length).All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    internal static CoopSessionProof Create(Plan plan,string? regulation,CancellationToken ct,
        string? actualCoop=null,string? configuredIni=null) {
        string coop=actualCoop??ModScanner.CoopDll(plan.Coop)??throw new IOException("Не найдена активная DLL Seamless Co-op.");
        string ini=configuredIni??Path.Combine(plan.Coop!,"ersc_settings.ini");
        string game=Path.Combine(plan.Game,"eldenring.exe");
        string balance=regulation??Path.Combine(plan.Game,"regulation.bin");
        using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Value(string item) {
            byte[] data=Encoding.UTF8.GetBytes(item);
            Span<byte> size=stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(size,data.Length);
            digest.AppendData(size);digest.AppendData(data);
        }
        void FileValue(string role,string path){Value(role);Value(ConflictValidator.Hash(path,ct));}
        Value("elden-coop-files-r250");
        Value(FileVersionInfo.GetVersionInfo(game).FileVersion??"");
        FileValue("game",game);FileValue("regulation",balance);
        string coopHash=ConflictValidator.Hash(coop,ct);Value("ersc");Value(coopHash);
        foreach(var dll in plan.ErrDlls.Where(x=>ModScanner.IsErrNative(Path.GetFileName(x))).OrderBy(x=>Path.GetFileName(x),StringComparer.OrdinalIgnoreCase))
            FileValue(Path.GetFileName(dll).ToLowerInvariant(),dll);
        string binaries=Convert.ToHexString(digest.GetCurrentHash());
        // Password is never in the code: a shared short fingerprint would let peers guess
        // weak passwords offline. Compare a received encrypted password separately.
        var doc=new IniDocument(ini);
        var values=new Dictionary<string,string>(doc.Values,StringComparer.OrdinalIgnoreCase);
        if(plan.Config.Enabled.HasFlag(Mods.Reforged)) {
            if(plan.Config.FilesMode!=BuildFiles.Original)
                foreach(var pair in Coop203.Overrides(doc))values[pair.Key]=pair.Value;
            else values["GAMEPLAY/allow_invaders"]="0"; // Also applied by the original-mode per-session INI.
        }
        var policy=new StringBuilder();
        Value(AutoBuilder.CoopSaveExtension(plan.Config));
        foreach(var item in values.Where(x=>x.Key.StartsWith("SCALING/",StringComparison.OrdinalIgnoreCase)||
            x.Key is "GAMEPLAY/allow_invaders" or "GAMEPLAY/death_debuffs" or "GAMEPLAY/allow_summons" or "GAMEPLAY/max_players")
            .OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase)) {Value(item.Key.ToLowerInvariant());Value(item.Value);policy.Append(item.Key.ToLowerInvariant()).Append('=').Append(item.Value).Append('\n');}
        string? password=doc.Get("PASSWORD/cooppassword");
        if(!IniDocument.PasswordOk(password)&&plan.Coop is string root)password=AutoBuilder.SteamPassword(plan.Config,root);
        return new(Prefix+Convert.ToHexString(digest.GetHashAndReset().AsSpan(0,10)),balance,coopHash,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(policy.ToString()))),password,binaries);
    }
    // Avoid including password in debugger or diagnostic display.
    public override string ToString()=>Code;
    internal static bool PasswordMatches(string? local,string received) {
        if(!IniDocument.PasswordOk(local)||!IniDocument.PasswordOk(received))return false;
        var a=Encoding.UTF8.GetBytes(local!);var b=Encoding.UTF8.GetBytes(received);
        try{return CryptographicOperations.FixedTimeEquals(a,b);}
        finally{CryptographicOperations.ZeroMemory(a);CryptographicOperations.ZeroMemory(b);}
    }
    // Generated profiles use only deterministic package graphs. Resolve their last
    // regulation provider with the same dependency order, not file/folder names.
    internal static string? LastRegulation(IEnumerable<TomlTable> input) {
        var rows=input.Where(x=>x.GetValueOrDefault("enabled") is not false).ToArray();
        var ids=rows.Select(x=>x.GetValueOrDefault("id") as string??throw new IOException("В пакете не указан ID.")).ToArray();
        var indices=ids.Select((id,i)=>(id,i)).ToDictionary(x=>x.id,x=>x.i,StringComparer.Ordinal);
        var prior=rows.Select(_=>new HashSet<int>()).ToArray();
        for(int i=0;i<rows.Length;i++)foreach(var key in new[]{"load_before","load_after"})
            foreach(var edge in ShimonNativeProfile.Tables(rows[i],key))
                if(edge.GetValueOrDefault("id") is string id&&indices.TryGetValue(id,out int j)) {
                    if(key=="load_after")prior[i].Add(j);else prior[j].Add(i);
                }
        string? last=null;var done=new HashSet<int>();
        while(done.Count<rows.Length) {
            int i=Enumerable.Range(0,rows.Length).FirstOrDefault(n=>!done.Contains(n)&&prior[n].IsSubsetOf(done),-1);
            if(i<0)throw new IOException("Цикл приоритетов regulation.bin.");
            done.Add(i);
            if((rows[i].GetValueOrDefault("path")??rows[i].GetValueOrDefault("source")) is string folder&&
                Disk.Child(folder,"regulation.bin") is string path&&Disk.FileOk(path))last=path;
        }
        return last;
    }
    internal static CoopSessionProof Preview(LauncherConfig cfg,CancellationToken ct) {
        if(!cfg.Enabled.HasFlag(Mods.Coop))throw new IOException("Сначала включите Seamless Co-op.");
        var plan=ConflictValidator.VerifySelection(cfg,ct);
        // A preview never mounts DLLs into ERR, writes settings or runs the game.
        if(ReforgedRecipe.Stock(plan) is {} stock) {
            var dll=ModScanner.CoopDll(plan.Coop)??throw new IOException("Не найдена активная DLL Seamless Co-op.");
            Coop203.VerifyDll(dll,ct);Coop203.ValidateLocale(plan.Coop!,ct);
            var layers=ErrResourceLayers.Read(stock,plan,ErrSettings.Read(stock.Root).Model.GetValueOrDefault("center_status_bars") is true,new(),ct);
            var adapted=AdaptedBuild.Prepare(plan,layers,ct);
            var balance=(plan.Config.FilesMode==BuildFiles.Original&&plan.Shimon is {} voice?
                ShimonVoice.Layers(voice,plan.ShimonEdition!.Value).Select(x=>x.Folder).Reverse().Concat(layers.Select(x=>x.Path).Reverse()):
                layers.Select(x=>x.Path).Reverse())
                .Select(x=>Path.Combine(x,"regulation.bin")).FirstOrDefault(Disk.FileOk);
            if(adapted is {} build&&Disk.FileOk(Path.Combine(build.Folder,"regulation.bin")))balance=Path.Combine(build.Folder,"regulation.bin");
            if(plan.Config.ExperimentalTrade) {
                if(balance is null)throw new IOException("Не найден regulation.bin для сверки обмена Co-op.");
                RegulationMerger.InitGameCodec(plan.Game);
                balance=CoopTradePatch.Build(balance,Path.Combine(Workspace.Root,"_coop_trade"),ct:ct);
            }
            return Create(plan,balance,ct);
        }
        var run=ConfigBuilder.Prepare(plan,ct);
        try{return Create(plan,run.EffectiveRegulation,ct,run.CoopRuntime?.Dll,run.CoopRuntime?.Ini);}
        finally{if(run.Toml!=null)ConfigBuilder.Cleanup(run.Folder);}
    }
}
