using System.Media;
namespace EldenRingLauncher;

internal enum InterfaceCue {Tap,Startup,Confirm}

internal sealed class InterfaceAudio : IDisposable {
    private static readonly Lazy<Dictionary<InterfaceCue,byte[]>> Factory=new(()=>{
        var resources=new Dictionary<InterfaceCue,byte[]>();
        foreach(var cue in Enum.GetValues<InterfaceCue>()){
            using var source=typeof(InterfaceAudio).Assembly.GetManifestResourceStream("EldenRingLauncher.Audio."+cue.ToString().ToLowerInvariant()+".wav")
                ??throw new IOException("Отсутствует звук интерфейса.");
            if(source.Length>32_000)throw new IOException("Лишние данные в звуке интерфейса.");
            var b=new byte[source.Length];source.ReadExactly(b);resources[cue]=b;
        }
        return resources;
    });
    private SoundPlayer? active;
    private MemoryStream? activeStream;
    private Dictionary<InterfaceCue,byte[]> cache=[];
    private int scaledAt=-1;
    private long lastAt=-1000;
    private InterfaceCue previous;

    internal void Play(InterfaceCue cue,int volume) {
        if(volume<=0){Stop();return;}
        long now=Environment.TickCount64;
        if(cue==InterfaceCue.Tap&&now-lastAt<(previous==InterfaceCue.Tap?80:230))return;
        if(cue==InterfaceCue.Confirm&&previous==cue&&now-lastAt<180)return;
        try{
            if(volume!=scaledAt){
                cache=Factory.Value.ToDictionary(x=>x.Key,x=>InterfaceAudioPcm.Scale(x.Value,volume));
                scaledAt=volume;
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
