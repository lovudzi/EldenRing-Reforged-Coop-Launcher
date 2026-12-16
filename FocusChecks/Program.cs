using System.Reflection;
var assembly=Assembly.LoadFrom(Path.GetFullPath(args.Single()));
var api=assembly.GetType("EldenRingLauncher.OwnedGameProcess")!;
var owns=api.GetMethod("OwnsParentChain",BindingFlags.Static|BindingFlags.NonPublic)!;
int passed=0;
void Check(bool ok,string name) {
    if(!ok)throw new InvalidOperationException(name);
    passed++;Console.WriteLine("PASS "+name);
}
bool Owned(int child,long childTicks, Dictionary<int,int> parents,Dictionary<int,long>? live=null) =>
  (bool)owns.Invoke(null,[10,100L,child,childTicks,parents,
      (Func<int,long?>)(id=>live is not null&&live.TryGetValue(id,out long t)?t:null)])!;
Check(Owned(10,100,[]),"same pid requires same creation time");
Check(!Owned(10,105,[]),"reused root PID rejected");
Check(Owned(20,120,new(){[20]=10}),"direct parent, session and path checked outside predicate");
Check(!Owned(20,85,new(){[20]=10}),"a pre-existing game cannot belong to this launch");
Check(Owned(30,130,new(){[30]=20,[20]=10},new(){[20]=120}),"validated native loader chain");
Check(!Owned(30,130,new(){[30]=20,[20]=10}),"unverifiable exited intermediate is rejected");
Check(!Owned(30,130,new(){[30]=20,[20]=10},new(){[20]=150}),"recycled intermediate PID rejected");
Check(!Owned(30,130,new(){[30]=20,[20]=10},new(){[20]=90}),"ancestor must be born no earlier than launcher");
Check(!Owned(30,130,new(){[30]=20,[20]=30},new(){[20]=110}),"cycles rejected");
Check(!Owned(40,150,new(){[40]=9},new(){[9]=155}),"unrelated Steam broker rejected");
Console.WriteLine(passed+" ownership checks.");
