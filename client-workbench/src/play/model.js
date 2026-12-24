// What the adventure stage shows for one snapshot: book, chapter, party, goal and the notice bar.
// Pure data so the rules are testable without a page; screen.js only draws the result.
import {ruleName,buildName,actionLabel,resourceName,shownLabel,checkLabel} from '../rule-labels.js';
import {orderedCombatUnits,combatUnitConditions} from '../combat-reader.js';
import * as turn from './turn.js';
import {playerText} from './wording.js';
import {equipmentName} from './dnd.js';
import {nameUnits} from './units.js';

const digits=['零','一','二','三','四','五','六','七','八','九'];
export function numeral(n){
  if(n<10)return digits[n];
  if(n<20)return '十'+(n%10?digits[n%10]:'');
  if(n<100)return digits[Math.floor(n/10)]+'十'+(n%10?digits[n%10]:'');
  return String(n);
}
// Companions show a wound word, never their exact hit points.
// `own`: of the party's, a quarter left or less has a word of its own; of a foe one only sees that it bleeds.
export function health(hp,max,own=false){
  if(!Number.isFinite(hp))return '伤势未明';
  if(hp<=0)return '倒地';
  if(!(max>0))return '伤势未明';
  if(hp>=max)return '完好';
  return own&&hp*4<=max?'重伤':hp*2<=max?'浴血':'轻伤';
}

// The colour of a bar: steady, half or less (orange), a quarter or less (red).
export const danger=share=>share<=.25?'grave':share<=.5?'hurt':'';
export function bookModel(s){
  const self=(s.party?.members||[]).find(m=>m.id===s.party.selfActorId);
  return {levelUp:!!self?.levelUp,title:s.name||'未命名战役',sub:[s.chapter>0?'第'+numeral(s.chapter)+'章':'',s.archived?'已归档':''].filter(Boolean).join(' · ')};
}
// Where the table is: the place, whether a fight is on, the hour and the weather (SceneView, WorldClock).
export function chapterModel(s){
  const fight=s.combat?.status==='active',scene=s.scene||{};
  return {place:scene.title||'',fight,round:fight?s.combat.round||0:0,sceneId:scene.id||'',minute:scene.minute??null,day:scene.day??null,daypart:scene.daypart||'',weather:scene.weather||'',ambience:scene.ambience||'',music:scene.music||'',mood:scene.mood||'',
    rest:(s.events||[]).findLast(e=>/^party\.rest\.(short|long)$/.test(e?.kind||''))?.id||''};
}
const slug=v=>String(v||'').trim().toLowerCase().replace(/\s+/g,'-');
// A rail entry's hover card (visual-v3 §5): who this is and how they stand. Same rule as the rail:
// exact hit points only for oneself (`life` is worked out by the caller), a wound word for the rest.
function characterCard(c,self,life,extra=[]){
  return {sub:[c.species?buildName('species',slug(c.species),c.species):'',
      [c.className?ruleName(c.className):'',c.level>0?c.level+' 级':''].filter(Boolean).join(' '),
      c.background?buildName('background',slug(c.background),c.background):''].filter(Boolean).join(' · '),
    rows:[['生命',life],Number.isFinite(c.armorClass)?['护甲等级',String(c.armorClass)]:null,...extra,
      self?null:['装备',[...new Set((c.inventory||[]).filter(i=>i.equipped).map(i=>equipmentName(i.id,i.name)))].join('、')],
      c.concentration?['专注',buildName('spell',c.concentration.spellId)]:null].filter(row=>row?.[1]),
    hint:self?'按 C 查看完整角色':''};
}
// What a character holds right now, for the party window: the spell it concentrates on, the effects on
// it (Bless, Bardic Inspiration...), and what is left of its resources (hit dice aside).
const RECOVERY={long:'长休后恢复',short:'短休或长休后恢复','short-one':'短休恢复 1 次，长休全部恢复',turn:'每回合恢复'};
// The short name beside the picture: 1环, 引导神力, 回气; a free casting goes by its spell.
const resourceTag=name=>{const full=resourceName(name),level=/^(\d) 环/.exec(full)?.[1];return level?level+'环':full.replace(/^免费施放：/,'').replace(/（.*$/,'');};
export function statusChips(c){
  if(!c)return [];
  return [...(c.concentration?[{kind:'focus',tag:'专注',text:'专注：'+buildName('spell',c.concentration.spellId),facts:'受伤要过体质豁免；专注另一个法术时结束',spell:c.concentration.spellId}]:[]),
    // A timed condition shows as the condition itself, and so does a potion's (Invisibility).
    ...(c.effects||[]).filter(e=>!/^(condition|potion-fragile)\//.test(e.id)).map(e=>({kind:'buff',tag:ruleName(e.name||e.id),text:ruleName(e.name||e.id),facts:'正在生效',spell:slug(e.name||e.id)})),
    ...(c.resources||[]).filter(r=>r.maximum>0&&!/^Hit Dice/.test(r.name)).map(r=>({kind:'res',tag:resourceTag(r.name),text:resourceName(r.name).replace(/^免费施放：([^（]*)（.*$/,'$1（免费）'),
      facts:'剩余 '+r.current+' / '+r.maximum+(RECOVERY[r.recovery]?' · '+RECOVERY[r.recovery]:''),
      // Whose sign it wears: a spell cast for free, a slot's level, or the action it pays for.
      spell:/^Free: ([a-z0-9-]+) \[/.exec(r.name)?.[1]||'',level:/^(?:Spell|Pact) Slots \((\d)/.exec(r.name)?.[1]||'',resource:r.name,current:r.current,maximum:r.maximum}))];
}
// The conditions behind the words on show, for their rules.
const ruled=list=>Object.fromEntries(list.map(c=>[ruleName(c),c]));
function member(id,c,self,exact=false,revival=''){
  const conditions=c.conditions||[],dead=conditions.includes('Dead'),wound=dead?'死亡':health(c.hitPoints,c.maxHitPoints,true);
  return {id,self,classId:slug(c.className),name:c.name||'',ac:self&&Number.isFinite(c.armorClass)?c.armorClass:null,
    hp:c.hitPoints,maxHp:c.maxHitPoints,health:wound,exact,
    // Death ends every other condition; the wound word says it.
    tags:dead?[]:[...(c.dying?[c.dying.stable?'已稳定':'死亡豁免 成功'+(c.dying.successes||0)+' · 失败'+(c.dying.failures||0)]:[]),
      ...conditions.map(ruleName).filter(t=>t!==wound)],status:dead?[]:statusChips(c),conditions:ruled(conditions),
    // One's own portrait not drawn (declined when joining) or failed: it can be asked for from the party window.
    draw:self&&['missing','failed'].includes(c.portrait?.status)?{portraitId:c.portrait.id||'',failureId:c.portrait.status==='failed'?c.portrait.failureId||'':''}:null,
    card:characterCard(c,self,self||exact?c.hitPoints+' / '+c.maxHitPoints:wound,revival?[['复活',revival]]:[])};
}
// In a fight the same rail lists the initiative order (visual-v3 §3): own hit points and AC, a wound
// sign for everyone else. The order is the server's; nothing is sorted here.
// A character down at 0 HP shows its death saves so far; three of either ends it.
const EFFECTS={sap:'攻势受挫',slow:'减速',vex:'露出破绽',help:'受牵制'};
// What the words the rulebook has no entry for do.
export const MEANS={攻势受挫:'下一次攻击检定有劣势',减速:'速度减 10 尺',露出破绽:'打中过它的人下一次攻击它有优势',受牵制:'下一个攻击它的队友有优势',闪避中:'攻击它有劣势，它的敏捷豁免有优势',撤离中:'这回合移动不引发借机攻击',
  狂暴:'钝击、穿刺、挥砍伤害减半，力量攻击伤害更高',鲁莽攻击:'力量近战攻击有优势，别人攻击它也有优势',已稳定:'不再做死亡豁免，仍然昏迷'};
function combatant(u,combat,self,ch,named){
  const st=u.standard||{},mine=u.id===self,wound=st.dead?'死亡':u.withdrawn?'已离场':st.yielded?'投降':health(u.hitPoints,u.maxHitPoints,u.team!=='enemy');
  const initiative=Number.isFinite(u.initiative)?['先攻',String(u.initiative)]:null;
  const saving=st.zeroHitPointUnconscious&&!st.dead&&!st.stable;
  return {id:u.id,self:mine,classId:ch?slug(ch.className):'',current:u.id===combat.activeActorId,foe:u.team==='enemy',name:named.name,mark:named.mark,gone:['死亡','已离场'].includes(wound),
    ac:mine&&Number.isFinite(u.armorClass)?u.armorClass+(st.holds||[]).reduce((sum,h)=>sum+(h.mods?.ac||0),0):null,
    hp:u.hitPoints,maxHp:u.maxHitPoints,health:wound,
    tags:st.dead?[]:[...new Set([saving?'死亡豁免 成功'+(st.deathSuccesses||0)+' · 失败'+(st.deathFailures||0):'',...combatUnitConditions(u),
      st.stable?'已稳定':'',u.dodging?'闪避中':'',u.disengaging?'撤离中':'',st.rageTurnEnds>0?'狂暴':'',st.turn?.reckless?'鲁莽攻击':'',...(st.masteryEffects||[]).map(e=>EFFECTS[e.kind]||'')])].filter(t=>t&&t!==wound),
    status:st.dead?[]:statusChips(ch),conditions:ruled([...(st.conditions||[]),...(ch?.conditions||[])]),
    // In a fight the battle unit holds the hit points; an enemy has no character to describe.
    card:ch?characterCard(ch,mine,mine?u.hitPoints+' / '+u.maxHitPoints:wound,[initiative].filter(Boolean))
      :{sub:u.team==='enemy'?'敌人':'',rows:[['伤势',wound],initiative].filter(Boolean),hint:''}};
}
// `exact`: the host's table, where every character's hit points are known.
export function partyModel(s,options={}){
  const away=new Set((s.party?.members||[]).filter(m=>m?.role==='player'&&m.online===false&&m.id!==s.party.selfActorId).map(m=>m.id));
  // Who stands by whom for the next ability check; `helped` (on a teammate, out of a fight) is this seat's own doing.
  const me=s.party?.selfActorId,helps=s.helps||[],named=new Map((s.party?.members||[]).map(m=>[m.id,m.character?.name||'']));
  const quiet=s.combat?.status!=='active'&&!s.archived&&!!s.character&&!(s.character.conditions||[]).includes('Dead');
  return rows(s,options).map(m=>({...m,tags:[...m.tags,...helps.filter(x=>x.helper===m.id).map(x=>'协助'+(x.target===me?'你':named.get(x.target)||'')),...(away.has(m.id)?['离线']:[])],
    ...(quiet&&!options.exact&&!m.foe&&!m.self&&m.health!=='死亡'?{helped:helps.some(x=>x.helper===me&&x.target===m.id)}:{})}));
}
function rows(s,{exact=false}={}){
  if(s.combat?.status==='active'){
    const self=s.party?.selfActorId??'player';
    // Concentration and identity live on the character, not the battle unit.
    const character=id=>id===self?s.character:(s.party?.members||[]).find(m=>m.id===id)?.character;
    const named=nameUnits(s.combat.units);
    return orderedCombatUnits(s.combat).map(u=>({...combatant(u,s.combat,self,character(u.id),named.get(u.id)),exact:exact&&u.team!=='enemy'}));
  }
  const members=(s.party?.members||[]).filter(m=>m&&!m.revoked&&m.character);
  if(!members.length)return s.character?[member('self',s.character,true)]:[];
  return members.map(m=>member(m.id,m.character,m.id===s.party.selfActorId,exact,m.revival));
}
// The quest under way; when none is, the last one finished stays in view with its outcome.
// What the party is at now: the matter the story took up last, else the adventure's own quest; the others wait below it on the card.
export function goalModel(s){
  const taken=(s.worldMemory||[]).filter(m=>m?.kind==='quest'&&m.status==='active'&&m.name&&!m.hidden&&m.visibility!=='host').sort((a,b)=>(b.updatedSequence||0)-(a.updatedSequence||0));
  const own=questModel(s);
  if(!taken.length)return own;
  const [now,...rest]=taken;
  return {title:now.name,sub:'',summary:String(now.summary||'').trim(),objectives:[],others:[...rest.map(m=>m.name),...(own&&own.sub!=='已完成'?[own.title]:[])]};
}
function questModel(s){
  const quests=(s.world?.quests||[]).filter(q=>q?.title),quest=quests.find(q=>q.status==='active');
  // The hover card lists the quest's summary and objectives.
  const card=q=>({summary:String(q.summary||'').trim(),objectives:(q.objectives||[]).filter(o=>o?.text).map(o=>({text:o.text,done:!!o.complete}))});
  if(!quest){const done=quests.filter(q=>q.status==='completed').at(-1);return done?{title:done.title,sub:'已完成',...card(done)}:null;}
  const objectives=quest.objectives||[];
  return {title:quest.title,sub:objectives.length?'目标 '+objectives.filter(o=>o.complete).length+'/'+objectives.length:'',...card(quest)};
}

// The host's line of who the table waits on: whose action the host is answering, who owes a roll, an
// answer or a choice, and who is away; seats in the same state share one entry. `runs`: the host's run progress
// (story-progress.js). Idle seats are left out.
const WHO={acting:'主持在回应',answer:'等回答',roll:'等投掷',choice:'等选择',offline:'离线'};
export function whoModel(s,runs=[]){
  const states=new Map();
  for(const m of (s.party?.members||[]).filter(m=>m?.role==='player'&&!m.revoked&&m.character)){
    const mine=runs.filter(r=>r.actorId===m.id);
    const state=mine.some(r=>r.status==='running')?'acting':mine.some(r=>r.status==='waiting'&&r.steps?.at(-1)?.waitKind==='player')?'answer'
      :m.waiting==='roll'?'roll':m.waiting==='choice'?'choice':m.online===false?'offline':'';
    if(state)states.set(state,[...states.get(state)||[],m.character.name||'']);
  }
  return [...states].map(([state,names])=>({name:names.join('、'),state,label:WHO[state],each:names.map(name=>({name,label:WHO[state]}))}));
}
// The same line for the players' table, from what the server says each seat is in the middle of (`seats`), with the
// words the host is on. A roll the table makes together (initiative, a party's check) is one entry naming who has rolled and
// who has not. `each`: seat by seat, for the hover card. Nothing pending: the host listens.
const REACTS={reaction:'反应',opportunity:'借机攻击',death:'死亡豁免',concentration:'专注豁免','area-save':'豁免','missile-allocation':'分配飞弹',strike:'命中后的选择',readied:'准备好的攻击'};
const ABILITY=/^(strength|dexterity|constitution|intelligence|wisdom|charisma)$/i;
const checkName=what=>checkLabel(ABILITY.test(what)?{ability:what.toLowerCase()}:{skill:what});
export function seatsModel(seats,{names,words=[],telling=false,fight=false}){
  const out=[],told=new Set();
  const matter=s=>s.state==='initiative'?'先攻':s.what==='death'?'死亡豁免':s.what?checkName(s.what)+(s.save?'豁免':''):'投掷';
  for(const s of seats){
    if(told.has(s)||!['initiative','roll'].includes(s.state))continue;
    const group=seats.filter(x=>x.state===s.state&&matter(x)===matter(s)&&names(x.actorId));if(s.state==='roll'&&group.length<2)continue;
    for(const x of group)told.add(x);
    const said=done=>group.filter(x=>!!x.done===done).map(x=>names(x.actorId)).join('、');
    out.push({state:s.state,name:matter(s),label:[said(true)&&'已掷 '+said(true),said(false)&&'未掷 '+said(false)].filter(Boolean).join(' · '),
      each:group.map(x=>({name:names(x.actorId),label:matter(s)+(x.done?'：已掷':'：还没掷')}))});
  }
  for(const s of seats){
    const name=names(s.actorId);if(!name||told.has(s)||s.state==='proposed')continue;
    // The bar quotes the words itself: a line that is all speech loses its own marks.
    const said=(words.filter(w=>w.actorId===s.actorId&&w.state==='heard').at(-1)?.text||'').replace(/^[“「"]([^“”「」"]*)[”」"]$/,'$1');
    out.push(s.state==='host'?{state:'acting',name,label:'主持在回应',text:said}
      :{state:s.state,name,label:s.state==='asked'?'等回答':s.state==='consent'?'等点头':s.state==='choice'?'等选择':s.state==='turn'?'的回合'
        :s.state==='react'?'等回应：'+(REACTS[s.what]||'反应')
        :'等投掷'+(s.what?'：'+matter(s):'')});
    const last=out.at(-1);last.each=[{name,label:last.label,text:last.text}];
  }
  // Several waited on for the same thing share one plate: the bar has room for one line.
  for(let i=1;i<out.length;i++){
    const same=out.findIndex((x,k)=>k<i&&!x.text&&!out[i].text&&x.state===out[i].state&&x.label===out[i].label);
    if(same>=0){out[same].name+='、'+out[i].name;out[same].each.push(...out[i].each);out.splice(i--,1);}
  }
  if(telling&&!out.some(x=>x.state==='acting'))out.push({state:'acting',name:'主持',label:'在写'});
  return out.length||fight?out:[{state:'idle',name:'主持',label:'等你们行动'}];
}
// A new player's first words: looking around, a person met here, a place the party can go.
export function examplesModel(s){
  const scene=s.scene?.id,npc=(s.world?.npcs||[]).find(n=>n?.met&&n.sceneId===scene&&n.name);
  const place=(s.availableActions||[]).find(a=>a.kind==='travel'&&!a.details?.unavailableReason&&a.details?.targetLabel);
  return ['环顾四周，看看有什么值得注意的',npc?'向'+npc.name+'打听这里的情况':'问问同伴接下来怎么办',place?'去'+place.details.targetLabel+'看看':''].filter(Boolean);
}
// One bar above the input: what needs the player now. Retry comes first (nothing else may be sent),
// then the player's own waits, then whose turn it is. `act` names what the bar's button does.
export function noticeModel(t,{pending=false,sending=false,recovery=false,ask=null}={}){
  const s=t.snapshot,session=t.session;
  // While it is on its way the story's progress line speaks; the bar only when its answer never came.
  if(pending)return sending?null:{tone:'idle',label:'没收到回应',text:'重试不会重复执行',action:'重试',act:'retry'};
  if(!turn.lifecycleAllowsActions(s)&&(s.pendingRoll||s.pendingIntent))
    return {tone:'roll',label:s.pendingRoll?'未完成的投掷':'未完成的选择',text:'',action:'查看',act:s.pendingRoll?'roll':'intent'};
  // A roll the server holds back (own consent given, the party not yet; or the context moved on) shows
  // why, and the card it opens offers only the reason and the way out.
  if(turn.canConfirmRoll(session,s))return s.pendingRoll.available===false
    ?{tone:'idle',label:'等待投掷',text:s.pendingRoll.reason||shownLabel(s.pendingRoll.label),action:'查看',act:'roll'}
    :{tone:'roll',label:'等待投掷',text:shownLabel(s.pendingRoll.label),action:'投掷',act:'roll'};
  if(s.pendingIntent&&turn.matchesConfirmation(session,s,'intent',s.pendingIntent.id))
    return {tone:'roll',label:'等待选择',text:s.pendingIntent.question||s.pendingIntent.text||'',action:'选择',act:'intent'};
  if(ask)return {tone:'roll',label:'队友提议',text:shownLabel(ask.label),action:'回应',act:'ask'};
  if(t.mode==='business'&&!session&&t.active.length>1)return {tone:'roll',label:'有几件事在进行',text:'',action:'查看',act:'sessions'};
  // The question itself stands whole under the story (screen.js); the bar says where to answer.
  if(session?.phase==='needsAnswer')return {tone:'turn',label:'主持在问你',text:'',action:'放弃这次行动',act:'stop',quiet:true};
  if(recovery)return {tone:'roll',label:'上一步已记下',text:'',action:'继续',act:'continue'};
  if(session?.phase==='needsConfirmation'&&session.confirmation?.kind==='ruling')
    return {tone:'idle',label:'等待主持',text:session.confirmation.prompt||'主持正在裁定',action:'放弃这次行动',act:'stop',quiet:true};
  if(s.pendingRoll)return {tone:'idle',label:'等待投掷',text:shownLabel(s.pendingRoll.label),action:'',act:''};
  if(s.pendingIntent)return {tone:'idle',label:'等待选择',text:s.pendingIntent.question||'',action:'',act:''};
  const combat=s.combat;
  if(combat?.status==='active'&&combat.activeActorId){
    const self=s.party?.selfActorId??'player';
    // A reaction, save or allocation the battle holds for this seat, often in someone else's turn.
    if(combat.standard?.wait?.actorId===self)return {tone:'roll',label:'需要你回应',text:playerText(combat.standard.wait.description),action:'回应',act:'respond'};
    // The turn is this seat's, but what happened before it is still being told: its choices come after.
    if(combat.activeActorId===self&&!(s.availableActions||[]).some(a=>a.kind?.startsWith('combat.')))
      return {tone:'idle',label:'马上轮到你',text:'主持正在讲述刚才发生的事',action:'',act:''};
    if(combat.activeActorId===self)return {tone:'turn',label:'轮到你行动',text:'第 '+combat.round+' 轮',action:'',act:''};
    // The one the fight waits on has left the table: a teammate here may have the engine act for them.
    const cover=(s.availableActions||[]).find(a=>a.kind==='combat.cover'&&a.available!==false);
    if(cover)return {tone:'roll',label:'等待他人',text:((combat.units||[]).find(u=>u.id===cover.target)?.name||'队友')+' 不在桌前',action:'代为行动',act:'cover'};
    // The fight may wait on someone else than whose turn it is (a save or a reaction in a foe's turn).
    const unit=id=>nameUnits(combat.units).get(id)?.name,held=unit(combat.standard?.wait?.actorId);
    return {tone:'idle',label:'等待他人',text:held?held+' 正在回应':(unit(combat.activeActorId)||'其他角色')+' 正在行动',action:'',act:''};
  }
  return null;
}
