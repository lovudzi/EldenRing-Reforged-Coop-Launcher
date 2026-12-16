const {readFile}=require('node:fs/promises');
const {join,extname}=require('node:path');
const assert=require('node:assert/strict');
const {chromium}=require('playwright');
const origin='https://launcher.invalid';
const mime={'.html':'text/html','.js':'application/javascript','.css':'text/css','.webp':'image/webp','.svg':'image/svg+xml','.png':'image/png'};
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.R267_CHROMIUM||undefined,args:['--no-sandbox']});
 try{
  const open=async reducedMotion=>{
   const p=await browser.newPage({reducedMotion,viewport:{width:1100,height:840}});
   await p.route(origin+'/**',async route=>{
     const url=new URL(route.request().url()),ext=extname(url.pathname);
     const file=url.pathname==='/custom-theme.png'?'landslide.webp':url.pathname.slice(1);
     try{await route.fulfill({contentType:file==='landslide.webp'?mime['.webp']:mime[ext],body:await readFile(join(__dirname,file))});}
     catch{await route.fulfill({status:404});}
   });
   await p.addInitScript(()=>{
     window.posts=[]; window.chrome ||= {};
     window.chrome.webview={addEventListener(_,cb){window.host=state=>cb({data:{type:'state',state}})},postMessage(msg){window.posts.push(msg)}};
   });
   await p.goto(origin+'/index.html'); return p;
  };
  const page=await open('no-preference');
  const latest=()=>page.evaluate(()=>window.posts.at(-1));
  assert.equal(await page.locator('#startup-intro').isVisible(),false);
  await page.evaluate(()=>window.host({theme:'clock',themeState:'morning',startupAnimation:true}));
  assert.equal(await page.locator('#startup-intro').isVisible(),true);
  assert.equal(await page.locator('body').getAttribute('data-scene'),'morning');
  await page.locator('#startup-intro').waitFor({state:'hidden',timeout:1500});
  const backdrop=page.locator('#world-backdrop');
  assert.match(await backdrop.getAttribute('src'),/^w271-light-(0[1-9]|1\d|20)\.webp$/);
  await page.waitForFunction(()=>{const bg=document.getElementById('world-backdrop');return bg.complete&&bg.naturalWidth>0;});
  await page.evaluate(()=>window.WallpaperGallery.select('morning','original')&&updateFrame());
  assert.equal(await backdrop.getAttribute('src'),'morning.webp');
  await page.evaluate(()=>window.WallpaperGallery.select('morning','random')&&updateFrame());
  assert.match(await backdrop.getAttribute('src'),/^w271-light-(0[1-9]|1\d|20)\.webp$/);
  const assertStatusGlass=async()=>{
   const list=page.locator('.fact-list'),rows=page.locator('.fact-list>.fact');
   assert.equal(await rows.count(),3);
   for(const node of [list,...await rows.all()]){
    assert.deepEqual(await node.evaluate(el=>{const c=getComputedStyle(el);return [c.backgroundColor,c.borderRadius,c.backdropFilter]}),['rgba(0, 0, 0, 0)','0px','none']);
   }
   assert.equal(await rows.first().evaluate(el=>getComputedStyle(el).borderBottomWidth),'1px');
   assert.equal(await rows.last().evaluate(el=>getComputedStyle(el).borderBottomWidth),'0px');
  };
  await assertStatusGlass();
  const header=page.locator('#window-topbar'), rect=await header.boundingBox();
  const x=rect.x+rect.width/2,y=rect.y+rect.height/2;
  await page.mouse.dblclick(x,y);
  assert.deepEqual(await latest(),{action:'maximize'});
  await page.mouse.move(x,y);await page.mouse.down();await page.mouse.move(x+18,y+3);await page.mouse.up();
  assert.deepEqual(await latest(),{action:'window-drag'});
  await page.locator('#window-min').click();assert.deepEqual(await latest(),{action:'minimize'});
  await page.evaluate(()=>window.host({maximized:true}));
  assert.equal(await page.locator('#window-max').getAttribute('aria-label'),'Восстановить окно');
  await page.locator('#window-close').click();assert.deepEqual(await latest(),{action:'close'});
  await page.getByRole('link',{name:'Настройки',exact:true}).click();
  await page.getByLabel('Тема лаунчера').selectOption('windows');
  assert.deepEqual(await latest(),{action:'theme',arg:'windows',value:'windows'});
  await page.getByRole('button',{name:'На рабочий стол',exact:true}).click();assert.deepEqual(await latest(),{action:'desktop-shortcut'});
  await page.getByRole('button',{name:'В меню «Пуск»',exact:true}).click();assert.deepEqual(await latest(),{action:'start-shortcut'});
  await page.getByRole('button',{name:'Закрепить на панели задач',exact:true}).click();assert.deepEqual(await latest(),{action:'taskbar-pin'});
  await page.getByRole('button',{name:'Выбрать фото…',exact:true}).click();assert.deepEqual(await latest(),{action:'theme-photo'});
  await page.evaluate(()=>window.host({theme:'windows',themeState:'evening',themePhotoUri:'https://launcher.invalid/custom-theme.png?v=1111111111111111111111111111111111111111111111111111111111111111'}));
  assert.equal(await page.locator('.theme-photo-preview').count(),1);
  assert.match(await page.locator('#world-backdrop').getAttribute('src'),/custom-theme\.png/);
  await page.getByRole('button',{name:'Стандартный фон',exact:true}).click();assert.deepEqual(await latest(),{action:'theme-photo-clear'});
  await page.evaluate(()=>window.host({running:true}));
  assert.equal(await page.locator('#world-backdrop').isVisible(),false);
  assert.equal(await page.locator('#world-backdrop').getAttribute('src'),null);
  assert.equal(await page.locator('.theme-photo-preview').count(),0);
  await page.setViewportSize({width:360,height:480});
  assert.equal(await page.locator('#window-close').isVisible(),true);
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth),true);
  await page.locator('#tip-button').click();
  assert.equal(await page.getByRole('heading',{name:'Горячие клавиши'}).isVisible(),true);
  await page.getByRole('button',{name:'Закрыть, Q'}).click();
  await page.evaluate(()=>window.host({running:false,theme:'day',themeState:'day',themePhotoUri:'',uiSounds:true,uiSoundVolume:22}));
  assert.match(await page.locator('#theme-caption').innerText(),/День/);
  const day=await header.evaluate(el=>getComputedStyle(el).backgroundImage);
  const count=()=>page.evaluate(()=>window.posts.filter(x=>x.action==='ui-tap'||x.action==='ui-tab').length);
  let taps=await count();
  await page.getByRole('link',{name:'Главная',exact:true}).click();
  assert.equal(await count(),++taps);
  await page.locator('#window-max').click();
  assert.equal(await count(),taps);
  await page.evaluate(()=>window.host({theme:'night',themeState:'night'}));
  assert.match(await backdrop.getAttribute('src'),/^w271-night-(0[1-9]|1\d|20)\.webp$/);
  await assertStatusGlass();
  assert.notEqual(await header.evaluate(el=>getComputedStyle(el).backgroundImage),day);
  await page.getByRole('link',{name:'Настройки',exact:true}).click();
  assert.equal(await count(),++taps);
  assert.match(await page.locator('#theme-caption').innerText(),/Ночь/);
  const audio=page.getByRole('switch',{name:'Звуковые эффекты панели',exact:true});
  await audio.focus();await page.keyboard.press('Space');
  assert.equal(await count(),taps);
  assert.deepEqual(await latest(),{action:'ui-pref',arg:'sounds',value:false});
  const volume=page.locator('input[data-input="ui-volume"]');
  await volume.focus();await page.keyboard.press('ArrowDown');
  assert.deepEqual(await latest(),{action:'ui-volume',value:21});
  assert.equal(await count(),taps);
  const startup=page.getByRole('switch',{name:'Анимация при запуске',exact:true});
  await startup.focus();await page.keyboard.press('Space');
  assert.equal(await count(),++taps);
  await page.evaluate(()=>window.host({running:true}));
  await page.getByRole('link',{name:'Главная',exact:true}).click();
  assert.equal(await count(),taps);
  await page.evaluate(()=>window.host({running:false,uiSoundVolume:0}));
  await page.getByRole('link',{name:'Настройки',exact:true}).click();
  assert.equal(await count(),taps);
  const clock=await page.evaluate(()=>{
    S.theme='clock';S.themeState=null;
    return [5,6,11,12,17,18,22,23].map(h=>currentPhase(h));
  });
  assert.deepEqual(clock,['night','morning','morning','day','day','evening','evening','night']);
  const reduced=await open('reduce');
  await reduced.evaluate(()=>window.host({startupAnimation:true}));
  assert.equal(await reduced.locator('#startup-intro').isVisible(),false);
  console.log('PASS Chromium R267: drag only from titlebar, double-click, frame buttons/restore, responsive 370x480, confirmed time boundaries, Settings and safe photo, game visual pause, splash/reduced motion, quiet UI audio guards.');
 }finally{await browser.close();}
})().catch(err=>{console.error(err);process.exit(1)});
