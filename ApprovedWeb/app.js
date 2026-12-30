/* Approved layout; runtime state and commands belong to the desktop host. */
const P={
  mark:'<ellipse cx="12" cy="10" rx="5" ry="7"/><path d="M12 2v20M3 9c5 7 13 7 18 0M5 17c5-3 9-3 14 0M8 3c1 2 3 3 4 3s3-1 4-3"/>',
  home:'<path d="M3 11 12 4l9 7M5 10v10h14V10M10 20v-6h4v6"/>',
  mods:'<path d="m12 3 9 5-9 5-9-5 9-5Zm-9 9 9 5 9-5M3 16l9 5 9-5"/>',
  hero:'<circle cx="12" cy="7" r="3.3"/><path d="M5 20v-2a7 7 0 0 1 14 0v2M3 20h18"/>',
  friends:'<circle cx="9" cy="7" r="3"/><path d="M3 19v-2a6 6 0 0 1 12 0v2m1-15a3 3 0 0 1 0 6m5 9v-2a6 6 0 0 0-4-5"/>',
  network:'<circle cx="12" cy="5" r="2"/><circle cx="5" cy="18" r="2"/><circle cx="19" cy="18" r="2"/><path d="m11 7-5 9m7-9 5 9M7 18h10"/>',
  screen:'<rect x="3" y="4" width="18" height="13" rx="2"/><path d="M8 21h8m-4-4v4"/>',
  settings:'<path d="M5 7h14M5 17h14"/><circle cx="9" cy="7" r="2.1" fill="currentColor"/><circle cx="15" cy="17" r="2.1" fill="currentColor"/>',
  sword:'<path d="m7 17 10-10 3-4-4 3L6 16m-2-2 6 6m-2-2-4 4"/>',
  coop:'<path d="m4 5 4 1 10 10m2-11-4 1L6 16M14 18l4-4m-12 0 4 4m-4 0-3 3m15-3 3 3"/>',
  voice:'<path d="M3 10v4h4l5 4V6l-5 4H3m12-1c2 2 2 4 0 6m3-8c3 3 3 7 0 10"/>',
  quest:'<path d="M6 4h11a2 2 0 0 1 2 2v14H7a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2m2 5h6m-6 4h6"/>',
  fps:'<path d="M4 17a8 8 0 1 1 16 0M12 15l4-5M5 20h14"/><circle cx="12" cy="16" r="1"/>',
  shield:'<path d="m12 3 7 3v5c0 5-3 8-7 10-4-2-7-5-7-10V6l7-3Z"/><path d="m9 12 2 2 4-4"/>',
  play:'<path d="M8 5v14l11-7L8 5Z" fill="currentColor" stroke="none"/>',
  stop:'<rect x="7" y="7" width="10" height="10" rx="1" fill="currentColor" stroke="none"/>',
  arrow:'<path d="M4 12h15m-6-6 6 6-6 6"/>',
  wifi:'<path d="M3 9c5-5 13-5 18 0M6 12c3-3 9-3 12 0m-9 3c2-2 4-2 6 0"/><circle cx="12" cy="19" r="1" fill="currentColor"/>',
  lock:'<rect x="5" y="10" width="14" height="10" rx="2"/><path d="M8 10V7a4 4 0 0 1 8 0v3m-4 4v2"/>',
  info:'<circle cx="12" cy="12" r="9"/><path d="M12 11v5m0-8h.01"/>',
  eye:'<path d="M2 12s4-6 10-6 10 6 10 6-4 6-10 6-10-6-10-6Z"/><circle cx="12" cy="12" r="2.5"/>',
  copy:'<rect x="8" y="8" width="11" height="12" rx="1"/><path d="M15 8V4H4v12h4"/>',
  star:'<path d="M12 2v20M2 12h20m-17-7 14 14m0-14L5 19"/>',
  cache:'<path d="M6 7h12l-1 13H7L6 7ZM4 7h16M9 7V4h6v3m-5 4v5m4-5v5"/>',
  plus:'<path d="M12 5v14M5 12h14"/>',
  minimize:'<path d="M5 15h14"/>',
  maximize:'<rect x="5" y="5" width="14" height="14" rx="1"/>',
  restore:'<path d="M9 5h10v10M5 9h10v10H5z"/>',
  close:'<path d="m6 6 12 12M18 6 6 18"/>'
};
function icon(name,size=18){return '<svg aria-hidden="true" focusable="false" width="'+size+'" height="'+size+'" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.55" stroke-linecap="round" stroke-linejoin="round">'+(P[name]||'')+'</svg>'}
window.icon=icon;
const e=x=>String(x??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
window.escapeHTML=e;
const nav=[
 ['home','Главная','Главная','home'],['mods','Моды и сборка','Моды','mods'],['character','Персонаж','Персонаж','hero'],
 ['network','Сеть и кооп','Сеть','network'],['screen','Экран и оверлей','Экран','screen'],['settings','Настройки','Настройки','settings']
];
const mods={
 err:{name:'Elden Ring Reforged',description:'Правила и баланс мира',icon:'sword',hot:1},
 coop:{name:'Seamless Co-op',description:'Совместное прохождение',icon:'coop',hot:2},
 voice:{name:'Русская озвучка SHIMON',description:'Дубляж и русский текст',icon:'voice',hot:3},
 quest:{name:'Журнал квестов',description:'Отслеживание этапов NPC',icon:'quest',hot:4},
 fps:{name:'UnlockTheFps',description:'Лимит FPS вне Reforged',icon:'fps',hot:5}
};
const bridge=window.chrome?.webview;
const S={
 page:'home',mods:{err:false,coop:false,voice:false,quest:false,fps:false},build:'original',source:'auto',
 running:false,busy:false,connected:false,transport:'tier',network:'idle',peerCount:0,ip:'',autoScan:false,role:'host',
 overlay:false,corner:'right',opacity:82,key:'Shift + F2',shown:false,compact:false,moon:false,hints:true,maximized:false,theme:'clock',themeState:null,windowsDark:null,startupAnimation:null,panelOpacity:78,wallpaperOpacity:83,themePhotoUri:'',uiSounds:false,uiSoundVolume:15,uiSoundPack:'relic',
 hero:null,characters:null,status:'',netStatus:'',roomLink:'',assetCapability:{},paths:{},charView:0,quests:null,stats:null,statDraft:null,questProgress:null,homeQuestProgress:null
};
const main=document.getElementById('content'),toastEl=document.getElementById('toast'),dialog=document.getElementById('dialog'),picker=document.getElementById('path-picker');
const $=(id)=>document.getElementById(id);
function readGlassPref(key){try{return window.localStorage.getItem('erd-glass:'+key)==='1';}catch{return false;}}
const glassPrefs={chronicle:readGlassPref('chronicle'),quiet:readGlassPref('quiet')};
function toggleGlassPref(key,value){
 glassPrefs[key]=typeof value==='boolean'?value:!glassPrefs[key];
 try{window.localStorage.setItem('erd-glass:'+key,glassPrefs[key]?'1':'0');}catch{}
 render();
}
let glassFrame=0;
main.addEventListener?.('pointermove',ev=>{
 if(S.running||glassPrefs.quiet||ev.pointerType!=='mouse'||glassFrame||window.matchMedia?.('(prefers-reduced-motion: reduce)').matches||!window.requestAnimationFrame)return;
 const rect=main.getBoundingClientRect();if(!rect.width||!rect.height)return;
 const x=Math.max(0,Math.min(100,Math.round((ev.clientX-rect.left)*100/rect.width/4)*4));
 const y=Math.max(0,Math.min(100,Math.round((ev.clientY-rect.top)*100/rect.height/4)*4));
 glassFrame=window.requestAnimationFrame(()=>{
  glassFrame=0;if(S.running||glassPrefs.quiet)return;
  document.body.style.setProperty('--gloss-x',x+'%');document.body.style.setProperty('--gloss-y',y+'%');
 });
},{passive:true});
let scrollGlassFrame=0;
main.addEventListener?.('scroll',()=>{
 if(S.running||glassPrefs.quiet||scrollGlassFrame||window.matchMedia?.('(prefers-reduced-motion: reduce)').matches||!window.requestAnimationFrame)return;
 scrollGlassFrame=window.requestAnimationFrame(()=>{
  scrollGlassFrame=0;if(S.running||glassPrefs.quiet)return;
  document.body.style.setProperty('--gloss-scroll',Math.max(0,Math.min(16,Math.floor(main.scrollTop/45)))+'%');
 });
},{passive:true});
let toastTimer, toastText='', pathDialog='', pickerKey='', pickerRequest=0;
let transferTarget='', homeQuestRequest='';
let pickerState=null, panel='', activeConfirm=false, transferDraft=null, backupEntries=[];
const soundPackNames={relic:'Реликвия · мягкое золото',parchment:'Пергамент · приглушённый щелчок'};
const themeNames={day:'Светлая тема',night:'Тёмная тема',windows:'Синхронизация с Windows',clock:'По времени суток'};
const sceneNames={morning:'Утро',day:'День',evening:'Вечер',night:'Ночь'};
const systemDark=window.matchMedia?.('(prefers-color-scheme: dark)');
function currentPhase(hour=new Date().getHours()){
 if(Object.hasOwn(sceneNames,S.themeState))return S.themeState;
 if(S.theme==='day')return 'day';
 if(S.theme==='night')return 'night';
 if(S.theme==='windows')return (S.windowsDark??systemDark?.matches??true)?'night':'day';
 return hour>=6&&hour<12?'morning':hour>=12&&hour<18?'day':hour>=18&&hour<23?'evening':'night';
}
function customThemePhoto(){
 const raw=S.themePhotoUri;
 if(typeof raw!=='string'||!raw)return '';
 try{
   const resolved=new URL(raw,'https://launcher.invalid/');
   return resolved.origin==='https://launcher.invalid'&&!resolved.username&&!resolved.password&&!resolved.hash&&
     /^\/custom-theme\.png$/.test(resolved.pathname)&&/^\?v=[a-f0-9]{64}$/.test(resolved.search)?resolved.href:'';
 }catch{return '';}
}
let themePreviewKey='';
const validPanelOpacity=v=>Number.isInteger(v)&&v>=45&&v<=100;
const validWallpaperOpacity=v=>Number.isInteger(v)&&v>=0&&v<=100;
const appearanceSliders={
 'panel-opacity':{key:'panelOpacity',label:'Непрозрачность стекла',valid:validPanelOpacity},
 'wallpaper-opacity':{key:'wallpaperOpacity',label:'Видимость фоновых обоев',valid:validWallpaperOpacity}
};
let appearanceDrag=null;
const pendingAppearance={};
function previewAppearance(input,v){
 const spec=appearanceSliders[input];if(!spec?.valid(v))return;
 document.body.style?.setProperty('--'+input,v+'%');
 const label=$(input+'-label');if(label) label.textContent=spec.label+' · '+v+'%';
}
function applyAppearanceValue(input,v){
 const spec=appearanceSliders[input];
 if(!spec?.valid(v))return;
 const pending=pendingAppearance[input];
 if(pending&&v!==pending.value&&Date.now()<pending.until)return;
 delete pendingAppearance[input];
 S[spec.key]=v;
}
function commitAppearance(input,v){
 const spec=appearanceSliders[input];
 if(locked()||!spec?.valid(v)||S[spec.key]===v)return;
 S[spec.key]=v;pendingAppearance[input]={value:v,until:Date.now()+2500};
 previewAppearance(input,v);send(input,undefined,v);
}
function endAppearanceDrag(commit){
 const drag=appearanceDrag;if(!drag)return;
 appearanceDrag=null;
 if(commit&&!drag.el.disabled)commitAppearance(drag.input,Number(drag.el.value));
 if(drag.redraw)render();
}
function updateFrame(){
 const phase=currentPhase(), photo=customThemePhoto(), backdrop=$('world-backdrop'), root=document.body;
 const scene=!photo&&!S.running&&S.connected?window.WallpaperGallery?.pick(phase):null;
 const max=$('window-max');
 max.innerHTML=icon(S.maximized?'restore':'maximize',15);
 max.title=S.maximized?'Восстановить окно':'Развернуть';
 max.setAttribute('aria-label',max.title);
 if(!S.connected)return;
 previewAppearance('panel-opacity',S.panelOpacity);previewAppearance('wallpaper-opacity',S.wallpaperOpacity);
 if(root.dataset)root.dataset.scene=phase;
 root.classList.toggle('game-visuals-paused',S.running===true);
 root.classList.toggle('theme-custom',!!photo);
 if(S.running){
   backdrop.hidden=true;
   backdrop.removeAttribute?.('src');
 }else{
   const next=photo||scene?.file||phase+'.webp';
   if(backdrop.getAttribute?.('src')!==next){
     backdrop.onerror=()=>{if(backdrop.getAttribute?.('src')!==next)return;
       if(photo||scene){backdrop.onerror=null;backdrop.setAttribute('src',phase+'.webp');}
       else backdrop.hidden=true;
     };
     backdrop.hidden=false;
     backdrop.setAttribute('src',next);
   }
 }
 root.classList.toggle('window-maximized',S.maximized===true);
 themePreviewKey=phase+'|'+photo;
 const caption=$('theme-caption');
 if(caption)caption.textContent=photo?'Фон: ваша фотография':'Фон: '+sceneNames[phase]+(scene?' · '+scene.label:'');
 const mode=$('wallpaper-collection'), label=$('wallpaper-collection-label');
 if(mode&&label&&window.WallpaperGallery){
   mode.value=window.WallpaperGallery.value(phase);
   label.textContent='Коллекция · '+(window.WallpaperGallery.family(phase)==='night'?'тёмная тема':'светлая тема');
 }
}
let lastHoveredSoundKey=null,lastHoverSoundAt=-Infinity;
const modalUiActions=new Set(['show-paths','shortcuts','open-panel','prepare-transfer','prepare-restore','pick-path','update-local','transfer-hero']);
function canPlayUi(){return S.uiSounds===true&&S.uiSoundVolume>0&&!S.running&&S.connected;}
function modalSound(){
 if(canPlayUi())send('ui-modal');
}
let introShown=false;
function maybeShowIntro(){
 if(introShown||!S.connected||S.startupAnimation===null)return;
 introShown=true;
 if(S.startupAnimation!==true||window.matchMedia?.('(prefers-reduced-motion: reduce)').matches||S.running)return;
 const intro=$('startup-intro');
 intro.addEventListener('animationend',event=>{
  if(event.target===intro)intro.hidden=true;
 });
 intro.hidden=false;
 if(S.uiSounds&&S.uiSoundVolume>0)send('ui-startup');
 // Fallback when animations are canceled by a system setting or a stalled renderer.
 window.setTimeout(()=>{intro.hidden=true;},820);
}
function gallerySettings(photo){
 const library=window.WallpaperGallery, phase=currentPhase();
 if(!library)return '';
 const mode=library.value(phase), group=library.family(phase);
 const options=[['random','Случайный при открытии'],['original','Исходный фон текущей темы'],
  ...library.names.map((name,i)=>[String(i+1).padStart(2,'0'),name])];
 return '<label class="field modal-scan"><span id="wallpaper-collection-label" class="field-label">Коллекция · '+(group==='night'?'тёмная тема':'светлая тема')+'</span>'+
  '<select id="wallpaper-collection" data-input="wallpaper-collection"'+(photo||locked()?' disabled':'')+'>'+
  options.map(([key,label])=>'<option value="'+key+'"'+(key===mode?' selected':'')+'>'+e(label)+'</option>').join('')+
  '</select></label><div class="row modal-scan">'+button('Следующий фон','wallpaper-next',{glyph:'arrow',disabled:!!photo||locked()})+
  '</div>'+(photo?'<p class="muted small">Сейчас выбран личный фон. Чтобы листать коллекцию, сначала нажмите «Стандартный фон».</p>':'');
}
function themeSettings(){
 const photo=customThemePhoto();
 return '<label class="field"><span class="field-label">Тема лаунчера</span><select data-input="theme"'+(locked()?' disabled':'')+'>'+
 Object.entries(themeNames).map(([v,label])=>'<option value="'+v+'"'+(S.theme===v?' selected':'')+'>'+label+'</option>').join('')+'</select></label>'+
 gallerySettings(photo)+
 settingRow('Анимация при запуске','Короткое появление эмблемы при запуске',toggle('Анимация при запуске',S.startupAnimation===true,'startup-animation','','При запуске лаунчера',locked()))+
 '<label class="field modal-scan"><span id="panel-opacity-label" class="field-label">Непрозрачность стекла · '+S.panelOpacity+'%</span>'+
 '<input data-input="panel-opacity" type="range" min="45" max="100" step="1" value="'+S.panelOpacity+'"'+(locked()?' disabled':'')+'></label>'+
 '<label class="field modal-scan"><span id="wallpaper-opacity-label" class="field-label">Видимость фоновых обоев · '+S.wallpaperOpacity+'%</span>'+
 '<input data-input="wallpaper-opacity" type="range" min="0" max="100" step="1" value="'+S.wallpaperOpacity+'"'+(locked()?' disabled':'')+'></label>'+
 '<p class="muted small appearance-note">Эти настройки не делают текст или окно Windows прозрачными. При выключенных эффектах стекло становится матовым, а видимость обоев всё равно регулируется.</p>'+

 '<div class="row modal-scan"><span id="theme-caption" class="muted small">'+e(photo?'Фон: ваша фотография':'Фон: '+sceneNames[currentPhase()])+'</span></div>'+
 (photo&&!S.running?'<img class="theme-photo-preview" src="'+e(photo)+'" alt="Ваша фотография для фона" loading="lazy">':'')+
 '<div class="row modal-scan">'+button('Выбрать фото…','theme-photo',{glyph:'eye',disabled:locked()})+
 (photo?button('Стандартный фон','theme-photo-clear',{cls:'ghost',disabled:locked()}):'')+'</div>';
}
const componentLabels={
 checking:['Проверка…','gold'],installed:['Установлен','ok'],ready:['Готов','ok'],missing:['Не установлен',''],
 needsInstall:['Требуется установка','gold'],pending:['Ожидание…','gold'],downloading:['Загрузка…','gold'],
 verifying:['Проверка файла…','gold'],installing:['Установка…','gold'],consent:['Ожидает подтверждения Windows','gold'],
 restart:['Требуется перезапуск','gold'],cancelled:['Установка отменена',''],error:['Ошибка','danger'],unknown:['Не проверен','']
};
let componentInstallSent=false,hideComponentOffer=false;
function componentInfo(){
 const data=S.components;
 return data&&typeof data==='object'&&!Array.isArray(data)?data:null;
}
function componentPhase(data){
 const raw=data?.phase||'unknown';
 return Object.hasOwn(componentLabels,raw)?raw:'unknown';
}
function componentBadge(phase){const [label,kind]=componentLabels[phase]||componentLabels.unknown;return badge(label,kind);}
function componentWorking(data){
 return componentInstallSent||data?.busy===true||['pending','checking','downloading','verifying','installing','consent'].includes(componentPhase(data));
}
function componentCanInstall(data){
 if(locked()||componentWorking(data))return false;
 return data?.canInstall===true||(data?.canInstall!==false&&['missing','needsInstall','error','cancelled'].includes(componentPhase(data)));
}
function componentOffer(){
 const data=componentInfo();
 if(!data||S.running||hideComponentOffer||data.offer!==true||['ready','installed','unknown'].includes(componentPhase(data)))return '';
 const running=componentWorking(data);
 return '<aside class="panel component-offer modal-scan" aria-label="Подготовка сети"><div class="component-offer-copy"><h2>Подготовка сети</h2>'+
 '<p class="muted small">Проверить компоненты для игры через интернет. Офлайн-LAN устанавливается отдельно в настройках.</p>'+
 (data.message?'<p class="muted small" role="status">'+e(data.message)+'</p>':'')+'</div><div class="row">'+
 button(running?'Подготовка…':'Подготовить онлайн-сеть','components-install',{arg:'core',cls:'primary',glyph:'shield',disabled:!componentCanInstall(data)})+
 button('Подробнее','go',{arg:'settings',cls:'ghost'})+button('Не сейчас','components-dismiss',{cls:'ghost',disabled:running})+'</div></aside>';
}
function componentSettings(){
 const data=componentInfo();
 const rows=(Array.isArray(data?.items)?data.items:[]).slice(0,12).filter(x=>x&&typeof x.name==='string').map(x=>{
   const phase=Object.hasOwn(componentLabels,x.status)?x.status:'unknown';
   return '<div class="component-row"><div><h3>'+e(x.name)+'</h3>'+
   (x.detail?'<p class="muted small">'+e(x.detail)+'</p>':'')+'</div>'+componentBadge(phase)+'</div>';
 }).join('');
 const phase=componentPhase(data),work=componentWorking(data);
 return '<section class="panel component-settings"><div class="panel-head"><div><h2>Компоненты лаунчера</h2>'+
 '<p class="muted small">WebView2, сетевые компоненты и необязательный UnlockTheFps.</p></div>'+mini('network')+'</div>'+
 '<div class="component-list">'+(rows||notice('Сведения о компонентах ещё не получены.'))+'</div>'+
 '<div class="row modal-scan" role="status" aria-live="polite">'+componentBadge(work&&!['checking','downloading','verifying','installing','consent'].includes(phase)?'pending':phase)+
 (data?.message?'<p class="muted small component-message">'+e(data.message)+'</p>':'')+'</div>'+
 '<p class="muted small modal-scan">Если нужен Npcap, откроется его официальный установщик. Windows может запросить ваше подтверждение.</p>'+
 '<div class="row modal-scan">'+button(work?'Подготовка…':'Установить недостающие компоненты','components-install',{arg:'core',cls:'primary',glyph:'shield',disabled:!componentCanInstall(data)})+
 (phase==='installing'?button('Остановить загрузку','components-cancel',{cls:'ghost',glyph:'arrow'}):
 [['npcap','Установить Npcap'],['gbe','Установить офлайн-LAN'],['fps','Установить UnlockTheFps']].filter(([id])=>data?.items?.some(x=>x.id===id&&x.status!=='ready')).map(([id,label])=>button(label,'components-install',{arg:id,cls:'ghost',glyph:'shield',disabled:!componentCanInstall(data)})).join(''))+
 (data?.canRefresh!==false?button('Проверить ещё раз','components-status',{cls:'ghost',glyph:'eye',disabled:locked()||work}):'')+'</div></section>';
}
const locked=()=>!S.connected||S.running||S.busy;
const supportsSaveEdit=slot=>/(^|\.)(co2|voice)$/i.test(String(slot));
const statWriteIndices=x=>x?.writable===true&&supportsSaveEdit(x.slot)&&typeof x.token==='string'&&/^[a-f0-9]{64}$/i.test(x.token)&&
 Array.isArray(x.editableIndices)&&x.editableIndices.length===5&&[3,4,5,6,7].every(i=>x.editableIndices.includes(i))?x.editableIndices:null;
function validStatWrite(x,draft){
 const indices=statWriteIndices(x);
 if(!indices||x.slot!==S.charSlot||!Number.isInteger(S.charIndex)||Number(x.index)!==indexForHost(S.charIndex)||
    !Array.isArray(draft)||draft.length!==8||x.values?.length!==8||x.minimum?.length!==8||
    !draft.every((v,i)=>Number.isInteger(v)&&(indices.includes(i)?v>=x.minimum[i]&&v<=99:v===x.values[i])))return false;
 return draft.some((v,i)=>v!==x.values[i])&&draft.reduce((a,b)=>a+b,0)===x.values.reduce((a,b)=>a+b,0);
}

const isActiveCharacter=(slot,index)=>slot?.heroes?.some(h=>Number(h.index)===index)===true;
const voiceLabel=()=>!S.mods.voice?'Оригинальная озвучка':S.voiceEdition==='voiceover'?'Закадровый перевод':S.voiceEdition==='dub'?'Русский дубляж':'Русская озвучка';
const indexForHost=index=>index+(S.characterIndexBase===0?1:0);
function setFramePref(key){
 if(S.connected&&bridge)send('ui-pref',key,S[key]!==true);
 else {S[key]=S[key]!==true;render();}
}

function send(action,arg,value){
 if(!bridge){notify('Откройте лаунчер Windows для этого действия.');return;}
 const msg={action};if(arg!==undefined)msg.arg=arg;if(value!==undefined)msg.value=value;
 bridge.postMessage(msg);
}
function drawToast(){
 const target=picker.open?picker:dialog.open?dialog:null;
 const local=target?.querySelector('.modal-toast');
 for(const box of [dialog,picker]){
   const status=box.querySelector('.modal-toast');
   if(status){status.hidden=status!==local||!toastText;if(!status.hidden)status.textContent=toastText;}
 }
 toastEl.hidden=!!local||!toastText;
 if(!toastEl.hidden)toastEl.textContent=toastText;
}
function notify(text){
 if(!text)return;
 toastText=String(text);drawToast();
 clearTimeout(toastTimer);
 toastTimer=setTimeout(()=>{toastText='';drawToast();},5000);
}
const button=(text,action,{cls='',arg='',glyph='',disabled=false,title=''}={})=>
 '<button type="button" class="button '+cls+'" data-action="'+action+'" data-arg="'+e(arg)+'"'+(disabled?' disabled':'')+(title?' title="'+e(title)+'"':'')+'>'+(glyph?icon(glyph,16):'')+e(text)+'</button>';
const badge=(text,kind='')=>'<span class="badge '+kind+'">'+e(text)+'</span>';
const mini=(name)=>'<span class="mini-icon">'+icon(name,19)+'</span>';
const notice=(text)=>'<div class="notice">'+icon('info',15)+'<span>'+e(text)+'</span></div>';
const pageHead=(k,title,summary,side='')=>'<div class="page-head"><div><div class="eyebrow">'+e(k)+'</div><h1>'+e(title)+'</h1><p class="muted small">'+e(summary)+'</p></div>'+side+'</div>';
function selectedHero(){
 const h=S.hero;
 if(typeof h==='string'&&h.trim())return {name:h};
 if(h&&typeof h==='object'&&typeof h.name==='string'&&h.name.trim())return h;
 return {name:'Герой не выбран'};
}
function mainHeroCrown(h){
 return S.saveSync===true&&h?.mainHero===true?'<span class="ch-crown" aria-label="Главный герой" title="Главный герой">♛ ГГ</span>':'';
}
function mainHeroControl(){
 const text=S.saveSync===true?(S.mainHeroStatus||'Главный герой пока не назначен.'):
   'Обычный режим сейвов · каждый режим отдельно';
 return '<div class="ch-main-control"><div><strong>Главный герой (ГГ)</strong><p class="muted small">'+e(text)+'</p></div>'+
 toggle('Главный герой (ГГ)',S.saveSync===true,'save-sync','','Автоперенос между совместимыми модовыми сохранениями',locked())+'</div>';
}
function assignMainHeroButton(hero,slot){
 if(!hero||isSteamSlot(slot?.slot)||S.saveSync===true&&hero.mainHero===true)return '';
 const b=button('Назначить Главным героем (ГГ)','main-hero',{cls:'ghost',glyph:'star',disabled:locked()||S.saveSync!==true});
 return !locked()&&S.saveSync!==true?characterTip(b,'Включите тумблер ГГ для автопереноса между режимами'):b;
}
function heroMeta(h,slot){
 const info=[];
 if(Number.isInteger(h?.level))info.push('Уровень '+h.level);
 if(h?.className)info.push(h.className);
 else if(h?.archetype)info.push(h.archetype);
 else if(h?.name)info.push('Класс не подтверждён');
 if(slot)info.push(slot.name||slot.slot);
 return info.join(' · ');
}
function heroProvenance(h,slot){
 if(!h?.name)return 'Нет данных о герое.';
 const history=Array.isArray(h.historyLabels)?h.historyLabels.filter(x=>typeof x==='string'&&x.trim()):[];
 const origin=h.originLabel||'Происхождение не подтверждено';
 const current=slot?.name||slot?.slot||h.modeLabel||'Текущий режим неизвестен';
 return [h.name+(S.saveSync===true&&h.mainHero===true?' · Главный герой':''),heroMeta(h), 'Сейчас: '+current,'Происхождение: '+origin,
   'История: '+(history.join(' → ')||'Нет подтверждённых переносов'),h.transferHint].filter(Boolean).join('\n');
}
function characterTip(content,tip){
 return '<span class="ch-tip" tabindex="0" aria-label="'+e(tip)+'">'+content+'<span class="ch-tooltip" role="tooltip">'+e(tip)+'</span></span>';
}
function activeSaveSlot(){
 const slots=Array.isArray(S.characterSlots)?S.characterSlots:[];
 return slots.find(x=>x.slot===(S.hero?.slot||S.activeCharacterSlot))||
   slots.find(x=>x.heroes?.some(h=>identity(h)===identity(S.hero)));
}
function identity(h){
 return !h?.name?'':JSON.stringify([h.index,h.name,h.level,h.seconds]);
}
function modeSaveSlot(){const slots=Array.isArray(S.characterSlots)?S.characterSlots:[];return slots.find(x=>x.slot===S.activeCharacterSlot)||slots.find(x=>x.slot===S.charSlot)||activeSaveSlot();}
function questEntries(p){
 return (Array.isArray(p?.quests)?p.quests:Array.isArray(p?.entries)?p.entries:[]).filter(q=>typeof q?.title==='string');
}
function countEvaluatedQuestStages(p){
 return questEntries(p).reduce((total,q)=>total+(Array.isArray(q.stages)?q.stages.filter(st=>st?.state==='confirmed'||st?.state==='not-confirmed').length:0),0);
}
function confirmedQuestStages(p){
 return questEntries(p).flatMap(q=>(Array.isArray(q.stages)?q.stages:[])
   .filter(st=>st?.state==='confirmed').map(st=>({title:q.title,stage:st.title})));
}
function homeQuestLine(h){
 if(!h?.name||h.name==='Герой не выбран')return '';
 const p=S.homeQuestProgress, slot=activeSaveSlot()?.slot;
 if(p?.slot===slot&&Number(p?.index)===indexForHost(Number(h.index))){
   if(typeof p.reason==='string'&&p.reason&&p.evidence!=='confirmed')
     return '<div class="muted small ch-home-quest">'+e(p.reason)+'</div>';
   const confirmed=confirmedQuestStages(p);
   if(confirmed.length){
     const latest=confirmed.at(-1);
     return '<div class="muted small ch-home-quest">'+e('Подтверждённые этапы: '+confirmed.length+' из '+countEvaluatedQuestStages(p)+' проверяемых · '+latest.title+' — '+latest.stage)+'</div>';
   }
 }
 return '<div class="muted small ch-home-quest">Прогресс квестов не подтверждён</div>';
}
function countPlayers(n){
 const abs=Math.abs(n);
 const last=abs%10, last2=abs%100;
 return n+' '+(last===1&&last2!==11?'игрок':last>=2&&last<=4&&!(last2>=12&&last2<=14)?'игрока':'игроков');
}
function networkStatus(){
 if(!S.connected)return {text:'Подключение интерфейса…',state:'amber',sub:''};
 if(!S.mods.coop)return {text:'Соло-игра',state:'',sub:'Сеть лаунчера выключена'};
 if(S.network==='idle')return {text:'Кооп: сеть не выбрана',state:'',sub:'Выберите транспорт'};
 if(S.network==='search')return {text:S.transport==='lan'?'LAN: поиск игроков…':'EasyTier: ожидание игроков',state:'amber',sub:S.netStatus};
 if(S.network==='missing')return {text:S.transport==='lan'?'LAN: игроков нет':'EasyTier: ожидание игроков',state:S.transport==='lan'?'danger':'amber',sub:S.netStatus};
 const count=Number(S.peerCount)||0;
 if(S.transport==='lan'){
   if(!count&&!S.lanHosting)return {text:'LAN: игроков нет',state:'danger',sub:S.netStatus};
   return {text:(S.lanHosting?'LAN: Хост · ':'LAN: подключено · ')+countPlayers(count),state:count?'teal':'amber',sub:S.netStatus};
 }
 if(!count)return {text:'EasyTier: ожидание игроков',state:'amber',sub:S.netStatus};
 return {text:'EasyTier: '+countPlayers(count)+(Number.isFinite(S.ping)?' · '+Math.round(S.ping)+' мс':''),state:'teal',sub:S.netStatus};
}
function fact(glyph,text,extra=''){
 return '<div class="fact">'+icon(glyph,17)+'<span>'+e(text)+'</span><span class="f-state">'+e(extra)+'</span></div>';
}
function launcherUpdateBanner(){
 if(typeof S.availableLauncherUpdate!=='string'||!S.availableLauncherUpdate)return '';
 return '<aside class="panel component-offer update-banner gold modal-scan" aria-label="Обновление лаунчера"><div class="component-offer-copy"><h2>Вышла новая версия R'+e(S.availableLauncherUpdate)+'</h2>'+
 '<p class="muted small" style="overflow-wrap:anywhere">'+e(S.autoUpdateStatus||'Нажмите для обновления. Игра и сохранения не затрагиваются.')+'</p></div><div class="row">'+
 (S.fullLauncherInstallerAvailable?button('Скачать полный установщик R'+S.availableLauncherUpdate,'update-full',{cls:'primary',glyph:'arrow',disabled:locked()}):
 button(S.updatesAvailable===false?'Подробнее':'Обновить лаунчер','update-github',{cls:'primary',glyph:'arrow',disabled:locked()}))+'</div></aside>';
}
function launchSteps(){
 const rows=S.launchSteps;
 if(!Array.isArray(rows)||rows.length!==4)return '';
 return '<section class="panel compact launch-checklist" aria-label="Этапы запуска"><h3>Этапы запуска</h3><ol>'+rows.map(r=>
  '<li><span>'+e(r.label)+'</span><strong>'+e(r.state)+'</strong></li>').join('')+'</ol>'+
  (S.canConfirmCoopWorld?'<p class="muted small">Подтвердите только после того, как увидите напарника в игровом мире.</p>'+button('Подтвердить: друг в мире','confirm-coop-world',{cls:'ghost'}):'')+
  '</section>';
}
const playModeLabels={'err-solo':'Соло Reforged','coop-friend':'Кооп с подтверждённым напарником',coop:'Кооп-режим до подтверждения','voice':'Только озвучка',vanilla:'Обычная игра',modded:'Другие моды',external:'Вне лаунчера'};
function trackedTime(value){
 const t=Number.isFinite(value)?Math.max(0,Math.floor(value)):0,h=Math.floor(t/3600),m=Math.floor(t%3600/60);
 return h?h+' ч '+String(m).padStart(2,'0')+' мин':m?m+' мин':t?'меньше минуты':'0 мин';
}
function playStatsCard(){
 const stats=S.playStats;
 if(!stats||!Array.isArray(stats.days)||!Array.isArray(stats.modes))return '';
 const modes=stats.modes.filter(x=>Object.hasOwn(playModeLabels,x?.id)&&Number.isFinite(x.seconds)&&x.seconds>0);
 const days=stats.days.slice(-7).filter(x=>typeof x?.day==='string'&&/^\d{4}-\d{2}-\d{2}$/.test(x.day)&&Number.isFinite(x.seconds));
 const max=Math.max(60,...days.map(x=>Math.max(0,x.seconds)));
 const bars=days.map(x=>{
  const label=x.day.slice(8,10)+'.'+x.day.slice(5,7);
  const height=Math.max(2,Math.min(100,Math.round(100*x.seconds/max)));
  return '<li title="'+e(label+' · '+trackedTime(x.seconds))+'" aria-label="'+e(label+' · '+trackedTime(x.seconds))+'"><span class="play-day-bar" style="--play-bar:'+height+'%" aria-hidden="true"></span><span>'+e(x.day.slice(8,10))+'</span></li>';
 }).join('');
 const boss=S.bossStats;
 const bossKnown=boss&&boss.slot===S.activeCharacterSlot&&Number.isSafeInteger(boss.defeated)&&boss.defeated>=0&&Number.isSafeInteger(boss.checkedCount)&&boss.defeated<=boss.checkedCount;
 return '<section class="panel compact play-stats" aria-label="Статистика игры"><div class="row between"><h3>Статистика игры</h3>'+badge(trackedTime(stats.totalSeconds),'gold')+'</div>'+
 '<div class="play-stats-grid"><div><h4>По режимам</h4>'+(modes.length?'<dl>'+modes.map(x=>'<div><dt>'+e(playModeLabels[x.id])+'</dt><dd>'+e(trackedTime(x.seconds))+'</dd></div>').join('')+'</dl>':'<p class="muted small">Разбивка появится после запуска игры.</p>')+
 (stats.legacySeconds>0?'<p class="muted small">Ранее учтено без разбивки: '+e(trackedTime(stats.legacySeconds))+'</p>':'')+'</div>'+
 '<div><h4>Последние 7 дней · '+e(trackedTime(stats.sevenDaySeconds))+'</h4><ol class="play-days" aria-label="Игровое время по дням">'+bars+'</ol></div></div>'+
 '<p class="muted small">'+(bossKnown?e('Повержено боссов: '+boss.defeated+' · проверено '+boss.checkedCount+' флагов'):
 e(boss&&boss.slot===S.activeCharacterSlot&&typeof boss.reason==='string'?boss.reason:'Боссы: нет подтверждённых данных об активном герое'))+'</p></section>';
}
function viewHome(){
 const h=selectedHero(),n=networkStatus(),picked=activeSaveSlot();
 return launcherUpdateBanner()+componentOffer()+'<div class="hero-layout"><section class="scene" aria-label="Баннер Междуземья"><span class="scene-index">ТВОЁ ПРИКЛЮЧЕНИЕ</span>'+
 '<div class="scene-content"><div class="eyebrow">ЛАУНЧЕР МЕЖДУЗЕМЬЯ</div><h1>Междуземье ждёт</h1><p class="lead">Твой герой. Твоя сборка. Мир готов, когда готов ты.</p>'+
 '<div class="row">'+button(S.running?'Игра запущена':S.busy?'Подготовка…':'Играть','play',{cls:'primary large',glyph:'play',disabled:locked()})+
 '<small>'+e(S.running?'Игра запущена':S.mods.coop?'Кооперативный режим':'Одиночный режим')+'</small></div></div></section>'+
 '<aside class="panel assembly"><div class="row between"><span class="eyebrow no-rule">АКТИВНАЯ СБОРКА</span>'+badge(S.build==='adapted'?'Адаптированная':'Оригинальная','gold')+'</div>'+
 '<div class="mode-banner"><img class="sigil" src="'+(S.mods.err?'hero.webp':'vanilla.webp')+'" alt=""><div><div class="mode-title">'+(S.mods.err?'Elden Ring Reforged':'Elden Ring')+'</div><div class="mode-sub">'+(S.mods.coop?'Совместное прохождение':'Одиночная игра')+'</div></div></div>'+
 '<div class="fact-list">'+fact('coop','Seamless Co-op',S.mods.coop?'Включён':'Выключен')+fact('voice',voiceLabel(),S.mods.voice?'SHIMON':'')+
 '<div class="fact">'+icon('network',17)+'<span>'+e(n.text)+'</span><span class="dot '+n.state+'"></span></div></div>'+
 button('Открыть сборку','go',{arg:'mods',cls:'ghost',glyph:'arrow'})+'</aside></div>'+
 '<div class="home-bottom"><section class="panel compact hero-card"><img class="hero-avatar" src="hero.webp" alt=""><div class="fill"><div class="eyebrow no-rule">ВЫБРАННЫЙ ГЕРОЙ</div><h3>'+characterTip(e(h.name),heroProvenance(h,picked))+mainHeroCrown(h)+'</h3><div class="muted small">'+(h.level?e([heroMeta(h,picked),h.time].filter(Boolean).join(' · ')):'Выберите персонажа')+'</div>'+homeQuestLine(h)+mainHeroControl()+'</div>'+button('К персонажу','go',{arg:'character',cls:'ghost',glyph:'arrow'})+'</section>'+
 '<section class="panel compact"><div class="row home-network-head"><span class="dot '+n.state+'"></span><h3>'+e(n.text)+'</h3>'+homeFriendsButton()+'</div><div class="statline"><span>'+e(n.sub)+'</span>'+(!S.mods.coop?'':button('Сеть','go',{arg:'network',cls:'ghost'}))+'</div></section></div>'+launchSteps()+playStatsCard();
}
function toggle(label,value,action,arg,tip,locked=false){
 return '<span class="switch-wrap"'+(S.hints&&tip?' data-tip="'+e(locked?(S.running?'Заблокировано во время игры':'Недоступно сейчас'):tip)+'"':'')+'><button type="button" class="switch" role="switch" aria-label="'+e(label)+'" aria-checked="'+value+'" data-action="'+action+'" data-arg="'+e(arg)+'"'+(locked?' disabled':'')+'></button></span>';
}
function viewMods(){
 const cards=Object.entries(mods).map(([id,m])=>'<article class="mod-row '+(S.mods[id]?'on':'')+'">'+mini(m.icon)+
 '<div><h3>'+m.name+'</h3><p>'+m.description+'</p></div>'+toggle(m.name,S.mods[id],'toggle-mod',id,'Вкл/выкл '+m.name+' (Ctrl + Shift + '+m.hot+')',locked())+
 '<div class="mod-row-bottom">'+badge(S.mods[id]?'Включён':'Выключен',S.mods[id]?'teal':'')+'<kbd>Ctrl + Shift + '+m.hot+'</kbd></div>'+
 (id==='voice'&&S.mods.voice?'<label class="field mod-detail"><span class="field-label">Режим озвучки</span><select data-input="voice-edition" '+(locked()?'disabled':'')+'>'+
 (!S.voiceEdition?'<option value="" selected disabled>Выберите режим</option>':'')+'<option value="dub"'+(S.voiceEdition==='dub'?' selected':'')+'>Русский дубляж</option><option value="voiceover"'+(S.voiceEdition==='voiceover'?' selected':'')+'>Закадровый перевод</option></select></label>':'')+'</article>').join('');
 return pageHead('ПОДГОТОВКА', 'Моды и сборка','Включайте только то, с чем хотите играть.',S.running?badge('Игра запущена','gold'):'')+
 '<div class="stack"><section class="panel gold"><div class="panel-head"><div><h2>Файлы сборки</h2><p class="muted small">Как подключать выбранные моды</p></div><kbd>Ctrl + Shift + R</kbd></div>'+
 '<div class="segmented large-segment" aria-label="Режим сборки">'+
 ['adapted','original'].map(x=>'<button type="button" aria-pressed="'+(x===S.build)+'" data-action="build" data-arg="'+x+'"'+(locked()?' disabled':'')+'>'+(x==='adapted'?'Адаптированная сборка':'Оригинальные файлы')+'</button>').join('')+'</div></section>'+
 (S.running?notice('Заблокировано во время игры. Закройте Elden Ring, чтобы изменить сборку.'):'')+
 '<div class="mod-grid">'+cards+'</div><div class="grid cols-2"><section class="panel"><div class="panel-head"><div><h2>Источник кооператива</h2><p class="muted small">Одновременно подключается только одна копия.</p></div>'+mini('coop')+'</div>'+
 '<label class="field"><span class="field-label">Активный источник</span><select data-input="source" '+(locked()||!S.mods.coop?'disabled':'')+'><option value="auto"'+(S.source==='auto'?' selected':'')+'>Автоматически</option><option value="ext"'+(S.source==='ext'?' selected':'')+'>Внешний Seamless Co-op</option><option value="err"'+(S.source==='err'?' selected':'')+'>Копия в папке Reforged</option></select></label></section>'+
 '<section class="panel"><div class="panel-head"><h2>Быстрые действия</h2></div><div class="row">'+button('Папки','show-paths',{arg:'folders',glyph:'mods'})+button('Параметры','show-paths',{arg:'parameters',glyph:'settings'})+button('Адаптировать и проверить','adapt',{glyph:'shield',disabled:locked()})+button('Горячие клавиши','shortcuts',{glyph:'info'})+button('Перейти в соло','solo',{glyph:'shield',disabled:locked()})+'</div><p class="muted small" style="margin-top:11px">Ctrl + Shift + S выключает кооп и сеть лаунчера.</p></section></div></div>';
}
function homeFriendsButton(){
 return '<button type="button" class="icon-button friends-shortcut" data-action="open-friends" aria-label="Друзья" aria-haspopup="dialog" title="Друзья EasyTier Game">'+icon('friends',19)+'</button>';
}
function friendRows(source){
 return Array.isArray(source)?source.filter(x=>x&&typeof x.id==='string'&&typeof x.nick==='string'):[];
}
function networkFriendsContent(lockedActions){
 const activeEasyTier=S.mods.coop===true&&S.transport!=='lan';
 const friends=friendRows(S.networkFriends);
 const peers=activeEasyTier?friendRows(S.networkPlayers).filter(x=>x.present===true):[];
 return '<div class="friends-rows">'+(friends.length?friends.map(f=>'<div class="row friends-row">'+mini('hero')+'<div class="fill"><strong>'+e(f.nick)+'</strong><p class="small muted">'+(activeEasyTier&&f.present===true?'В этой комнате':'Присутствие не подтверждено')+'</p></div>'+
 button('Подключиться','friend-join',{arg:f.id,glyph:'arrow',disabled:lockedActions||!activeEasyTier||f.canAct!==true})+button('Убрать','friend-remove',{arg:f.id,cls:'ghost',disabled:lockedActions||!activeEasyTier||f.canAct!==true})+'</div>').join(''):notice('Пока никого нет. Подключитесь к комнате EasyTier Game и сохраните участника.'))+'</div>'+
 (peers.length?'<div class="divider"></div><h3>Участники текущей комнаты</h3><div class="friends-rows modal-scan">'+peers.map(p=>'<div class="row friends-row"><strong class="fill">'+e(p.nick)+'</strong>'+button('Добавить в друзья','friend-save',{arg:p.id,disabled:lockedActions||p.canAct!==true})+'</div>').join('')+'</div>':'');
}
function networkFriends(lockedActions){
 return '<section class="panel"><div class="panel-head"><div><h2>Друзья</h2><p class="muted small">Список хранится только на этом ПК. Подключение откроет сохранённую комнату, если приглашение ещё действует.</p></div>'+mini('hero')+'</div>'+networkFriendsContent(lockedActions)+'</section>';
}
function friendsDialogHtml(){
 const footer='<div class="row modal-scan">'+button('Открыть сеть и кооп','friends-network',{cls:'ghost',glyph:'arrow'})+'</div>';
 if(S.transport==='lan')return notice('Здесь отображаются только друзья EasyTier Game. Для подключения выберите EasyTier Game на вкладке «Сеть и кооп».')+footer;
 return '<p class="muted small modal-scan">Друзья EasyTier Game хранятся на этом ПК. Подключение использует сохранённое приглашение.</p>'+
 (!S.mods.coop?notice('Для подключения включите Seamless Co-op.'):S.running?notice('Изменение подключения недоступно во время игры.'): '')+
 '<div class="modal-scan">'+networkFriendsContent(locked())+'</div>'+footer;
}
let friendsDialogContent='';
function showFriendsDialog(){
 panel='friends';friendsDialogContent=friendsDialogHtml();
 showDialog('Друзья','<div id="friends-dialog-content">'+friendsDialogContent+'</div>',{preservePanel:true});
 dialog.querySelector('[data-action=close-dialog]')?.focus();
}
function refreshFriendsDialog(){
 const next=friendsDialogHtml();if(next===friendsDialogContent)return;
 const container=dialog.querySelector('#friends-dialog-content');if(!container)return;
 const active=document.activeElement,focusWithin=active&&container.contains(active),arg=active?.dataset?.arg,action=active?.dataset?.action,scrollTop=dialog.scrollTop;
 container.innerHTML=next;friendsDialogContent=next;dialog.scrollTop=scrollTop;
 if(focusWithin){
   const restore=[...container.querySelectorAll('button[data-action]')].find(el=>!el.disabled&&el.dataset.action===action&&el.dataset.arg===arg);
   (restore||dialog.querySelector('[data-action=close-dialog]'))?.focus({preventScroll:true});
 }
}
function viewNetwork(){
 const n=networkStatus(),lan=S.transport==='lan',ready=S.network==='ready'&&S.mods.coop;
 const disabled=locked()||!S.mods.coop;
 const tag=badge(n.text,n.state==='teal'?'ok':n.state==='danger'?'danger':'');
 const room=S.roomLink?button('Скопировать приглашение','copy',{glyph:'copy'}):'';
 return pageHead('СВЯЗЬ','Сеть и кооп','Два транспорта. Одна панель для хоста и гостя.',tag)+
 '<div class="stack">'+(!S.mods.coop?notice('Соло-игра: фоновые службы выключены. Чтобы показать сеть, включите Seamless Co-op на вкладке «Моды и сборка».'):'')+
 '<div class="grid cols-2"><section class="panel gold"><div class="panel-head"><div><h2>Способ подключения</h2><p class="muted small">EasyTier для удалённой игры или локальный IPv4.</p></div>'+mini('network')+'</div>'+
 '<div class="segmented large-segment"><button type="button" data-action="transport" data-arg="tier" aria-pressed="'+!lan+'"'+(disabled?' disabled':'')+'>EasyTier Game</button><button type="button" data-action="transport" data-arg="lan" aria-pressed="'+lan+'"'+(disabled?' disabled':'')+'>Офлайн Wi-Fi / iPhone</button></div><div class="divider"></div>'+
 (lan?'<label class="field"><span class="field-label">Прямой IPv4 друга</span><input type="text" data-input="ip" placeholder="Например, 172.20.10.2" value="'+e(S.ip)+'" readonly></label>'+
 '<div class="row" style="margin-top:15px">'+button('Открыть настройки LAN','open-panel',{cls:'primary',glyph:'arrow',arg:'network'})+'</div>':
 '<label class="field"><span class="field-label">Код приглашения</span><input type="text" data-input="invite" placeholder="Вставьте код друга" maxlength="180" value="'+e(S.invite)+'" '+(disabled?'disabled':'')+'></label>'+
 '<div class="row" style="margin-top:15px">'+button('Создать комнату','net-create',{cls:'primary',glyph:'arrow',disabled})+button('Войти в комнату','net-join',{glyph:'arrow',disabled})+
 (S.network!=='idle'?button('Отключиться','net-leave',{cls:'ghost',disabled}):'')+'</div>')+'</section>'+
 '<section class="panel"><div class="panel-head"><div><h2>Игроки и правила</h2><p class="muted small">'+e(S.nickname||'Состояние текущего подключения')+'</p></div>'+mini(lan?'wifi':'coop')+'</div>'+
 '<div class="roster">'+(ready?'<div class="player">'+mini('hero')+'<strong>'+e(n.text)+'</strong>'+badge('В комнате','ok')+'</div>':notice('В комнате пока нет подтверждённых участников.'))+'</div>'+
 '<div class="divider"></div>'+notice(S.netDetail||S.netStatus||'Параметры сети ещё не получены.')+
 (S.mods.coop&&lan&&S.lanRulesStatus?'<p class="muted small modal-scan">'+e(S.lanRulesStatus)+'</p>':'')+
 (S.mods.coop&&!lan?'<div class="modal-scan">'+notice([S.compatibility,S.coopStatus].filter(Boolean).join(' · ')||'Перед запуском проверьте совместимость сборок вместе с напарником.')+'</div>':'')+
 '<div class="row modal-scan">'+button('Параметры подключения','open-panel',{glyph:'shield',arg:'network'})+
 (S.mods.coop&&!lan?button('Проверить и отправить код','net-check',{glyph:'shield',disabled:locked()||!ready})+button('Передать правила комнаты','sync',{glyph:'coop',disabled:locked()||!ready}):'')+room+'</div></section></div>'+(!lan&&S.mods.coop?networkFriends(disabled):'')+
 '<section class="panel compact"><div class="row"><span class="dot teal"></span><h3>VPN и Zapret не отключаются</h3></div><p class="muted small" style="margin-top:6px">Лаунчер не останавливает VPN и Zapret. Маршрут проверяйте в диагностике сети.</p></section></div>';
}
function overlayBox(){
 const items=[['FPS','—'],['Пинг','—'],['Квесты','—']];
 return '<div class="overlay-box '+S.corner+'" style="opacity:'+S.opacity/100+'">'+items.map(([a,b])=>'<div class="overlay-row"><span>'+a+'</span><b>'+b+'</b></div>').join('')+'</div>';
}
function settingRow(label,description,control){return '<div class="row between" style="padding:8px 0"><div class="fill"><h3>'+e(label)+'</h3><p class="muted small">'+e(description)+'</p></div>'+control+'</div>'}
function viewScreen(){
 const w={fps:['FPS и время кадра','Частота кадров и время между ними'],ping:['Пинг','Задержка до участника комнаты']};
 return pageHead('ОТОБРАЖЕНИЕ','Экран и оверлей','Только нужные индикаторы. Без чата и голоса.',badge('БЕЗ РАМОК'))+
 '<div class="grid cols-2"><section class="panel"><div class="panel-head"><h2>В игре</h2>'+toggle('Внутриигровой оверлей',S.overlay,'overlay-enabled','','Включить оверлей',locked())+'</div>'+
 Object.entries(w).map(([k,[label,desc]])=>settingRow(label,desc,badge(S.widgetCaps?.[k]===true?'Доступно':'Нет данных',S.widgetCaps?.[k]===true?'ok':''))).join('')+
 settingRow('Квесты в оверлее','Только подтверждённые этапы сохранения; чтение идёт при открытой панели.',
 toggle('Квесты в оверлее',S.overlayQuests!==false,'overlay-quests','','Показывать подтверждённые этапы',locked()))+
 settingRow('Делиться этапами квестов','Только ID подтверждённых этапов, один проверенный друг, только в этой игре. Оба должны включить обмен, открыть оверлей и подтвердить, что друг уже в мире.',
 toggle('Делиться этапами квестов',S.questShareConsent===true,'quest-share','','Обмен этапами на один запуск',S.questShareConsent!==true&&(!S.overlay||S.overlayQuests===false||!S.mods.coop)))+
 '<div class="divider"></div><div class="grid cols-2"><label class="field"><span class="field-label">Угол экрана</span><select data-input="corner" '+(locked()?'disabled':'')+'><option value="right"'+(S.corner==='right'?' selected':'')+'>Верхний правый</option><option value="left"'+(S.corner==='left'?' selected':'')+'>Верхний левый</option></select></label>'+
 '<label class="field"><span class="field-label">Горячая клавиша</span><select data-input="overlay-key" '+(locked()?'disabled':'')+'><option'+(S.key==='Shift + F2'?' selected':'')+'>Shift + F2</option><option'+(S.key==='Insert'?' selected':'')+'>Insert</option></select></label></div>'+
 '<label class="field" style="margin-top:13px"><span id="opacity-label" class="field-label">Непрозрачность '+S.opacity+'%</span><input type="range" min="35" max="100" step="1" value="'+S.opacity+'" data-input="opacity" '+(locked()?'disabled':'')+'></label></section>'+
 '<section class="panel"><div class="panel-head"><div><h2>Предпросмотр</h2><p class="muted small">Положение и прозрачность панели.</p></div>'+mini('eye')+'</div>'+
 '<div class="onscreen" id="onscreen">'+(S.overlay?overlayBox():'<span class="badge">Оверлей выключен</span>')+'</div><div class="row" style="margin-top:13px">'+button('Настройки экрана','open-panel',{glyph:'eye',arg:'screen'})+'<kbd>'+e(S.key)+'</kbd></div></section>'+
 '<section class="panel compact"><div class="panel-head"><h2>Запуск и производительность</h2>'+mini('eye')+'</div>'+
 settingRow('Пропуск стартовых логотипов при запуске','Только для поддерживаемого ME3. Штатный запуск Steam и загрузчики без этой опции не меняются.',
  toggle('Пропуск стартовых логотипов при запуске',S.skipIntroLogos!==false,'skip-intro-logos','','Применяется к следующему запуску',locked()))+
 '<label class="field"><span class="field-label">Когда игра не в фокусе</span><select data-input="background-economy" '+(locked()?'disabled':'')+'><option value="normal"'+(S.backgroundEconomy===true?'':' selected')+'>Обычный режим в фоне</option><option value="eco"'+(S.backgroundEconomy===true?' selected':'')+'>Экономия в фоне (только соло)</option></select></label>'+
 '<p class="muted small">'+e(S.backgroundEconomyStatus||'Понижает только приоритет подтверждённого процесса в соло. Кооп и лимит FPS не меняются.')+'</p></section>'+
 '<section class="panel compact"><div class="row between"><div class="fill"><h3>Кэш шейдеров</h3><p class="muted small">Очистка кэша драйвера в этой версии недоступна.</p></div>'+button('Открыть обслуживание','open-panel',{glyph:'cache',arg:'settings',disabled:locked()})+'</div></section></div>';
}
function scanActions(){
 const running=S.discovering===true;
 return '<div class="row modal-scan">'+button(running?'Ищу игру и моды…':'Найти игру и моды на ПК автоматически','scan-mods',{cls:'primary',glyph:'eye',disabled:locked()||running})+
 (running?button('Отменить поиск','scan-cancel',{glyph:'arrow'}):'')+'</div>'+
 (S.discoverySummary?'<p class="muted small modal-scan" role="status">'+e(S.discoverySummary)+'</p>':'');
}
function viewSettings(){
 return pageHead('ЛАУНЧЕР','Настройки','Пути, оформление и диагностика.')+
 '<div class="grid cols-2">'+componentSettings()+'<section class="panel"><div class="panel-head"><div><h2>Пути к компонентам</h2><p class="muted small">Установленные компоненты и папки игры.</p></div>'+mini('mods')+'</div>'+
 settingRow('Игра','Elden Ring',button('Папки','show-paths',{arg:'folders',glyph:'mods'}))+settingRow('Моды','Штатные каталоги сборки',button('Параметры','show-paths',{arg:'parameters',glyph:'settings'}))+scanActions()+'</section>'+
 '<section class="panel gold"><div class="panel-head"><h2>Оформление</h2>'+mini('star')+'</div>'+
 themeSettings()+
 '<div class="field modal-scan"><span class="field-label">Вид лаунчера</span><div class="segmented large-segment" role="group" aria-label="Вид лаунчера">'+
 ['classic','showcase'].map(key=>'<button type="button" aria-pressed="'+(glassPrefs.chronicle===(key==='showcase'))+'" data-action="glass-chronicle" data-arg="'+key+'">'+(key==='classic'?'Классический':'Компактный / Витринный')+'</button>').join('')+'</div></div>'+
 settingRow('Уменьшить эффекты','Убрать размытие, отражения и полупрозрачность',toggle('Уменьшить эффекты',glassPrefs.quiet,'glass-quiet','','Выключить эффекты стекла'))+
 settingRow('Холодный акцент','Переключить тёплое золото на лунный оттенок',toggle('Холодный акцент',S.moon,'moon','','Переключить палитру'))+
 settingRow('Подсказки к тумблерам','Показывать сочетание при наведении',toggle('Подсказки к тумблерам',S.hints,'hints','','Подсказки горячих клавиш'))+
 settingRow('Компактная навигация','Показывать только значки вкладок',toggle('Компактная навигация',S.compact,'compact','','Компактный вид'))+'</section>'+
 '<section class="panel"><div class="panel-head"><div><h2>Звуки интерфейса</h2><p class="muted small">Тихий отклик на кнопки лаунчера. Во время игры выключен.</p></div>'+mini('voice')+'</div>'+
 settingRow('Звуковые эффекты панели','Навигация, основные кнопки и переключатели',toggle('Звуковые эффекты панели',S.uiSounds===true,'toggle-ui-sounds','','Звуки только в лаунчере',locked()))+
 '<label class="field modal-scan"><span class="field-label">Набор звуков</span><select data-input="ui-sound-pack"'+(locked()||!S.uiSounds?' disabled':'')+'>'+
 Object.entries(soundPackNames).map(([v,label])=>'<option value="'+v+'"'+(S.uiSoundPack===v?' selected':'')+'>'+label+'</option>').join('')+'</select></label>'+
 '<label class="field modal-scan"><span id="ui-volume-label" class="field-label">Громкость звуков лаунчера · '+S.uiSoundVolume+'%</span>'+
 '<input data-input="ui-volume" type="range" min="0" max="100" step="1" value="'+S.uiSoundVolume+'"'+(locked()||!S.uiSounds?' disabled':'')+'></label>'+
 '<div class="row modal-scan">'+[['Запуск','startup'],['Клик','tap'],['Вкладка','tab'],['Окно','modal'],['Наведение','hover'],['Подтверждение','confirm']].map(([label,arg])=>
 button(label,'ui-preview',{arg,glyph:'voice',disabled:locked()||!S.uiSounds||!S.uiSoundVolume})).join('')+'</div></section>'+
 '<section class="panel"><div class="panel-head"><h2>Ярлыки Windows</h2>'+mini('screen')+'</div>'+
 '<div class="row">'+button('На рабочий стол','desktop-shortcut',{glyph:'plus',disabled:locked()})+
 button('В меню «Пуск»','start-shortcut',{glyph:'plus',disabled:locked()})+
 button('Закрепить на панели задач','taskbar-pin',{glyph:'info',disabled:locked()})+button('Открыть помощник панели','tray-start',{glyph:'screen',disabled:locked()})+'</div><p class="muted small">Помощник работает в трее. Автозапуск можно включить через его меню.</p></section>'+
 '<section class="panel"><div class="panel-head"><h2>Диагностика</h2>'+mini('info')+'</div>'+
 '<div class="row">'+button('Отчёт о сеансе','open-panel',{glyph:'quest',arg:'settings'})+'</div></section>'+
 '<section class="panel"><div class="panel-head"><div><h2>Обновление</h2><p class="muted small">' +e(S.updatesAvailable===false?'Установка требует ключа издателя.':S.availableLauncherUpdate?'Доступна версия R'+S.availableLauncherUpdate+'.':'Проверьте релизы или выберите архив обновления.')+'</p></div>'+mini('cache')+'</div>'+
 settingRow('Автообновление','Только подписанные пакеты. Перезапуск после 45 секунд без действий, если игра и окна настроек закрыты.',toggle('Автообновление',S.autoLauncherUpdates===true,'update-auto','','Устанавливать подписанные обновления в простое',locked()||S.updatesAvailable===false))+
 (S.autoUpdateStatus?'<p class="muted small" style="overflow-wrap:anywhere" role="status">'+e(S.autoUpdateStatus)+'</p>':'')+'<div class="row">'+button('Обновить из файла','update-local',{glyph:'mods',disabled:locked()})+button('Проверить на GitHub','update-github',{glyph:'arrow',disabled:locked()})+
 (S.fullLauncherInstallerAvailable?button('Скачать полный установщик R'+S.availableLauncherUpdate,'update-full',{glyph:'arrow',disabled:locked()}):'')+'</div></section></div>';
}
function viewCharacter(){
 const slots=Array.isArray(S.characterSlots)?S.characterSlots:[];
 const slot=slots.find(x=>x.slot===S.charSlot)??slots[0];
 const heroes=slot&&Array.isArray(slot.heroes)?slot.heroes:[];
 const hero=heroes.find(x=>Number(x.index)===S.charIndex);
 const indexBase=S.characterIndexBase===0||heroes.some(x=>Number(x.index)===0)?0:1;
 const slotList=slots.map((x,i)=>'<button type="button" class="button ch-slot '+(x===slot?'is-selected':'')+'" data-action="char-slot" data-arg="'+i+'"><span class="ch-ext">'+e(x.slot)+'</span><span><strong>'+e(x.name||x.slot)+'</strong><small>'+e(x.note||x.changed)+'</small></span></button>').join('');
 const gallery=slot?.changed||heroes.length?Array.from({length:10},(_,i)=>{
   const h=heroes.find(x=>Number(x.index)===i+indexBase);
   const card='<button type="button" class="button ch-hero '+(h?'has-hero ':'')+(h&&hero===h?'is-selected':'')+'" '+(h?'data-action="char-hero" data-arg="'+e(h.index)+'"':'disabled')+'><span class="ch-num">'+String(i+1).padStart(2,'0')+'</span><span class="ch-card-body"><strong>'+e(h?.name||'Свободная ячейка')+mainHeroCrown(h)+'</strong><span>'+e(heroMeta(h))+'</span></span></button>';
   if(!h)return card;
   const tip=heroProvenance(h,slot);
   return '<div class="ch-tip">'+card.replace('type="button"','type="button" aria-description="'+e(tip)+'"')+'<span class="ch-tooltip" role="tooltip">'+e(tip)+'</span></div>';
 }).join(''):'';
 const native=button('Открыть менеджер сохранений','open-panel',{arg:'character',cls:'primary',glyph:'arrow'});
 const tabs=['Герои и слоты','Квесты','Характеристики 1 к 1','Перенос и бэкапы'].map((l,i)=>button(l,'char-view',{arg:String(i),cls:i===S.charView?'is-selected':'ghost'})).join('');
 const names=['Жизненная сила','Интеллект','Стойкость','Сила','Ловкость','Мудрость','Вера','Колдовство'];
 let sub='';
 if(S.charView===1){
   const quests=Array.isArray(S.quests)?S.quests:[];
   const p=S.questProgress, matching=hero&&p?.slot===slot?.slot&&Number(p?.index)===indexForHost(Number(hero.index));
   const confirmed=matching?confirmedQuestStages(p):[];
   sub='<section class="panel ch-pad"><h2>Квесты</h2>'+(confirmed.length?
     badge('Подтверждённые этапы: '+confirmed.length+' из '+countEvaluatedQuestStages(p)+' проверяемых','ok')+
     '<div class="ch-quest-list">'+questEntries(p).map(q=>{
       const stages=(Array.isArray(q.stages)?q.stages:[]).filter(st=>st?.state==='confirmed'||st?.state==='not-confirmed');
       if(!stages.length)return '';
       const count=stages.filter(st=>st.state==='confirmed').length;
       return '<details class="ch-quest"><summary>'+e(q.title)+' · '+count+' из '+stages.length+'</summary>'+
         stages.map(st=>'<div><h3>'+e(st.title)+'</h3>'+badge(st.state==='confirmed'?'Подтверждено':'Не подтверждено',st.state==='confirmed'?'ok':'')+
           '<p class="muted small">'+e(st.details)+'</p></div>').join('')+'</details>';
     }).join('')+'</div>':
     notice(matching&&typeof p.reason==='string'&&p.reason?p.reason:'Нет подтверждённых флагов прогресса. Ниже справочник, а не прогресс героя.')+
     '<div class="ch-quest-list">'+quests.map(q=>'<details class="ch-quest"><summary>'+e(q.title)+'</summary>'+((Array.isArray(q.stages)?q.stages:[]).map(st=>'<div><h3>'+e(st.title)+'</h3><p class="muted small">'+e(st.details)+'</p></div>').join(''))+'</details>').join('')+'</div>')+'</section>';
 }
 if(S.charView===2){
   const x=S.stats, draft=S.statDraft;
   const valid=x&&Array.isArray(x.values)&&x.values.length===8;
   const editable=valid&&draft&&Array.isArray(x.minimum)&&x.minimum.length===8&&supportsSaveEdit(x.slot);
   const allowed=statWriteIndices(x);
   const pool=editable?x.values.reduce((a,b)=>a+b,0)-draft.reduce((a,b)=>a+b,0):0;
   sub='<section class="panel ch-pad"><h2>Характеристики 1 к 1</h2>'+
   (valid?'<p class="muted small">'+e(x.name)+' · '+e(x.className||x.archetype)+' · Уровень '+e(x.level)+'</p>'+
   (editable?notice(x.reason||(allowed?'Сохранение создаст резервную копию. Доступны только проверенные характеристики.':'Предпросмотр. Запись отключена: внутренние поля этого формата не подтверждены.'))+badge('Свободные очки: '+pool,'gold'):notice(isSteamSlot(x.slot)?'Steam .sl2 доступен только для чтения.':(x.reason||'Характеристики доступны только для чтения: внутренние поля этого формата не подтверждены.')))+
   '<div class="ch-stats">'+names.map((n,i)=>'<div class="ch-stat"><div><strong>'+n+'</strong><small>Минимум '+e(x.minimum?.[i]??'—')+(allowed&&!allowed.includes(i)?' · Только просмотр':'')+'</small></div><div class="ch-adjust">'+
   (editable?button('−','stat-minus',{arg:i,disabled:locked()||!!allowed&&!allowed.includes(i)||draft[i]<=x.minimum[i]}):'')+'<output>'+e((editable?draft:x.values)[i])+'</output>'+
   (editable?button('+','stat-plus',{arg:i,disabled:locked()||!!allowed&&!allowed.includes(i)||pool<1||draft[i]>=99}):'')+'</div></div>').join('')+'</div>'+
   (allowed?'<div class="ch-actions">'+button('Применить и сохранить статы','stat-apply',{cls:'primary',glyph:'shield',disabled:locked()||!validStatWrite(x,draft)})+'</div>':''):
   notice('Выберите героя на вкладке «Герои и слоты», чтобы прочитать характеристики.'))+'</section>';
 }
 if(S.charView===3)sub='<section class="panel ch-pad"><h2>Перенос и бэкапы</h2>'+notice('Импорт из Steam .sl2 возможен только в модовые сохранения. Запись обратно в Steam заблокирована.')+'<div class="ch-actions">'+native+'</div></section>';

 return pageHead('АРХИВ ПОГАСШИХ','Персонаж','Герои, квесты и сохранения в одном разделе.')+
 '<div class="ch-shell"><div class="panel ch-banner">'+mini('hero')+'<div><div class="ch-kicker">ХРАНИЛИЩЕ СОХРАНЕНИЙ</div><h2>'+e(hero?.name||selectedHero().name)+mainHeroCrown(hero||S.hero)+'</h2><p class="muted small">Оригинальный Steam .sl2 доступен только для чтения.</p></div>'+badge('STEAM ЗАЩИЩЁН','ok')+'</div>'+
 '<section class="panel ch-pad">'+mainHeroControl()+'</section>'+
 '<nav class="ch-subnav" aria-label="Подразделы персонажа">'+tabs+'</nav>'+
 (S.charView===0?'<div class="ch-columns"><section class="panel ch-pad"><h2>Сохранения</h2><div class="ch-slot-list">'+(slotList||'<p class="ch-empty">Нет данных для просмотра.</p>')+'</div></section>'+
 '<section class="panel ch-pad"><h2>Герои и слоты</h2>'+(gallery?'<div class="ch-gallery">'+gallery+'</div>':'<p class="ch-empty">Выберите доступный файл в менеджере сохранений.</p>')+
 '<div class="ch-actions">'+(hero?button('Перенести в другой режим','open-panel',{arg:'character',cls:'primary',glyph:'arrow',disabled:locked()}):native)+
 assignMainHeroButton(hero,slot)+
 (hero&&supportsSaveEdit(slot?.slot)?button('Удалить выбранного героя…','save-delete-character',{glyph:'cache',disabled:locked()}):'')+'</div></section></div>':sub)+'</div>';
}
const views={home:viewHome,mods:viewMods,character:viewCharacter,network:viewNetwork,screen:viewScreen,settings:viewSettings};
function renderOverlay(){
 const box=$('floating-overlay');
 box.hidden=!S.shown||!S.overlay;box.classList.toggle('left',S.corner==='left');
 box.innerHTML=box.hidden?'':overlayBox();
 const inline=$('onscreen');if(inline)inline.innerHTML=S.overlay?overlayBox():'<span class="badge">Оверлей выключен</span>';
}
function render({scroll=false}={}){
 // Replacing an active range element aborts Windows/Chromium's native drag.
 // Host status updates can wait until pointer release; CSS preview remains live.
 if(appearanceDrag){
   if(!scroll&&!locked()){appearanceDrag.redraw=true;return;}
   appearanceDrag=null;
 }

 const previous=document.activeElement;const action=previous?.dataset.action,arg=previous?.dataset.arg;
 const charA=previous?.dataset.char,charV=previous?.dataset.arg;
 const input=previous?.dataset.input,selection=input==='invite'?[previous.selectionStart,previous.selectionEnd]:null;
 const previousScroll=main.scrollTop;
 document.body.classList.toggle('moon',S.moon);document.body.classList.toggle('compact-demo',S.compact);
 document.body.classList.toggle('alt-chronicle',glassPrefs.chronicle);document.body.classList.toggle('effects-quiet',glassPrefs.quiet);
 $('nav').innerHTML=nav.map(([key,title,short,glyph])=>'<a href="#'+key+'" class="nav-link '+(S.page===key?'active':'')+'" aria-label="'+title+'"'+(S.page===key?' aria-current="page"':'')+'>'+icon(glyph,19)+'<span class="nav-full">'+title+'</span><span class="nav-short">'+short+'</span></a>').join('');
 $('crumb').textContent=nav.find(x=>x[0]===S.page)?.[1]||'Главная';
 const version=typeof S.buildVersion==='string'&&/^\d{1,5}\.\d{1,5}\.\d{1,5}$/.test(S.buildVersion)?'R'+S.buildVersion:'';
 const versionBadge=$('build-indicator'), railBuild=$('rail-build');
 if(versionBadge)versionBadge.textContent=version||'ELDEN RING';
 if(railBuild)railBuild.textContent=version?'Windows x64 · '+version:'Windows x64';

 $('size-button').setAttribute('aria-pressed',String(S.compact));
 $('size-button').classList.toggle('selected',S.compact);
 $('size-button').title=S.compact?'Развернуть навигацию':'Свернуть навигацию';
 $('size-button').setAttribute('aria-label',$('size-button').title);
 main.innerHTML=views[S.page]();
 updateFrame();
 maybeShowIntro();
 const back=$('back-button');
 back.hidden=S.page==='home';
 const n=networkStatus();
 $('footer-status').innerHTML='<span class="dot '+(S.running?'amber':n.state)+'"></span> &nbsp;'+e(S.status||(S.running?'Игра запущена · переключатели сборки заблокированы':n.text));
 renderOverlay();
 if(!scroll)main.scrollTop=previousScroll;
 if(scroll){main.scrollTop=0;main.focus({preventScroll:true});}
 else if(input){
   for(const el of main.querySelectorAll('[data-input]'))if(el.dataset.input===input&&!el.disabled){el.focus({preventScroll:true});if(selection)el.setSelectionRange(...selection);break;}
 }
 else if(action||charA){
   const attrs=charA?['char',charA,charV]:['action',action,arg];
   for(const el of main.querySelectorAll('button')){
     if(el.dataset[attrs[0]]===attrs[1]&&el.dataset.arg===attrs[2]&&!el.disabled){el.focus({preventScroll:true});break;}
   }
 }
}
function go(page){
 if(!Object.hasOwn(views,page))return;
 if(location.hash!=='#'+page)location.hash=page;else if(S.page!==page){S.page=page;render({scroll:true});}
}
function closeDialog(){
 if(activeConfirm){activeConfirm=false;send('confirm-answer','cancel');}
 if(dialog.open)dialog.close();
}
function goBack(){
 if(picker.open){closePicker();return true;}
 if(dialog.open){closeDialog();return true;}
 if(S.page==='home')return false;
 go('home');return true;
}
const pathLabels={game:'Папка игры',mods:'Общая папка модов',adaptation:'Папка адаптации',saves:'Папка сохранений',err:'Elden Ring Reforged',coop:'Seamless Co-op',voice:'Русская озвучка SHIMON',quest:'Журнал квестов',fps:'UnlockTheFps'};
function drawPaths(){
 if(!pathDialog||activeConfirm)return;
 const title=pathDialog==='folders'?'Папки':'Параметры';
 const entries=pathDialog==='folders'?['game','mods','adaptation','saves']:['mods','err','coop','voice','quest','fps'];
 const focused=document.activeElement?.dataset;
 const buttons=entries.map(k=>{
   const value=typeof S.paths[k]==='string'&&S.paths[k].trim()?S.paths[k]:'Не указана';
   return '<div class="path-entry"><div class="path-content"><h3>'+e(pathLabels[k])+'</h3><span class="path-value" title="'+e(value)+'">'+e(value)+'</span></div>'+
     '<div class="row path-actions">'+(pathDialog==='folders'?button('Открыть','open-path',{arg:k,glyph:'arrow',disabled:locked()||!S.paths[k],title:'Открыть: '+pathLabels[k]}):'')+
     (pathDialog==='folders'&&['adaptation','saves'].includes(k)?'':button('Выбрать…','pick-path',{arg:k,glyph:'mods',disabled:locked(),title:'Выбрать: '+pathLabels[k]}))+'</div></div>';
 }).join('');
 const scan=pathDialog==='parameters'?scanActions():'';
 showDialog(title,'<p>'+(pathDialog==='folders'?'Рабочие папки лаунчера.':'Поиск в общей папке или отдельный путь для каждого мода.')+'</p>'+
   '<div class="path-list">'+buttons+'</div>'+scan,{preservePaths:true});
 if(focused)for(const el of dialog.querySelectorAll('button')){
   if(el.dataset.action===focused.action&&el.dataset.arg===focused.arg&&!el.disabled){el.focus({preventScroll:true});break;}
 }
}
function closePicker(){
 pickerKey='';pickerState=null;pickerRequest=0;
 if(picker.open)picker.close();
}
function renderPicker(){
 if(!pickerKey)return;
 const x=pickerState;
 const validPath=typeof x?.current==='string'&&x.current.length>0;
 const candidates=x?.candidates===true;
 const items=Array.isArray(x?.items)?x.items.filter(v=>typeof v?.name==='string'&&typeof v?.path==='string'):null;
 const list=items?.map(v=>button(v.name,candidates?'select-candidate':'browse-path',{
   arg:v.path,glyph:'mods',cls:'path-choice',disabled:locked(),title:v.path
 })).join('');
 $('path-picker-body').innerHTML='<h2 id="path-picker-title">'+e(candidates?(x.items?.length?'Уточните папку мода':'Компонент не найден'):pathLabels[pickerKey])+'</h2>'+
 (x?'<div class="path-picker-caption"><span class="path-value">'+e(x.current||x.root||'Диски компьютера')+'</span>'+
 (!candidates&&typeof x.parent==='string'?button('Выше','browse-path',{arg:x.parent,glyph:'arrow',disabled:locked()}):'')+'</div>':'<p role="status">Загрузка папок…</p>')+
 (items?'<div class="path-choices">'+(list||(candidates?notice('В этой папке не найден нужный компонент. Вернитесь к списку папок и выберите другую.'):'<p class="muted small">Нет вложенных папок.</p>'))+'</div>':'')+
 (candidates&&typeof x.root==='string'?'<div class="row modal-scan">'+button('Вернуться к папкам','browse-path',{arg:x.root,glyph:'mods',disabled:locked()})+'</div>':'')+
 (x?.truncated?notice('Показана часть папок. Откройте более узкий каталог.'): '')+'<div role="status" class="modal-toast" hidden></div>'+
 '<div class="row modal-actions">'+(!candidates&&validPath?button('Выбрать эту папку','set-path',{arg:x.current,cls:'primary',disabled:locked()}):'')+
 '<button type="button" class="button ghost" data-action="close-picker" aria-label="Назад, Q">Назад <kbd>[Q]</kbd></button></div>';
 if(!picker.open){picker.showModal();modalSound();}
 drawToast();
}
picker.addEventListener('close',()=>{if(!picker.open){pickerKey='';pickerState=null;pickerRequest=0;drawToast();}});
function showDialog(title,body,{preservePaths=false,preservePanel=false}={}){
 if(!preservePaths)pathDialog='';
 if(!preservePanel)panel='';
 const opened=!dialog.open, nextTitle=title!==$('modal-title')?.textContent;
 $('dialog-body').innerHTML='<h2 id="modal-title">'+e(title)+'</h2>'+body+'<div role="status" class="modal-toast" hidden></div>'+
 '<div class="row modal-actions"><button type="button" class="button ghost" data-action="close-dialog" aria-label="Закрыть, Q">Закрыть <kbd>[Q]</kbd></button></div>';
 if(opened)dialog.showModal();
 if(opened||nextTitle)modalSound();
 drawToast();
}
dialog.addEventListener('close',()=>{if(!dialog.open){
 const restoreFriends=panel==='friends'&&S.page==='home';
 pathDialog='';panel='';transferDraft=null;
 if(activeConfirm){activeConfirm=false;send('confirm-answer','cancel');}
 if(restoreFriends)main.querySelector('[data-action="open-friends"]')?.focus({preventScroll:true});
 drawToast();
}});
dialog.addEventListener('cancel',ev=>{ev.preventDefault();closeDialog();});
function isSteamSlot(slot){return /(?:^|\.)sl2$/i.test(String(slot).trim())||/^steam$/i.test(String(slot).trim());}
function coopPasswordFields(){return '<label class="field modal-scan"><span class="field-label">Новый пароль Seamless Co-op</span><input id="new-coop-password" type="password" maxlength="180" autocomplete="new-password"></label>'+
     '<div class="row modal-scan">'+button('Сохранить пароль','coop-password-save',{glyph:'lock',disabled:locked()||!S.mods.coop})+
     button('Создать и скопировать пароль','coop-password-generate',{glyph:'copy',disabled:locked()||!S.mods.coop})+'</div>';}
function showPanel(k){
 panel=k;
 if(k==='network'){
   const n=networkStatus();
   if(S.transport!=='lan'){
     return showDialog('Параметры EasyTier Game', notice(S.netDetail||n.text)+
       '<label class="field modal-scan"><span class="field-label">Игровой ник</span><input data-input="nickname" value="'+e(S.nickname||'')+'" maxlength="32" '+(locked()?'disabled':'')+'></label>'+coopPasswordFields(),{preservePanel:true});
   }
   showDialog('Сеть и кооп','<p>'+e(n.text)+'</p>'+notice(S.netDetail||S.netStatus||'Состояние локальной сети определяется лаунчером. ')+
     '<div class="row between modal-scan"><span>Поиск в локальной сети</span>'+toggle('Поиск в локальной сети',S.lanDiscoveryEnabled===true,'lan-auto','','Переключить поиск LAN',locked())+'</div>'+
     '<label class="field modal-scan"><span class="field-label">Роль в LAN</span><select data-input="lan-role" '+(locked()?'disabled':'')+'><option value="host"'+(S.lanHosting?' selected':'')+'>Хост</option><option value="guest"'+(!S.lanHosting?' selected':'')+'>Гость</option></select></label>'+
     '<label class="field modal-scan"><span class="field-label">IPv4 друга</span><input data-input="lan-ip" value="'+e(S.ip)+'" placeholder="Например, 172.20.10.2" maxlength="15" '+(locked()?'disabled':'')+'></label>'+
     '<div class="row modal-scan">'+button('Скопировать LAN-приглашение','lan-copy',{glyph:'copy',disabled:locked()})+'</div>'+
     '<label class="field modal-scan"><span class="field-label">LAN-приглашение</span><input id="lan-invite-value" maxlength="180" autocomplete="off"></label>'+
     '<div class="row modal-scan">'+button('Применить приглашение','lan-invite',{cls:'primary',glyph:'arrow',disabled:locked()})+'</div>'+
     coopPasswordFields(),{preservePanel:true});
 }
 if(k==='screen')showDialog('Параметры экрана',notice('Авто ориентируется на частоту монитора. Безопасный режим использует 60 FPS.')+
   '<div class="row modal-scan">'+button('Авто по герцовке','fps-preset',{arg:'auto',glyph:'screen',disabled:locked(),cls:S.fpsPreset==='auto'?'primary':''})+button('Безопасные 60 FPS','fps-preset',{arg:'60',glyph:'shield',disabled:locked(),cls:S.fpsPreset==='60'?'primary':''})+'</div>',{preservePanel:true});
 if(k==='settings')showDialog('Диагностика','<p>Проверка компонентов и сведения о последнем сеансе.</p>'+
   '<div class="row">'+button('Отчёт о сеансе','diagnostics',{glyph:'quest'})+'</div>');
 if(k==='character'){
   transferTarget='';
   return showTransfer();
 }

}
function transferHtml(){
 const slots=Array.isArray(S.characterSlots)?S.characterSlots:[];
 const current=slots.find(x=>x.slot===S.charSlot)||modeSaveSlot();
 const heroes=Array.isArray(current?.heroes)?current.heroes:[];
 const hero=heroes.find(x=>Number(x.index)===S.charIndex)||heroes.find(x=>identity(x)===identity(S.hero))||heroes[0];
 const destinations=slots.filter(x=>typeof x.slot==='string'&&x.slot!==current?.slot&&!isSteamSlot(x.slot));
 const target=destinations.find(x=>x.slot===transferTarget);
 const supported=Array.isArray(current?.transferTargets)?current.transferTargets.includes(target?.slot):
   (Array.isArray(S.transferTargets)?S.transferTargets.some(x=>x?.source===current?.slot&&x?.target===target?.slot):false);
 const existing=Array.isArray(target?.heroes)?target.heroes:[];
 const safeWhole=target&&!target.changed&&!target.note;
 const busy=locked();
 const card=(h,slot)=>'<li><strong>'+e(h?.name)+mainHeroCrown(h)+'</strong><span class="muted small">'+e(heroMeta(h,slot)||'Уровень и класс не определены')+'</span></li>';
 const activeOptions=destinations.map(x=>'<option value="'+e(x.slot)+'"'+(x===target?' selected':'')+'>'+e(x.name||x.slot)+'</option>').join('');
 const rows=(list,slot)=>'<ul class="ch-transfer-heroes">'+list.map(x=>card(x,slot)).join('')+'</ul>';
 const heroStates=!current?'Исходное сохранение пока не найдено.':current.note||(!heroes.length?'В исходном сохранении нет героев.':'');
 const freeCell=target?.changed?Array.from({length:10},(_,i)=>i+1).find(i=>!existing.some(h=>indexForHost(Number(h.index))===i)):null;
 const targetStatus=!target?'Выберите режим назначения.':target.note||
   (!supported?'Перенос одного героя в этот режим не подтверждён.':
     !target.changed?'Целевого файла ещё нет. Сначала создайте сохранение в этом режиме.':
     !freeCell?'В режиме нет свободных ячеек.':'Свободная ячейка: '+freeCell+'. Другие герои не изменятся.');
 const finalSummary=hero&&target?.changed&&!target.note&&supported&&freeCell
    ?'<p class="muted small ch-transfer-summary">'+e(hero.name+' · уровень '+hero.level+' → '+(target.name||target.slot)+', ячейка '+freeCell+
      '. Исходник останется на месте, прежний файл попадёт в бэкап.')+'</p>':'';
 return notice('Steam .sl2 открыт только для чтения. Перед переносом лаунчер создаёт резервную копию.')+
   '<div class="ch-transfer-layout modal-scan"><section class="panel ch-pad"><h3>Откуда</h3>'+
   '<p class="muted small">'+e(current?(current.name||current.slot)+' · '+current.slot:'Режим не определён')+'</p>'+
   (hero?rows([hero],current):notice(heroStates))+
   (heroes.length>1?'<details><summary>Другие герои · '+(heroes.length-1)+'</summary>'+rows(heroes.filter(x=>x!==hero),current)+'</details>':'')+
   '</section><span class="ch-transfer-arrow" aria-hidden="true">➔</span><section class="panel ch-pad"><h3>Куда</h3><label class="field modal-scan"><span class="field-label">Режим назначения</span>'+
   '<select id="transfer-target" data-input="transfer-target"'+(busy?' disabled':'')+'><option value="">Выберите режим</option>'+activeOptions+'</select></label>'+
   (existing.length?rows(existing,target):'')+'<p class="muted small modal-scan" role="status">'+e(targetStatus)+'</p></section></div>'+finalSummary+
   '<div class="row modal-scan">'+button('Перенести в выбранный режим','transfer-hero',{cls:'primary',glyph:'arrow',arg:hero?Number(hero.index):'',disabled:busy||!hero||!supported||!freeCell||!!target?.note})+
   button('История бэкапов','save-history',{glyph:'quest'})+
   (safeWhole&&hero?button('Копировать весь файл…','prepare-transfer',{glyph:'copy',disabled:busy,arg:current.slot}):'')+'</div>'+
   '<p class="muted small modal-scan">Отметка ГГ в лаунчере не меняет героя на экране «Продолжить» в игре.</p>';
}
function showTransfer(){
 return showDialog('Перенести в другой режим',transferHtml(),{preservePanel:true});
}
function refreshPanel(){
 if(!dialog.open||!panel||activeConfirm)return;
 if(panel==='friends')return refreshFriendsDialog();
 const bindings={
   network:{'lan-auto':S.lanDiscoveryEnabled===true,'lan-copy':null,'lan-invite':null,'coop-password-save':null,'coop-password-generate':null},
   screen:{'fps-preset':null},character:{'save-sync':S.saveSync===true}
 };
 const lookup=bindings[panel];
 if(!lookup)return;
 const disabled=locked()||(panel==='network'&&!S.mods.coop);
 for(const el of dialog.querySelectorAll('button[data-action]')){
   const action=el.dataset.action;
   if(!Object.hasOwn(lookup,action))continue;
   el.disabled=disabled;
   if(typeof lookup[action]==='boolean')el.setAttribute('aria-checked',String(lookup[action]));
   if(action==='fps-preset')el.classList.toggle('primary',S.fpsPreset===el.dataset.arg);
 }
 const lanRole=dialog.querySelector('[data-input=lan-role]');
 const lanIp=dialog.querySelector('[data-input=lan-ip]');
 const nick=dialog.querySelector('[data-input=nickname]');
 for(const [el,value] of [[lanRole,S.lanHosting?'host':'guest'],[lanIp,S.ip],[nick,S.nickname||'']]){
   if(el&&document.activeElement!==el){el.value=value;el.disabled=disabled;}
 }
}
function showBackupEntries(entries){
 backupEntries=entries;
 panel='save-history';
 showDialog('История бэкапов','<div class="path-list">'+(entries.map((x,i)=>
   '<div class="path-entry"><strong>'+e(x.label)+'</strong><div class="row">'+(Array.isArray(x.slots)?x.slots.filter(slot=>!isSteamSlot(slot)).map(slot=>
   button('Восстановить '+slot+'…','prepare-restore',{arg:i+'|'+slot,disabled:locked()})).join(''):'')+'</div></div>').join('')||'<p>Резервных копий пока нет.</p>')+'</div>');
}
function showHostConfirm(x){
 if(picker.open)closePicker();
 if(activeConfirm)return;
 activeConfirm=true;
 const options=Array.isArray(x.options)?x.options.filter(v=>typeof v==='string'):[];
 const selection=options.length?'<label class="field"><span class="field-label">Вариант</span><select id="confirm-choice">'+
   options.map((v,i)=>'<option value="'+i+'">'+e(v)+'</option>').join('')+'</select></label>':'';
 showDialog(x.title||'Подтверждение','<p class="preserve-lines">'+e(x.text||'')+'</p>'+selection+
   '<div class="row modal-scan">'+button(x.acceptLabel||'Подтвердить','accept-host-confirm',{cls:'primary',glyph:'shield'})+'</div>');
}

function showKeys(){
 const keys=Object.values(mods).map(x=>'<div class="row"><span>'+e(x.name)+'</span><kbd>Ctrl + Shift + '+x.hot+'</kbd></div>');
 keys.unshift('<div class="row"><span>Назад или закрыть окно</span><kbd>[Q]</kbd></div>');
 keys.push('<div class="row"><span>Переключить сборку</span><kbd>Ctrl + Shift + R</kbd></div>','<div class="row"><span>Перейти в соло</span><kbd>Ctrl + Shift + S</kbd></div>');
 showDialog('Горячие клавиши','<p>Работают только в активном окне лаунчера. Во время игры переключатели заблокированы.</p><div class="kbd-list">'+keys.join('')+'</div>');
}
function requestCharacterProgress(){
 if(!S.questProgressEnabled||!S.charSlot||!Number.isInteger(S.charIndex))return;
 send('quest-progress',S.charSlot,indexForHost(S.charIndex));
}
function handle(action,arg=''){
 switch(action){
 case 'go':return go(arg);
 case 'open-friends':return showFriendsDialog();
 case 'friends-network':closeDialog();return go('network');
 case 'scan-cancel':return send(action);
 case 'components-dismiss':hideComponentOffer=true;return render();
 case 'components-status':if(!locked()&&!componentWorking(componentInfo())&&componentInfo()?.canRefresh!==false)send(action);return;
 case 'components-cancel':return send(action);
 case 'components-install':
   if(componentCanInstall(componentInfo())){
     componentInstallSent=true;
     send(action,arg||'core');return render();
   }
   return;
 case 'minimize':case 'maximize':case 'close':return send(action);
 case 'close-picker':return closePicker();
 case 'close-dialog':return closeDialog();
 case 'back':return goBack();
 case 'show-paths':
   if(arg!=='folders'&&arg!=='parameters')return;
   pathDialog=arg;drawPaths();return send('paths');
 case 'shortcuts':return showKeys();
 case 'compact':case 'moon':case 'hints':return setFramePref(action);
 case 'glass-chronicle':return toggleGlassPref('chronicle',arg==='showcase'?true:arg==='classic'?false:undefined);
 case 'glass-quiet':return toggleGlassPref('quiet');
 case 'wallpaper-next':
   if(locked()||customThemePhoto()||!window.WallpaperGallery)return;
   window.WallpaperGallery.next(currentPhase());updateFrame();return;
 case 'open-panel':return showPanel(arg);
 case 'notice-copy':return send('notice-copy');
 case 'quest-share':return send(action,'',S.questShareConsent!==true);
 case 'confirm-coop-world':case 'diagnostics':case 'save-history':return send(action);
 case 'accept-host-confirm':{
   if(!activeConfirm)return;
   const choice=document.getElementById('confirm-choice');
   const option=choice&&dialog.querySelector('#confirm-choice')?Number(choice.value):undefined;
   activeConfirm=false;dialog.close();return send('confirm-answer','accept',option);
 }
 case 'transfer-hero':{
   if(locked())return;
   const source=S.characterSlots?.find(x=>x.slot===S.charSlot)||modeSaveSlot();
   const target=transferTarget,index=indexForHost(Number(arg));
   const dest=S.characterSlots?.find(x=>x.slot===target);
   const supported=Array.isArray(source?.transferTargets)?source.transferTargets.includes(target):
     (Array.isArray(S.transferTargets)&&S.transferTargets.some(x=>x?.source===source?.slot&&x?.target===target));
   if(!source||!dest||isSteamSlot(target)||source.slot===target||!supported||dest.note||!dest.changed||
      (dest.heroes?.length||0)>=10||!Number.isInteger(index)||index<1||index>10||!isActiveCharacter(source,Number(arg)))return;
   return bridge?.postMessage({action:'hero.transfer',source:source.slot,target,index});
 }
 case 'prepare-transfer':{
   if(locked())return;
   const source=arg||$('transfer-source')?.value,target=transferTarget||$('transfer-target')?.value;
   if(!source||!target||source===target||isSteamSlot(target))return notify('Выберите два разных сохранения. Steam .sl2 не может быть целью.');
   transferDraft={source,target};
   return showDialog('Подтвердите перенос',notice('Будет скопирован весь файл, включая всех героев. Импорт возможен только в пустой модовый слот.')+
   '<p>'+e(source)+' → '+e(target)+'</p><div class="row modal-scan">'+button('Создать бэкап и перенести','accept-transfer',{cls:'primary',glyph:'shield'})+'</div>');
 }
 case 'accept-transfer':{
   const draft=transferDraft;if(locked()||!draft||isSteamSlot(draft.target))return;
   transferDraft=null;dialog.close();return send('save-transfer',draft.source,draft.target);
 }
 case 'prepare-restore':{
   if(locked())return;
   const i=arg.indexOf('|'),entry=backupEntries[Number(arg.slice(0,i))],slot=arg.slice(i+1);
   if(!entry||!Array.isArray(entry.slots)||!entry.slots.includes(slot)||isSteamSlot(slot))return;
   transferDraft={slot,index:entry.index};
   return showDialog('Подтвердите восстановление',notice('Резервная копия заменит текущее модовое сохранение.')+
     '<p>'+e(slot)+'</p><div class="row modal-scan">'+button('Восстановить сохранение','accept-restore',{cls:'primary',glyph:'shield'})+'</div>');
 }
 case 'accept-restore':{
   const draft=transferDraft;if(locked()||!draft||isSteamSlot(draft.slot)||!Number.isInteger(draft.index))return;
   transferDraft=null;dialog.close();return send('save-restore',draft.slot,draft.index);
 }
 case 'open-path':if(!locked()&&Object.hasOwn(pathLabels,arg))send('open-path',arg);return;
 case 'char-view':
   S.charView=Number(arg);
   if(S.charView===1){
     if(S.quests===null)send('quest-catalog');
     requestCharacterProgress();
   }
   if(S.charView===2&&Number.isInteger(S.charIndex)&&S.charSlot!==undefined)send('character-stats',S.charSlot,S.charIndex+(S.characterIndexBase===0?1:0));
   return render();
 case 'stat-apply':{
   const x=S.stats,draft=S.statDraft;
   if(locked()||!validStatWrite(x,draft))return;
   return bridge?.postMessage({action:'stat.apply',source:x.slot,index:Number(x.index),token:x.token,values:draft.slice()});
 }
 case 'stat-minus':case 'stat-plus':{
   if(locked()||!S.stats||!S.statDraft||!/(^|\.)(co2|voice)$/i.test(String(S.stats.slot)))return;
   const i=Number(arg);if(!Number.isInteger(i)||i<0||i>7)return;
   const allowed=statWriteIndices(S.stats);if(allowed&&!allowed.includes(i))return;
   const pool=S.stats.values.reduce((a,b)=>a+b,0)-S.statDraft.reduce((a,b)=>a+b,0);
   if(action==='stat-minus'&&S.statDraft[i]>S.stats.minimum[i])S.statDraft[i]--;
   if(action==='stat-plus'&&pool>0&&S.statDraft[i]<99)S.statDraft[i]++;
   return render();
 }

 case 'char-slot':{
   const slot=S.characterSlots?.[Number(arg)];if(!slot)return;
   S.charSlot=slot.slot;S.charIndex=null;S.stats=null;S.statDraft=null;S.questProgress=null;return render();
 }
 case 'char-hero':{const slot=S.characterSlots?.find(x=>x.slot===S.charSlot)??S.characterSlots?.[0];if(!slot)return;S.charSlot=slot.slot;S.charIndex=Number(arg);S.stats=null;S.statDraft=null;S.questProgress=null;return render();}
 case 'copy':
   if(S.roomLink)send('net-copy');
   return;
 }
 if(locked()){if(S.running)notify('Заблокировано во время игры');return;}
 switch(action){
 case 'play':return send('play');
 case 'startup-animation':return send('ui-pref','startup',S.startupAnimation!==true);
 case 'ui-preview':if(['startup','tap','confirm','hover','modal','tab'].includes(arg)&&S.uiSounds&&S.uiSoundVolume>0)return send('ui-preview',arg);return;
 case 'update-auto':return send(action,'',S.autoLauncherUpdates!==true);
 case 'toggle-ui-sounds':return send('ui-pref','sounds',S.uiSounds!==true);
 case 'theme-photo':case 'theme-photo-clear':case 'desktop-shortcut':case 'start-shortcut':case 'taskbar-pin':case 'tray-start':return send(action);
 case 'main-hero':{
   const slot=S.characterSlots?.find(x=>x.slot===S.charSlot);
   if(S.saveSync!==true||!slot||isSteamSlot(slot.slot)||!isActiveCharacter(slot,S.charIndex))return;
   const index=indexForHost(S.charIndex);
   if(!Number.isInteger(index)||index<1||index>10)return;
   return send(action,slot.slot,index);
 }
 case 'save-delete-character':{
   const slot=S.characterSlots?.find(x=>x.slot===S.charSlot);
   if(!slot||!supportsSaveEdit(slot.slot)||!isActiveCharacter(slot,S.charIndex))return;
   const index=indexForHost(S.charIndex);
   if(!Number.isInteger(index)||index<1||index>10)return;
   return send(action,slot.slot,index);
 }
 case 'pick-path':
   if(!Object.hasOwn(pathLabels,arg))return;
   pickerKey=arg;pickerState=null;pickerRequest=0;renderPicker();return send('pick-path',arg);
 case 'browse-path':
   if(!picker.open||!pickerKey)return;
   if(pickerRequest)return;
   pickerRequest=Date.now();
   send('browse-path',pickerKey,arg);
   setTimeout(()=>{if(pickerRequest&&Date.now()-pickerRequest>=1500)pickerRequest=0;},1700);
   return;
 case 'set-path':case 'select-candidate':
   if(!picker.open||!pickerKey||!arg)return;
   return send(action==='select-candidate'?'choose-path':'set-path',pickerKey,arg);
 case 'coop-password-save':{
   const pass=$('new-coop-password');
   if(!pass||!pass.value.trim())return notify('Укажите пароль Seamless Co-op.');
   send('coop-password','save',pass.value);pass.value='';return;
 }
 case 'coop-password-generate':return send('coop-password','generate');
 case 'scan-mods':case 'adapt':case 'update-github':case 'update-full':case 'lan-copy':case 'net-check':case 'sync':return send(action);
 case 'update-local':
   return showDialog('Обновить из файла', '<p>Укажите полный путь к архиву обновления .zip или .elp.</p>'+
    '<label class="field"><span class="field-label">Путь к архиву</span><input id="update-archive" placeholder="C:\\Downloads\\EldenRingLauncher.zip" maxlength="4096" autocomplete="off"></label>'+
    '<div class="row modal-scan">'+button('Проверить архив','review-update-local',{cls:'primary',glyph:'shield'})+'</div>');
 case 'review-update-local':{
   const path=$('update-archive')?.value.trim();
   if(!path||!/[.](zip|elp)$/i.test(path))return notify('Выберите архив .zip или .elp.');
   return send('update-local',undefined,path);
 }
 case 'fps-preset':if(arg==='auto'||arg==='60')send(action,undefined,arg);return;
 case 'lan-auto':return send(action,undefined,S.lanDiscoveryEnabled!==true);
 case 'save-sync':return send(action,undefined,S.saveSync!==true);
 case 'lan-invite':{const code=$('lan-invite-value')?.value.trim();if(!code)return notify('Вставьте LAN-приглашение.');return send(action,undefined,code);}
 case 'toggle-mod':if(Object.hasOwn(mods,arg))send('mod',arg,!S.mods[arg]);return;
 case 'build':return send('build',undefined,arg);
 case 'solo':return send('solo');
 case 'transport':return send('transport',undefined,arg);
 case 'overlay-enabled':return send('overlay','enabled',!S.overlay);
 case 'overlay-quests':return send('overlay','quests',S.overlayQuests===false);
 case 'skip-intro-logos':if(!locked())return send(action,'',S.skipIntroLogos===false);return;
 case 'net-create':case 'net-leave':return send(action);
 case 'friend-save':case 'friend-remove':case 'friend-join':{
   if(locked()||!S.mods.coop||S.transport==='lan')return;
   const source=action==='friend-save'?S.networkPlayers:S.networkFriends;
   if(Array.isArray(source)&&source.some(row=>row.id===arg&&row.canAct===true))send(action,arg);
   return;
 }
 case 'net-join':{
   const invite=(S.invite||'').trim();
   if(!invite)return notify('Вставьте код приглашения.');
   return send(action,undefined,invite);
 }
 }
}
// Mouse movement, rather than pointer-enter on DOM replacements, prevents
// state refreshes from playing hover sounds under a stationary cursor.
document.addEventListener('pointermove',ev=>{
 if(!ev.isTrusted||ev.pointerType!=='mouse'||ev.buttons!==0||!canPlayUi()||locked())return;
 const control=ev.target.closest('#nav a.nav-link,button[data-action],button[data-char]');
 const available=control&&!control.disabled&&control.getAttribute('aria-disabled')!=='true'&&
  !control.closest('.window-controls')&&control.dataset.action!=='toggle-ui-sounds';
 const key=available?(control.getAttribute('href')||[control.dataset.action,control.dataset.char,control.dataset.arg].join(':')):null;
 if(key===lastHoveredSoundKey)return;
 lastHoveredSoundKey=key;
 const now=performance.now();
 if(key!==null&&now-lastHoverSoundAt>=330){lastHoverSoundAt=now;send('ui-hover');}
},{passive:true});
document.documentElement.addEventListener('pointerleave',()=>{lastHoveredSoundKey=null;},{passive:true});
document.addEventListener('click',ev=>{
 const btn=ev.target.closest('button[data-action]');
 const navLink=ev.target.closest('#nav a.nav-link');
 if(btn?.disabled)return;
 const soundButton=btn&&btn.dataset.action!=='toggle-ui-sounds'&&!btn.classList.contains('window-button')&&btn.matches('.button.primary,.switch');
 if(ev.isTrusted&&!ev.defaultPrevented&&canPlayUi()){
  if(navLink&&navLink.getAttribute('aria-current')!=='page')send('ui-tab');
  else if(soundButton&&!modalUiActions.has(btn.dataset.action))send('ui-tap');
 }
 if(btn)handle(btn.dataset.action,btn.dataset.arg);
});
document.addEventListener('pointerdown',ev=>{
 const el=ev.target;
 if(locked()||el?.disabled||el?.type!=='range'||!Object.hasOwn(appearanceSliders,el.dataset?.input))return;
 appearanceDrag={el,input:el.dataset.input,id:ev.pointerId,redraw:false};
},{passive:true});
document.addEventListener('pointerup',ev=>{
 if(appearanceDrag?.id===ev.pointerId)setTimeout(()=>{if(appearanceDrag?.id===ev.pointerId)endAppearanceDrag(true);},0);
},{passive:true});
document.addEventListener('pointercancel',ev=>{
 if(appearanceDrag?.id!==ev.pointerId)return;
 endAppearanceDrag(false);updateFrame();
},{passive:true});
document.addEventListener('change',ev=>{
 const el=ev.target, tag=el.dataset.input;
 if(locked()||el.disabled)return;
 if(tag==='transfer-target'&&panel==='character'){
   transferTarget=el.value;
   showTransfer();
   $('transfer-target')?.focus({preventScroll:true});
   return;
 }
 if(tag==='ui-sound-pack'&&Object.hasOwn(soundPackNames,el.value))return send('ui-sound-pack',undefined,el.value);
 if(tag==='ui-volume'){const v=Number(el.value);if(Number.isInteger(v)&&v>=0&&v<=100)return send('ui-volume',undefined,v);}
 if(Object.hasOwn(appearanceSliders,tag)){
   if(appearanceDrag?.el===el){endAppearanceDrag(true);return;}
   return commitAppearance(tag,Number(el.value));
 }
 if(tag==='wallpaper-collection'&&window.WallpaperGallery?.select(currentPhase(),el.value)){updateFrame();return;}
 if(tag==='theme'&&Object.hasOwn(themeNames,el.value))return send('theme',el.value,el.value);
 if(tag==='voice-edition'&&['dub','voiceover'].includes(el.value))send('voice-edition',undefined,el.value);
 if(tag==='background-economy'&&!locked())return send('background-economy','',el.value==='eco');
 if(tag==='nickname'&&el.value.trim())send('net-nickname',undefined,el.value.trim());
 if(tag==='lan-role')send('lan-role',undefined,el.value);
 if(tag==='lan-ip')send('lan-ip',undefined,el.value.trim());
 if(tag==='source')send('source',undefined,el.value);
 if(tag==='corner')send('overlay','right',el.value==='right');
 if(tag==='overlay-key')send('overlay','key',el.value);
 if(tag==='opacity')send('overlay','opacity',Number(el.value));
});
document.addEventListener('input',ev=>{
 const el=ev.target;
 if(Object.hasOwn(appearanceSliders,el.dataset.input)&&!el.disabled)previewAppearance(el.dataset.input,Number(el.value));
 if(el.dataset.input==='ui-volume'){
   const label=$('ui-volume-label');if(label)label.textContent='Громкость звуков лаунчера · '+el.value+'%';
 }
 if(el.dataset.input==='invite')S.invite=el.value;
 if(el.dataset.input==='opacity'){
   const label=$('opacity-label');if(label)label.textContent='Непрозрачность '+el.value+'%';
   const preview=$('onscreen')?.querySelector('.overlay-box');if(preview)preview.style.opacity=Number(el.value)/100;
 }
});
function isEditable(element){
 return element?.isContentEditable===true||!!element?.closest?.('input,textarea,select,[contenteditable]:not([contenteditable=false]),[role=textbox],[role=combobox],[role=searchbox],[role=spinbutton]');
}
document.addEventListener('keydown',ev=>{
 if(ev.defaultPrevented||ev.repeat||ev.isComposing||ev.altKey||ev.metaKey||
    isEditable(ev.target)||isEditable(document.activeElement)||ev.composedPath?.().some(isEditable))return;
 if(!ev.ctrlKey&&!ev.shiftKey&&(ev.code==='KeyQ'||String(ev.key).toLowerCase()==='q')){
   if(goBack())ev.preventDefault();
   return;
 }
 if(!ev.ctrlKey||!ev.shiftKey||dialog.open||picker.open)return;
 const key=ev.code;
 const mod=Object.keys(mods).find(x=>'Digit'+mods[x].hot===key||'Numpad'+mods[x].hot===key);
 if(!mod&&key!=='KeyR'&&key!=='KeyS')return;
 ev.preventDefault();
 if(mod)handle('toggle-mod',mod);
 else if(key==='KeyR')handle('build',S.build==='adapted'?'original':'adapted');
 else handle('solo');
});
function applyState(state){
 const before=JSON.stringify(S);
 const previousPaths=JSON.stringify(S.paths);
 const previousLock=locked();
 const wasInstallSent=componentInstallSent;
 const priorLauncherUpdate=S.availableLauncherUpdate;
 S.connected=true;
 if(Object.hasOwn(state,'components')){
   S.components=state.components;
   const data=componentInfo();
   if(data?.busy!==true||['checking','downloading','verifying','installing','consent'].includes(componentPhase(data)))componentInstallSent=false;
 }
 if(Object.hasOwn(themeNames,state.theme))S.theme=state.theme;
 if(Object.hasOwn(sceneNames,state.themeState))S.themeState=state.themeState;
 if(typeof state.startupAnimation==='boolean')S.startupAnimation=state.startupAnimation;
 applyAppearanceValue('panel-opacity',state.panelOpacity);
 applyAppearanceValue('wallpaper-opacity',state.wallpaperOpacity);
 if(typeof state.uiSounds==='boolean')S.uiSounds=state.uiSounds;
 if(Object.hasOwn(soundPackNames,state.uiSoundPack))S.uiSoundPack=state.uiSoundPack;
 if(Number.isInteger(state.uiSoundVolume)&&state.uiSoundVolume>=0&&state.uiSoundVolume<=100)S.uiSoundVolume=state.uiSoundVolume;
 if(typeof state.windowsDark==='boolean')S.windowsDark=state.windowsDark;
 if(typeof state.themePhotoUri==='string')S.themePhotoUri=state.themePhotoUri;
 if(state.themePhotoUri===null)S.themePhotoUri='';
 if(typeof state.maximized==='boolean')S.maximized=state.maximized;
 if(state.mods)for(const id of Object.keys(mods))if(typeof state.mods[id]==='boolean')S.mods[id]=state.mods[id];
 for(const k of ['build','source','running','busy','discovering','discoverySummary','transport','network','status','hero','overlay','overlayQuests','questShareConsent','netStatus','lanHosting','nickname','peerCount','ping','roomLink','networkFriends','networkPlayers','assetCapability','characterSlots','characterIndexBase','widgetCaps','saveSync','updatesAvailable','autoLauncherUpdates','availableLauncherUpdate','autoUpdateStatus','fullLauncherInstallerAvailable','buildVersion','revision','lanRulesStatus','compatibility','coopStatus','playStats','bossStats','skipIntroLogos','backgroundEconomy','backgroundEconomyStatus','launchSteps','canConfirmCoopWorld','netDetail','lanDiscoveryEnabled','voiceEdition','fpsPreset','moon','hints','compact','activeCharacterSlot','mainHeroStatus','questProgressEnabled','homeQuestProgress','transferTargets']){
   if(Object.hasOwn(state,k))S[k]=state[k];
 }
 if(state.paths&&typeof state.paths==='object'&&!Array.isArray(state.paths))S.paths={...S.paths,...state.paths};
 if(picker.open&&pickerKey&&previousLock!==locked())renderPicker();
 if(Object.hasOwn(state,'lanDirectPeer'))S.ip=typeof state.lanDirectPeer==='string'?state.lanDirectPeer:'';
 if(typeof state.overlayKey==='string'&&['Shift + F2','Insert'].includes(state.overlayKey))S.key=state.overlayKey;
 if(typeof state.overlayRight==='boolean')S.corner=state.overlayRight?'right':'left';
 if(Number.isFinite(state.overlayOpacity)){
   const raw=state.overlayOpacity<=1?state.overlayOpacity*100:state.overlayOpacity;
   S.opacity=Math.round(Math.min(100,Math.max(35,raw)));
 }
 const hero=typeof S.hero==='object'?S.hero:null, active=activeSaveSlot()?.slot;
 if(S.questProgressEnabled&&active&&Number.isInteger(hero?.index)){
   const current=JSON.stringify([active,hero.index,hero.seconds,activeSaveSlot()?.changed]);
   if(current!==homeQuestRequest){
     homeQuestRequest=current;
     S.homeQuestProgress=null;
     send('quest-progress',active,indexForHost(hero.index));
   }
 }else homeQuestRequest='';
 if(JSON.stringify(S)!==before||wasInstallSent!==componentInstallSent)render();
 if(S.availableLauncherUpdate&&S.availableLauncherUpdate!==priorLauncherUpdate)notify('Вышла новая версия лаунчера R'+S.availableLauncherUpdate+'.');
 if(dialog.open&&pathDialog&&(JSON.stringify(S.paths)!==previousPaths||previousLock!==locked()))drawPaths();
 refreshPanel();
}
bridge?.addEventListener('message',ev=>{
 const msg=ev.data;
 if(!msg||typeof msg!=='object')return;
 if(msg.type==='paths'&&msg.state&&typeof msg.state==='object'&&!Array.isArray(msg.state)){applyState({paths:msg.state});return;}
 if(msg.type==='path-picker'||msg.type==='path-candidates'){
   const x=msg.state;
   if(!x||!picker.open||typeof x.key!=='string'||x.key!==pickerKey)return;
   pickerRequest=0;pickerState={...x,candidates:msg.type==='path-candidates'};
   return renderPicker();
 }
 if(msg.type==='path-saved'&&picker.open&&(msg.state===pickerKey||msg.state?.key===pickerKey)){
   closePicker();
   if(msg.state&&typeof msg.state==='object'&&typeof msg.state.path==='string')applyState({paths:{[msg.state.key]:msg.state.path}});
   else send('paths');
   return;
 }
 if(msg.type==='notice'&&!activeConfirm&&msg.state&&typeof msg.state==='object'){
   const x=msg.state;
   return showDialog(x.title||'Диагностика', '<p class="preserve-lines">'+e(x.text||'')+'</p>'+
      (x.copy===true?'<div class="row">'+button('Скопировать','notice-copy',{glyph:'copy'})+'</div>':''));
 }
 if(msg.type==='confirm'&&msg.state&&typeof msg.state==='object')return showHostConfirm(msg.state);
 if(msg.type==='save-history'&&Array.isArray(msg.state))return showBackupEntries(msg.state);
 if(msg.type==='quest-catalog'&&Array.isArray(msg.state)){S.quests=msg.state;return render();}
 if(msg.type==='quest-progress'&&msg.state&&typeof msg.state==='object'){
   const x=msg.state;
   const current=S.hero;
   if(x.slot===(current?.slot||activeSaveSlot()?.slot)&&current&&Number(x.index)===indexForHost(Number(current.index)))S.homeQuestProgress=x;
   if(x.slot===S.charSlot&&Number.isInteger(S.charIndex)&&Number(x.index)===indexForHost(S.charIndex))S.questProgress=x;
   return render();
 }
 if(msg.type==='character-stats'&&msg.state&&typeof msg.state==='object'){
   const x=msg.state, expected=S.charIndex+(S.characterIndexBase===0?1:0);
   if(x.slot!==S.charSlot||Number(x.index)!==expected)return;
   if(!Array.isArray(x.values)||x.values.length!==8||!x.values.every(Number.isInteger)||
      (x.minimum!=null&&(!Array.isArray(x.minimum)||x.minimum.length!==8||!x.minimum.every(Number.isInteger))))return;
   S.stats=x;S.statDraft=x.values.slice();return render();
 }
 if(msg.type==='toast'&&typeof msg.state==='string')notify(msg.state);
 else if(msg.state&&typeof msg.state==='object'&&!Array.isArray(msg.state))applyState(msg.state);
 if(typeof msg.toast==='string')notify(msg.toast);
 if(Array.isArray(msg.characters))applyState({characterSlots:msg.characters});
});
function updatePage(){
 const key=location.hash.slice(1);
 S.page=Object.hasOwn(views,key)?key:'home';
 if(S.page==='character'&&bridge)send('character-slots');
 render({scroll:true});
}
$('brand-glyph').innerHTML='<img class="brand-emblem" src="brand.svg" alt="" width="35" height="35">';
$('size-button').innerHTML=icon('screen',18);
$('window-min').innerHTML=icon('minimize',15);
$('window-close').innerHTML=icon('close',15);
const titleStrip=$('window-topbar');
const onDraggableHeader=ev=>!ev.target?.closest?.('button,a,input,select,textarea,[role=button],[data-no-window-drag]');
let dragStart=null;
titleStrip.addEventListener('pointerdown',ev=>{
 dragStart=null;
 if(ev.isTrusted&&ev.isPrimary&&ev.button===0&&onDraggableHeader(ev)&&bridge&&!dialog.open&&!picker.open)
   dragStart=[ev.pointerId,ev.clientX,ev.clientY];
});
titleStrip.addEventListener('pointermove',ev=>{
 if(!ev.isTrusted||!dragStart||ev.pointerId!==dragStart[0]||!(ev.buttons&1)){dragStart=null;return;}
 if(Math.hypot(ev.clientX-dragStart[1],ev.clientY-dragStart[2])<5)return;
 dragStart=null;
 send('window-drag',glassPrefs.chronicle?'showcase':undefined);
});
for(const event of ['pointerup','pointercancel','pointerleave'])titleStrip.addEventListener(event,()=>{dragStart=null;});
titleStrip.addEventListener('dblclick',ev=>{
 if(ev.isTrusted&&ev.button===0&&onDraggableHeader(ev)&&bridge&&!dialog.open&&!picker.open)send('maximize');
});
systemDark?.addEventListener?.('change',()=>{if(S.theme==='windows'&&S.windowsDark==null)updateFrame();});
window.setInterval?.(()=>{if(themePreviewKey!==currentPhase()+'|'+customThemePhoto())updateFrame();},30000);
window.addEventListener('hashchange',updatePage);
updatePage();
if(bridge)send('init');
