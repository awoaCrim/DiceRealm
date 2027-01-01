// What a player who has looked away must not miss: a chime and a blinking tab when the table waits on them,
// what a teammate does for or to this seat said from their portrait (bubbles.js), and large words over the table for what
// changes the game (someone down, loot, a quest), each gone by itself.
import {h} from '../dom.js';
import {glyph} from '../glyphs.js';
import {icon} from '../icons.js';
import {chime} from './sfx.js';
import {partyModel,bookModel} from './model.js';
import {respondModel} from './combat.js';
import {ruleName,shownLabel} from '../rule-labels.js';
import {handedSince,handedText} from './hands.js';
import * as turn from './turn.js';

// What the table waits on this seat for, or null: `key` changes with every new occasion.
export function attention(t,{ask=null}={}){
  const s=t.snapshot,session=t.session,wait=respondModel(s);
  if(!turn.lifecycleAllowsActions(s))return null;
  if(s.pendingRoll&&s.pendingRoll.available!==false&&turn.canConfirmRoll(session,s))return {key:'roll:'+s.pendingRoll.id,text:'等你投掷：'+shownLabel(s.pendingRoll.label)};
  if(s.pendingIntent&&turn.matchesConfirmation(session,s,'intent',s.pendingIntent.id))return {key:'intent:'+s.pendingIntent.id+':'+(s.pendingIntent.question||''),text:'等你选择'};
  if(session?.phase==='needsAnswer')return {key:'ask:'+session.sessionId+':'+(session.question||''),text:'主持在问你'};
  if(ask)return {key:'consent:'+ask.intentId,text:'队友等你点头'};
  if(wait?.options.length)return {key:'wait:'+wait.key,text:'等你回应：'+wait.title};
  const c=s.combat;
  if(c?.status==='active'&&c.activeActorId===(s.party?.selfActorId??'player'))return {key:'turn:'+c.id+':'+(c.standard?.turnSerial??c.round),text:'轮到你了'};
  return null;
}

// What changed between two readings of the room that everyone should notice. by: the teammate it comes from, and say: how it
// reads in a bubble at their portrait; title and text stand in for it when they are nowhere in sight.
export function news(before,after){
  if(!before)return [];
  const out=[],quests=s=>new Map((s.world?.quests||[]).filter(q=>q?.title).map(q=>[q.id??q.title,q])),old=quests(before);
  for(const [id,q] of quests(after)){
    const was=old.get(id);
    if(q.status==='active'&&was?.status!=='active')out.push({sign:'flag',title:'新任务',text:q.title,to:'journal'});
    else if(q.status==='completed'&&was&&was.status!=='completed')out.push({sign:'flag',title:'任务完成',text:q.title,tone:'good',to:'journal'});
    else for(const o of q.objectives||[])if(o?.complete&&was?.objectives?.some(w=>w.text===o.text&&!w.complete))out.push({sign:'flag',title:'目标达成',text:o.text,tone:'good',to:'journal'});
  }
  // What the world will remember the party for (world memory, kind "deed").
  const known=new Set((before.worldMemory||[]).map(m=>m.id));
  for(const m of after.worldMemory||[])if(m.kind==='deed'&&!m.hidden&&m.visibility!=='host'&&!known.has(m.id))out.push({sign:'star',title:'世界会记得',text:m.name,tone:'good',to:'journal'});
  // A letter or a map handed over: the board has it.
  const kept=new Set((before.notes||[]).map(n=>n.id));
  for(const n of after.notes||[])if(n.kind==='handout'&&!kept.has(n.id))out.push({sign:n.mapId?'map':'letter',title:'收进手记',text:n.title,tone:'good',to:'board'});
  // Put into one's hands by a teammate: said where it can be looked at and given back.
  for(const x of handedSince(before,after)){
    const from=(after.party?.members||[]).find(m=>m.id===x.from)?.character?.name||'队友';
    out.push({sign:'gift',title:from+'递给你',text:handedText(x),by:x.from,say:'给你：'+handedText(x),nudge:true,tone:'good',to:'items',back:{operation:'give',to:x.from,...(x.cp?{cp:x.cp}:{itemId:x.itemId,quantity:x.quantity})}});
  }
  // While the table gathers, whoever was to begin may leave, and it falls to the next.
  const begins=s=>s.opening?.needed===true&&s.opening.captain||'';
  if(begins(before)&&begins(after)&&begins(before)!==begins(after)){
    const to=begins(after);out.push({sign:'crown',title:to===after.party?.selfActorId?'现在由你开始':'现在由'+((after.party?.members||[]).find(m=>m.id===to)?.character?.name||'队友')+'开始',to:'party'});
  }
  const people=s=>new Map(partyModel(s).filter(m=>!m.foe).map(m=>[m.id,m])),then=people(before);
  const seats=s=>new Map((s.party?.members||[]).filter(m=>m?.role==='player'&&!m.revoked&&m.character&&m.id!==s.party?.selfActorId).map(m=>[m.id,m])),seated=seats(before);
  for(const m of seats(after).values()){
    const was=seated.get(m.id),name=m.character.name;
    if(!was)out.push({sign:'person',title:name+'加入了队伍',by:m.id,say:'我来了',tone:'good',to:'party'});
    else if(m.online===true&&was.online===false)out.push({sign:'person',title:name+'回来了',by:m.id,say:'我回来了',tone:'good',to:'party'});
    else if(m.online===false&&was.online===true)out.push({sign:'person',title:name+'掉线了',by:m.id,say:name+'掉线了',told:true,to:'party'});
    if(was&&m.character.level>was.character.level)out.push({sign:'star',title:name+'升到 '+m.character.level+' 级',by:m.id,say:'我 '+m.character.level+' 级了！',tone:'good',to:'party'});
  }
  for(const m of seated.values())if(!seats(after).has(m.id))out.push({sign:'person',title:m.character.name+'离开了队伍',to:'party'});
  for(const m of people(after).values()){
    const was=then.get(m.id);if(!was)continue;
    const dead=m.health==='死亡',down=x=>x.health==='倒地',name=m.self?'你':m.name;
    if(dead&&was.health!=='死亡')out.push({sign:'skull',title:name+'死了',tone:'bad',to:'events'});
    else if(!dead&&down(m)&&!down(was))out.push({sign:'heart',title:name+'倒下了',tone:'bad',to:'events'});
    else if(!down(m)&&!dead&&(down(was)||was.health==='死亡'))out.push({sign:'heart',title:name+'醒过来了',tone:'good',to:'events'});
  }
  const mine=s=>s.character||{},had=mine(before),has=mine(after),gone=(has.conditions||[]).includes('Dead')||(has.conditions||[]).includes('Unconscious');
  if(!gone){
    const fresh=(has.conditions||[]).filter(c=>!(had.conditions||[]).includes(c));
    if(fresh.length)out.push({sign:'spark',title:'你陷入'+fresh.map(ruleName).join('、'),tone:'bad',to:'character'});
  }
  if(had.concentration&&!has.concentration)out.push({sign:'focus',title:'专注中断',text:ruleName(had.concentration.spellName||had.concentration.spellId),tone:'bad',to:'events'});
  if(bookModel(after).levelUp&&!bookModel(before).levelUp)out.push({sign:'star',title:'可以升级了',tone:'good',to:'character'});
  return out;
}

export function createAlerts({onOpen,onBack=()=>{},say=()=>false}){
  const element=h('div.pl-news',{role:'status','aria-live':'polite'});
  let key='',due='',title='',blink=0;
  const away=()=>document.hidden||!document.hasFocus();
  function rest(){clearInterval(blink);blink=0;if(title){document.title=title;title='';}}
  function call(text){
    chime();
    if(!away())return;
    rest();title=document.title;let on=false;
    const flip=()=>{on=!on;document.title=on?'● '+text:title;};
    flip();blink=setInterval(flip,1000);
  }
  const back=()=>{if(!away())rest();};
  document.addEventListener('visibilitychange',back);globalThis.addEventListener?.('focus',back);
  const tell=x=>x.by&&say(x.by,x.say,{ms:8000,sign:x.nudge?x.sign:'',told:!!x.told,act:x.back?{label:'退回',run:()=>onBack(x.back)}:null})||show(x);
  // One plate per piece of news; it stays while the pointer rests on it, and pressing it opens what it is about.
  function show({sign,title:head,text='',tone='',to='',back=null}){
    let timer=0;
    const close=()=>{clearTimeout(timer);plate.remove();},later=()=>{clearTimeout(timer);timer=setTimeout(close,7000);};
    const plate=h('div.pl-news-plate',{'data-tone':tone,onpointerenter:()=>clearTimeout(timer),onpointerleave:later},
      h('button.pl-news-open',{type:'button',onclick:()=>{close();if(to)onOpen(to);}},glyph(sign),h('b',{},head),text?h('span',{},text):null),
      back?h('button.pl-news-act',{type:'button',onclick:()=>{close();onBack(back);}},'退回'):null,
      h('button.pl-news-close',{type:'button','aria-label':'关闭',onclick:close},icon('x')));
    element.append(plate);for(const old of [...element.children].filter(p=>p!==lost).slice(0,-4))old.remove();
    later();
  }
  // Cut off from the table: said for as long as it lasts, once it has lasted a moment.
  let off=0,lost=null;
  function cut(on){
    if(on===!!(off||lost))return;
    clearTimeout(off);off=0;lost?.remove();lost=null;
    if(on)off=setTimeout(()=>{off=0;lost=h('div.pl-news-plate',{'data-tone':'bad'},h('div.pl-news-open',{},glyph('chain'),h('b',{},'连接中断'),h('span',{},'正在重试…')));element.prepend(lost);},3000);
  }
  return {element,cut,
    // Said once for each occasion; when it has passed the tab goes quiet.
    wait(next){due=next?.text||'';if((next?.key||'')===key)return;key=next?.key||'';next?call(next.text):rest();},
    // A teammate has pressed the bell: rung again, with what they wait for.
    called(id,name){call(due||name+'在等你');tell({sign:'bell',title:name+'在等你',text:due,by:id,say:due||'在等你',nudge:true});},
    // The others would rather go on: said to the one they wait for while there is still time to act.
    hurried({by,name,votes,need}){const how=need>1?'（'+votes+'/'+need+'）':'';call(name+'想先往下走'+how);tell({sign:'bell',title:name+'想先往下走'+how,text:due,by,say:'先往下走吧'+how,nudge:true,tone:'bad'});},
    show:items=>items.forEach(tell),
    dispose(){rest();cut(false);document.removeEventListener('visibilitychange',back);globalThis.removeEventListener?.('focus',back);}};
}
