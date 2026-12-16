using System.Buffers.Binary;
using System.Security.Cryptography;

namespace EldenRingLauncher;

internal static class ModRecovery
{
    internal static readonly Component[] ModsList=[Component.Coop,Component.Reforged,Component.Voice,Component.Fps,Component.Quest];
    internal static string? Field(LauncherConfig c,Component k)=>k switch {
        Component.Coop=>c.Coop,Component.Reforged=>c.Reforged,Component.Voice=>c.Voice,Component.Fps=>c.Fps,Component.Quest=>c.Quest,_=>null
    };
    private static string? Normalize(Component k,string? p) => k switch {
        Component.Voice=>ShimonVoice.Find(p)?.Root??ModScanner.VoiceData(p),
        Component.Reforged=>ContentScan.ErrAt(p)?.Root,
        Component.Coop=>ModScanner.CoopDll(p)!=null?p:null,
        Component.Fps=>OptionalMods.Find(k,p)?.Dll,
        Component.Quest=>OptionalMods.Find(k,p)?.Dll??QuestResources.Find(p),
        _=>null
    };
    internal static string? Fingerprint(Component kind,string? path,CancellationToken ct) {
        try {
            var files=kind switch {
                Component.Coop=>[ModScanner.CoopDll(path)],
                Component.Reforged=>ContentScan.ErrAt(path) is ErrLayout err?
                    new[]{Path.Combine(err.Data,"regulation.bin")}.Concat(err.Natives).ToArray():[],
                Component.Voice=>ShimonVoice.Find(path) is ShimonPackage shimon?
                    new[]{shimon.Profile,ContentScan.VoiceAnchor(shimon.Base)??shimon.Profile}:[ContentScan.VoiceAnchor(path)],
                Component.Fps=>[OptionalMods.Find(kind,path)?.Dll],
                Component.Quest=>OptionalMods.Find(kind,path) is {} q?[q.Dll]:QuestResources.Index(QuestResources.Find(path,ct),ct).OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).Take(20).Select(x=>x.Value).ToArray(),
                _=>Array.Empty<string?>()
            };
            if(files.Length==0||files.Any(x=>!Disk.FileOk(x)))return null;
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buf=new byte[65536],size=new byte[8];
            foreach(var file in files) {
                using var stream=new FileStream(file!,FileMode.Open,FileAccess.Read,FileShare.Read);
                BinaryPrimitives.WriteInt64LittleEndian(size,stream.Length);hash.AppendData(size);
                foreach(long at in new[]{0L,Math.Max(0,stream.Length/2-buf.Length/2),Math.Max(0,stream.Length-buf.Length)}.Distinct()) {
                    ct.ThrowIfCancellationRequested();
                    stream.Position=at;
                    int count=(int)Math.Min(buf.Length,stream.Length-at);
                    stream.ReadExactly(buf.AsSpan(0,count));hash.AppendData(buf,0,count);
                }
            }
            return Convert.ToHexString(hash.GetHashAndReset());
        }catch(Exception e) when(ContentScan.Recoverable(e)){return null;}
    }
    internal static LauncherConfig Record(LauncherConfig c,CancellationToken ct,Component? only=null,bool forgetMissing=false) {
        var map=new Dictionary<string,string>(c.ModFingerprints??[],StringComparer.OrdinalIgnoreCase);
        foreach(var k in ModsList.Where(k=>only is null||k==only)) {
            string? signature=Fingerprint(k,Field(c,k),ct);
            if(signature!=null)map[k.ToString()]=signature;
            else if(forgetMissing)map.Remove(k.ToString());
        }
        return c with {ModFingerprints=map};
    }
    internal static bool StartupScanNeeded(LauncherConfig c) {
        if(!c.SignatureScanCompleted||!ModScanner.Game(c.Game)||c.Root!=null&&!Directory.Exists(c.Root))return true;
        foreach(var k in ModsList) {
            var path=Field(c,k);
            if(path is null)continue;
            if(Normalize(k,path) is null)return true;
        }
        return false;
    }
    internal static LauncherConfig Recover(LauncherConfig c,ScanReport report,CancellationToken ct) {
        var game=ModScanner.Game(c.Game)?c.Game:report.PreferredSteamGame??
            ModScanner.Choose(c.Game,report.Found[Component.Game],ModScanner.Game);
        var engine=ModScanner.Choose(c.Engine,report.Found[Component.Engine],ModScanner.Engine);
        string? RecoverOne(Component k) {
            var old=Field(c,k);
            if(Normalize(k,old) is string direct)return direct;
            IEnumerable<string> discovered=report.Found[k].Distinct(SignatureIndex.Cmp);
            if(k==Component.Coop&&old!=null&&c.CoopManual&&!SignatureIndex.Eq(old,Disk.Child(c.Game,"SeamlessCoop")))
                discovered=discovered.Where(x=>!SignatureIndex.Eq(x,Disk.Child(game,"SeamlessCoop")));
            var hits=discovered.ToArray();
            if(hits.Length==0)return old;
            if(old!=null&&c.ModFingerprints?.TryGetValue(k.ToString(),out var fingerprint)==true) {
                var same=hits.Where(x=>string.Equals(Fingerprint(k,x,ct),fingerprint,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                return same.Length==1?same[0]:old;
            }
            if(k==Component.Voice&&hits.Length>1) {
                var audio=hits.Where(x=>!report.VoiceTextOnly.Contains(x)).ToArray();
                if(audio.Length==1)return audio[0];
            }
            return hits.Length==1?hits[0]:old;
        }
        string? standard=Disk.Child(game,"SeamlessCoop");
        var coop=ModScanner.CoopDll(c.Coop)!=null?c.Coop:
            (!c.CoopManual?ModScanner.SteamCoop(game):null)??RecoverOne(Component.Coop);
        var fps=RecoverOne(Component.Fps);
        var retainedFps=SignatureIndex.Eq(fps,c.Fps)||c.Fps!=null&&OptionalMods.Find(Component.Fps,fps)!=null;
        var modEngine=c.Mode;
        if(c.Enabled.HasFlag(Mods.Coop)&&modEngine==LaunchMode.Standard&&ModScanner.CoopDll(coop)!=null&&
            !SignatureIndex.Eq(coop,standard))modEngine=LaunchMode.ModEngine3;
        var recovered=c with {SignatureScanCompleted=true,Game=game,Engine=engine,Steam=report.Steam,Mode=modEngine,
            Coop=coop,CoopManual=c.CoopManual&&coop!=null,
            Reforged=RecoverOne(Component.Reforged),Voice=RecoverOne(Component.Voice),
            Fps=fps,FpsCap=retainedFps?c.FpsCap:null,Quest=RecoverOne(Component.Quest),
            Patches=ModScanner.Choose(c.Patches,report.Found[Component.Patches],ModScanner.Patch)??c.Patches,
            Me3Profile=Disk.FileOk(c.Me3Profile)?c.Me3Profile:ModScanner.PickProfile(report.Me3Profiles)};
        return Record(ModScanner.WithoutMissing(VoiceEditions.SyncRecovered(c,recovered)),ct);
    }
}
