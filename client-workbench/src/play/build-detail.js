// What the builder's hover card says about the thing under the pointer: the real rule facts from the
// catalog, then the rulebook's own text when the server has a rules pack.
import {h} from '../dom.js';
import {art} from './art.js';
import {ruleBody,ruleId} from './rulebook.js';
import {buildName,ruleName,ruleText,abilityName,sizeName,trainingName} from '../rule-labels.js';
import {schools,levelName,castingTime,spellRange,spellDuration,spellComponents,properties,masteries,kinds,damageType,coins,equipmentName} from './dnd.js';
import {primaryAbility} from './build-draft.js';

const FEAT_CATEGORY={O:'起源专长',G:'通用专长',FS:'战斗风格',EB:'传奇恩惠'};

const row=(label,value)=>value&&(!Array.isArray(value)||value.length)?h('div.bd-fact',{},h('dt',{},label),h('dd',{},value)):null;
const tags=list=>list.filter(Boolean).length?h('p.bd-tags',{},...list.filter(Boolean).map(t=>h('span',{},t))):null;
const abilityList=ids=>h('span.bd-abilities-inline',{},...ids.map(id=>h('span',{},art('ability',id),abilityName(id))));
const names=(list,kind)=>list.map(id=>buildName(kind,id)).join('、');

// The rulebook entry as DOM: nothing while it is on its way, nothing when there is none. A class,
// species or background shows only its facts: its whole text is too long for a hover card.
function rules(ctx,id,{strip=false}={}){
  const {rulebook,redraw}=ctx;
  if(!rulebook)return null;
  const entry=rulebook.peek(id);
  if(entry===undefined){void rulebook.get(id).then(redraw);return null;}
  if(!entry?.text)return null;
  let text=entry.text;
  if(strip){
    // The leading "标签：值" lines say what the structured facts above already say.
    const lines=text.split('\n');
    while(lines.length&&(!lines[0].trim()||/^[^：\n]{1,8}：|^(?:戏法|\d+环)（/.test(lines[0])))lines.shift();
    text=lines.join('\n');
  }
  return ruleBody(text);
}
const head=(kind,id,name,label,extra)=>h('header.bd-d-head',{},art(kind,id,label||name),h('div',{},h('h3',{},name),extra));

function classView(catalog,id,ctx){
  const c=catalog.classes.find(x=>x.id===id);if(!c)return null;
  const primary=primaryAbility(id),skills=c.skills.map(s=>buildName('skill',s)).join('、');
  return [head('class',id,buildName('class',id,c.name),c.label),
    h('dl.bd-d-facts',{},
      row('生命骰','d'+c.hitDie),row('主属性',primary&&abilityList([primary])),row('豁免熟练',abilityList(c.saves)),
      row('护甲',c.armor.length?c.armor.map(trainingName).join('、'):'无'),row('武器',c.weapons.map(trainingName).join('、')),
      row('技能','从 '+c.skills.length+' 项中选 '+c.skillCount+'：'+skills),
      row('一级特性',c.features.map(ruleText).join('、')),
      c.spellAbility?row('施法',abilityName(c.spellAbility)+' · 戏法 '+c.cantrips+' · 已准备 '+c.prepared+(c.spellbook?' · 法术书 '+c.spellbook:'')):null)];
}
function speciesView(catalog,id,ctx){
  const s=catalog.species.find(x=>x.id===id);if(!s)return null;
  return [head('species',id,buildName('species',id,s.name)),
    h('dl.bd-d-facts',{},
      row('体型',(s.sizes||[]).map(sizeName).join(' / ')),row('速度',s.speed+' 尺'),row('抗性',(s.resistances||[]).map(ruleName).join('、')),
      row('特性',s.features.map(ruleText).join('、')))];
}
function backgroundView(catalog,id,ctx){
  const b=catalog.backgrounds.find(x=>x.id===id);if(!b)return null;
  return [head('background',id,buildName('background',id,b.name)),
    h('dl.bd-d-facts',{},
      row('属性',abilityList(b.abilities)),row('技能',names(b.skills,'skill')),row('起源专长',b.feat&&buildName('feat',b.feat)),
      row('工具',names(b.tools.fixed,'equipment')))];
}
function featView(catalog,id,ctx){
  const f=catalog.feats.find(x=>x.id===id);if(!f)return null;
  return [head('feat',id,buildName('feat',id,f.name),'',tags([FEAT_CATEGORY[f.category]])),rules(ctx,ruleId.feat(id),{strip:true})];
}
// A summary line from the catalog ("用途：…；豁免：dexterity；伤害类型：acid"), shown only when the rulebook has no text.
function spellFallback(spell){
  const part=key=>spell.summary.split('；').find(p=>p.startsWith(key+'：'))?.slice(key.length+1);
  const use=part('用途');
  return use?h('p',{},ruleText(use)):null;
}
function spellView(catalog,id,ctx){
  const s=catalog.spells.find(x=>x.id===id);if(!s)return null;
  const text=rules(ctx,ruleId.spell(id),{strip:true});
  const missing=ctx.rulebook.peek(ruleId.spell(id))===null;
  return [head('spell',id,buildName('spell',id,s.name),'',tags([levelName(s.level)+(schools[s.school]?' · '+schools[s.school]+'系':''),s.concentration&&'专注',s.ritual&&'仪式'])),
    h('dl.bd-d-facts',{},row('施法时间',castingTime(s.casting)),row('距离',spellRange(s.range)),row('成分',spellComponents(s.components)),
      row('持续时间',spellDuration(s.duration,false))),
    text||(missing?spellFallback(s):null)];
}
function equipmentView(catalog,id,ctx){
  const e=catalog.equipment.find(x=>x.id===id);if(!e)return null;
  const weapon=!!e.weaponCategory,armor=['LA','MA','HA'].includes(e.kind),shield=e.kind==='S';
  const dice=weapon&&e.damage?e.damage+(damageType(id)?' '+damageType(id):'')+(e.versatileDamage?'（双手 '+e.versatileDamage+'）':''):'';
  const ac=armor?e.armorClass+(e.kind==='LA'?' + 敏捷':e.kind==='MA'?' + 敏捷（至多 +2）':''):shield?'+'+e.armorClass:'';
  return [head('equipment',id,equipmentName(id,e.name),'',tags([kinds[e.kind],weapon&&(e.weaponCategory==='martial'?'军用':'简易')])),
    h('dl.bd-d-facts',{},row('伤害',dice),row('护甲等级',ac),row('力量需求',e.strength?String(e.strength):''),row('隐匿',e.stealthDisadvantage?'劣势':''),
      row('属性',(e.properties||[]).map(p=>properties[p]||p).join('、')),row('精通',(e.mastery||[]).map(m=>masteries[m]||m).join('、')),
      row('重量',e.weightPounds?e.weightPounds+' 磅':''),row('价格',coins(e.price))),
    rules(ctx,ruleId.equipment(id),{strip:true})];
}
const views={class:classView,species:speciesView,background:backgroundView,feat:featView,spell:spellView,equipment:equipmentView};

// One thing's hover card. Rule text that arrives later paints the card again in place.
export function detailCard(catalog,{kind,id},rulebook){
  const holder=h('section.bd-d',{'data-kind':kind});
  const paint=()=>{const body=views[kind]?.(catalog,id,{rulebook,redraw:paint});holder.replaceChildren(...(body||[]).filter(Boolean));};
  paint();
  return holder;
}
