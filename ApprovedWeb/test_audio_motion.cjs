const {readFileSync}=require('node:fs');
const {join}=require('node:path');
const assert=require('node:assert/strict');
const vm=require('node:vm');
const source=readFileSync(join(__dirname,'app.js'),'utf8');
const core=source.slice(source.indexOf('let lastHoveredSoundKey'),source.indexOf('let introShown='));
const hooks=source.slice(source.indexOf('// Mouse movement'),source.indexOf("document.addEventListener('change'"));
const native=readFileSync(join(__dirname,'../Source/MainForm.ApprovedUi.cs'),'utf8');
assert.match(native,/"ui-tap","ui-hover","ui-tab","ui-modal","ui-startup"/);
const handlers={};
let now=1000;
const posts=[];
const S={uiSounds:true,uiSoundVolume:28,connected:true,running:false,busy:false};
const ctx=vm.createContext({document:{addEventListener(key,cb){handlers[key]=cb;},
  documentElement:{addEventListener(key,cb){handlers[key]=cb;}}},
 S,locked:()=>S.running||S.busy,performance:{now:()=>now},send:(action)=>posts.push(action),
 handle:(action)=>{if(action==='open-panel')vm.runInContext('modalSound()',ctx);}
});
vm.runInContext(core+hooks,ctx);
function event({key='play',href=null,disabled=false,system=false,selected=false,pointerType='mouse',
 isTrusted=true,buttons=0,interactive=true}={}){
 const obj={disabled,dataset:{action:key},
  classList:{contains:()=>system},matches:()=>true,
  getAttribute(k){if(k==='href')return href;if(k==='aria-current'&&selected)return 'page';return null;},
  closest:()=>system?obj:null};
 return {isTrusted,pointerType,buttons,target:{closest(s){
  if(!interactive)return null;
  if(s==='button[data-action]')return href?null:obj;
  if(s==='#nav a.nav-link')return href?obj:null;
  return obj;
 }}};
}
function output(...expected){assert.deepEqual(posts.splice(0),expected);}
handlers.pointermove(event()); output('ui-hover');
now+=400;
handlers.pointermove(event()); output(); // Moving within same effective control
handlers.pointermove(event({interactive:false})); output();
handlers.pointermove(event({pointerType:'touch'})); output();
handlers.pointermove(event({isTrusted:false})); output();
handlers.pointermove(event({buttons:1})); output();
handlers.pointermove(event({system:true})); output();
handlers.pointermove(event({disabled:true})); output();
handlers.pointermove(event({key:'toggle-ui-sounds'})); output();
handlers.pointermove(event({key:'go'})); output('ui-hover');
handlers.pointermove(event({key:'solo'})); output(); // Throttled
handlers.pointerleave(); now+=400;
handlers.pointermove(event({key:'solo'})); output('ui-hover');
handlers.click(event({href:'#mods'})); output('ui-tab');
handlers.click(event({href:'#mods',selected:true})); output();
handlers.click(event({key:'open-panel'})); output('ui-modal');
handlers.click(event()); output('ui-tap');
S.running=true; now+=400;
handlers.pointermove(event({key:'coop'}));
handlers.click(event());handlers.click(event({key:'open-panel'}));output();
S.running=false; S.uiSounds=false;now+=400;
handlers.pointermove(event({key:'coop'}));handlers.click(event());output();
S.uiSounds=true; S.uiSoundVolume=0;now+=400;
handlers.pointermove(event({key:'coop'}));handlers.click(event());output();
console.log('PASS audio cues: mouse-only eligible controls, throttling, no repeated same control, distinct tab/modal/tap, game/mute/volume guards');
