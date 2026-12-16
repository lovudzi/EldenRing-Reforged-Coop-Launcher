const assert=require('node:assert/strict');
const {join}=require('node:path');
const {pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
const img=process.env.R268_CAPTURE_DIR;
const chrome=process.env.R268_CHROMIUM;
const hero={name:'Стас — Предводитель Потускневших',index:1,slot:'co2',level:39,className:'Мерзавец',time:'29 ч 01 мин',mainHero:true,originLabel:'Подтверждён: обычный Seamless'};
const qs={slot:'co2',index:1,quests:[{title:'Квест Юры, охотника на Окровавленных Пальцев',stages:[{title:'Кровавые пальцы',state:'confirmed'}]}]};
async function assertFrame(p,comment){
  const r=await p.evaluate(()=>{
    const rect=s=>document.querySelector(s).getBoundingClientRect();
    const app=rect('.app'), c=rect('#window-close'), header=rect('.topbar');
    return {over:[...document.querySelectorAll('body *')].filter(e=>e.getBoundingClientRect().right>document.documentElement.clientWidth+1).slice(0,20).map(e=>[e.tagName,e.className,e.getBoundingClientRect().right]),viewport:document.documentElement.clientWidth,scrollWidth:document.documentElement.scrollWidth,
      app:[app.left,app.right],close:[c.left,c.right,c.top,c.bottom],header:[header.left,header.right,header.top,header.bottom],
      outerScroll:document.scrollingElement.scrollTop,bodyScroll:document.scrollingElement.scrollHeight,viewportHeight:document.documentElement.clientHeight,hit:document.elementFromPoint(c.left+c.width/2,c.top+c.height/2)?.closest('#window-close')!=null};
  });
  assert(r.outerScroll===0&&r.bodyScroll<=r.viewportHeight+1,comment+' outer scrollbar '+JSON.stringify(r));
  assert(r.scrollWidth<=r.viewport+1,comment+' horizontal overflow '+JSON.stringify(r));
  assert(Math.abs(r.app[0])<2&&Math.abs(r.app[1]-r.viewport)<2,comment+' inset app '+JSON.stringify(r));
  assert(Math.abs(r.close[1]-r.header[1])<2&&r.close[1]<=r.viewport+1&&r.hit,comment+' close '+JSON.stringify(r));
}
(async()=>{
 const browser=await chromium.launch({executablePath:chrome,args:['--no-sandbox','--allow-file-access-from-files']});
 try{
 for(const [w,h,dpr] of [[1707,1067,1.5],[1242,1487,1],[828,990,1.5],[690,500,1],[370,480,1],[310,500,1]]){
  const page=await browser.newPage({viewport:{width:w,height:h},deviceScaleFactor:dpr});
  await page.addInitScript(()=>{window.chrome||={};window.chrome.webview={addEventListener(_,cb){window.host=(type,state)=>cb({data:{type,state}})},postMessage(){}};});
  await page.goto(pathToFileURL(join(__dirname,'index.html')).href);
  for(const compact of [false,true]){
   await page.evaluate(({compact,hero,qs})=>{
     window.host('state',{revision:268,compact,theme:'day',themeState:'day',startupAnimation:false,mods:{err:true,coop:true,voice:true},voiceEdition:'dub',hero,activeCharacterSlot:'co2',saveSync:true,mainHeroStatus:'ГГ: Стас · автоперенос между .co2 и .voice',questProgressEnabled:true,characterSlots:[{name:'Обычный Seamless (.co2)',slot:'co2',heroes:[hero]}]});
     window.host('quest-progress',qs);
   },{compact,hero,qs});
   for(const route of ['home','mods','character','network','screen','settings']){
    await page.evaluate(route=>{location.hash=route;document.querySelector('main').scrollTop=0},route);
    await page.waitForFunction(([want])=>S.page===want,[route]);
    await assertFrame(page,[w,h,compact,route].join('x'));
    await page.evaluate(()=>document.querySelector('main').scrollTop=document.querySelector('main').scrollHeight);
    await assertFrame(page,[w,h,compact,route,'scroll'].join('x'));
   }
   await page.evaluate(()=>{location.hash='home';document.querySelector('main').scrollTop=0});
   await page.waitForFunction(()=>S.page==='home');
   const home=await page.evaluate(()=>{
     const hero=document.querySelector('.hero-card'), info=hero.querySelector('.fill'), act=hero.querySelector('.button');
     return {card:hero.clientWidth,info:info.clientWidth,ix:info.getBoundingClientRect().right,ax:act.getBoundingClientRect().left,
       scene:document.querySelector('.scene h1').clientWidth,sceneScroll:document.querySelector('.scene h1').scrollWidth,cols:getComputedStyle(document.querySelector('.hero-layout')).gridTemplateColumns.split(' ').length};
   });
   assert(home.info>=Math.min(home.card*.65,230),'hero compressed at '+w+': '+JSON.stringify(home));
   assert(home.sceneScroll<=home.scene+1,'clipped scene heading at '+w+': '+JSON.stringify(home));
   assert.equal(home.cols,w>740?2:1,'wrong home columns at '+w+', compact='+compact);
   if(img&&(w===828||w===1707))await page.screenshot({path:join(img,'r268-'+w+'-'+(compact?'compact':'full')+'.png')});
  }
  console.log('PASS',w+'×'+h,'DPR '+dpr,'wide/compact all six routes; full-width shell, Close hit test after scrolling, hero and two-column reflow');
  await page.close();
 }
 }finally{await browser.close()}
})().catch(err=>{console.error(err);process.exit(1)});
