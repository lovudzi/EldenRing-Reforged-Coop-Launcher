using System.Reflection;
var assembly=Assembly.LoadFrom(Path.GetFullPath(args.Single()));
var flags=BindingFlags.NonPublic|BindingFlags.Static;
var api=assembly.GetType("EldenRingLauncher.PrincipalSaveSync")!;
var record=assembly.GetType("EldenRingLauncher.PrincipalCharacter")!;
var af=new string('A',32);var bf=new string('B',32);var cf=new string('C',32);
const string account="76561198000000000";
object main=Activator.CreateInstance(record,[account,"co2",1,"Fixture",(byte)1,
    new Dictionary<string,int>{["voice"]=3},new Dictionary<string,uint>{["co2"]=60,["voice"]=60},null])!;
object Register(object old,string acct,string slot,int index,uint seconds,string before,string after)=>
    api.GetMethod("MarkStatEdit",flags)!.Invoke(null,[old,acct,slot,index,seconds,before,after])!;
object? Edit(object owner)=>record.GetProperty("StatEdit")!.GetValue(owner);
bool Is(object? marker,string slot,int index,uint seconds,string from,uint toSeconds,string to)=>
    (bool)api.GetMethod("MatchesEdit",flags)!.Invoke(null,[marker,slot,index,seconds,from,toSeconds,to])!;
void Check(bool v,string title){if(!v)throw new Exception(title);Console.WriteLine("PASS "+title);}
var edit=Edit(Register(main,account,"co2",1,60,af,bf));
Check(Is(edit,"co2",1,60,bf,60,af),"edit is newer at unchanged playtime");
Check(!Is(edit,"co2",1,60,bf,60,cf),"divergent target is never overwritten");
Check(!Is(edit,"co2",1,60,cf,60,af),"externally changed source cannot impersonate edit");
Check(!Is(edit,"co2",1,60,bf,61,af),"newer playtime cannot be rolled back");
Check(!Is(edit,"co2",2,60,bf,60,af),"another hero is not selected");
Check(!Is(edit,"voice",1,60,bf,60,af),"mode is required");
var second=Edit(Register(Register(main,account,"co2",1,60,af,bf),account,"co2",1,60,bf,cf));
Check(Is(second,"co2",1,60,cf,60,af),"two verified edits keep the original destination digest");
Check(Edit(Register(main,account,"sl2",1,60,af,bf)) is null,"Steam writes cannot be represented");
Check(Edit(Register(main,account,"err",1,60,af,bf)) is null,"unknown ERR writer not enabled");
Check(Edit(Register(main,"76561198000000001","co2",1,60,af,bf)) is null,"another account rejected");
Check(Edit(Register(main,account,"voice",2,60,af,bf)) is null,"unlinked character rejected");
Check(Edit(Register(main,account,"co2",1,60,af,af)) is null,"unchanged edits are not promoted");
var backup=assembly.GetType("EldenRingLauncher.CoopSaveBackup")!.GetMethod("BackupBeforeLaunch",flags)!;
var temp=Path.Combine(Path.GetTempPath(),"R273-disk-audit-"+Guid.NewGuid().ToString("N"));
var testSaves=Path.Combine(temp,"saves");var testCopies=Path.Combine(temp,"copies");
var profile=Path.Combine(testSaves,account);
int Snapshot(Action? gate=null)=>(int)backup.Invoke(null,[CancellationToken.None,testSaves,testCopies,gate??(Action)(()=>{})])!;
string[] Copies()=>Directory.GetDirectories(Path.Combine(testCopies,account),"before-launch-*");
try {
    Directory.CreateDirectory(profile);
    var file=Path.Combine(profile,"ER0000.co2"); byte[] bytes=[1,2,3];
    File.WriteAllBytes(file,bytes);
    Check(Snapshot()==1&&File.ReadAllBytes(Path.Combine(Copies().Single(),"ER0000.co2")).SequenceEqual(bytes),"prelaunch makes a byte-exact copy on disk");
    Check(Snapshot()==0&&Copies().Length==1,"prelaunch does not save duplicate bytes");
    try{Snapshot(()=>throw new IOException("Synthetic active game"));throw new InvalidOperationException("closed gate ignored");}
    catch(TargetInvocationException ex){Check(ex.InnerException is IOException&&Copies().Length==1,"prelaunch refuses when active-game gate rejects");}
    for(byte i=0;i<12;i++){File.WriteAllBytes(file,[i,22,33]);Check(Snapshot()==1,"changed save still snapshots");}
    Check(Copies().Length==13,"prelaunch does not rotate away the thirteenth snapshot");
}finally{Directory.Delete(temp,true);}
