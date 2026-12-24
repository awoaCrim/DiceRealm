// What a fight (or a whole adventure) is remembered for: who hit hardest, who the dice hated, the blow that ended it and the
// thing nobody would have bet on. Read from the server's own records; the card is made to be photographed.
import {h} from '../dom.js';
import {activityResultItems,recordedCheckParts} from '../combat-log.js';
import {art,hasArt} from './art.js';

// The chance a d20 had of reaching what it needed.
export function odds(need,mode='normal',{critical=false}={}){
  const one=Math.max(critical?.05:0,Math.min(critical?.95:1,(21-need)/20));
  return mode==='advantage'?1-(1-one)**2:mode==='disadvantage'?one**2:one;
}
const DOING=/^(attack|opportunity_attack|turn|monster_action|combat\.)/;
// members: actor id → name. The records in order; hit points lost by a foe are credited to whoever was acting.
export function highlights(entries,members,{fight=null}={}){
  const people=new Map([...members].map(([id,name])=>[id,{id,name,damage:0,best:0,kills:0,ones:0,twenties:0}]));
  const points=new Map();let doer='',last=null,odd=null,rolled=0;
  const unlikely=(p,chance,won,text)=>{const strange=won?1-chance:chance;if(strange>=.7&&(!odd||strange>odd.strange))odd={who:p.name,id:p.id,strange,won,chance,text};};
  for(const entry of [...entries].sort((a,b)=>a.sequence-b.sequence))for(const item of activityResultItems(entry)){
    const log=item.type==='combat'?item.entry:null,battle=log?.presentation?.combatId||'';
    if(fight&&battle!==fight)continue;
    const check=log?log.check:item.check,p=people.get(log?log.actorId:entry.actorId);
    if(p&&check&&!check.automatic&&log?.kind!=='initiative'&&log?.kind!=='stealth'){
      const face=Number.isFinite(check.selected)?check.selected:check.rolls?.[0];rolled++;
      if(face===1)p.ones++;else if(face===20)p.twenties++;
      if(check.hasDc!==false&&check.dc>0){const parts=recordedCheckParts(check);unlikely(p,odds(check.dc-check.modifier,check.mode),!!check.success,parts.label);}
    }
    if(!log)continue;
    if(DOING.test(log.kind))doer=log.actorId;
    const a=log.attack;
    if(p&&a?.rolls?.length){
      rolled++;if(a.selected===1)p.ones++;else if(a.selected===20)p.twenties++;
      unlikely(p,odds(a.armorClass-a.modifier,a.mode,{critical:true}),!!a.hit,'攻击');
    }
    const units=log.presentation?.units;
    if(!units?.length){if(p&&a?.damage>0){p.damage+=a.damage;p.best=Math.max(p.best,a.damage);}continue;}
    for(const u of units){
      const key=battle+':'+u.id,was=points.get(key);points.set(key,u.hitPoints);
      const lost=(was??u.hitPoints)-u.hitPoints,by=people.get(doer);
      if(lost<=0||!by||members.has(u.id))continue;
      by.damage+=lost;by.best=Math.max(by.best,lost);
      if(u.hitPoints<=0){by.kills++;last={who:by.name,id:by.id,damage:lost,round:log.round,foe:foeName(log.text)};}
    }
  }
  const top=(key,list=[...people.values()])=>list.reduce((a,b)=>b[key]>(a?.[key]||0)?b:a,null);
  return {people:[...people.values()],rolled,mvp:top('damage'),unlucky:top('ones'),last,odd};
}
// "路旁地精承受26点…" names who was struck.
const foeName=text=>/^(.{1,24}?)(?:承受|受到|死亡|降至)/.exec(text||'')?.[1]||'';
const percent=x=>Math.max(1,Math.round(x*100))+'%';

export function highlightCards(m){
  return [
    m.mvp&&{kind:'mvp',title:'输出 MVP',id:m.mvp.id,who:m.mvp.name,value:String(m.mvp.damage),unit:'点伤害'},
    m.last&&{kind:'last',title:'绝杀一击',id:m.last.id,who:m.last.who,value:String(m.last.damage),unit:m.last.foe?'终结'+m.last.foe:'点伤害'},
    m.odd&&{kind:m.odd.won?'odd':'fumble',title:'最离谱操作',id:m.odd.id,who:m.odd.who,value:percent(m.odd.chance),unit:m.odd.won?'的机会，'+m.odd.text+(m.odd.text==='攻击'?'命中了':'成了'):'能成的'+m.odd.text+(m.odd.text==='攻击'?'落空了':'砸了')},
    m.unlucky&&{kind:'fumble',title:'最非酋',id:m.unlucky.id,who:m.unlucky.name,value:String(m.unlucky.ones),unit:'次天然 1'}
  ].filter(Boolean);
}
// title: the fight's or the adventure's name; face: a party member's picture, or null.
export function highlightElement(m,{title='',sub='',face=()=>null,classOf=()=>''}={}){
  const cards=highlightCards(m);if(!cards.length)return null;
  return h('section.hl',{'aria-label':title+' 高光'},h('header.hl-head',{},h('h3',{},title),sub?h('p',{},sub):null),
    h('div.hl-cards',{},...cards.map(c=>h('article.hl-card',{'data-kind':c.kind},h('p.hl-title',{},c.title),
      h('span.hl-face',{'aria-hidden':'true'},face(c.id)?.cloneNode(true)||(hasArt('class',classOf(c.id))?art('class',classOf(c.id)):h('i',{},c.who.slice(0,1)))),
      h('b.hl-who',{},c.who),h('p.hl-value',{},h('strong',{},c.value),h('span',{},c.unit))))));
}
