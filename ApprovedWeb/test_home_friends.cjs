const assert=require('node:assert/strict');
const {join}=require('node:path');
const {pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
(async()=>{
 const b=await chromium.launch({executablePath:process.env.R268_CHROMIUM,args:['--no-sandbox','--allow-file-access-from-files']});
 try{
 for(const [width,height,phase,dpr] of [[370,480,'day',1.5],[940,720,'night',1.25]]){
  const p=await b.newPage({viewport:{width,height},deviceScaleFactor:dpr});
  await p.addInitScript(()=>{window.sent=[];window.chrome||={};window.chrome.webview={
    addEventListener(_,cb){window.host=state=>cb({data:{type:'state',state}})},postMessage(msg){window.sent.push(msg);}
  };});
  await p.goto(pathToFileURL(join(__dirname,'index.html')).href);
  await p.evaluate(phase=>window.host({theme:'windows',themeState:phase,transport:'tier',mods:{coop:true},
    networkFriends:[{id:'one',nick:'Напарник <a>',present:false,canAct:true}],networkPlayers:[{id:'two',nick:'Гость',present:true,canAct:true}]}),phase);
  const control=p.getByRole('button',{name:'Друзья',exact:true});
  assert.equal(await control.evaluate(el=>getComputedStyle(el).borderRadius),'50%');
  await control.click();
  const dialog=p.getByRole('dialog',{name:'Друзья',exact:true});
  assert.match(await dialog.innerText(),/Напарник <a>/);
  assert.match(await dialog.innerText(),/Гость/);
  const rect=await dialog.boundingBox();
  assert(rect&&rect.x>=-1&&rect.x+rect.width<=width+1&&rect.y>=-1&&rect.y+rect.height<=height+1);
  await dialog.getByRole('button',{name:'Подключиться',exact:true}).click();
  assert((await p.evaluate(()=>window.sent)).some(x=>x.action==='friend-join'&&x.arg==='one'));
  await p.evaluate(()=>window.host({running:true}));
  assert(await dialog.getByRole('button',{name:'Подключиться',exact:true}).isDisabled());
  await p.keyboard.press('Escape');
  assert.equal(await dialog.isVisible(),false);
  await p.waitForFunction(()=>document.activeElement?.dataset?.action==='open-friends',{},{timeout:2000});
  await p.close();
 }
 console.log('PASS home Friends dialog, two palettes, high DPI, game lock, focus return');
 }finally{await b.close();}
})().catch(err=>{console.error(err);process.exit(1);});
