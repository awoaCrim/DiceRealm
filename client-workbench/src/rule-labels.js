// Display-only Chinese labels for D&D rule identifiers. Requests and stored values keep
// the canonical IDs; skill names match the Unity rules translation.
import data from './rule-names-generated.js';
export const abilityLabels={strength:'力量',dexterity:'敏捷',constitution:'体质',intelligence:'智力',wisdom:'感知',charisma:'魅力'};
export const skillLabels={
  Acrobatics:'体操','Animal Handling':'驯兽',Arcana:'奥秘',Athletics:'运动',Deception:'欺瞒',History:'历史',
  Insight:'洞悉',Intimidation:'威吓',Investigation:'调查',Medicine:'医药',Nature:'自然',Perception:'察觉',
  Performance:'表演',Persuasion:'游说',Religion:'宗教','Sleight of Hand':'巧手',Stealth:'隐匿',Survival:'求生'
};
const lookup=(labels,value)=>Object.hasOwn(labels,value)?labels[value]:value;
export const abilityLabel=value=>lookup(abilityLabels,value);
// A save forced by a spell records the spell's id as its skill (sacred-flame): it reads as the spell's name.
export const skillLabel=value=>Object.hasOwn(skillLabels,value)?skillLabels[value]:/^[a-z0-9]+(-[a-z0-9]+)*$/.test(value)?buildName('spell',value):value;
/** A recorded check is named by its skill, else by its ability. */
export const checkLabel=check=>check.skill?skillLabel(check.skill):abilityLabel(check.ability);

// Generated names shared with Unity (scripts/build_character_reference.py).
const ABILITIES={str:'力量',dex:'敏捷',con:'体质',int:'智力',wis:'感知',cha:'魅力',...abilityLabels};
const SIZES={T:'微型',S:'小型',M:'中型',L:'大型',H:'巨型',G:'超巨型'};

export function ruleName(value){
  const text=String(value??'').trim();
  return data.names[text.toLowerCase()]??text;
}
// Armor and weapon training: whole categories, or single weapons where a class gets only some
// martial weapons (a rogue's rapier).
const TRAINING={light:'轻甲',medium:'中甲',heavy:'重甲',shield:'盾牌',simple:'简易武器',martial:'军用武器',improvised:'临时武器'};
export const trainingName=id=>TRAINING[id]||buildName('equipment',id);
export function buildName(kind,id,fallback=id){
  return data.build[kind+':'+id]??ruleName(fallback);
}
// A character carries its background by English name; the sheet, the card and the builder read the same Chinese one.
// Everything a character is trained as, each with its own levels: 战士 1 级 / 野蛮人 1 级.
export function classLine(c){
  const classes=(c?.advancement?.classes||[]).filter(x=>x?.level>0),level=n=>n>0?' '+n+' 级':'';
  return classes.length>1?classes.map(x=>buildName('class',x.classId)+level(x.level)).join(' / '):c?.className?ruleName(c.className)+level(c.level):'';
}
export const backgroundName=name=>name?buildName('background',name.trim().toLowerCase().replace(/\s+/g,'-'),name):'';
export const abilityName=id=>ABILITIES[id]??ruleName(id);
export const sizeName=id=>SIZES[id]??ruleName(id);
const list=(values,name)=>values.map(v=>name(v.trim())).filter(Boolean).join('、');

// Source ids inside server prose ("Acid Splash（class:wizard）", "subclass:druid:moon") as names ("Acid Splash（法师）").
export const sourceText=text=>String(text??'').replace(/(?<![a-z])(?:subclass:[a-z0-9-]+:|class:|species:|background:)[a-z0-9-]+(?:\/[a-z0-9:-]+)*/g,m=>m.split('/').map(sourcePart).join(' · '));
// Composite feature strings built by the server's BuildEvaluator.
export function featureText(text){
  const value=String(text??'');
  if(value.startsWith('Languages: '))return '语言：'+list(value.slice(11).split(','),id=>buildName('language',id));
  if(value.startsWith('Size: ')){
    const [size,speed]=value.slice(6).split('; speed: ');
    return '体型：'+sizeName(size)+(speed?' · 速度：'+speed.replace(' ft',' 尺'):'');
  }
  if(value.startsWith('Saving throw proficiencies: '))return '豁免熟练：'+list(value.slice(28).split(','),ruleName);
  const sourced=sourceText(value);
  // A bare feature uses its feature translation: "Versatile" is also a weapon property (多用).
  return sourced===value?(data.build['feature:'+value]??ruleName(value)):sourced;
}

const VALUE_KIND={subclass:'subclass',languages:'language',language:'language',skill:'skill',skills:'skill',expertise:'skill','origin-feat':'feat',feat:'feat',
  versatile:'feat',masteries:'equipment',spell:'spell',spells:'spell',cantrip:'spell',cantrips:'spell'};
const SOURCE_KIND={subclass:'subclass',class:'class',species:'species',background:'background',feat:'feat'};

// The species lineages, as BuildChoices lists them.
const LINEAGE={drow:'卓尔','high-elf':'高等精灵','wood-elf':'木精灵',forest:'森林侏儒',rock:'岩侏儒',abyssal:'深渊血统',chthonic:'冥界血统',infernal:'炼狱血统'};
// The sacred and primal orders a cleric or druid takes up (BuildChoices).
const ORDER={protector:'守护者',thaumaturge:'奇术师',warden:'守卫者',magician:'魔术师'};
function sourcePart(part){
  const [kind,...rest]=part.split(':'),id=rest.join(':');
  if(kind==='lineage')return LINEAGE[id]??ruleName(id);
  if(id&&SOURCE_KIND[kind])return buildName(SOURCE_KIND[kind],id);
  // A bare part is a class, or a feature by its name (human/versatile).
  return id?ruleName(id):ORDER[part]??data.build['class:'+part]??data.build['feature:'+part[0].toUpperCase()+part.slice(1)]??ruleName(part);
}
function selectionValue(group,value){
  if(group==='size')return sizeName(value);
  // A tiefling's abyssal legacy is not the Abyssal language.
  if(group==='lineage')return LINEAGE[value]??ruleName(value);
  if(group==='spell-ability')return abilityName(value);
  if(VALUE_KIND[group])return buildName(VALUE_KIND[group],value);
  if(group.startsWith('tools'))return buildName('equipment',value);
  for(const kind of ['feat','spell','equipment','language','skill','class','species','background','feature']){
    const name=data.build[kind+':'+value];if(name)return name;
  }
  return ruleName(value);
}
// A resource's engine name ("Spell Slots (1st)") as the sheet reads it.
export const resourceName=name=>{
  const die=/^Hit Dice \((d\d+)\)$/.exec(name||'');
  if(die)return '生命骰（'+die[1]+'）';
  const slots=/^Spell Slots \((\d+)(?:st|nd|rd|th)\)$/.exec(name||'');
  if(slots)return slots[1]+' 环法术位';
  const channel=/^Channel Divinity \[([a-z]+)\]$/.exec(name||'');
  if(channel)return '引导神力（'+buildName('class',channel[1])+'）';
  // A spell a feat or species lets the character cast once without a slot: "Free: cure-wounds [background:acolyte/…]".
  const free=/^Free: ([a-z0-9-]+) \[(.+)\]$/.exec(name||'');
  if(free)return '免费施放：'+buildName('spell',free[1])+'（'+featureText(free[2])+'）';
  return featureText(name);
};

// Server prose that still carries canonical English names ("Human · 额外技能熟练") or source keys,
// read in Chinese. Whole names only, longest first, never inside a longer word.
let namePattern=null;
export function ruleText(text){
  // "Magic动作" is the 2024 Magic action, already a whole phrase ("Magic" alone reads 魔法动作);
  // a Shield reaction is the spell, not the armour.
  const value=String(text??'').replace(/Magic ?动作/g,'魔法动作').replace(/Shield ?反应/g,'护盾术反应')
    .replace(/(?:Spell|Pact) Slots \((\d)(?:st|nd|rd|th)\)/g,'$1 环法术位')
    .replace(/Free: ([a-z0-9-]+) \[[^\]]+\]/g,(_,id)=>'免费施放：'+buildName('spell',id))
    .replace(/(?<![a-z])(?:subclass:[a-z0-9-]+:|class:|species:|background:)[a-z0-9-]+(?:\/[a-z0-9:-]+)*/g,m=>m.split('/').map(sourcePart).join(' · '));
  namePattern??=new RegExp('(?<![A-Za-z0-9_-])(?:'+Object.keys(data.names).filter(k=>data.names[k]!==k).sort((a,b)=>b.length-a.length)
    .map(k=>k.replace(/[.*+?^${}()|[\]\\]/g,'\\$&')).join('|')+')(?![A-Za-z0-9_-])','gi');
  return value.replace(namePattern,m=>data.names[m.toLowerCase()]??m);
}
// The last look before a sentence is on the page (dom.js): rule terms the engine's Chinese prose still carries are read by
// their names, once each (维持生命 Preserve Life, Dodge / 闪避). A text wholly in English is a name or a code of its own.
const TERMS={attack:'攻击',search:'搜寻',dodge:'闪避',disengage:'撤离',help:'援助',utilize:'操作',ready:'准备',influence:'影响',study:'研究',
  evasion:'反射闪避','supreme healing':'至高治疗','blessed healer':'受祝治疗者','divine sense':'神圣感知','preserve life':'维持生命','divine spark':'神圣火花',
  scholar:'学者',origin:'起源',graze:'擦掠',cleave:'顺劈',topple:'失衡',push:'推离',slow:'迟缓',vex:'侵扰',nick:'轻捷',sap:'削弱',javelins:'标枪',daggers:'匕首',arrows:'箭',bolts:'弩矢'};
const TERM=new RegExp('(?<![A-Za-z0-9_-])(?:'+Object.keys(TERMS).sort((a,b)=>b.length-a.length).join('|')+')(?![A-Za-z0-9_-])','gi');
export function proseText(text){
  const value=String(text);
  if(!/[A-Za-z]{3}/.test(value)||!/[\u4e00-\u9fff]/.test(value))return value;
  return abilityAbbreviations(ruleText(value.replace(TERM,m=>TERMS[m.toLowerCase()]))).replace(/([\u4e00-\u9fff]{2,})(?: \/)? \1(?![\u4e00-\u9fff])/g,'$1')
    .replace(/([\u4e00-\u9fff]) (?=(?:动作|豁免|检定|伤害))/g,'$1');
}
// A server action label ("Acid Splash / 中心(3,3)（class:wizard）") in Chinese. Its leading name is read as a
// spell first: in a cast or reaction "Shield" is the spell, not the armour. The engine's bilingual self
// actions ("Dodge / 闪避") keep their Chinese half.
const BILINGUAL=/^(?:Dodge|Dash|Disengage|Search|Second Wind|Action Surge) \/ /;
// Ability abbreviations in engine prose ("CON豁免") read as their names.
export const abilityAbbreviations=text=>String(text??'').replace(/(?<![A-Za-z])(?:STR|DEX|CON|INT|WIS|CHA)(?![A-Za-z])/g,m=>ABILITIES[m.toLowerCase()]);
export function actionLabel(text){
  // The name ends at its target (" / ") or, for a spell on oneself, at its source or note ("（").
  const value=String(text??'').replace(BILINGUAL,''),cut=value.search(/ \/ |（/);
  const head=cut<0?value:value.slice(0,cut);
  const spell=data.build['spell:'+head.trim().toLowerCase().replace(/[^a-z0-9]+/g,'-')];
  return abilityAbbreviations(spell?spell+ruleText(value.slice(head.length)):ruleText(value));
}
// A label read on its own (a title, a line in the story): the name and its target as "钉锤 · 弯刀河匪".
export const shownLabel=text=>actionLabel(text).replace(/ \/ /g,' · ');
// The name of one option in a build choice group; special keys hold top-level build arrays.
const SPECIAL_KIND={$classSkills:'skill',$expertise:'skill',$cantrips:'spell',$spellbook:'spell',$preparedSpells:'spell'};
export function optionName(key,id){
  if(SPECIAL_KIND[key])return buildName(SPECIAL_KIND[key],id);
  if(String(key).startsWith('equipment:'))return buildName('equipment',id);
  return selectionValue(String(key).split('/').pop(),id);
}
