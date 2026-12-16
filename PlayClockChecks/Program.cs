using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
var type=Assembly.LoadFrom(Path.GetFullPath(args.Single())).GetType("EldenRingLauncher.PlayClock",true)!;
const BindingFlags internalInstance=BindingFlags.NonPublic|BindingFlags.Instance;
DateTimeOffset wall=new(2026,12,16,23,59,55,TimeSpan.FromHours(3));
long tick=0;
var dir=Directory.CreateTempSubdirectory("launcher-playclock-");
int tests=0;
try {
    var path=Path.Combine(dir.FullName,"playtime.r241");
    File.WriteAllText(path,"125\n");
    object Fixture()=>Activator.CreateInstance(type,internalInstance,null,
        [path,(Func<long>)(()=>tick),(Func<DateTimeOffset>)(()=>wall)],null)!;
    object clock=Fixture();
    void Call(string method,params object[] values)=>type.GetMethod(method,internalInstance)!.Invoke(clock,values);
    JsonElement Report()=>JsonSerializer.SerializeToElement(type.GetMethod("Snapshot",internalInstance)!.Invoke(clock,null));
    void Check(bool success,string label){if(!success)throw new InvalidOperationException(label);tests++;Console.WriteLine("PASS "+label);}
    void Advance(int seconds){tick+=seconds*Stopwatch.Frequency;wall=wall.AddSeconds(seconds);}
    Check(Report().GetProperty("legacySeconds").GetInt64()==125,"old total migrated without inventing weekly or mode totals");
    Call("Sample",true,"coop");Advance(10);Call("Sample",true,"coop");
    Check(Report().GetProperty("days").EnumerateArray().TakeLast(2).Select(x=>x.GetProperty("seconds").GetInt64()).SequenceEqual([5L,5L]),"midnight splits sampled play across local dates");
    Advance(20);Call("Sample",true,"coop-friend");
    Check(Report().GetProperty("totalSeconds").GetInt64()==135,"suspend or unobserved gaps excluded");
    Advance(10);Call("Sample",false,"external");
    Check(Report().GetProperty("currentMode").ValueKind==JsonValueKind.Null,"stop clears live mode");
    Check(Report().GetProperty("modes").GetArrayLength()==2,"mode counters separate");
    clock=Fixture();
    Check(Report().GetProperty("totalSeconds").GetInt64()==145&&Report().GetProperty("sevenDaySeconds").GetInt64()==20,"session checkpoint survives restart");
    Advance(8*86400);Call("Sample",false,"external");
    Check(Report().GetProperty("sevenDaySeconds").GetInt64()==0&&Report().GetProperty("totalSeconds").GetInt64()==145,"rolling week only");
    File.WriteAllText(path+".stats.json","invalid");
    clock=Fixture();
    Check(Report().GetProperty("totalSeconds").GetInt64()==125,"damaged ledger falls back to legacy total");
}finally{dir.Delete(true);}
Console.WriteLine(tests+" playtime checks.");
