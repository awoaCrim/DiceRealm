// Engine prose on the player page (visual-v3 §5). The server writes a choice's price and note for the
// host and the AI DM: ability ids, how the engine settles it, English rule names. The player reads the
// price as the turn budget chips say it, and of the note the first sentence (what the choice does) and
// whom an area reaches. Display only: choices are still sent by their kind and target.
import {ruleText,abilityAbbreviations,resourceName} from '../rule-labels.js';
import {masteries} from './dnd.js';

const SHAPES={Sphere:'球形',Emanation:'散发',Cube:'立方',Cone:'锥形',Line:'线形',Cylinder:'圆柱'};
const ACTIONS={Attack:'攻击',Utilize:'使用',Help:'协助',Magic:'魔法'};
// The server marks every standard-combat choice with its ruleset; it says nothing about the choice.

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
  let text=String(cost??'').replace(/(?:Spell Slots|Hit Dice) \([^)]+\)|Channel Divinity \[[a-z]+\]/g,resourceName).replace(/Free: [a-z0-9-]+ \[[^\]]+\]/g,'免费施放');
  for(const [from,to] of COSTS)text=text.split(from).join(to);
  // An equipment change that takes no adventure time ("0 秒") has no price to show.
  return playerText(text.split(/[;；]/).map(part=>part.trim()).filter(part=>part&&!/^0 ?秒$/.test(part)).join(' · ')
    .replace(/(\d+) ?秒/g,(m,n)=>n>=3600&&n%3600===0?n/3600+' 小时':n>=60&&n%60===0?n/60+' 分钟':m));
}

// The first sentence of a note: what the choice does.
export function noteText(note){
  const text=String(note??'').trim(),end=text.indexOf('。');
  return playerText(end<0?text:text.slice(0,end+1));
}

// A spell read as one spell: how it is cast in a fight, how long it is concentrated on and what it does, on one line
// ("动作 · 专注 1 分钟 · 攻击和豁免减1d4"). Rules every spell shares are the rulebook's, not each card's.
const PARTS={action:'动作',bonus:'附赠动作',reaction:'反应',extra:'不耗动作'};
export function spellSummary(cast){
  const effect=noteText(cast?.effect).replace(/[。；;]+$/,'');
  return [PARTS[cast?.economy]||'',cast?.focusMinutes?'专注 '+cast.focusMinutes+' 分钟':'',effect].filter(Boolean).join(' · ');
}
// What pays for a spell (a slot level, a free use, nothing for a cantrip).
export function payText(resource){
  const name=String(resource??'').trim().replace(/\s*×\s*1$/,'');
  if(!name)return '不耗法术位';
  // A free use is just 免费: where it comes from (背景 · 专长 · 法表) is on the character sheet.
  return playerText(resourceName(name).replace(/^免费施放：.*$/,'免费'));
}

// A choice's lines under its label: target, price, reach and what it does; a line the label already says is left out.
// A choice the AI DM offered from the sheet (equipment, an item, a spell or feature to record) carries
// the host's bookkeeping notes; the player reads only what it takes.
export function detailLines(label,details,category='action'){
  if(category!=='action')return [costText(details?.cost)].filter(text=>text&&!String(label).includes(text));
  return [playerText(details?.targetLabel),costText(details?.cost),playerText(details?.range),noteText(details?.note)]
    .map(text=>String(text??'').trim()).filter(text=>text&&text!=='无'&&!String(label).includes(text));
}

// What a roll is for: the choice it carries out, by its target and cost; for any other roll, the server's own words.
// A target the card's title already names is not repeated.
export function rollWhy(roll,title=''){
  if(!roll.target)return playerText(roll.description);
  const target=playerText(roll.target),cost='消耗：'+(costText(roll.cost)||'无');
  return String(title).includes(target)?cost:'目标：'+target+' · '+cost;
}
