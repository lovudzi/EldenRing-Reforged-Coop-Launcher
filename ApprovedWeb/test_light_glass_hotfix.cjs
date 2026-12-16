const assert=require('node:assert/strict');
const {join}=require('node:path');
const {pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.R268_CHROMIUM,args:['--no-sandbox','--allow-file-access-from-files']});
 try{
 for(const [width,height,dpr] of [[990,540,1.5],[370,480,1],[1440,810,1.25]]){
  const page=await browser.newPage({viewport:{width,height},deviceScaleFactor:dpr});
  await page.addInitScript(()=>{window.sent=[];window.chrome||={};window.chrome.webview={
   addEventListener(_,cb){window.host=state=>cb({data:{type:'state',state}})},postMessage(msg){window.sent.push(msg)}
  };});
  await page.goto(pathToFileURL(join(__dirname,'index.html')).href);
  await page.evaluate(()=>window.host({revision:271,buildVersion:'271.0.1',theme:'day',themeState:'day',startupAnimation:false,mods:{err:true,coop:true,voice:true},panelOpacity:64,wallpaperOpacity:83}));
  assert.equal(await page.locator('#build-indicator').innerText(),'R271.0.1');
  const computed=()=>{
    const s=q=>getComputedStyle(document.querySelector(q));
    return {
     glass:s('.panel').backgroundImage,blur:s('.panel').backdropFilter,whole:s('.panel').opacity,wall:s('.world-backdrop').opacity,
     bodyScroll:document.scrollingElement.scrollTop, outerHeight:document.scrollingElement.scrollHeight, viewportHeight:document.documentElement.clientHeight,
     rows:[...document.querySelectorAll('.fact,.fact-list')].map(e=>getComputedStyle(e).backgroundColor)
    };
  };
  const initial=await page.evaluate(computed);
  assert(initial.rows.length>=4);
  assert(initial.rows.every(x=>x==='rgba(0, 0, 0, 0)'));
  assert.match(initial.blur,/blur/);
  assert.equal(initial.whole,'1');assert.equal(initial.wall,'0.83');
  assert.equal(initial.bodyScroll,0);assert(initial.outerHeight<=initial.viewportHeight+1);
  await page.getByRole('link',{name:'Настройки',exact:true}).click();
  const wall=page.locator('[data-input="wallpaper-opacity"]'),glass=page.locator('[data-input="panel-opacity"]');
  const wallOriginalGlass=await page.evaluate(computed);
  await wall.focus();await page.keyboard.press('Home');
  await page.waitForFunction(()=>window.sent.some(m=>m.action==='wallpaper-opacity'&&m.value===0));
  const wallpaperOff=await page.evaluate(computed);
  assert.equal(wallpaperOff.wall,'0');assert.equal(wallpaperOff.glass,wallOriginalGlass.glass);
  await page.evaluate(()=>window.host({wallpaperOpacity:0}));
  await glass.focus();await page.keyboard.press('End');
  await page.waitForFunction(()=>window.sent.some(m=>m.action==='panel-opacity'&&m.value===100));
  const glassOpaque=await page.evaluate(computed);
  assert.equal(glassOpaque.wall,'0');assert.notEqual(glassOpaque.glass,wallpaperOff.glass);
  await page.evaluate(()=>window.host({panelOpacity:100}));
  await wall.scrollIntoViewIfNeeded();
  const rect=await wall.boundingBox(), y=rect.y+rect.height/2;
  await wall.evaluate(e=>{e.testToken=123;});
  await page.mouse.move(rect.x+rect.width*.12,y);
  await page.mouse.down();
  await page.evaluate(()=>window.host({status:'Статус изменился во время перетаскивания'}));
  assert.equal(await wall.evaluate(e=>e.testToken),123);
  await page.mouse.move(rect.x+rect.width*.62,y);
  await page.mouse.up();
  await page.waitForFunction(()=>window.sent.some(m=>m.action==='wallpaper-opacity'&&m.value>=50&&m.value<=75));
  assert.equal(await page.locator('#footer-status').innerText().then(s=>s.trim().replace(/^\s+/u,'')),'Статус изменился во время перетаскивания');
  await page.getByRole('switch',{name:'Уменьшить эффекты'}).click();
  assert.equal((await page.evaluate(computed)).blur,'none');
  await page.evaluate(()=>window.host({running:true}));
  assert.equal(await wall.isDisabled(),true);
  assert.equal(await page.locator('#world-backdrop').isVisible(),false);
  console.log('PASS light glass',width+'×'+height,'DPR '+dpr,'rows, current version, independent sliders, drag survives host refresh, quiet and game pause.');
  await page.close();
 }
 }finally{await browser.close();}
})().catch(err=>{console.error(err);process.exit(1)});
