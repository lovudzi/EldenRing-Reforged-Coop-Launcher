const assert=require('node:assert/strict');
const {join}=require('node:path');
const {pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
(async()=>{
 const b=await chromium.launch({executablePath:process.env.R268_CHROMIUM,args:['--no-sandbox','--allow-file-access-from-files']});
 try{
  const p=await b.newPage({viewport:{width:370,height:480},deviceScaleFactor:1.5});
  await p.addInitScript(()=>{window.sent=[];window.chrome||={};window.chrome.webview={
   addEventListener(_,cb){window.host=state=>cb({data:{type:'state',state}})},postMessage(msg){window.sent.push(msg);}
  };});
  await p.goto(pathToFileURL(join(__dirname,'index.html')).href);
  await p.evaluate(()=>window.host({theme:'day',themeState:'day',mods:{coop:true},transport:'lan',network:'ready',peerCount:1}));
  assert.equal(await p.locator('.launch-checklist').count(),0);
  assert.match(await p.locator('.assembly').innerText(),/LAN:/);
  const base=[
   {label:'Файлы найдены',state:'Да'},{label:'Профиль проверен',state:'Да'},
   {label:'Игра запущена',state:'Да'},{label:'Кооп в мире подтверждён',state:'Не подтверждено'}];
  await p.evaluate(launchSteps=>window.host({launchSteps,running:true,busy:true,canConfirmCoopWorld:true}),base);
  assert.equal(await p.locator('.launch-checklist li').count(),4);
  assert.match(await p.locator('.launch-checklist li').last().innerText(),/Не подтверждено/);
  await p.getByRole('button',{name:'Подтвердить: друг в мире'}).click();
  assert.ok(JSON.stringify(await p.evaluate(()=>window.sent)).includes('confirm-coop-world'));
  base[3].state='Подтверждено игроком';
  await p.evaluate(launchSteps=>window.host({launchSteps,canConfirmCoopWorld:false}),base);
  assert.equal(await p.getByRole('button',{name:'Подтвердить: друг в мире'}).count(),0);
  assert.match(await p.locator('.launch-checklist li').last().innerText(),/Подтверждено игроком/);
  console.log('PASS connection status independent of launch status; manual proof works during game, at narrow DPI');
 }finally{await b.close();}
})().catch(err=>{console.error(err);process.exit(1);});
