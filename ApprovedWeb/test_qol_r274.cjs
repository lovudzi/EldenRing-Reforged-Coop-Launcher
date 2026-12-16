const assert=require('node:assert/strict');
const {join}=require('node:path');
const {pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
(async()=>{
 const b=await chromium.launch({executablePath:process.env.R268_CHROMIUM,args:['--no-sandbox','--allow-file-access-from-files']});
 try{
  for(const [width,height,deviceScaleFactor,phase] of [[370,480,1.5,'day'],[1050,680,1.25,'night']]){
    const p=await b.newPage({viewport:{width,height},deviceScaleFactor});
    await p.addInitScript(()=>{window.sent=[];window.chrome||={};window.chrome.webview={
     addEventListener(_,cb){window.host=state=>cb({data:{type:'state',state}})},postMessage(msg){window.sent.push(msg);}
    };});
    await p.goto(pathToFileURL(join(__dirname,'index.html')).href);
    await p.evaluate(phase=>window.host({theme:'windows',themeState:phase,skipIntroLogos:true,backgroundEconomy:false,activeCharacterSlot:'sl2',
     mods:{err:false,coop:false,voice:false},
     playStats:{totalSeconds:1200,legacySeconds:300,sevenDaySeconds:900,
      days:Array.from({length:7},(_,i)=>({day:'2026-12-'+(10+i),seconds:i*60})),modes:[{id:'vanilla',seconds:900}]},
     bossStats:{slot:'sl2',defeated:2,checkedCount:15}}),phase);
    const card=p.locator('.play-stats');
    assert.match(await card.innerText(),/Повержено боссов: 2 · проверено 15 флагов/);
    assert.equal(await card.locator('.play-days li').count(),7);
    assert.equal(await p.evaluate(()=>document.scrollingElement.scrollWidth),width);
    await p.evaluate(()=>window.host({bossStats:{slot:'sl2',defeated:null,checkedCount:15,reason:'Активный герой не подтверждён.'}}));
    assert.match(await card.innerText(),/Активный герой не подтверждён/);
    assert.doesNotMatch(await card.innerText(),/боссов: 0/);
    await p.getByRole('link',{name:'Экран и оверлей'}).click();
    await p.getByLabel('Когда игра не в фокусе').selectOption('eco');
    let messages=await p.evaluate(()=>window.sent); assert(messages.some(x=>x.action==='background-economy'&&x.value===true));
    await p.getByRole('switch',{name:'Пропуск стартовых логотипов при запуске'}).click();
    messages=await p.evaluate(()=>window.sent); assert(messages.some(x=>x.action==='skip-intro-logos'&&x.value===false));
    await p.evaluate(()=>window.host({running:true}));
    assert(await p.getByLabel('Когда игра не в фокусе').isDisabled());
    await p.close();
  }
  console.log('PASS R274 play stats, unknown boss count, one-click preferences, light/dark responsive controls and game lock');
 }finally{await b.close();}
})().catch(err=>{console.error(err);process.exit(1);});
