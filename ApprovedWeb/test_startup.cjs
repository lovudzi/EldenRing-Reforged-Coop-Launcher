const {readFileSync}=require('node:fs');
const {join}=require('node:path');
const assert=require('node:assert/strict');
const vm=require('node:vm');
const source=readFileSync(join(__dirname,'app.js'),'utf8');
const startup=source.slice(source.indexOf('let introShown='),source.indexOf('function themeSettings('));
const css=readFileSync(join(__dirname,'style.css'),'utf8');
const native=readFileSync(join(__dirname,'..','Source','MainForm.ApprovedUi.cs'),'utf8');
assert.match(css,/animation:intro-dissolve \.76s/);
assert.match(css,/\.startup-intro\{background:radial-gradient\(ellipse at center,var\(--scene-tone\),var\(--scene-crest\) 80%\)\}/);
assert.match(native,/"ui-tap","ui-startup","ui-volume"/);
assert.match(native,/if\(webReady&&config\.StartupAnimation&&!startupCuePlayed\)/);
function setup(state={},reduced=false){
 const listeners={},intro={hidden:true,addEventListener(key,cb){listeners[key]=cb;}};
 const posts=[],timers=[];
 const ctx=vm.createContext({
  S:{connected:true,startupAnimation:true,running:false,uiSounds:true,uiSoundVolume:28,...state},
  $:()=>intro,
  window:{matchMedia:()=>({matches:reduced}),setTimeout:(cb,ms)=>timers.push([cb,ms])},
  send:(...args)=>posts.push(args)
 });
 vm.runInContext(startup,ctx);
 return {ctx,intro,posts,timers,listeners,show:()=>vm.runInContext('maybeShowIntro()',ctx)};
}
{
 const a=setup({startupAnimation:null});
 a.show();assert.equal(a.intro.hidden,true);
 a.ctx.S.startupAnimation=true;
 a.show();assert.equal(a.intro.hidden,false);
 assert.deepEqual(a.posts,[['ui-startup']]);
 a.listeners.animationend({target:{}});assert.equal(a.intro.hidden,false);
 a.listeners.animationend({target:a.intro});assert.equal(a.intro.hidden,true);
 a.show();assert.equal(a.intro.hidden,true);
 assert.equal(a.posts.length,1);
}
for(const state of [{startupAnimation:false},{running:true}]){
 const a=setup(state);a.show();assert.equal(a.intro.hidden,true);assert.equal(a.posts.length,0);
}
{
 const a=setup({},true);a.show();assert.equal(a.intro.hidden,true);assert.equal(a.posts.length,0);
}
for(const state of [{uiSounds:false},{uiSoundVolume:0}]){
 const a=setup(state);a.show();assert.equal(a.intro.hidden,false);assert.equal(a.posts.length,0);
 assert.equal(a.timers[0][1],820);a.timers[0][0]();assert.equal(a.intro.hidden,true);
}
console.log('PASS startup: once per load, native audio request only when enabled, reduced motion, game/mute/volume guards, completion/fallback.');
