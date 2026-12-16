const assert=require('node:assert/strict');
const {join}=require('node:path');
const {pathToFileURL}=require('node:url');
const {chromium}=require('playwright');
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.R269_CHROMIUM,args:['--no-sandbox','--allow-file-access-from-files']});
 try{
 for(const [width,height] of [[1242,920],[370,480]]){
  const page=await browser.newPage({viewport:{width,height}});
  await page.addInitScript(()=>{window.posts=[]; window.chrome||={};window.chrome.webview={
   addEventListener(_,f){window.host=state=>f({data:{type:'state',state}})}, postMessage(msg){window.posts.push(msg)}};
  });
  await page.goto(pathToFileURL(join(__dirname,'index.html')).href);
  const dependency=page.locator('.component-offer');
  const install=()=>page.getByRole('button',{name:/^(Подготовить онлайн-сеть|Установить недостающие компоненты)$/});
  const sent=()=>page.evaluate(()=>window.posts.filter(x=>/^components-/.test(x.action)));
  await page.evaluate(()=>window.host({theme:'day',themeState:'day',components:{phase:'checking',offer:false,
    items:[{id:'npcap',name:'Npcap',status:'checking'}]}}));
  assert.equal(await dependency.isVisible(),false);
  assert.equal((await sent()).length,0);
  await page.evaluate(()=>window.host({components:{phase:'missing',offer:true,items:[{id:'npcap',name:'Npcap',status:'missing'}]}}));
  assert.equal(await dependency.isVisible(),true);
  assert.equal(await page.getByRole('button',{name:'Играть'}).isEnabled(),true);
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth===document.documentElement.clientWidth),true);
  await install().click();
  assert.deepEqual(await sent(),[{action:'components-install',arg:'core'}]);
  assert.equal(await page.getByRole('button',{name:'Подготовка…',exact:true}).isDisabled(),true);
  await page.evaluate(()=>window.host({components:{phase:'consent',offer:true,message:'Ожидается подтверждение в Windows',items:[{id:'npcap',name:'Npcap',status:'consent'}]}}));
  assert.equal(await dependency.getByRole('status').innerText(),'Ожидается подтверждение в Windows');
  await dependency.getByRole('button',{name:'Подробнее'}).click();
  await page.getByRole('heading',{name:'Компоненты лаунчера'}).waitFor({state:'visible'});
  assert.equal(await page.getByRole('heading',{name:'Компоненты лаунчера'}).isVisible(),true);
  assert.equal(await page.getByRole('button',{name:'Подготовка…',exact:true}).isDisabled(),true);
  assert.match(await page.locator('.component-settings').innerText(),/официальный установщик.*Windows/);
  await page.evaluate(()=>window.host({components:{phase:'error',offer:true,message:'Ошибка загрузки',items:[{id:'npcap',name:'Npcap',status:'error'}]}}));
  assert.match(await page.locator('.component-settings').getByRole('status').innerText(),/Ошибка загрузки/);
  await install().click();
  assert.deepEqual(await sent(),[{action:'components-install',arg:'core'},{action:'components-install',arg:'core'}]);
  await page.evaluate(()=>window.host({components:{phase:'ready',offer:false,items:[{id:'npcap',name:'Npcap',status:'installed'}]}}));
  assert.match(await page.locator('.component-settings').innerText(),/Установлен/);
  await page.getByRole('link',{name:'Главная',exact:true}).click();
  assert.equal(await dependency.isVisible(),false);
  await page.close();
  console.log('PASS R271 Chromium',width+'×'+height, 'optional setup, explicit consent action, pending/error/retry/verified states, no width overflow');
 }
 }finally{await browser.close();}
})().catch(err=>{console.error(err);process.exit(1)});
