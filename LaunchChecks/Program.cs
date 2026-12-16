using EldenRingLauncher;
static void Check(bool condition,string label) {if(!condition)throw new Exception(label);}
var coop=new LaunchSteps(true);
Check(!coop.Advance(4)&&!coop.Advance(3)&&!coop.CanConfirm,"transport cannot imply game or player");
Check(coop.Advance(1)&&!coop.Advance(1)&&coop.Advance(2)&&!coop.Advance(4),"preflight stages are ordered");
Check(coop.Advance(3)&&coop.CanConfirm&&coop.Read()[3].State=="Не подтверждено","process does not imply co-op");
Check(coop.Advance(4)&&!coop.CanConfirm&&coop.Read()[3].State=="Подтверждено игроком","manual proof is explicit once");
coop.End();
Check(!coop.Advance(4)&&coop.Read()[3].State=="Подтверждено игроком","status survives session");
var solo=new LaunchSteps(false);
Check(solo.Advance(1)&&solo.Advance(2)&&solo.Advance(3)&&!solo.Advance(4)&&solo.Read()[3].State=="Не требуется в соло","solo never confirms co-op");
var ended=new LaunchSteps(true);
Check(ended.Advance(1)&&ended.Advance(2)&&ended.Advance(3),"second game starts");ended.End();
Check(!ended.CanConfirm&&!ended.Advance(4)&&ended.Read()[3].State=="Не подтверждено","no stale confirmation after exit");
Console.WriteLine("PASS 8 ordered, truthful launch status cases");
