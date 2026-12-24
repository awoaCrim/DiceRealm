// Engine prose on the player page (visual-v3 §5). The server writes a choice's price and note for the
// host and the AI DM: ability ids, how the engine settles it, English rule names. The player reads the
// price as the turn budget chips say it, and of the note the first sentence (what the choice does) and
// whom an area reaches. Display only: choices are still sent by their kind and target.
import {ruleText,abilityAbbreviations,resourceName} from '../rule-labels.js';
import {masteries} from './dnd.js';

const SHAPES={Sphere:'球形',Emanation:'散发',Cube:'立方',Cone:'锥形',Line:'线形',Cylinder:'圆柱'};
const ACTIONS={Attack:'攻击',Utilize:'使用',Help:'协助',Magic:'魔法'};
// The server marks every standard-combat choice with its ruleset; it says nothing about the choice.
const STANDARD_RANGE='标准2024模式 · 每格5尺';

// Weapon masteries by name (Nick：…, Graze …); Slow is also a spell, so only as a mastery's own heading.
const MASTERY=/(?<![A-Za-z])(Nick|Vex|Graze|Cleave|Push|Sap|Topple|Slow(?=[：:]))(?![A-Za-z])/g;
export function playerText(text){
  return ruleText(abilityAbbreviations(String(text??'').replace(MASTERY,m=>masteries[m]??m).replace(/(?<![A-Za-z])(STR|DEX|CON|INT|WIS|CHA)失败/g,'$1豁免失败')
    .replace(/(?<![A-Za-z])(?:Sphere|Emanation|Cube|Cone|Line|Cylinder)(?![A-Za-z])/g,m=>SHAPES[m])
    .replace(/(?<![A-Za-z])(Attack|Utilize|Help|Magic) ?动作/g,(_,a)=>ACTIONS[a]+'动作')
    .replace(/(\d) ?HP(?![A-Za-z])/g,'$1点生命').replace(/(?<![A-Za-z])HP(?![A-Za-z])/g,'生命值')));
}

// Longest first: a phrase is replaced before any shorter phrase inside it.
const COSTS=[['先编辑分配；确认施放时才消耗1 Magic动作','分配好后施放：动作'],['1 Magic动作 + 原来源资源；还须本人施法确认','动作 + 法术位'],
  ['1 个 Attack 动作（逐次选择攻击目标）','动作'],['本次 Attack 动作剩余攻击 ×1','本次攻击动作的下一击'],['1 个 Attack 动作中的一次攻击','攻击动作中的一击'],
  ['1 个 Utilize 动作','动作'],['1 个 Help 动作','动作'],['1 Magic动作','动作'],['1 个动作','动作'],
  ['1 附赠动作','附赠动作'],['1附赠动作','附赠动作'],['1 次反应','反应'],['1反应','反应'],['此来源无资源消耗','']];
export function costText(cost){
  let text=String(cost??'').replace(/(?:Spell Slots|Hit Dice) \([^)]+\)/g,resourceName);
  for(const [from,to] of COSTS)text=text.split(from).join(to);
  // An equipment change that takes no adventure time ("0 秒") has no price to show.
  return playerText(text.split(/[;；]/).map(part=>part.trim()).filter(part=>part&&!/^0 ?秒$/.test(part)).join(' · ')
    .replace(/(\d+) ?秒/g,(m,n)=>n>=3600&&n%3600===0?n/3600+' 小时':n>=60&&n%60===0?n/60+' 分钟':m));
}

// The first sentence, and an area's reach ("目标：…" later in the note, allies marked 同伴).
export function noteText(note){
  const text=String(note??'').trim(),end=text.indexOf('。'),reach=/目标：([^。]+)。/.exec(text);
  return playerText((end<0?text:text.slice(0,end+1))+(reach&&end>=0&&reach.index>end?' 波及：'+reach[1]+'。':''));
}

// A spell read as one spell: how it is cast, how long it holds and what it does, on one line
// ("动作 · 专注 1 分钟 · 攻击和豁免减1d4"). Rules every spell shares (one slot a turn, a new concentration
// ends the old) are the rulebook's, not each card's. `cast`: the action part of a combat price; empty outside a fight.
// Left to the rulebook or said elsewhere on the card: shared slot and concentration rules, the duration
// (the card says 专注 N 分钟) and who it reaches (the targets are listed under it).
const SHARED_RULES=/每个回合最多消耗一个法术位。|[，,]?替换原专注|[，,]?至法术结束（最多[^）]*）/g;
export function spellSummary(note,cast=''){
  const text=String(note??'').replace(SHARED_RULES,''),hold=/专注(?:最多)?\s*(\d+)\s*分钟/.exec(text);
  const effect=noteText(text.replace(/[；;]?\s*专注(?:最多)?\s*\d+\s*分钟[^。；;]*[。；;]?/,'')).replace(/\s*波及：.*$/,'').replace(/[。；;]+$/,'');
  return [cast?costText(cast):'',hold?'专注 '+hold[1]+' 分钟':'',effect].filter(Boolean).join(' · ');
}
// What pays for a spell (a slot level, a free use, nothing for a cantrip), from the price's resource part.
export function payText(resource){
  const name=String(resource??'').trim().replace(/\s*×\s*1$/,'');
  if(!name||/此来源无资源消耗|不消耗法术位/.test(name))return '不耗法术位';
  if(name==='戏法')return '戏法';
  // A free use is just 免费: where it comes from (背景 · 专长 · 法表) is on the character sheet.
  return playerText(resourceName(name).replace(/^免费施放：.*$/,'免费'));
}

// A choice's lines under its label: target, price, reach and what it does; a line the label already says is left out.
// A choice the AI DM offered from the sheet (equipment, an item, a spell or feature to record) carries
// the host's bookkeeping notes; the player reads only what it takes.
const NO_PRICE=/请求阶段|不消耗已记录/;
export function detailLines(label,details,category='action'){
  if(category!=='action')return [costText(details?.cost)].filter(text=>text&&!NO_PRICE.test(text)&&!String(label).includes(text));
  const range=[STANDARD_RANGE,'当前场景'].includes(details?.range)?'':playerText(details?.range);
  return [playerText(details?.targetLabel),costText(details?.cost),range,noteText(details?.note)]
    .map(text=>String(text??'').trim()).filter(text=>text&&text!=='无'&&!String(label).includes(text));
}

// A roll card's description ends with the choice it carries out ("目标：X。消耗：Y。"); the sentence
// before it is the server's consent wording for the host.
// A target the card's title already names is not repeated.
export function rollWhy(description,title=''){
  const text=String(description??''),m=/目标：(.+?)。消耗：(.+?)。\s*$/.exec(text);
  if(!m)return playerText(text);
  const target=playerText(m[1]),cost='消耗：'+(costText(m[2])||'无');
  return String(title).includes(target)?cost:'目标：'+target+' · '+cost;
}
