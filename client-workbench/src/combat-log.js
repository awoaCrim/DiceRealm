import {h,kv,number,signed} from './dom.js';
import {checkLabel,buildName,ruleName} from './rule-labels.js';
import {glyph,wordGlyph} from './glyphs.js';

const dice=values=>Array.isArray(values)&&values.length?'['+values.join(', ')+']':'未记录骰点';
const modes={normal:'普通',advantage:'优势',disadvantage:'劣势'};
// What a saved roll was made with, and why: 「劣势：中毒」. Both cancelling out is told without a colour.
export const edgeMark=roll=>{const word=roll.mode==='normal'?'':modes[roll.mode];
  return word||roll.why?h('span.roll-edge',{'data-edge':roll.mode},[word,roll.why].filter(Boolean).join('：')):null;};
// Bonus dice are signed: Bless adds its d4, Bane takes one away.
const signedDice=values=>values.map(v=>(v<0?' − ':' + ')+Math.abs(v)).join('');
const checkKey=check=>check?JSON.stringify([check.ability,check.skill,check.testKind,check.mode,check.rolls,
  check.selected,check.modifier,check.total,check.hasDc,check.dc,check.difficultyClasses,check.success,check.bonusRolls,check.bonusSource]):'';

// One recorded check as reading parts. Only saved values; the verdict is the server's against one DC.
export function recordedCheckParts(check){
  const combatLabels={Initiative:'先攻','Death Saving Throw':'死亡豁免',Concentration:'专注豁免',Attack:'攻击',Shove:'抵抗推搡',Topple:'躲避杂物'};
  const label=combatLabels[check.skill]||(checkLabel(check)||'已记录')+(check.testKind==='save'?'豁免':'检定');
  const dc=check.skill==='Initiative'?'—':Array.isArray(check.difficultyClasses)&&check.difficultyClasses.length?check.difficultyClasses.join(' / '):check.hasDc===false||!Number.isFinite(check.dc)?'—':String(check.dc);
  const automatic=check.mode==='automatic-failure';
  // No verdict for initiative, opposed or multi-DC records.
  const single=check.skill!=='Initiative'&&check.hasDc!==false&&Number.isFinite(check.dc)&&!(Array.isArray(check.difficultyClasses)&&check.difficultyClasses.length);
  const verdict=automatic?'失败':single&&typeof check.success==='boolean'?(check.success?'成功':'失败'):'';
  const rolls=Array.isArray(check.rolls)?check.rolls:[];
  // Heroic Inspiration: the d20s as first rolled, then the ones that count.
  const faces=(Array.isArray(check.rerolled)?check.rerolled.join('/')+'→':'')+rolls.join('/');
  const die=rolls.length>1?'d20 '+faces+(Number.isFinite(check.selected)?' 取 '+check.selected:''):rolls.length?'d20 '+faces:'';
  const modifier=die&&Number.isFinite(check.modifier)&&check.modifier!==0?(check.modifier>0?' + ':' − ')+Math.abs(check.modifier):'';
  const bonus=die&&Array.isArray(check.bonusRolls)?signedDice(check.bonusRolls):'';
  const math=automatic?'未掷骰':die?die+modifier+bonus+' = '+number(check.total):'总值 '+number(check.total);
  return {label,dc,verdict,math,automatic};
}
export function recordedCheckText(check){
  const {label,dc,verdict,automatic}=recordedCheckParts(check);
  return label+' · DC '+dc+' · '+(automatic?'未掷骰':'掷骰 '+number(check.total))+(verdict?' · '+verdict:'');
}
// "d20 4/18 取 18 −2": the saved dice behind the total, for a hover title rather than the line.
// A natural 20 or 1 is the whole table's moment (screen.js drama): the line says whose it was.
export const natural=(check,who)=>!check.automatic&&(check.selected===20||check.selected===1)?{'data-natural':String(check.selected),'data-who':who}:{};
export function recordedCheckDice(check){
  if(check.mode==='automatic-failure'||!Array.isArray(check.rolls)||!check.rolls.length)return '';
  const die=check.rolls.length>1?'d20 '+check.rolls.join('/')+(Number.isFinite(check.selected)?' 取 '+check.selected:''):'d20 '+check.rolls[0];
  const bonus=Array.isArray(check.bonusRolls)?signedDice(check.bonusRolls):'';
  return die+(Number.isFinite(check.modifier)?' '+signed(check.modifier):'')+bonus;
}

// presentation.text is the saved concise recap. Guests consume only the authorized
// projection already delivered to them; they never fetch the host overview/detail.
export function combatEntryText(entry,{host=false}={}){
  return host?entry.text||entry.presentation?.text||'':entry.presentation?.text||entry.text||'';
}

/** Human-readable facts from saved dice only. Source-book/audit fields stay out of normal UI. */
export function combatRollFacts(entry,{includeCheck=true,nameFor=id=>id}={}){
  const facts=[],attack=entry.attack,spell=entry.spell;
  if(attack){
    const mode=modes[attack.mode]||attack.mode;
    facts.push(['攻击投掷',[
      mode,'d20 '+dice(attack.rolls),Number.isFinite(attack.selected)?'取 '+attack.selected:'',
      '修正 '+signed(attack.modifier),'总值 '+number(attack.total),attack.armorClass>0?'目标 AC '+number(attack.armorClass):''
    ].filter(Boolean).join(' · ')]);
    facts.push(['攻击结果',attack.critical===true?'重击':attack.hit===true?'命中':attack.graze===true?'擦伤':attack.hit===false?'未命中':'未记录']);
    if(attack.damageRolls?.length)facts.push(['伤害骰',dice(attack.damageRolls)]);
    if(attack.alternateRolls?.length)facts.push(['备选伤害骰',dice(attack.alternateRolls)]);
    if(attack.effectiveDice?.length)facts.push(['采用伤害骰',dice(attack.effectiveDice)]);
    if(Number.isFinite(attack.damageModifier))facts.push(['伤害修正',signed(attack.damageModifier)]);
    for(const extra of attack.extras||[])facts.push([extra.name,dice(extra.rolls)+' · '+extra.damage+' '+ruleName(extra.damageType)]);
    if(Number.isFinite(attack.damage))facts.push(['造成伤害',String(attack.damage)]);
  }
  if(spell){
    facts.push(['法术',buildName('spell',spell.spellId)]);
    if(spell.targetId)facts.push(['目标',nameFor(spell.targetId)]);
    if(Number.isFinite(spell.slotLevel))facts.push(['施放环级',spell.slotLevel===0?'戏法':spell.slotLevel+' 环']);
    if(spell.damageRolls?.length)facts.push(['法术伤害骰',dice(spell.damageRolls)]);
    if(Number.isFinite(spell.damage))facts.push(['法术伤害',String(spell.damage)+(spell.damageType?' · '+ruleName(spell.damageType):'')]);
  }
  if(includeCheck&&entry.check){
    const check=entry.check;
    facts.push(['已存'+(check.testKind==='save'?'豁免':'检定'),recordedCheckText(check)]);
    if(check.mode!=='automatic-failure'){
      const selection=[modes[check.mode]||check.mode,Number.isFinite(check.selected)?'采用 '+check.selected:''].filter(Boolean).join(' · ');
      facts.push(['检定骰点','d20 '+dice(check.rolls)+' · 修正 '+signed(check.modifier)]);
      if(check.bonusRolls?.length)facts.push(['额外骰',dice(check.bonusRolls)]);
      if(selection)facts.push(['检定取值',selection]);
    }
  }
  return facts;
}

export function combatEntryCard(entry,{host=false,includeCheck=true,nameFor=id=>id,compact=false}={}){
  const facts=combatRollFacts(entry,{includeCheck,nameFor}),text=combatEntryText(entry,{host});
  // In the story the dice behind a record read on hover; the battle report window lists them.
  return h('section'+(compact?'.msg.msg-combat':'.combat-log-detail'),{
    title:compact&&facts.length?facts.map(([k,v])=>k+'：'+(typeof v==='string'?v:v?.textContent||'')).join('\n'):null,
    'data-combat-sequence':String(entry.sequence),'data-combat-id':entry.presentation?.combatId||'',
    'aria-label':'战报 · 第 '+number(entry.round)+' 回合 · 记录 '+number(entry.sequence)
  },h('div.combat-entry-head',{},h('strong',{},'战报'),h('span',{},'第 '+number(entry.round)+' 回合 · #'+number(entry.sequence))),
    text?h('p.combat-prose',{},text):h('p.muted',{},'这条记录未保存简报文字。'),
    facts.length&&!compact?kv(facts):null);
}

// A battle record as a player reads it at the table: the d20, the bonus, the total against the armor
// class and the verdict, then the damage dice. The attack and the armor class are signs, a damage type its
// sign and its word; the verdict is always a word. Returns null for records that have no dice to show.
export function battleRollLine(entry,{nameFor=id=>id,die=()=>null}={}){
  const attack=entry.attack,actor=nameFor(entry.actorId);
  const math=(rolls,selected,modifier,total,bonus=[])=>'d20 '+(rolls.length>1?rolls.join(' / ')+' 取 '+selected:rolls[0])+
    (modifier?(modifier>0?' + ':' − ')+Math.abs(modifier):'')+signedDice(bonus)+' = '+total;
  // One record, one line: who, what, the total and how it went. How it went keeps together where the line has to break. The sum behind it is on the line's label.
  const line=(outcome,sum,label,...parts)=>h('div.msg.msg-roll.msg-battle',{'data-outcome':outcome,'data-combat-sequence':String(entry.sequence)},
    h('p.roll-line.msg-c',{'data-hint':sum},die(),h('span.roll-name',{'data-unit':entry.actorId||null},actor),h('span.roll-label',{},...[label].flat()),h('span.roll-end',{},...parts.filter(Boolean))));
  const total=value=>h('b.roll-total',{},String(value)),edge=roll=>modes[roll.mode]&&roll.mode!=='normal'?h('span.roll-edge',{'data-edge':roll.mode},modes[roll.mode]):null,
    why=roll=>roll.why?[roll.mode==='normal'?'':modes[roll.mode],roll.why].filter(Boolean).join('：'):'';
  if(attack&&Array.isArray(attack.rolls)&&attack.rolls.length){
    const target=(entry.presentation?.units||[]).find(unit=>unit.id!==entry.actorId),verdict=attack.critical?'重击':attack.hit?'命中':attack.graze?'擦掠':'未命中';
    const type=attack.damageType,used=attack.effectiveDice?.length?attack.effectiveDice:attack.damageRolls||[];
    // "4 + 2 挥砍 + 神圣惩击 8 光耀 = 14": each part keeps its own type when they differ.
    const extras=attack.extras||[],mixed=extras.some(e=>e.damageType!==type);
    const hurt=Number.isFinite(attack.damage)&&attack.damage>0,harm=hurt?'伤害 '+(used.length?used.join(' + '):'')+(used.length&&attack.damageModifier?(attack.damageModifier>0?' + ':' − ')+Math.abs(attack.damageModifier):'')+
      (mixed&&type?' '+ruleName(type):'')+extras.map(e=>' + '+e.name+' '+e.damage+(mixed?' '+ruleName(e.damageType):'')).join('')+(used.length?' = ':'')+attack.damage+(type&&!mixed?' '+ruleName(type):''):'';
    const thrown=math(attack.rolls,attack.selected,attack.modifier-(attack.bonusRolls||[]).reduce((a,b)=>a+b,0),attack.total,attack.bonusRolls||[])+(attack.armorClass>0?' 对 AC '+number(attack.armorClass):'');
    const node=line(attack.hit||attack.critical?'success':attack.graze?'neutral':'failure',[why(attack),thrown,harm].filter(Boolean).join(' · '),[glyph('sword','攻击'),target?h('span.roll-target',{'data-unit':target.id},nameFor(target.id)):null],
      edge(attack),total(attack.total),h('span.roll-result',{},verdict),hurt?h('span.roll-harm',{},wordGlyph(mixed||!type?'':ruleName(type))||glyph('blood','伤害'),h('b',{},String(attack.damage))):null);
    node.dataset.attack=attack.critical?'critical':attack.hit?'hit':attack.graze?'graze':'miss';
    return node;
  }
  if(entry.kind==='initiative'&&entry.check?.rolls?.length){
    const {rolls,selected,modifier}=entry.check;
    return line('neutral',math(rolls,selected,modifier,entry.check.total),'先攻',total(entry.check.total));
  }
  // A save or check rolled in the fight (death save, concentration, Medicine, Search) reads the same way.
  const check=entry.check;
  if(check&&Array.isArray(check.rolls)&&check.rolls.length&&check.mode!=='automatic-failure'){
    const parts=recordedCheckParts(check),bonus=check.bonusRolls||[];
    // A check's modifier is its own; its bonus dice (Bless, Guidance) stand beside it. An attack's modifier includes them.
    const thrown=math(check.rolls,check.selected,check.modifier,check.total,bonus)+(parts.dc!=='—'?' 对 DC '+parts.dc:'');
    const node=line(parts.verdict==='成功'?'success':parts.verdict==='失败'?'failure':'neutral',[why(check),thrown].filter(Boolean).join(' · '),parts.label,
      edge(check),total(check.total),parts.verdict?h('span.roll-result',{},parts.verdict):null);
    for(const [key,value] of Object.entries(natural(check,actor)))node.setAttribute(key,value);
    return node;
  }
  return null;
}

/**
 * Steps own their order. InitialResult is often a copy of the last mechanical
 * step, so it contributes only facts not present in those steps. Combat sequence
 * alone is not an identity: each new combat starts counting again.
 */
export function activityResultItems(entry){
  const steps=(entry.steps||[]).filter(step=>step.result);
  const sources=steps.length?steps.map(step=>({result:step.result,fallback:false})):
    entry.initialResult?[{result:entry.initialResult,fallback:false}]:[];
  if(steps.length&&entry.initialResult)sources.push({result:entry.initialResult,fallback:true});
  const items=[],combatSeen=new Set(),stepLogs=new Set(),stepChecks=new Set();
  for(const {result,fallback} of sources){
    const logs=result.combatLog||[],key=checkKey(result.check);
    // A save/check may be attached both to Resolution and to its CombatEntry.
    const inLog=key&&logs.some(log=>checkKey(log.check)===key);
    if(result.check&&!inLog&&(!fallback||!stepChecks.has(key)))items.push({type:'check',check:result.check,...(result.outcome?{outcome:result.outcome}:{})});
    if(!fallback&&key)stepChecks.add(key);
    for(const log of logs){
      const combatId=log.presentation?.combatId;
      const identity=combatId?JSON.stringify([combatId,log.sequence]):'';
      const saved=JSON.stringify(log);
      if(identity&&combatSeen.has(identity)||fallback&&!identity&&stepLogs.has(saved))continue;
      if(identity)combatSeen.add(identity);
      if(!fallback)stepLogs.add(saved);
      const logCheck=checkKey(log.check);
      // A fallback can carry additional combat text, but must not repeat a
      // check already displayed in an earlier step of this same activity.
      const includeCheck=!fallback||!stepChecks.has(logCheck);
      items.push({type:'combat',entry:log,includeCheck});
      if(!fallback&&logCheck)stepChecks.add(logCheck);
    }
  }
  if(!items.some(item=>item.type==='check'||item.entry.check)&&entry.ruling?.check)
    items.push({type:'check',check:entry.ruling.check});
  return items;
}

// Only the exact system-generated copy is redundant. Authored narrative and the
// old combat.start instructional summary retain their own text.
export function duplicatesCombatNarrative(entry){
  if(entry.narrativeSource!=='system'||!entry.narrative)return false;
  const results=[entry.initialResult,...(entry.steps||[]).map(step=>step.result)].filter(Boolean);
  return results.some(result=>result.combatLog?.length&&entry.narrative===result.combatLog.map(log=>log.text).join('\n'));
}
