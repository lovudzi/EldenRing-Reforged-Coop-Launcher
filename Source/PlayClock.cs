using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace EldenRingLauncher;

internal sealed class PlayClock {
    private static readonly string[] ModeIds=["err-solo","coop","coop-friend","voice","vanilla","modded","external"];
    private readonly string journal;
    private readonly Func<long> time;
    private readonly Func<DateTimeOffset> wall;
    private long lastTicks,savedSeconds,legacySeconds;
    private double seconds;
    private string? current;
    private readonly Dictionary<string,double> days=new(StringComparer.Ordinal);
    private readonly Dictionary<string,double> modes=new(StringComparer.Ordinal);

    internal sealed record Ledger(int Version,long Legacy,long Total,Dictionary<string,double> Days,Dictionary<string,double> Modes);
    internal PlayClock(string path,Func<long>? monotonic=null,Func<DateTimeOffset>? civilTime=null) {
        journal=path+".stats.json";time=monotonic??Stopwatch.GetTimestamp;
        wall=civilTime??(()=>DateTimeOffset.Now);
        try {
            if(Disk.FileOk(path)&&long.TryParse(Disk.ReadText(path,128).Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out long prior)&&prior>=0)
                legacySeconds=prior;
            if(Disk.FileOk(journal)&&JsonSerializer.Deserialize<Ledger>(Disk.ReadText(journal,64*1024)) is
                {Version:1,Legacy:>=0,Total:>=0,Days:{} d,Modes:{} m} ledger &&
                ledger.Total>=ledger.Legacy&&ledger.Total<=10_000_000_000&&d.Count<=64&&m.Count<=ModeIds.Length&&
                d.All(x=>TryDay(x.Key,out _)&&Valid(x.Value,ledger.Total))&&
                m.All(x=>ModeIds.Contains(x.Key,StringComparer.Ordinal)&&Valid(x.Value,ledger.Total))&&
                Math.Abs(m.Values.Sum()+ledger.Legacy-ledger.Total)<1.001) {
                legacySeconds=ledger.Legacy;
                foreach(var (key,value) in d)days[key]=value;
                foreach(var (key,value) in m)modes[key]=value;
            }
        } catch(Exception e) when(ContentScan.Recoverable(e)||e is JsonException){}
        seconds=legacySeconds+modes.Values.Sum();savedSeconds=Seconds;lastTicks=time();
    }

    private static bool Valid(double n,long total)=>double.IsFinite(n)&&n>=0&&n<=total+1d;
    private static bool TryDay(string key,out DateOnly date)=>DateOnly.TryParseExact(key,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date);
    private static string Key(DateOnly date)=>date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static void Add(Dictionary<string,double> map,string key,double elapsed)=>map[key]=map.GetValueOrDefault(key)+elapsed;
    internal long Seconds=>(long)seconds;
    internal void Sample(bool game,string mode="external") {
        long now=time();
        double elapsed=(now-(double)lastTicks)/Stopwatch.Frequency;
        if(current is {} previous&&elapsed>0&&elapsed<=18) {
            var end=wall();
            DateOnly today=DateOnly.FromDateTime(end.DateTime);
            double split=Math.Min(elapsed,end.TimeOfDay.TotalSeconds);
            if(split<elapsed&&today> DateOnly.MinValue)Add(days,Key(today.AddDays(-1)),elapsed-split);
            if(split>0)Add(days,Key(today),split);
            Add(modes,previous,elapsed);
            seconds+=elapsed;
        }
        bool ended=current!=null&&!game;
        current=game?(ModeIds.Contains(mode,StringComparer.Ordinal)?mode:"external"):null;
        lastTicks=now;
        if(ended||Seconds-savedSeconds>=30)Save();
    }
    internal void Save() {
        if(Seconds==savedSeconds)return;
        try {
            // Keep only the most recent 64 date buckets and never drop mode totals.
            foreach(var k in days.Keys.OrderDescending(StringComparer.Ordinal).Skip(64).ToArray())days.Remove(k);
            Disk.Write(journal,JsonSerializer.Serialize(new Ledger(1,legacySeconds,Seconds,days,modes))+"\n");
            savedSeconds=Seconds;
        }catch(Exception e) when(ContentScan.Recoverable(e)){}
    }
    internal object Snapshot() {
        DateOnly today=DateOnly.FromDateTime(wall().DateTime);
        var week=Enumerable.Range(0,7).Reverse().Select(i=>Key(today.AddDays(-i)))
            .Select(day=>new{day,seconds=(long)days.GetValueOrDefault(day)}).ToArray();
        return new{totalSeconds=Seconds,legacySeconds,sevenDaySeconds=week.Sum(x=>x.seconds),days=week,
            modes=ModeIds.Where(id=>modes.ContainsKey(id)).Select(id=>new{id,seconds=(long)modes[id]}).ToArray(),currentMode=current};
    }
    internal string Display=>$"Время в игре   {Seconds/3600} ч {Seconds/60%60:00} мин";
}
