// Combat on the player page (visual-v3 §3, §5): the turn budget and action buttons above the input.
// The server owns every rule. Buttons, cells and targets come only from the snapshot's action list
// (availableActions is the whitelist; actionOptions adds prices and the reasons a choice is closed),
// and a choice is sent as its kind/target, never as client-computed movement or damage.
import {h} from '../dom.js';
import {icon} from '../icons.js';
import {actionLabel,ruleName} from '../rule-labels.js';
import {detailLines,playerText,costText,noteText,spellSummary,payText} from './wording.js';
import {art,hasArt} from './art.js';
import {glyph} from '../glyphs.js';
import {createPop} from './pop.js';
import {danger} from './model.js';

// Unity sent these without a review step; everything else shows its price first. A death save and
// the final missile cast only open the server's own consent card, which states the cost.
const DIRECT=new Set(['combat.move','combat.attack','combat.end_turn','combat.death_save','combat.missile_cast']);
// What has a card or a place of its own to be confirmed in.
const ASKED=new Set(['combat.attack','combat.cast','combat.end_turn','combat.death_save','combat.missile_cast','combat.react']);
const NAMES={'combat.attack':'攻击','combat.cast':'施法','combat.dodge':'闪避','combat.dash':'疾走','combat.disengage':'撤离',
  'combat.second_wind':'回气','combat.action_surge':'动作如潮','combat.haste':'加速','combat.react':'反应','combat.stand':'起身','combat.search':'搜寻',
  'combat.pick_up':'拾取','combat.switch':'换装','combat.retreat':'撤退','combat.stabilize':'稳定伤者','combat.death_save':'死亡豁免',
  'combat.concentration_save':'专注豁免','combat.concentration_end':'结束专注','combat.area_save':'区域豁免',
  'combat.missile_allocate':'分配飞弹','combat.missile_cast':'施放飞弹','combat.quick_dash':'疾走',
  'combat.end_turn':'结束回合','combat.rage':'狂暴','combat.reckless':'鲁莽攻击','combat.unarmed':'徒手','combat.shove':'推搡擒抱','combat.topple':'推倒杂物','combat.offhand':'副手攻击',
  'combat.cleave':'横扫','combat.martial_arts':'武艺徒手','combat.flurry':'疾风连击','combat.patient_defense':'坚韧防御','combat.step_of_the_wind':'疾风步',
  'combat.cunning':'灵巧动作','combat.steady_aim':'稳定瞄准','combat.lay_on_hands':'圣疗','combat.healing_hands':'治愈之手','combat.potion':'药水','combat.help':'协助',
  'combat.innate_sorcery':'先天术法','combat.adrenaline_rush':'肾上腺激涌','combat.escape':'挣脱','combat.inspire':'吟游激励','combat.channel':'引导神力',
  'combat.hide':'躲藏','combat.ready':'准备攻击','combat.maneuver':'战技'};

// Deeds that strike nobody, by the record they leave: the map names them over whoever does them.
const DEEDS=new Set(['combat.dodge','combat.dash','combat.quick_dash','combat.disengage','combat.haste','combat.second_wind','combat.action_surge','combat.rage','combat.reckless',
  'combat.patient_defense','combat.step_of_the_wind','combat.cunning','combat.steady_aim','combat.lay_on_hands','combat.healing_hands','combat.potion','combat.help',
  'combat.innate_sorcery','combat.adrenaline_rush','combat.inspire','combat.channel','combat.ready']);
export const deedName=kind=>DEEDS.has(kind)?NAMES[kind]:'';

// What seldom decides a turn stands behind one key, so that the row holds what one plays by.
const SELDOM=new Set(['combat.shove','combat.help','combat.ready','combat.switch','combat.unarmed','combat.search','combat.hide']);

const WAITS={reaction:'反应',opportunity:'借机攻击',death:'死亡豁免',concentration:'专注豁免','area-save':'区域豁免',
  'missile-allocation':'分配魔法飞弹',strike:'命中',readied:'准备好的攻击'};

const STRIKES={hit:'命中',critical:'重击',miss:'未命中'};

// The wait the battle holds for this seat (a reaction, save or missile allocation), often in someone
// else's turn, with the choices that answer it. `key` names it so the card opens by itself only once.
export function respondModel(s){
  const combat=s?.combat,wait=combat?.status==='active'?combat.standard?.wait:null;
  if(!wait||wait.actorId!==(s.party?.selfActorId??'player'))return null;
  // Letting go of a spell answers only the question whether it is held.
  const options=combatView(s).groups.filter(g=>g.kind!=='combat.end_turn'&&(g.kind!=='combat.concentration_end'||wait.kind==='concentration')).flatMap(g=>g.options);
  return {key:[combat.id,combat.standard.turnSerial,wait.kind,wait.targetId].join(':'),title:STRIKES[wait.roll]||WAITS[wait.kind]||'需要你回应',
    // A death save is a die to throw: its rule and the throw, nothing to weigh.
    throws:wait.kind==='death',why:playerText(wait.description),options};
}

// The snapshot's choices that `keep` selects. One is open only if whitelisted and the server gave no
// reason against it; a closed one keeps that reason.
export function offeredChoices(s,keep){
  const allowed=new Set((s?.availableActions||[]).map(a=>a.kind+'\n'+a.target));
  const listed=s?.actionOptions?.length?s.actionOptions:s?.availableActions||[];
  return listed.filter(a=>a?.kind&&keep(a)).map(a=>{
    const reason=a.details?.unavailableReason||'';
    const available=allowed.has(a.kind+'\n'+a.target)&&!reason;
    return {kind:a.kind,target:a.target||'',label:actionLabel(a.label)||NAMES[a.kind]||a.kind,details:a.details||null,area:a.area||null,aim:a.aim||null,aims:a.aims||(a.aim?[a.aim]:null),subject:a.subject||null,hitWhy:a.hitWhy||'',edge:a.edge||'',edgeWhy:a.edgeWhy||'',damage:a.damage||'',path:a.path||null,economy:a.economy||'free',risks:a.risks||[],feet:a.feet??null,name:a.name?actionLabel(a.name):'',use:a.use||'',source:a.source||'',pay:a.pay??null,effect:a.effect||'',focusMinutes:a.focusMinutes||0,hitChance:a.hitChance??null,available,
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
  // With the main attacks made, clicking a foe strikes with the off-hand weapon while it still may.
  if(![...attacks.values()].flat().some(o=>o.available))
    for(const o of options.filter(o=>o.kind==='combat.offhand'&&o.available))attacks.set(o.target,[o]);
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
  // A teammate dying within reach is what this turn is about: helping them stands next to attacking, not pages away.
  const order=kind=>({'combat.attack':0,'combat.stabilize':1,'combat.end_turn':3})[kind]??2;
  groups.sort((a,b)=>order(a.kind)-order(b.kind));
  const unit=(combat.units||[]).find(u=>u.id===self)||null;
  return {combat,self,unit,mine:combat.activeActorId===self,moves,attacks,groups,layout:combat.boardLayout||null,focus:s.character?.concentration?.spellId||''};
}

// An area spell that can land on many cells (Acid Splash) is listed once and its centre is picked on
// the map; the picked centre then opens its own card with the server's note.
// A spell aimed at one creature is listed once as well, and the creature is picked on the map, also when there is only one.
export function reviewEntries(options){
  // An aimed spell is one pick whatever pays for it (the slot is chosen after the target); a placed
  // shape keeps one pick per source, its centres being that source's.
  const key=o=>(o.area||o.aims)&&o.name?o.name+(o.use?' · '+o.use:'')+(o.area&&o.source?'（'+actionLabel(o.source)+'）':''):'';
  const count=new Map();
  for(const o of options){const k=key(o);if(k)count.set(k,(count.get(k)||0)+1);}
  const entries=[];
  for(const o of options){
    const k=key(o);
    // A placed shape is always picked on the map, so its cells are seen before anything is spent.
    if(!k||!o.aims&&count.get(k)<2&&!o.area.cells){entries.push(o);continue;}
    let entry=entries.find(e=>e.pick&&e.label===k);
    if(!entry)entries.push(entry={kind:o.kind,target:'',label:k,name:o.name,pick:true,aim:!!o.aims,subject:o.subject||null,options:[]});
    entry.options.push(o);
  }
  for(const e of entries.filter(e=>e.pick)){
    // A place is counted once however many slots could pay for it.
    const open=new Set(e.options.filter(o=>o.available).flatMap(o=>o.area?[o.area.x+','+o.area.y]:o.aims)).size;
    e.available=open>0;e.reason=open?'':e.options[0].reason;
    // An aimed spell is cast on the creature clicked, so its effect is read here; a centre opens its own card.
    e.details={targetLabel:e.aim?'在地图上选择目标（'+open+' 个可选）':'在地图上选择位置（'+open+' 处可选）',cost:e.options[0].details?.cost||'',
      ...(e.aim?{range:e.options[0].details?.range||'',note:e.options[0].details?.note||''}:{})};
  }
  return entries;
}

// An action used on a creature (shove, help, lay on hands) is picked on the map like an attack, also when only one is in reach; the card after the click holds only that creature's choices. Spells have their own pick.
export function groupPick(group){
  const aims=new Set((group?.options||[]).map(o=>o.aim||''));
  if(!group||group.kind==='combat.cast'||group.kind==='combat.missile_cast'||aims.has('')||!aims.size)return null;
  return {kind:group.kind,label:group.name,pick:true,aim:true,whole:true,available:group.options.some(o=>o.available),options:group.options};
}
// What one does by oneself (Dodge, Dash) is aimed too, at one's own piece: the button only takes it up, and a second press, on
// the button or on the piece, does it (user 2026-12-29). Ending the turn asks in its own way, and a death save is thrown.
export function selfPick(group,self){
  const [option]=group?.options.length===1&&!group.spell&&!ASKED.has(group.kind)?group.options:[];
  return option?.available&&!option.aim&&!option.area?{kind:group.kind,label:group.name,pick:true,aim:true,whole:true,available:true,options:[{...option,aim:self,aims:[self]}]}:null;
}
// Whether what is taken up reaches nobody but oneself (Dodge, Lay on Hands with no one beside, a spell on oneself): then the same
// button again does it.
export const onlySelf=(pick,self)=>!!pick?.aim&&pick.options.length>0&&pick.options.every(o=>o.aims?.every(id=>id===self)??o.aim===self);
// The chance to hit as it stands beside a target: one figure, or from the least to the most where the ways differ.
export function oddsText(options){
  const all=(options||[]).filter(o=>o.available&&o.hitChance!=null).map(o=>o.hitChance),low=Math.min(...all),high=Math.max(...all);
  return all.length?(low===high?'':low+'–')+high+'%':'';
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
  const levels=[],targets=[];
  for(const o of options){
    const where=[o.use,o.details?.targetLabel].filter(Boolean).join(' '),pay=payText(o.pay);
    if(!levels.includes(pay))levels.push(pay);
    let target=targets.find(t=>t.label===where);
    if(!target)targets.push(target={label:where,by:new Map()});
    if(!target.by.has(pay)||o.available&&!target.by.get(pay).available)target.by.set(pay,o);
  }
  const first=options.find(o=>o.available)||options[0];
  const level=levels.find(l=>targets.some(t=>t.by.get(l)?.available))||levels[0];
  return {kind:'spell',title:name,subject:first?.subject||null,summary:spellSummary(first),levels,level,targets};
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
  // A weapon or a potion is shown by its action's drawing: the bar is one set of line drawings, no painted things among them.
  if(group.picture==='spell'&&group.subject&&hasArt(group.picture,group.subject))return art(group.picture,group.subject);
  const name=ACT_ART[group.kind];
  return name&&hasArt('action',name)?art('action',name):icon(actIcons[group.kind]||'sparkles');
}
// Advantage or Disadvantage on an attack before it is made: the word and what gives it ("劣势：中毒").
export const EDGES={advantage:'优势',disadvantage:'劣势'};
export const edgeText=o=>o?.edgeWhy?(EDGES[o.edge]?EDGES[o.edge]+'：':'')+o.edgeWhy:EDGES[o?.edge]||'';
// The edge every one of these open attacks would be made with, '' when they differ.
export function sharedEdge(options){
  const open=(options||[]).filter(o=>o.available&&o.hitWhy),edge=open[0]?.edge||'';
  return open.every(o=>o.edge===edge)?edge:'';
}
// Which part of the turn a group is paid with.
export function economy(group){
  const part=(group.options.find(o=>o.available)||group.options[0])?.economy;
  return part==='action'||part==='bonus'?part:'other';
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
  const range=same('range')?playerText(first.details?.range):'';
  const attack=group.kind==='combat.attack',entries=options.length>1&&!attack?reviewEntries(options).map(o=>o.label):[];
  return {name:attack&&group.weapon?group.name+' · '+group.weapon:group.name,rows:[cost&&['消耗',cost],range&&['距离',range],edge].filter(Boolean),note,
    choices:entries.slice(0,6),more:Math.max(0,entries.length-6),
    hint:attack&&group.available?'再点地图上的敌人（Esc 取消），也可以直接点敌人':'',reason:group.available?'':group.reason};
}
// What the turn still holds when the player ends it: an unspent action or bonus action that something
// on offer could use. Ending the turn then asks first.
export function unusedTurn(view){
  const unit=view?.unit;if(!view?.mine||!unit)return [];
  // Paying again for the spell one already concentrates on is no use left in the turn.
  const again=o=>!!view.focus&&o.subject===view.focus&&!!o.pay;
  const open=view.groups.filter(g=>!['combat.end_turn','combat.react'].includes(g.kind)).flatMap(g=>g.options.filter(o=>o.available&&!again(o)).map(o=>({g,o})));
  const has=part=>open.some(({o})=>o.economy===part);
  // The attacks left of an Attack action already begun, and what else the turn gives (a Nick off-hand attack, Haste,
  // the next ray), are named as themselves.
  return [unit.actionAvailable&&has('action')?'动作':unit.standard?.attacksRemaining>0&&has('action')?'一次攻击':'',
    unit.bonusActionAvailable&&has('bonus')?'附赠动作':'',...new Set(open.filter(({o})=>o.economy==='extra').map(({g,o})=>g.kind==='combat.cast'?o.name:g.name))].filter(Boolean);
}
// The hotbar's slots: a weapon attack under its weapon's name and picture, each spell on its own slot
// (its choices are its targets), everything else as the server groups it.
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
      for(const o of g.options){const k=o.subject;if(!bySpell.has(k))bySpell.set(k,[]);bySpell.get(k).push(o);}
      for(const [k,options] of bySpell){
        const open=options.filter(o=>o.available);
        out.push({...g,name:options[0].name,options,subject:options[0].subject||null,picture:'spell',available:open.length>0,reason:open.length?'':options[0].reason,direct:false,spell:k});
      }
      continue;
    }
    // Attacking is always 「攻击」 with the weapon in hand as its picture; the target is clicked on the map.
    if(g.kind==='combat.attack'){
      const plain=g.options.find(o=>!o.target.startsWith('mastery/'))||g.options[0];
      out.push({...g,name:NAMES['combat.attack'],weapon:plain?plain.name:g.weapon||'',subject:plain?.subject||g.subject||null,picture:'equipment'});continue;
    }
    out.push({...g,subject:g.options.find(o=>o.subject)?.subject||null,picture:g.kind==='combat.potion'?'equipment':null});
  }
  return out;
}
// Why this seat does nothing though its turn may come: the fight passes it over.
export function sitsOut(unit,mine=false){
  const st=unit?.standard;if(!st||st.dead)return '';
  const why=st.zeroHitPointUnconscious?st.stable?'昏迷，已稳定':'':(st.conditions||[]).filter(s=>INCAPACITATING.has(s)).map(ruleName).join('、');
  return why&&why+(mine?'：这回合只能结束':'：轮到你时自动跳过');
}
// The hotbar's geometry: a slot is 64px (its picture, its name under it) with a 4px gap; a page arrow is 24px.
const AID_NAMES={luck:'幸运',heroic:'激励',bardic:'诗人骰'};
const GAP=4,PITCH=60+GAP,PAGE=20,EDGE=42,APART=17;
// onGroup says whether the press only took the action up, to be done by a second one in the same place.
export function createCombatBar({onGroup,onAid,onSkip=()=>{}}){
  const budget=h('div.pl-budget');
  const buttons=h('div.pl-acts.pl-hotbar');
  // One row of slots: as many whole slots as the bar's room holds, paged left and right (the arrows, or
  // the wheel over the row) when there are more. `fit` tells the bar its room (the map window's width).
  const page=dir=>buttons.scrollBy({left:dir*(buttons.clientWidth+GAP),behavior:'smooth'});
  const prev=h('button.pl-hot-page',{type:'button','aria-label':'上一页',title:'上一页',hidden:true,onclick:()=>page(-1)},icon('chevron-left'));
  const next=h('button.pl-hot-page',{type:'button','aria-label':'下一页',title:'下一页',hidden:true,onclick:()=>page(1)},icon('chevron-right'));
  // Ending the turn is the bar's one large key, at its right end beside the whole of it.
  const endSlot=h('div.pl-end-slot',{hidden:true});
  const others=h('button.pl-slot.pl-others',{type:'button',hidden:true,'aria-haspopup':'menu','aria-label':'其他行动'},h('span.pl-slot-face',{},glyph('more')),h('span.pl-slot-name',{},'其他'));
  const line=h('div.pl-hot-line',{},prev,buttons,next,others);
  const element=h('div.pl-combat',{hidden:true,'aria-label':'战斗行动'},budget,line,endSlot);
  const pop=createPop(element);
  // A line over the bar for what it cannot show by itself: why a press did nothing, why the turn passes this seat over, and that
  // the board is still playing back what happened, with the way past it.
  const word=h('p.pl-bar-word',{role:'status',hidden:true});let refusal='',passed='',watching=false,quiet=0,slow=0;
  function tellWord(){
    const text=refusal||(watching?'回合结算中':passed);word.hidden=!text;
    word.replaceChildren(text,...(watching&&!refusal?[h('button.pl-bar-skip',{type:'button',onclick:()=>onSkip()},'跳过')]:[]));
  }
  function refuse(text){refusal=text;tellWord();clearTimeout(quiet);quiet=setTimeout(()=>{refusal='';tellWord();},2400);}
  // Only a playback that takes a while is worth a word.
  function playing(on){if(on===!!slow)return;clearTimeout(slow);slow=on?setTimeout(()=>{watching=true;tellWord();},1200):0;if(!on&&watching){watching=false;tellWord();}}
  let seldom=[],state={busy:false,picking:null};
  // Whether a press on this may do anything now; if not, it says why.
  function may(group){
    if(state.busy)refuse('还在结算上一步');else if(!group?.available)refuse((group?.name||'')+'：'+(group?.reason||'现在不能用'));else return true;
    return false;
  }
  // The menu's rows stay while it is open and follow the turn: what is taken up there is done by pressing the same row again.
  const menuRows=new Map();
  function tellRow({row,text},group){
    const taken=!!state.picking&&!group.spell&&state.picking.kind===group.kind,edge=sharedEdge(group.options);
    row.setAttribute('aria-pressed',String(taken));group.available?row.removeAttribute('aria-disabled'):row.setAttribute('aria-disabled','true');
    text.replaceChildren(h('b',{},group.name),...(taken?[h('small',{'data-edge':'advantage'},state.picking.own?'再点一次':'选目标')]:!group.available?[h('small',{},group.reason)]:edge?[h('small',{'data-edge':edge},EDGES[edge])]:[]));
  }
  pop.menu(others,()=>{menuRows.clear();return seldom.map(group=>{
    const key=slotKey(group),text=h('span.pl-other-text'),row=h('button.btn.pl-other',{type:'button','aria-label':group.name,onclick:event=>{
      const now=seldom.find(g=>slotKey(g)===key);
      if(!may(now)||onGroup(now))event.preventDefault();
    }},h('span.pl-other-face',{'aria-hidden':'true'},slotFace(group)),text);
    menuRows.set(key,{row,text});tellRow({row,text},group);return row;
  });},{over:true,through:node=>!!node.closest?.('.pl-token[data-self=true][data-aim=open]')});
  let room=0;
  function edges(){prev.disabled=buttons.scrollLeft<=1;next.disabled=buttons.scrollLeft+buttons.clientWidth>=buttons.scrollWidth-1;}
  function fit(){
    const count=buttons.querySelectorAll('.pl-slot').length;
    if(!room||!count)return;
    // Beside the row stand the turn's economy (in a thin bar), the other actions and the end of the turn.
    const wide=(node,gap)=>node.hidden?0:node.offsetWidth+gap,thin=!!element.closest('.is-thin');
    const free=room-EDGE-wide(endSlot,APART)-wide(others,GAP)-(thin?wide(budget,APART):0),paged=count*PITCH-GAP>free;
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
    // 「移动」 lights up, while pointed at or pressed, every square within reach (adventure.css).
    return h((kind==='move'?'button':'span')+'.pl-chip'+(open?'':'.is-spent'),{'data-kind':kind,type:kind==='move'?'button':null},h('i.pl-gem',{'aria-hidden':'true'}),h('b',{},label),text?h('span',{},text):null,open?null:h('span.sr-only',{},'已用'));
  }
  // What can be spent on the next roll is one more piece of the economy, ticked to use it; what it does is on its hover card.
  function aid(a){
    const [name,...does]=a.label.split(' · '),node=h('button.pl-chip.pl-chip-aid',{type:'button','aria-pressed':String(armedNow.has(a.id)),'aria-label':a.label,onclick:()=>onAid(a.id)},h('i.pl-tick',{'aria-hidden':'true'}),h('b',{},AID_NAMES[a.id]||name));
    pop.hover(node,()=>[h('p.pl-hc-name',{},name),h('p.pl-hc-text',{},does.join('，')+'，用在下一次掷骰')],{side:'over',clear:element});return node;
  }
  let armedNow=new Set();
  // The party's window rests behind its tab in a fight: one's own hit points stay in sight here.
  const life=unit=>h('span.pl-chip',{'data-kind':'life',role:'img','aria-label':'生命 '+unit.hitPoints+'/'+unit.maxHitPoints+(unit.standard?.temporaryHitPoints?'，临时生命 '+unit.standard?.temporaryHitPoints:'')},
    glyph('heart'),h('b',{'data-level':danger(unit.hitPoints/unit.maxHitPoints)},unit.hitPoints+'/'+unit.maxHitPoints),unit.standard?.temporaryHitPoints?h('span.pl-spare',{},'+'+unit.standard?.temporaryHitPoints):null);
  let lastWeapon={};
  // On one's own turn every slot this battle has shown keeps its place, closed while it has no use,
  // so the buttons never move under the cursor as targets come into reach or go.
  let begun='',steadyFor='',steady={action:[],bonus:[],other:[]};
  function update(view,{busy=false,targeting=false,picking=false,aids=[],armed=new Set()}={}){
    armedNow=armed;const unit=view?.unit,show=!!view?.mine;
    // Between one's turns the bar rests where it is, dimmed; what is asked of the seat meanwhile is asked by its card.
    const rest=!show&&!!view&&buttons.childElementCount>0;
    element.hidden=!show&&!rest;element.inert=rest;element.classList.toggle('is-resting',rest);if(rest)endSlot.classList.remove('is-next');
    element.setAttribute('aria-busy',String(!rest&&!!busy));state={busy,picking};
    const out=sitsOut(unit,!!view?.mine);if(out!==passed){passed=out;tellWord();}
    // What others do to one between one's turns shows at once: the wound, and the reaction spent.
    if(rest&&unit)for(const now of [life(unit),chip('reaction','反应',unit.reactionAvailable)])budget.querySelector('[data-kind='+now.dataset.kind+']')?.replaceWith(now);
    if(!show){key='';if(!view)buttons.replaceChildren();return;}
    const next=JSON.stringify([unit&&[unit.movementRemaining,unit.speed,unit.actionAvailable,unit.bonusActionAvailable,unit.reactionAvailable,unit.hitPoints,unit.standard?.temporaryHitPoints],
      view.groups.map(g=>[g.kind,g.name,g.available,g.reason,g.options.length,g.options.map(o=>o.edge+o.edgeWhy).join()]),busy,targeting,picking,view.mine,aids.map(a=>[a.id,armed.has(a.id)])]);
    if(next===key)return;
    key=next;
    const end=view.groups.find(g=>g.kind==='combat.end_turn');
    const rows={action:[],bonus:[],other:[]};
    // Answers to a wait live on its card (the status line reopens it), not among the turn's actions.
    // Each spell stands under its own cost, not under its neighbour's.
    for(const g of slots(view.groups.filter(g=>g!==end&&g.kind!=='combat.react')))rows[g.kind==='combat.attack'?'action':economy(g)].push(g);
    // An incapacitated creature takes no actions or reactions at all, whatever its turn has left.
    const able=!(unit?.standard?.conditions||[]).some(s=>INCAPACITATING.has(s));
    // 「攻击」 always heads the seat's own turn, closed with the reason when nothing can be attacked.
    // It keeps the picture of the weapon last offered.
    const offered=rows.action.find(g=>g.kind==='combat.attack')?.options.find(o=>!o.target.startsWith('mastery/'));
    if(offered)lastWeapon={subject:offered.subject||null,weapon:offered.name};
    if(able&&!offered&&!rows.action.some(g=>g.kind==='combat.attack'))
      rows.action.unshift({kind:'combat.attack',name:NAMES['combat.attack'],options:[],...lastWeapon,picture:'equipment',available:false,
        reason:unit&&!unit.actionAvailable?'这回合的动作已经用了':unit?.movementRemaining>0?'够不着敌人，先在地图上点一格走近':'够不着敌人',direct:false});
    budget.replaceChildren(...(unit&&able?[
      life(unit),chip('action','动作',unit.actionAvailable),chip('bonus','附赠',unit.bonusActionAvailable),
      chip('move','移动',unit.movementRemaining>0,String(unit.movementRemaining)),chip('reaction','反应',unit.reactionAvailable)]:[]),
      // What can be spent on one's own next roll: set beforehand, so no roll has to stop and ask.
      ...aids.map(aid));
    endSlot.replaceChildren(...(end?[button(end,{busy,targeting,picking})]:[]));endSlot.hidden=!end;
    // Nothing left to use: the key to end the turn is the next thing to press, and lights up.
    endSlot.classList.toggle('is-next',!!end&&!unusedTurn(view).length);
    budget.hidden=!budget.childElementCount;
    // The turn's economy in order: what costs the action, the bonus action, then the rest, each its own
    // run of slots set apart by a rule. A slot is its picture; its name and price are on its hover card.
    const battle=view.combat.id+':'+view.self,round=battle+':'+view.combat.round;
    // A new turn is read from its first slot, not from where the last one was left.
    const left=begun===round?buttons.scrollLeft:0;begun=round;
    // Anyone can shove or help: their places are kept from the first turn, before a target is near.
    const anyone=kind=>({kind,name:NAMES[kind],options:[],available:false,direct:false});
    if(steadyFor!==battle){steadyFor=battle;steady={action:[anyone('combat.shove'),anyone('combat.help')],bonus:[],other:[]};}
    const spent={action:unit&&!unit.actionAvailable?'这回合的动作已经用了':'',bonus:unit&&!unit.bonusActionAvailable?'这回合的附赠动作已经用了':'',other:''};
    const row=id=>able?keep(steady[id],rows[id],spent[id]||'现在没有能用它的目标或位置'):rows[id];
    const all=['action','bonus','other'].map(id=>[id,row(id)]),rare=g=>SELDOM.has(g.kind);
    seldom=all.flatMap(([,list])=>list.filter(rare));for(const g of seldom){const row=menuRows.get(slotKey(g));if(row)tellRow(row,g);}
    others.hidden=!seldom.length;others.setAttribute('aria-disabled',String(!seldom.some(g=>g.available)));others.setAttribute('aria-pressed',String(!!picking&&seldom.some(g=>!g.spell&&g.kind===picking.kind)));
    buttons.replaceChildren(...all.map(([id,list])=>[id,list.filter(g=>!rare(g))]).filter(([,list])=>list.length).map(([id,list])=>h('div.pl-hot',{'data-economy':id},
      ...list.map(group=>slot(group,{busy,targeting,picking})))));
    // The first nine slots answer to the number keys, in the order they stand.
    [...buttons.querySelectorAll('.pl-slot')].slice(0,9).forEach((node,i)=>{node.dataset.key=String(i+1);
      node.querySelector('.pl-slot-foot').append(h('kbd.pl-slot-key',{'aria-hidden':'true'},String(i+1)));});
    fit();buttons.scrollLeft=left;if(!busy)bring();edges();
  }
  // With the action spent, what is still open may stand past the end of the row: it is brought into sight, once.
  let opened='';
  function bring(){
    const open=[...buttons.querySelectorAll('.pl-slot')].filter(n=>n.getAttribute('aria-disabled')!=='true'),names=open.map(n=>n.getAttribute('aria-label')).join();
    const at=n=>n.offsetLeft-buttons.offsetLeft,seen=n=>at(n)>=buttons.scrollLeft-1&&at(n)+n.offsetWidth<=buttons.scrollLeft+buttons.clientWidth+1;
    // What a number key has just taken up shows itself, wherever in the row it stands.
    const taken=buttons.querySelector('.pl-slot[aria-pressed=true]');
    if(!prev.hidden&&taken&&!seen(taken)){buttons.scrollLeft=at(taken);return;}
    if(names===opened)return;opened=names;
    if(prev.hidden||!open.length)return;
    if(!open.some(seen))buttons.scrollLeft=at(open[0]);
  }
  function slot(group,{busy,targeting,picking}){
    const attack=group.kind==='combat.attack',cast=!!group.spell;
    // What one attacks with stands under the crossed blades: they already say that it is an attack.
    const face=slotFace(group),edge=sharedEdge(group.options),called=attack&&group.weapon||group.name;
    // aria-disabled, not disabled: a closed choice still shows the server's reason on hover, and says it when pressed.
    // A choice that only waits for what is under way stays open (the bar is aria-busy meanwhile).
    const node=h('button.pl-slot',{type:'button','data-kind':group.kind,'aria-disabled':group.available?null:'true','aria-label':attack&&group.weapon?group.name+'：'+group.weapon:group.name,
      'aria-pressed':String(attack?targeting:!!picking&&(cast?picking.label===group.name:picking.kind===group.kind)),'aria-description':group.available?'':group.reason||null,
      onclick:()=>{pop.hide();if(may(group))onGroup(group);}},h('span.pl-slot-face',{},face),
      // The plate on the face's lower edge: the slot's number key, and the edge the attack would have.
      h('span.pl-slot-foot',{},edge?h('span.pl-slot-edge',{'data-edge':edge},EDGES[edge]):null),h('span.pl-slot-name',{},called));
    pop.hover(node,()=>hint(group),{side:'over',clear:element});
    return node;
  }
  // A number key presses its slot; Space ends the turn (which still asks when something is left to use). A key that can do nothing says so.
  function pressed(node){if(element.hidden)return false;if(element.inert){refuse(passed||'还没轮到你');return true;}if(!node)return false;node.click();return true;}
  const press=n=>pressed(buttons.querySelector('.pl-slot[data-key="'+n+'"]')),endTurn=()=>pressed(endSlot.querySelector('.pl-act.is-end'));
  function button(group,{busy,targeting,picking}){
    const node=h('button.pl-act.is-end',{type:'button','aria-disabled':group.available?null:'true','aria-label':group.name,'aria-description':group.available?'':group.reason||null,
      onclick:()=>{if(may(group))onGroup(group);}},icon('hourglass'),h('span',{},group.name));
    return node;
  }
  return {element,word,update,press,endTurn,playing};
}
