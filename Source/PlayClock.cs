using System.Diagnostics;
using System.Globalization;

namespace EldenRingLauncher;

internal sealed class PlayClock
{
    private readonly string path;
    private readonly Func<long> time;
    private long lastTicks,savedSeconds;
    private double seconds;
    private bool running;
    internal PlayClock(string path,Func<long>? monotonic=null) {
        this.path=path;time=monotonic??Stopwatch.GetTimestamp;
        try {
            if(Disk.FileOk(path)&&long.TryParse(Disk.ReadText(path,128).Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out long prior)&&prior>=0)
                savedSeconds=prior;
        }catch(Exception e) when(ContentScan.Recoverable(e)){}
        seconds=savedSeconds;lastTicks=time();
    }
    internal long Seconds=>(long)seconds;
    internal void Sample(bool game) {
        long now=time();
        double elapsed=Math.Max(0,(now-lastTicks)/(double)Stopwatch.Frequency);
        // Long gaps mean sleep/suspend or a blocked UI; never count them as play.
        if(running&&elapsed<=18)seconds+=elapsed;
        bool ended=running&&!game;running=game;lastTicks=now;
        if(ended||Seconds-savedSeconds>=60)Save();
    }
    internal void Save() {
        if(Seconds==savedSeconds)return;
        try {Disk.Write(path,Seconds.ToString(CultureInfo.InvariantCulture)+"\n");savedSeconds=Seconds;}
        catch(Exception e) when(ContentScan.Recoverable(e)){}
    }
    internal string Display=>$"Время в игре   {Seconds/3600} ч {Seconds/60%60:00} мин";
}
