// What the six abilities and the eighteen skills are for: the words a player needs while choosing or rolling.
import {h} from '../dom.js';
import {abilityLabel,skillLabel} from '../rule-labels.js';

const ABILITY={
  strength:'近战命中和伤害、推撞与擒抱、攀爬跳跃、负重。',
  dexterity:'远程和灵巧武器的命中与伤害、护甲等级、先攻、躲开火球和陷阱。',
  constitution:'每级的生命值、受伤时保持专注、扛住毒素与寒冷。',
  intelligence:'知识与推理；法师用它施法。',
  wisdom:'察觉动静、看穿意图、抵抗迷惑与恐惧；牧师、德鲁伊、游侠用它施法。',
  charisma:'说服、欺瞒、威吓、表演；吟游诗人、圣武士、术士、邪术师用它施法。'};
const SKILL={
  acrobatics:['dexterity','在窄处、滑处保持平衡，翻滚腾挪，挣脱擒抱。'],'animal-handling':['wisdom','安抚、驾驭动物，看懂它们想做什么。'],
  arcana:['intelligence','辨认法术、魔法物品、符文和异界生物。'],athletics:['strength','攀爬、跳远、游泳，挣脱擒抱。'],
  deception:['charisma','说谎、伪装、骗过对方。'],history:['intelligence','想起旧事、王国、战争和古老的器物。'],
  insight:['wisdom','看穿对方的心思，听出话里真假。'],intimidation:['charisma','用威势或威胁逼人就范。'],
  investigation:['intelligence','翻找线索，从痕迹推断出发生过什么，识破幻象。'],medicine:['wisdom','稳住濒死的同伴，诊断伤病、判断死因。'],
  nature:['intelligence','认识地形、动植物和天气。'],perception:['wisdom','看见、听见或闻到不对劲的东西：埋伏、暗门、脚步声。'],
  performance:['charisma','演奏、歌唱、讲故事、演戏。'],persuasion:['charisma','以理和善意说动别人。'],
  religion:['intelligence','认识神祇、仪式、圣徽和不死生物。'],'sleight-of-hand':['dexterity','扒窃、藏东西、变戏法、暗中动手脚。'],
  stealth:['dexterity','躲藏、潜行，不被看见也不被听见。'],survival:['wisdom','追踪脚印、辨别方向、觅食、预知天气。']};
const slug=id=>String(id??'').trim().toLowerCase().replace(/[ _]+/g,'-');

export function basicCard(id,note=''){
  const short=slug(id),key=short.length===3?Object.keys(ABILITY).find(a=>a.startsWith(short))||short:short,skill=SKILL[key],text=ABILITY[key]||skill?.[1];
  if(!text)return null;
  const name=skill?skillLabel(key.split('-').map(w=>w==='of'?w:w[0].toUpperCase()+w.slice(1)).join(' ')):abilityLabel(key);
  return [h('p.pop-title',{},name),h('p.pop-facts',{},[skill?abilityLabel(skill[0])+'技能':'属性',note].filter(Boolean).join(' · ')),h('p',{},text)];
}
