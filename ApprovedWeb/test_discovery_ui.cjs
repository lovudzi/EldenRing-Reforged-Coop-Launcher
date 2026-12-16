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
  await page.evaluate(()=>window.host({theme:'day',themeState:'day',running:false,busy:false,discovering:false}));
  await page.getByRole('link',{name:'Настройки',exact:true}).click();
  const scan=()=>page.getByRole('button',{name:'Найти игру и моды на ПК автоматически',exact:true});
  const sent=()=>page.evaluate(()=>window.posts.filter(x=>/^scan-/.test(x.action)));
  await scan().click();
  assert.deepEqual(await sent(),[{action:'scan-mods'}]);
  await page.evaluate(()=>window.host({busy:true,discovering:true,status:'Ищу Elden Ring и моды на ПК…'}));
  await page.getByRole('button',{name:'Ищу игру и моды…',exact:true}).waitFor();
  assert.equal(await page.getByRole('button',{name:'Ищу игру и моды…',exact:true}).isDisabled(),true);
  await page.getByRole('button',{name:'Отменить поиск',exact:true}).click();
  assert.deepEqual(await sent(),[{action:'scan-mods'},{action:'scan-cancel'}]);
  await page.evaluate(()=>window.host({busy:false,discovering:false,discoverySummary:'Поиск отменён. Пути не изменены.'}));
  await page.getByRole('status').filter({hasText:'Поиск отменён. Пути не изменены.'}).waitFor();
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth===document.documentElement.clientWidth),true);
  await page.getByRole('button',{name:'Параметры',exact:true}).click();
  assert.equal(await page.getByRole('dialog',{name:'Параметры'}).getByRole('button',{name:'Найти игру и моды на ПК автоматически',exact:true}).isEnabled(),true);
  await page.close();
  console.log('PASS discovery settings + path modal + busy cancel + response, viewport',width+'×'+height);
 }
 }finally{await browser.close();}
})().catch(err=>{console.error(err);process.exit(1)});
