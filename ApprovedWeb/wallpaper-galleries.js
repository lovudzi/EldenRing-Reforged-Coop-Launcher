/* Local wallpaper collection; storage contains only personal palette indices. */
(() => {
 'use strict';
 const names=Object.freeze([
  'Крепость над озером','Игла в песках','Тихие руины','Мост над плато','Береговой маяк','Древо на холме',
  'Ворота в горах','Камень у воды','Утонувшие арки','Мельница на склоне','Прибрежная крепость','Одинокий шпиль',
  'Ворота Пустоши','Древо над заводью','Камни на гребне','Маяк у перевала','Арки над долиной','Каменный мост',
  'Обелиск плато','Мельница на утёсе'
 ]);
 const family=phase=>phase==='night'||phase==='evening'?'night':'light';
 const memory={}, choices={};
 const key=(group,type)=>'erlauncher.wall271.'+group+'.'+type;
 const read=(group,type)=>{
  try{return window.localStorage.getItem(key(group,type));}catch{return null;}
 };
 const save=(group,type,value)=>{
  try{window.localStorage.setItem(key(group,type),String(value));}catch{}
 };
 const valid=x=>typeof x==='string'&&/^(0[1-9]|1\d|20)$/.test(x);
 const make=i=>String(i).padStart(2,'0');
 function value(phase){
  const group=family(phase), stored=choices[group]??read(group,'mode');
  return stored==='original'||valid(stored)?stored:'random';
 }
 function pick(phase){
  const group=family(phase), mode=value(phase);
  if(mode==='original')return null;
  let index=mode;
  if(mode==='random'){
   index=memory[group];
   if(!index){
    const previous=read(group,'last'), old=valid(previous)?Number(previous):0;
    let n=1+Math.floor(Math.random()*(names.length-(old?1:0)));
    if(old&&n>=old)n++;
    index=make(n);
    memory[group]=index;save(group,'last',index);
   }
  }
  return {file:'w271-'+group+'-'+index+'.webp',label:names[Number(index)-1],index};
 }
 function select(phase,mode){
  if(mode!=='random'&&mode!=='original'&&!valid(mode))return false;
  const group=family(phase);
  if(mode==='random'&&value(phase)!=='random')delete memory[group];
  choices[group]=mode;save(group,'mode',mode);
  return true;
 }
 function next(phase){
  const group=family(phase), mode=value(phase);
  const old=mode==='original'?0:Number(pick(phase).index);
  const index=make(1+old%names.length);
  if(mode==='random'){
   memory[group]=index;save(group,'last',index);
  }else{
   select(phase,index);
  }
  return pick(phase);
 }
 window.WallpaperGallery=Object.freeze({family,names,value,pick,select,next});
})();
