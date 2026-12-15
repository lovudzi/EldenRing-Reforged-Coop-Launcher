const {chromium}=require('playwright');
const {pathToFileURL}=require('node:url');
const {join}=require('node:path');
const assert=require('node:assert/strict');
(async()=>{
 const browser=await chromium.launch({executablePath:process.env.R266_CHROMIUM || undefined,args:['--no-sandbox','--allow-file-access-from-files']});
 try{
 const p=await browser.newPage({viewport:{width:1100,height:850}});p.on('pageerror',console.error);p.on('console',m=>console.log(m.text()));
 await p.addInitScript(()=>{
   window.webPosts=[];
   window.chrome ||= {};window.chrome.webview={addEventListener(_,cb){window.host=(type,state)=>cb({data:{type,state}})},postMessage(msg){window.webPosts.push(msg)}};
 });
 await p.goto(pathToFileURL(join(__dirname,'index.html')).href);
 const h={index:1,name:'Леона <img>',level:33,className:'Рыцарь',seconds:25,originLabel:'Подтверждён: Steam',historyLabels:['Steam','Co-op']};
 const guest={index:2,name:'Бернард',className:'Герой',level:27};
 await p.evaluate(({h,guest})=>window.host('state',{hero:h,activeCharacterSlot:'sl2',questProgressEnabled:true,characterSlots:[
 {slot:'sl2',name:'Steam .sl2',changed:'10:00',heroes:[h],transferTargets:['co2']},
 {slot:'co2',name:'Кооператив',changed:'10:00',heroes:[guest]},
 {slot:'err',name:'Одиночный ERR',heroes:[]}]}),{h,guest});
 await p.evaluate(()=>window.host('quest-progress',{slot:'sl2',index:1,quests:[{title:'Письмо',stages:[{title:'Найдено',state:'confirmed'},{title:'Не показывать',state:'unknown'}]}]}));
 assert.match(await p.locator('.ch-home-quest').innerText(),/Подтверждённые этапы: 1 из 1 проверяемых · Письмо — Найдено/);
 await p.locator('a[href="#character"]').click();
 const hero=p.getByRole('button',{name:/Леона/});
 await hero.hover();
 const tip=p.getByRole('tooltip');
 assert.match(await tip.innerText(),/Происхождение: Подтверждён: Steam/);
 const rr=await tip.boundingBox();
 assert(rr.x>=0&&rr.y>=0&&rr.x+rr.width<=1100);
 await hero.click();
 await p.getByRole('button',{name:'Перенести в другой режим'}).click();
 const compare=p.locator('.ch-transfer-layout');
 assert.match(await compare.innerText(),/Леона <img>/);
 await p.locator('#transfer-target').selectOption('co2');
 assert.match(await compare.innerText(),/Бернард/);
 assert.equal(await p.locator('#transfer-target option[value="sl2"]').count(),0);
 await p.getByRole('button',{name:'Перенести в выбранный режим'}).click();
 assert.deepEqual(await p.evaluate(()=>window.webPosts.at(-1)),{action:'hero.transfer',source:'sl2',target:'co2',index:1});
 assert.equal(await compare.evaluate(el=>getComputedStyle(el).gridTemplateColumns.split(' ').length),3);
 await p.setViewportSize({width:580,height:860});
 assert.equal(await compare.evaluate(el=>getComputedStyle(el).gridTemplateColumns.split(' ').length),1);
 await p.setViewportSize({width:370,height:480});
 assert(await p.locator('#dialog').evaluate(el=>el.scrollWidth<=el.clientWidth+1&&el.getBoundingClientRect().right<=innerWidth));
 const tm=await p.locator('.ch-transfer-arrow').boundingBox();
 assert(tm.x>=0&&tm.x+tm.width<=370);
 await p.setViewportSize({width:580,height:860});
 await p.locator('#transfer-target').selectOption('err');
 assert.equal(await p.getByRole('button',{name:'Перенести в выбранный режим'}).isDisabled(),true);
 await p.getByRole('button',{name:'Закрыть, Q'}).click();
 await p.getByRole('button',{name:'Квесты',exact:true}).click();
 await p.evaluate(()=>window.host('quest-progress',{slot:'sl2',index:1,quests:[{title:'Письмо',stages:[{title:'Найдено',state:'confirmed'},{title:'Не показывать',state:'unknown'}]}]}));
 assert.match(await p.locator('.ch-quest-list').innerText(),/Письмо/);
 assert.doesNotMatch(await p.locator('.ch-quest-list').innerText(),/Не показывать/);
 await p.getByRole('button',{name:'Характеристики 1 к 1',exact:true}).click();
 await p.evaluate(()=>window.host('character-stats',{slot:'sl2',index:1,name:'Леона',level:33,values:[12,12,12,12,12,12,12,12],minimum:null,writable:false}));
 assert.match(await p.locator('#content').innerText(),/Steam .sl2 доступен только для чтения/);
 assert.equal(await p.getByRole('button',{name:/сохранить статы/}).count(),0);
 console.log('PASS Chromium: real clicks, tooltip on screen/plausible escaped name, save comparison and narrow stacking, Steam guard, exact transfer command, unconfirmed quest suppression, stat write absent');
 }finally{await browser.close();}
})().catch(err=>{console.error(err);process.exit(1);});
