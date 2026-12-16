using System.Collections;
using System.Reflection;

var assembly=Assembly.LoadFrom(Path.GetFullPath(args.Single()));
var api=assembly.GetType("EldenRingLauncher.OverlayQuestSampling")!;
var entry=assembly.GetType("EldenRingLauncher.CharacterSaveFormat+Entry")!;
const BindingFlags Static=BindingFlags.NonPublic|BindingFlags.Static;
int checks=0;
void Check(bool ok,string label) {
    if(!ok)throw new InvalidOperationException(label);
    checks++;Console.WriteLine("PASS "+label);
}
Array Fixture(string first,uint fs,string second,uint ss) {
    Array result=Array.CreateInstance(entry,10);
    for(int slot=1;slot<=10;slot++)
        result.SetValue(Activator.CreateInstance(entry,[slot,slot==1?first:slot==2?second:"",30u,slot==1?fs:slot==2?ss:0u]),slot-1);
    return result;
}
int? Select(Array now,Array? previous=null,int? chosen=null)=>
    (int?)api.GetMethod("SelectIndex",Static)!.Invoke(null,[now,previous,chosen]);

var pair=Fixture("A",10,"B",20);
Check(Select(Fixture("A",10,"",0))==1,"one occupied slot is unambiguous");
Check(Select(pair)==null,"no guess between two heroes");
Check(Select(Fixture("A",10,"B",25),pair)==2,"one playtime delta identifies last saved hero");
Check(Select(Fixture("A",13,"B",25),pair)==null,"two changed heroes remain ambiguous");
Check(Select(Fixture("A",10,"B",20),pair,2)==2,"unchanged same hero retains verified selection");
Check(Select(Fixture("A",10,"C",20),pair,2)==null,"a replaced hero cannot inherit selection");
Check(Select(Fixture("A",10,"B",11),pair,2)==null,"a reset save cannot inherit selection");
var catalog=assembly.GetType("EldenRingLauncher.QuestLogReference")!;
var quests=((IEnumerable)catalog.GetMethod("Read",Static)!.Invoke(null,null)!).Cast<object>().ToArray();
object Get(object obj,string field)=>obj.GetType().GetProperty(field)!.GetValue(obj)!;
int[] ids=quests.SelectMany(q=>((IEnumerable)Get(q,"Stages")).Cast<object>().Select(s=>(int)Get(s,"Id"))).Take(4).ToArray();
Array Map(params int[] wire)=>(Array)api.GetMethod("FromIds",Static)!.Invoke(null,[wire])!;
Check(Map(-1,int.MaxValue,0).Length==0,"unknown remote stage IDs never render");
var output=Map(-1,ids[0],ids[0],ids[1],ids[2],ids[3]);
Check(output.Length==2&&output.Cast<object>().Select(q=>(int)Get(q,"Id")).SequenceEqual(ids.Take(2)),"known IDs de-duplicate and are bounded in UI");
Console.WriteLine(checks+" overlay checks.");
