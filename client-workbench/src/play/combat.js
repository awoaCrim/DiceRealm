// Combat on the player page (visual-v3 §3, §5): the turn budget and action buttons above the input.
// The server owns every rule. Buttons, cells and targets come only from the snapshot's action list
// (availableActions is the whitelist; actionOptions adds prices and the reasons a choice is closed),
// and a choice is sent as its kind/target, never as client-computed movement or damage.
import {h} from '../dom.js';
import {icon} from '../icons.js';
import {actionLabel} from '../rule-labels.js';
import {detailLines,playerText,costText,noteText,spellSummary,payText} from './wording.js';
import {art,hasArt} from './art.js';
import {createPop} from './pop.js';
import {nameUnits} from './units.js';

// Unity sent these without a review step; everything else shows its price first. A death save and
// the final missile cast only open the server's own consent card, which states the cost.
const DIRECT=new Set(['combat.move','combat.attack','combat.dodge','combat.dash','combat.disengage','combat.end_turn',
  'combat.death_save','combat.missile_cast']);
const NAMES={'combat.attack':'攻击','combat.cast':'施法','combat.dodge':'闪避','combat.dash':'疾走','combat.disengage':'撤离',
  'combat.second_wind':'回气','combat.action_surge':'动作如潮','combat.haste':'加速','combat.react':'反应','combat.stand':'起身','combat.search':'搜寻',
  'combat.pick_up':'拾取','combat.switch':'换装','combat.retreat':'撤退','combat.stabilize':'稳定伤者','combat.death_save':'死亡豁免',
  'combat.concentration_save':'专注豁免','combat.concentration_end':'结束专注','combat.area_save':'区域豁免',
  'combat.missile_allocate':'分配飞弹','combat.missile_cast':'施放飞弹','combat.quick_dash':'疾走',
  'combat.end_turn':'结束回合','combat.rage':'狂暴','combat.reckless':'鲁莽攻击','combat.unarmed':'徒手','combat.shove':'推搡擒抱','combat.topple':'推倒杂物','combat.offhand':'副手攻击',
  'combat.cleave':'横扫','combat.martial_arts':'武艺徒手','combat.flurry':'疾风连击','combat.patient_defense':'坚韧防御','combat.step_of_the_wind':'疾风步',
  'combat.cunning':'灵巧动作','combat.steady_aim':'稳定瞄准','combat.lay_on_hands':'圣疗','combat.healing_hands':'治愈之手','combat.potion':'药水','combat.help':'协助',
  'combat.innate_sorcery':'先天术法','combat.adrenaline_rush':'肾上腺激涌','combat.escape':'挣脱','combat.inspire':'诗人激励','combat.channel':'引导神力',
  'combat.hide':'躲藏','combat.ready':'准备攻击','combat.maneuver':'战技'};

const WAITS={reaction:'反应',opportunity:'借机攻击',death:'死亡豁免',concentration:'专注豁免','area-save':'区域豁免',
  'missile-allocation':'分配魔法飞弹',strike:'命中',readied:'准备好的攻击'};

// The wait the battle holds for this seat (a reaction, save or missile allocation), often in someone
// else's turn, with the choices that answer it. `key` names it so the card opens by itself only once.
export function respondModel(s){
  const combat=s?.combat,wait=combat?.status==='active'?combat.standard?.wait:null;
  if(!wait||wait.actorId!==(s.party?.selfActorId??'player'))return null;
  const options=combatView(s).groups.filter(g=>g.kind!=='combat.end_turn').flatMap(g=>g.options);
  return {key:[combat.id,combat.standard.turnSerial,wait.kind,wait.targetId].join(':'),title:wait.kind==='strike'&&/重击/.test(wait.description||'')?'重击':WAITS[wait.kind]||'需要你回应',
    why:playerText(wait.description),options};
}

// The snapshot's choices that `keep` selects. One is open only if whitelisted and the server gave no
// reason against it; a closed one keeps that reason.
export function offeredChoices(s,keep){
  const allowed=new Set((s?.availableActions||[]).map(a=>a.kind+'\n'+a.target));
  const listed=s?.actionOptions?.length?s.actionOptions:s?.availableActions||[];
  // A choice aimed at one of several of a name says which, as the map and the turn order do.
  const units=s?.combat?.status==='active'?s.combat.units||[]:[],named=nameUnits(units);
  const which=a=>{const unit=units.find(u=>u.id===(a.aim||(a.kind==='combat.attack'?a.target:''))),name=unit&&named.get(unit.id).name;
    if(!name||name===unit.name)return a;
    const say=text=>typeof text==='string'?text.replace(unit.name,()=>name):text;
    return {...a,label:say(a.label),details:a.details?{...a.details,targetLabel:say(a.details.targetLabel)}:a.details};};
  return listed.filter(a=>a?.kind&&keep(a)).map(which).map(a=>{
    const reason=a.details?.unavailableReason||'';
    const available=allowed.has(a.kind+'\n'+a.target)&&!reason;
    return {kind:a.kind,target:a.target||'',label:actionLabel(a.label)||NAMES[a.kind]||a.kind,details:a.details||null,area:a.area||null,aim:a.aim||null,subject:a.subject||null,hitWhy:a.hitWhy||'',edge:a.edge||'',edgeWhy:a.edgeWhy||'',damage:a.damage||'',path:a.path||null,hitChance:a.hitChance??null,available,
      reason:available?'':reason||'当前不可用'};
  });
}

export function combatView(s){
  const combat=s?.combat;
  if(combat?.status!=='active')return null;
  const self=s.party?.selfActorId??'player';
  // Acting for an absent teammate is the status bar's, not one of this seat's own moves.
  const options=offeredChoices(s,a=>a.kind.startsWith('combat.')&&!['combat.start','combat.cover'].includes(a.kind));
  const moves=new Map(options.filter(o=>o.kind==='combat.move').map(o=>[o.target,o]));
  const attacks=new Map();
  for(const o of options.filter(o=>o.kind==='combat.attack'))attacks.set(o.target,[...(attacks.get(o.target)||[]),o]);
  const groups=[];
  for(const o of options){
    if(o.kind==='combat.move')continue;
    let group=groups.find(g=>g.kind===o.kind);
    if(!group)groups.push(group={kind:o.kind,options:[]});
    group.options.push(o);
  }
  for(const group of groups){
    const open=group.options.filter(o=>o.available);
    group.name=NAMES[group.kind]||(group.options.length===1?group.options[0].label:group.kind);
    group.available=open.length>0;
    group.reason=group.available?'':group.options[0].reason;
    // One open choice of a plain kind goes straight to the server; the rest open the review card.
    group.direct=DIRECT.has(group.kind)&&group.kind!=='combat.attack'&&open.length===1&&group.options.length===1;
  }
  const order=kind=>kind==='combat.attack'?0:kind==='combat.end_turn'?2:1;
  groups.sort((a,b)=>order(a.kind)-order(b.kind));
  const unit=(combat.units||[]).find(u=>u.id===self)||null;
  return {combat,self,unit,mine:combat.activeActorId===self,moves,attacks,groups,layout:combat.boardLayout||null,focus:s.character?.concentration?.spellId||''};
}

// An area spell that can land on many cells (Acid Splash) is listed once and its centre is picked on
// the map; the picked centre then opens its own card with the server's note. The server builds such a
// label as "<spell> / <targetLabel>（<source>）", so dropping the target part names the spell.
// A spell aimed at one creature is listed once as well when it has several, and the creature is picked on the map.
export function reviewEntries(options){
  // An aimed spell is one pick whatever pays for it (the slot is chosen after the target); a placed
  // shape keeps one pick per source, its centres being that source's.
  const key=o=>{
    const named=o.details?.targetLabel;if(!(o.area||o.aim)||!named)return '';
    const cut=[named,actionLabel(named)].find(t=>o.label.includes(' / '+t));
    return !cut?'':o.aim?o.label.replace(' / '+cut,'').replace(/（[^（]*）$/,''):o.label.replace(' / '+cut,'');
  };
  const count=new Map();
  for(const o of options){const k=key(o);if(k)count.set(k,(count.get(k)||0)+1);}
  const entries=[];
  for(const o of options){
    const k=key(o);
    // A placed shape is always picked on the map, so its cells are seen before anything is spent.
    if(!k||count.get(k)<2&&!o.area?.cells){entries.push(o);continue;}
    let entry=entries.find(e=>e.pick&&e.label===k);
    if(!entry)entries.push(entry={kind:o.kind,target:'',label:k,pick:true,aim:!!o.aim,subject:o.subject||null,options:[]});
    entry.options.push(o);
  }
  for(const e of entries.filter(e=>e.pick)){
    // A place is counted once however many slots could pay for it.
    const open=new Set(e.options.filter(o=>o.available).map(o=>o.area?o.area.x+','+o.area.y:o.target)).size;
    e.available=open>0;e.reason=open?'':e.options[0].reason;
    // An aimed spell is cast on the creature clicked, so its effect is read here; a centre opens its own card.
    e.details={targetLabel:e.aim?'在地图上选择目标（'+open+' 个可选）':'在地图上选择位置（'+open+' 处可选）',cost:e.options[0].details?.cost||'',
      ...(e.aim?{range:e.options[0].details?.range||'',note:e.options[0].details?.note||''}:{})};
  }
  return entries;
}

// An action used on a creature (shove, help, lay on hands) that can reach more than one is picked on
// the map like an attack; the card after the click holds only that creature's choices. Spells have their own pick.
export function groupPick(group){
  const aims=new Set((group?.options||[]).map(o=>o.aim||''));
  if(!group||group.kind==='combat.cast'||group.kind==='combat.missile_cast'||aims.has('')||aims.size<2)return null;
  return {kind:group.kind,label:group.name,pick:true,aim:true,whole:true,available:group.options.some(o=>o.available),options:group.options};
}
// The card for one creature's choices: its name joins the title, and leaves each choice's label.
export function aimedCard(title,options){
  const target=options[0]?.details?.targetLabel||'';
  if(!target||!options.every(o=>o.aim&&o.aim===options[0].aim))return {title,options};
  return {title:title+' · '+target,options:options.map(o=>({...o,label:o.label.replace(' / '+target,''),details:o.details&&{...o.details,targetLabel:''}}))};
}

// One spell's choices as the spell card reads them: where it lands (each target once) and what pays for
// it (each slot level or free use once); the choice sent is the one at that target paid that way.
// `summary` is the spell on one line. Map picks (an aimed or placed spell) are not concrete choices.
export function spellCard(name,options){
  const parse=o=>{
    const [cast,...rest]=String(o.details?.cost||'').split(/[;；]/);
    return {where:String(o.label).split(' / ').slice(1).join(' / ').replace(/（[^（]*）$/,'').trim(),pay:payText(rest.join('；')),cast};
  };
  const levels=[],targets=[];
  for(const o of options){
    const {where,pay}=parse(o);
    if(!levels.includes(pay))levels.push(pay);
    let target=targets.find(t=>t.label===where);
    if(!target)targets.push(target={label:where,by:new Map()});
    if(!target.by.has(pay)||o.available&&!target.by.get(pay).available)target.by.set(pay,o);
  }
  const first=options.find(o=>o.available)||options[0];
  const level=levels.find(l=>targets.some(t=>t.by.get(l)?.available))||levels[0];
  return {kind:'spell',title:name,subject:first?.subject||null,summary:spellSummary(first?.details?.note,first?parse(first).cast:''),levels,level,targets};
}

// The review card's lines for one choice, in the player's words (wording.js), and why it is closed.
export const optionLines=o=>[...detailLines(o.label,o.details),...(o.available||!o.reason?[]:[o.reason])];
// A card's lines once each: what every server choice shares (a common note) goes under the title, not
// under each choice. The page's own helper (click targets on the map) has no say in it; an area spell
// grouped for a pick on the map is a real choice and does. A line repeating the card's own
// explanation is dropped.
export function cardLines(options,why=''){
  const lines=options.map(optionLines),server=lines.filter((list,i)=>!options[i].pick||options[i].options);
  const shared=server.length>1?server[0].filter(text=>text!==why&&server.every(list=>list.includes(text))):[];
  return {shared,each:lines.map(list=>list.filter(text=>text!==why&&!shared.includes(text)))};
}

// The 2024 conditions that include Incapacitated (the server's StandardCombatEngine.Incapacitated).
const INCAPACITATING=new Set(['Unconscious','Incapacitated','Paralyzed','Stunned','Petrified']);
const actIcons={'combat.attack':'target','combat.cast':'wand','combat.dodge':'shield','combat.dash':'run','combat.quick_dash':'run','combat.disengage':'walk',
  'combat.end_turn':'hourglass','combat.second_wind':'heart','combat.action_surge':'bolt','combat.haste':'bolt','combat.stand':'chevron-up','combat.stabilize':'heart','combat.pick_up':'hand','combat.switch':'hand','combat.search':'search','combat.death_save':'heart',
  'combat.rage':'fire','combat.reckless':'fire','combat.unarmed':'hand','combat.shove':'hand','combat.topple':'hand','combat.offhand':'target','combat.cleave':'target','combat.martial_arts':'hand',
  'combat.flurry':'bolt','combat.patient_defense':'shield','combat.step_of_the_wind':'run','combat.cunning':'run','combat.steady_aim':'target','combat.lay_on_hands':'heart',
  'combat.healing_hands':'heart','combat.potion':'heart','combat.help':'users','combat.innate_sorcery':'sparkles','combat.adrenaline_rush':'bolt','combat.escape':'hand','combat.inspire':'sparkles','combat.channel':'sparkles',
  'combat.hide':'eye','combat.ready':'hourglass','combat.maneuver':'sparkles'};
// The illustrated picture (art/action) for each kind of action, in the same drawn style as the spells and
// weapons, so the whole bar reads as one set; the line icons above are only a fallback.
const ACT_ART={'combat.attack':'attack','combat.offhand':'attack','combat.cleave':'attack','combat.unarmed':'martial-arts','combat.martial_arts':'martial-arts',
  'combat.shove':'shove','combat.topple':'topple','combat.escape':'escape','combat.dodge':'dodge','combat.dash':'dash','combat.quick_dash':'dash','combat.disengage':'disengage',
  'combat.second_wind':'second-wind','combat.action_surge':'action-surge','combat.haste':'dash','combat.search':'search','combat.help':'help','combat.rage':'rage','combat.reckless':'reckless-attack',
  'combat.flurry':'flurry-of-blows','combat.patient_defense':'patient-defense','combat.step_of_the_wind':'step-of-the-wind','combat.cunning':'cunning-action',
  'combat.steady_aim':'steady-aim','combat.lay_on_hands':'lay-on-hands','combat.healing_hands':'healing-hands','combat.innate_sorcery':'innate-sorcery',
  'combat.adrenaline_rush':'adrenaline-rush','combat.inspire':'bardic-inspiration','combat.channel':'channel-divinity-cleric','combat.cast':'magic','combat.missile_cast':'magic','combat.concentration_end':'end-concentration',
  'combat.hide':'hide','combat.ready':'ready','combat.maneuver':'bardic-inspiration',
  'combat.retreat':'retreat','combat.react':'opportunity-attack',
  'combat.stabilize':'stabilize','combat.death_save':'death-save','combat.stand':'stand','combat.pick_up':'pick-up','combat.switch':'switch','combat.potion':'potion'};
function slotFace(group){
  if(group.picture&&group.subject&&hasArt(group.picture,group.subject))return art(group.picture,group.subject);
  const name=ACT_ART[group.kind];
  return name&&hasArt('action',name)?art('action',name):icon(actIcons[group.kind]||'sparkles');
}
// Advantage or Disadvantage on an attack before it is made: the word and what gives it ("劣势：中毒").
export const EDGES={advantage:'优势',disadvantage:'劣势'};
export const edgeText=o=>o?.edgeWhy?(EDGES[o.edge]?EDGES[o.edge]+'：':'')+o.edgeWhy:EDGES[o?.edge]||'';
// The edge every one of these open attacks would be made with, '' when they differ.
export function sharedEdge(options){
  const open=(options||[]).filter(o=>o.available&&o.hitChance!=null),edge=open[0]?.edge||'';
  return open.every(o=>o.edge===edge)?edge:'';
}
// Which part of the turn a group is paid with, read from the server's own price.
export function economy(group){
  const cost=(group.options.find(o=>o.available)||group.options[0])?.details?.cost||'';
  return /附赠/.test(cost)?'bonus':/动作/.test(cost)&&!/不消耗动作|免费/.test(cost)?'action':'other';
}
// What the hover card over an action button says: its price, reach and effect when every choice shares
// them, otherwise the choices themselves, and why it is closed.
export function actionHint(group){
  // A spell's slot says what the spell does, once; where it lands and what pays are chosen on its card.
  const options=group.options,first=options.find(o=>o.available)||options[0]||{};
  // What gives the edge, when it is the same against every target.
  const whys=[...new Set(options.filter(o=>o.available&&o.edge).map(edgeText))],edge=sharedEdge(options)&&whys.length===1?[EDGES[first.edge],first.edgeWhy]:null;
  if(group.spell)return {name:group.name,rows:[edge].filter(Boolean),note:spellCard(group.name,group.options).summary,choices:[],more:0,hint:'',reason:group.available?'':group.reason};
  const same=key=>options.every(o=>(o.details?.[key]||'')===(first.details?.[key]||''));
  const cost=same('cost')?costText(first.details?.cost):'',note=same('note')?noteText(first.details?.note):'';
  const range=same('range')&&!/标准2024模式/.test(first.details?.range||'')?playerText(first.details?.range):'';
  const attack=group.kind==='combat.attack',entries=options.length>1&&!attack?reviewEntries(options).map(o=>o.label):[];
  return {name:attack&&group.weapon?group.name+' · '+group.weapon:group.name,rows:[cost&&['消耗',cost],range&&['距离',range],edge].filter(Boolean),note,
    choices:entries.slice(0,6),more:Math.max(0,entries.length-6),
    hint:attack&&group.available?'再点地图上的敌人（Esc 取消），也可以直接点敌人':'',reason:group.available?'':group.reason};
}
// What the turn still holds when the player ends it: an unspent action or bonus action that something
// on offer could use. Ending the turn then asks first.
export function unusedTurn(view){
  const unit=view?.unit;if(!view?.mine||!unit)return [];
  // Casting again the spell one already concentrates on is no use left in the turn.
  const again=(g,o)=>g.kind==='combat.cast'&&!!view.focus&&base(o.label).toLowerCase().replace(/[^a-z0-9]+/g,'-')===view.focus;
  // A Nick off-hand attack belongs to the Attack action: it is named as itself, not as the bonus action it spares.
  const extra=o=>/不消耗附赠/.test(o.details?.cost||'');
  const open=id=>view.groups.some(g=>!['combat.end_turn','combat.react'].includes(g.kind)&&g.options.some(o=>o.available&&!again(g,o)&&(id==='extra'?extra(o):!extra(o)&&economy({options:[o]})===id)));
  return [unit.actionAvailable&&open('action')?'动作':'',unit.bonusActionAvailable&&open('bonus')?'附赠动作':'',open('extra')?'副手攻击':''].filter(Boolean);
}
// The hotbar's slots: a weapon attack under its weapon's name and picture, each spell on its own slot
// (its choices are its targets), everything else as the server groups it.
const base=label=>String(label||'').split(' / ')[0].replace(/（[^（]*）$/,'').trim();
const slotKey=g=>g.kind+':'+(g.spell||'');
// `seen` (slots in the order first shown) grows with the new ones; those not offered now stay, closed.
export function keep(seen,now,reason){
  const current=new Map(now.map(g=>[slotKey(g),g]));
  let at=0;
  for(const g of now){
    const i=seen.findIndex(s=>slotKey(s)===slotKey(g));
    if(i<0)seen.splice(at++,0,g);else{seen[i]=g;at=i+1;}
    while(at<seen.length&&!current.has(slotKey(seen[at])))at++;
  }
  return seen.map(g=>current.get(slotKey(g))||{...g,options:[],available:false,reason,direct:false});
}
export function slots(groups){
  const out=[];
  for(const g of groups){
    if(g.kind==='combat.cast'&&g.options.some(o=>o.subject)){
      const bySpell=new Map();
      for(const o of g.options){const k=o.subject||base(o.label);if(!bySpell.has(k))bySpell.set(k,[]);bySpell.get(k).push(o);}
      for(const [k,options] of bySpell){
        const open=options.filter(o=>o.available);
        out.push({...g,name:base(options[0].label),options,subject:options[0].subject||null,picture:'spell',available:open.length>0,reason:open.length?'':options[0].reason,direct:false,spell:k});
      }
      continue;
    }
    // Attacking is always 「攻击」 with the weapon in hand as its picture; the target is clicked on the map.
    if(g.kind==='combat.attack'){
      const plain=g.options.find(o=>!o.target.startsWith('mastery/'))||g.options[0];
      out.push({...g,name:NAMES['combat.attack'],weapon:plain?base(plain.label):g.weapon||'',subject:plain?.subject||g.subject||null,picture:'equipment'});continue;
    }
    out.push({...g,subject:g.options.find(o=>o.subject)?.subject||null,picture:g.kind==='combat.potion'?'equipment':null});
  }
  return out;
}
// The hotbar's geometry: a slot is 56px (its picture, its name under it) with a 4px gap; a page arrow is
// 24px; the end-of-turn key is 64px, 12px beside them. The bar's own frame and padding take 44px.
const GAP=4,PITCH=56+GAP,PAGE=24,END=64;
export function createCombatBar({onGroup,onAid}){
  const budget=h('div.pl-budget');
  const buttons=h('div.pl-acts.pl-hotbar');
  // One row of slots: as many whole slots as the bar's room holds, paged left and right (the arrows, or
  // the wheel over the row) when there are more. `fit` tells the bar its room (the map window's width).
  const page=dir=>buttons.scrollBy({left:dir*(buttons.clientWidth+GAP),behavior:'smooth'});
  const prev=h('button.pl-hot-page',{type:'button','aria-label':'上一页',title:'上一页',hidden:true,onclick:()=>page(-1)},icon('chevron-left'));
  const next=h('button.pl-hot-page',{type:'button','aria-label':'下一页',title:'下一页',hidden:true,onclick:()=>page(1)},icon('chevron-right'));
  // Ending the turn is the bar's one large key, at its right end beside the whole of it.
  const endSlot=h('div.pl-end-slot',{hidden:true});
  const element=h('div.pl-combat',{hidden:true,'aria-label':'战斗行动'},budget,h('div.pl-hot-line',{},prev,buttons,next),endSlot);
  const pop=createPop(element);
  let room=0;
  function edges(){prev.disabled=buttons.scrollLeft<=1;next.disabled=buttons.scrollLeft+buttons.clientWidth>=buttons.scrollWidth-1;}
  function fit(){
    const count=buttons.querySelectorAll('.pl-slot').length;
    if(!room||!count)return;
    const free=room-44-(endSlot.hidden?0:END+12),paged=count*PITCH-GAP>free;
    const shown=Math.max(1,Math.floor((free-(paged?2*(PAGE+GAP):0)+GAP)/PITCH));
    buttons.style.width=paged?shown*PITCH-GAP+'px':'';
    prev.hidden=next.hidden=!paged;edges();
  }
  element.addEventListener('fit',event=>{room=event.detail;fit();});
  buttons.addEventListener('scroll',edges,{passive:true});
  buttons.addEventListener('wheel',event=>{
    if(prev.hidden)return;
    event.preventDefault();event.stopPropagation();
    buttons.scrollBy({left:event.deltaY||event.deltaX});
  },{passive:false});
  function hint(group){
    const t=actionHint(group);
    return [h('p.pl-hc-name',{},t.name),
      t.rows.length?h('dl.pl-hc-rows',{},...t.rows.flatMap(([k,v])=>[h('dt',{},k),h('dd',{},v)])):null,
      t.note?h('p.pl-hc-text',{},t.note):null,
      t.choices.length?h('ul.pl-hc-list',{},...t.choices.map(c=>h('li',{},c)),t.more?h('li.pl-hc-more',{},'另有 '+t.more+' 项'):null):null,
      t.hint?h('p.pl-hc-hint',{},t.hint):null,
      t.reason?h('p.pl-hc-reason',{},t.reason):null];
  }
  let key='';
  // What the turn still holds, each with its own gem (a circle, a triangle, a diamond; a bar for the feet): lit until spent.
  function chip(kind,label,open,text=''){
    return h('span.pl-chip'+(open?'':'.is-spent'),{'data-kind':kind},h('i.pl-gem',{'aria-hidden':'true'}),h('b',{},label),text?h('span',{},text):null,open?null:h('span.sr-only',{},'已用'));
  }
  let lastWeapon={};
  // On one's own turn every slot this battle has shown keeps its place, closed while it has no use,
  // so the buttons never move under the cursor as targets come into reach or go.
  let steadyFor='',steady={action:[],bonus:[],other:[]};
  function update(view,{busy=false,targeting=false,picking=false,aids=[],armed=new Set()}={}){
    const unit=view?.unit,show=!!view&&(view.mine||view.groups.length>0);
    element.hidden=!show;
    if(!show){key='';return;}
    const next=JSON.stringify([unit&&[unit.movementRemaining,unit.speed,unit.actionAvailable,unit.bonusActionAvailable,unit.reactionAvailable],
      view.groups.map(g=>[g.kind,g.name,g.available,g.reason,g.options.length,g.options.map(o=>o.edge+o.edgeWhy).join()]),busy,targeting,picking,view.mine,aids.map(a=>[a.id,armed.has(a.id)])]);
    if(next===key)return;
    key=next;
    const end=view.groups.find(g=>g.kind==='combat.end_turn');
    const rows={action:[],bonus:[],other:[]};
    // Answers to a wait live on its card (the status line reopens it), not among the turn's actions.
    for(const g of view.groups)if(g!==end&&g.kind!=='combat.react')rows[g.kind==='combat.attack'?'action':economy(g)].push(g);
    // An incapacitated creature takes no actions or reactions at all, whatever its turn has left.
    const able=!(unit?.standard?.conditions||[]).some(s=>INCAPACITATING.has(s));
    // 「攻击」 always heads the seat's own turn, closed with the reason when nothing can be attacked.
    // It keeps the picture of the weapon last offered.
    const offered=rows.action.find(g=>g.kind==='combat.attack')?.options.find(o=>!o.target.startsWith('mastery/'));
    if(offered)lastWeapon={subject:offered.subject||null,weapon:base(offered.label)};
    if(view.mine&&able&&!offered&&!rows.action.some(g=>g.kind==='combat.attack'))
      rows.action.unshift({kind:'combat.attack',name:NAMES['combat.attack'],options:[],...lastWeapon,available:false,
        reason:unit&&!unit.actionAvailable?'这回合的动作已经用了':'现在没有能攻击的目标',direct:false});
    budget.replaceChildren(...(unit&&able?[
      ...(view.mine?[]:[h('span.pl-budget-who',{},'回合外')]),
      chip('move','移动',unit.movementRemaining>0,unit.movementRemaining+'/'+unit.speed),
      chip('action','动作',unit.actionAvailable),chip('bonus','附赠',unit.bonusActionAvailable),
      chip('reaction','反应',unit.reactionAvailable)]:[]),
      // What can be spent on one's own next roll: set beforehand, so no roll has to stop and ask.
      ...aids.map(a=>h('button.pl-aid',{type:'button','aria-pressed':String(armed.has(a.id)),onclick:()=>onAid(a.id)},a.label)));
    endSlot.replaceChildren(...(end?[button(end,{busy,targeting,picking})]:[]));endSlot.hidden=!end;
    // Nothing left to use: the key to end the turn is the next thing to press, and lights up.
    endSlot.classList.toggle('is-next',!!end&&!unusedTurn(view).length);
    budget.hidden=!budget.childElementCount;
    // The turn's economy in order: what costs the action, the bonus action, then the rest, each its own
    // run of slots set apart by a rule. A slot is its picture; its name and price are on its hover card.
    const left=buttons.scrollLeft;
    const battle=view.combat.id+':'+view.self;
    // Anyone can shove or help: their places are kept from the first turn, before a target is near.
    const anyone=kind=>({kind,name:NAMES[kind],options:[],available:false,direct:false});
    if(steadyFor!==battle){steadyFor=battle;steady={action:[anyone('combat.shove'),anyone('combat.help')],bonus:[],other:[]};}
    const spent={action:unit&&!unit.actionAvailable?'这回合的动作已经用了':'',bonus:unit&&!unit.bonusActionAvailable?'这回合的附赠动作已经用了':'',other:''};
    const row=id=>view.mine&&able?keep(steady[id],slots(rows[id]),spent[id]||'现在没有能用它的目标或位置'):slots(rows[id]);
    buttons.replaceChildren(...['action','bonus','other'].map(id=>[id,row(id)]).filter(([,list])=>list.length).map(([id,list])=>h('div.pl-hot',{'data-economy':id},
      ...list.map(group=>slot(group,{busy,targeting,picking})))));
    // The first nine slots answer to the number keys, in the order they stand.
    [...buttons.querySelectorAll('.pl-slot')].slice(0,9).forEach((node,i)=>{node.dataset.key=String(i+1);
      node.querySelector('.pl-slot-face').append(h('kbd.pl-slot-key',{'aria-hidden':'true'},String(i+1)));});
    fit();buttons.scrollLeft=left;edges();
  }
  function slot(group,{busy,targeting,picking}){
    const attack=group.kind==='combat.attack',cast=group.kind==='combat.cast';
    const face=slotFace(group),edge=sharedEdge(group.options);
    // aria-disabled, not disabled: a closed choice still shows the server's reason on hover.
    const node=h('button.pl-slot',{type:'button','aria-disabled':busy||!group.available?'true':null,'aria-label':group.name,
      'aria-pressed':attack?String(targeting):cast?String(!!picking&&picking.label===group.name):null,'aria-description':group.available?'':group.reason||null,
      onclick:()=>{pop.hide();if(!busy&&group.available)onGroup(group);}},h('span.pl-slot-face',{},face,edge?h('span.pl-slot-edge',{'data-edge':edge},EDGES[edge]):null),h('span.pl-slot-name',{},group.name));
    pop.hover(node,()=>hint(group),{delay:120,side:'over'});
    return node;
  }
  // A number key presses its slot; Space ends the turn (which still asks when something is left to use).
  function press(n){const node=buttons.querySelector('.pl-slot[data-key="'+n+'"]');if(!node||element.hidden)return false;node.click();return true;}
  function endTurn(){const node=endSlot.querySelector('.pl-act.is-end');if(!node||element.hidden||node.getAttribute('aria-disabled')==='true')return false;node.click();return true;}
  function button(group,{busy,targeting,picking}){
    const node=h('button.pl-act.is-end',{type:'button','aria-disabled':busy||!group.available?'true':null,'aria-label':group.name,'aria-description':group.available?'':group.reason||null,
      onclick:()=>{if(!busy&&group.available)onGroup(group);}},icon('hourglass'),h('span',{},group.name));
    return node;
  }
  return {element,update,press,endTurn};
}
