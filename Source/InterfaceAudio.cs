using System.Media;
namespace EldenRingLauncher;

internal enum InterfaceCue {Tap,Startup,Confirm,Hover,Modal,Tab}

internal sealed class InterfaceAudio : IDisposable {
    internal const string Relic = "relic";
    internal const string Parchment = "parchment";
    internal static string NormalizePack(string? pack) => pack == Parchment ? Parchment : Relic;
    private static readonly Lazy<Dictionary<InterfaceCue,byte[]>> RelicSounds=new(() => ReadPack(Relic));
    private static readonly Lazy<Dictionary<InterfaceCue,byte[]>> ParchmentSounds=new(() => ReadPack(Parchment));

    private static Dictionary<InterfaceCue,byte[]> ReadPack(string pack) {
        var resources=new Dictionary<InterfaceCue,byte[]>();
        foreach(var cue in Enum.GetValues<InterfaceCue>()){
            using var source=typeof(InterfaceAudio).Assembly.GetManifestResourceStream(
                "EldenRingLauncher.Audio."+pack+"-"+cue.ToString().ToLowerInvariant()+".wav")
                ??throw new IOException("Отсутствует звук интерфейса.");
            if(source.Length>32_000)throw new IOException("Лишние данные в звуке интерфейса.");
            var b=new byte[source.Length];source.ReadExactly(b);resources[cue]=b;
        }
        return resources;
    }
    private SoundPlayer? active;
    private MemoryStream? activeStream;
    private Dictionary<InterfaceCue,byte[]> cache=[];
    private int scaledAt=-1;
    private string? scaledPack;
    private long lastAt=-1000;
    private InterfaceCue previous;

    internal void Play(InterfaceCue cue,int volume,string? packPreference) {
        if(volume<=0){Stop();return;}
        long now=Environment.TickCount64;
        long elapsed=now-lastAt;
        if(cue==InterfaceCue.Hover&&elapsed<330)return;
        if(cue==InterfaceCue.Tap&&elapsed<(previous switch {InterfaceCue.Hover=>0,InterfaceCue.Tap=>80,_=>180}))return;
        if(cue==InterfaceCue.Modal&&previous==cue&&elapsed<165)return;
        if(cue==InterfaceCue.Tab&&previous==cue&&elapsed<90)return;
        if(cue==InterfaceCue.Confirm&&previous==cue&&elapsed<180)return;
        try{
            var pack=NormalizePack(packPreference);
            if(volume!=scaledAt||pack!=scaledPack){
                var samples=pack==Parchment?ParchmentSounds.Value:RelicSounds.Value;
                cache=samples.ToDictionary(x=>x.Key,x=>InterfaceAudioPcm.Scale(x.Value,volume));
                scaledAt=volume;
                scaledPack=pack;
            }
            Stop();activeStream=new MemoryStream(cache[cue],false);
            active=new SoundPlayer(activeStream);
            active.Load();
            active.Play();
            previous=cue;lastAt=now;
        }catch(Exception e) when(ContentScan.Recoverable(e)||e is InvalidOperationException or InvalidDataException or TimeoutException or System.ComponentModel.Win32Exception){Stop();}
    }
    internal void Stop() {
        if(active!=null){
            try{active.Stop();}catch(InvalidOperationException){}
            active.Dispose();active=null;
        }
        activeStream?.Dispose();activeStream=null;
    }
    public void Dispose(){Stop();cache.Clear();}
}
