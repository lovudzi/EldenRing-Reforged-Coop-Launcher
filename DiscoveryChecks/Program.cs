using System.Collections;
using System.Reflection;
using System.Runtime.Loader;

if(args.Length!=1)throw new ArgumentException("Pass the unpacked EldenRingLauncher.dll produced by dotnet build (not the single-file EXE).");
var dll=Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving+=(ctx,name)=>{
    var dependency=Path.Combine(Path.GetDirectoryName(dll)!,name.Name+".dll");
    return File.Exists(dependency)?ctx.LoadFromAssemblyPath(dependency):null;
};
var launcher=AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
Type Find(string name)=>launcher.GetType("EldenRingLauncher."+name,throwOnError:true)!;
const BindingFlags Static=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
object? Call(string type,string method,params object?[] values)=>Find(type).GetMethod(method,Static)!.Invoke(null,values);
var configType=Find("LauncherConfig");
object Config(params (string Name,object? Value)[] props){
    var c=Activator.CreateInstance(configType)!;
    foreach(var (name,value) in props)configType.GetProperty(name)!.SetValue(c,value);
    return c;
}
object? Get(object o,string field)=>o.GetType().GetProperty(field)!.GetValue(o);
int checks=0;
void Check(bool ok,string label){
    if(!ok)throw new InvalidOperationException(label);
    Console.WriteLine("PASS "+label);checks++;
}
Check((bool)Call("DependencyBootstrap","WindowsAntivirusBlock",new System.ComponentModel.Win32Exception(225))!,
    "Windows malware block recognized");
Check((bool)Call("DependencyBootstrap","WindowsAntivirusBlock",new IOException("wrapped",new System.ComponentModel.Win32Exception(226)))!,
    "Windows quarantine nested in I/O error recognized");
Check(!(bool)Call("DependencyBootstrap","WindowsAntivirusBlock",new System.ComponentModel.Win32Exception(5))!,
    "generic access denial is not labeled as antivirus");
var sandbox=Path.Combine(Path.GetTempPath(),"launcher-discovery-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(sandbox);
try {
    var steam=Path.Combine(sandbox,"steam","steam.exe");
    var lib=Path.Combine(sandbox,"library");
    var volume=Path.Combine(sandbox,"disk-D");
    var empty=Path.Combine(sandbox,"disk-C");
    var steamGame=Path.Combine(lib,"steamapps","common","Elden Ring Fixture","Game");
    var localCopy=Path.Combine(volume,"another-install","Game");
    var voice=Path.Combine(volume,"some voice package");
    var err=Path.Combine(volume,"collection","ERR");
    var coop=Path.Combine(volume,"collection","Co-op");
    var quest=Path.Combine(volume,"nice-name","erquestlog.dll");
    var unrelated=Path.Combine(volume,"not-the-translation");
    void Write(string file,string value="test"){
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);File.WriteAllText(file,value);
    }
    void PeFixture(string file) {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // Only a PE identity fixture; never contains code or gets executed.
        var bytes=new byte[128];bytes[0]=0x4d;bytes[1]=0x5a;bytes[60]=64;bytes[64]=0x50;bytes[65]=0x45;
        bytes[68]=0x64;bytes[69]=0x86;bytes[87]=0x20;File.WriteAllBytes(file,bytes);
    }
    Write(steam);
    Write(Path.Combine(Path.GetDirectoryName(steam)!,"steamapps","libraryfolders.vdf"),
        "\"libraryfolders\" { \"1\" { \"path\" \""+lib.Replace("\\","\\\\")+"\" } }");
    Write(Path.Combine(lib,"steamapps","appmanifest_1245620.acf"),"\"installdir\" \"Elden Ring Fixture\"");
    Write(Path.Combine(steamGame,"eldenring.exe"));
    Write(Path.Combine(localCopy,"eldenring.exe"));
    Write(Path.Combine(voice,"elden-ru.me3"),"game = \"eldenring\"\n[[packages]]\npath = \"mod\"\n");
    Write(Path.Combine(voice,"mod","sd","enus","vcmain.bnk"));
    Write(Path.Combine(unrelated,"sd","some.bnk"));
    Write(Path.Combine(err,"mod","regulation.bin"));
    PeFixture(Path.Combine(err,"internals","modengine","dll","reforged.dll"));
    PeFixture(Path.Combine(coop,"ersc.dll"));
    Write(Path.Combine(coop,"ersc_settings.ini"));
    Write(Path.Combine(coop,"locale","english.json"),"{}");
    PeFixture(quest);
    Directory.CreateDirectory(empty);
    var scope=new[]{empty,volume};
    object Scan(object c,bool all,TimeSpan? budget=null,CancellationToken ct=default)=>
        Call("ModScanner","Scan",c,ct,scope,all,budget)!;
    bool Has(object report,string component,string path){
        var found=(IDictionary)Get(report,"Found")!;
        var key=Enum.Parse(Find("Component"),component);
        return ((IEnumerable<string>)found[key]!).Contains(path,StringComparer.OrdinalIgnoreCase);
    }
    var start=Config(("Steam",steam),("Root",empty));
    Check((bool)Call("ModRecovery","StartupScanNeeded",start)!,"new configuration triggers first-run discovery");
    var scoped=Scan(start,false);
    Check(!Has(scoped,"Quest",quest),"selected-folder scan does not search outside the selection");
    var report=Scan(start,true,TimeSpan.FromSeconds(15));
    Check(Has(report,"Game",steamGame)&&Has(report,"Game",localCopy),"Steam VDF/ACF plus another local volume found");
    Check(Has(report,"Reforged",err)&&Has(report,"Coop",coop)&&Has(report,"Quest",quest),"ERR, complete Co-op, and Quest Log recognized by signatures");
    Check(Has(report,"Voice",voice)&&!Has(report,"Voice",unrelated),"global voice discovery distinguishes SHIMON from generic audio banks");
    var recovered=Call("ModRecovery","Recover",start,report,CancellationToken.None)!;
    Check(Equals(Get(recovered,"Game"),steamGame),"one unambiguous Steam install beats loose game copies");
    Check(Equals(Get(recovered,"Voice"),voice)&&Equals(Get(recovered,"Reforged"),err)&&Equals(Get(recovered,"Coop"),coop)&&Equals(Get(recovered,"Quest"),quest),"component paths recovered");
    var saved=Config(("Game",localCopy),("Quest",quest),("Coop",coop),("CoopManual",true));
    var unchanged=Call("ModRecovery","Recover",saved,report,CancellationToken.None)!;
    Check(Equals(Get(unchanged,"Game"),localCopy)&&Equals(Get(unchanged,"Quest"),quest)&&Equals(Get(unchanged,"Coop"),coop)&&Equals(Get(unchanged,"CoopManual"),true),"existing valid manually selected paths take precedence");
    var freshGameOnly=Config(("Game",steamGame),("SignatureScanCompleted",true));
    Check(!(bool)Call("ModRecovery","StartupScanNeeded",freshGameOnly)!,"configured solo install does not rescan all disks on every launch");
    var limited=Scan(start,true,TimeSpan.Zero);
    Check(Equals(Get(limited,"Limited"),true)&&Equals(Get(limited,"Visited"),0),"time budget reports partial enumeration without losing Steam results");
    using var cancel = new CancellationTokenSource();
    cancel.Cancel();
    try {Scan(start,true,ct:cancel.Token);throw new InvalidOperationException("Canceled scan ran");}
    catch(TargetInvocationException ex) when(ex.InnerException is OperationCanceledException) {Check(true,"cancellation enforced at scanner entry");}
    var differentQuest=Path.Combine(volume,"second quest","QuestPath.dll");
    PeFixture(differentQuest);
    var ambiguous=Scan(start,true);
    var unresolved=Call("ModRecovery","Recover",start,ambiguous,CancellationToken.None)!;
    Check(Has(ambiguous,"Quest",quest)&&Has(ambiguous,"Quest",differentQuest)&&Get(unresolved,"Quest")==null,"two Quest Log candidates are never silently selected");
} finally{Directory.Delete(sandbox,recursive:true);}
Console.WriteLine($"Passed {checks} discovery checks against the compiled launcher.");
