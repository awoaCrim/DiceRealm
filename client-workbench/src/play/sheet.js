// The player's character sheet: a rail of pages on the left, one column of one page beside it. Each page holds what a
// D&D player looks for (abilities, saves and skills; what can be done; features, spells and items), and the rulebook text
// of a thing is on its hover card. It only reads the server's character; `operations` and `itemActions` add the
// commands the seat may send.
import {h,number,signed} from '../dom.js';
import {ruleName,buildName,backgroundName,abilityName,featureText,sizeName,resourceName,trainingName,classLine} from '../rule-labels.js';
import {glyph,wordGlyph,pips} from '../glyphs.js';
import {icon} from '../icons.js';
import {art,faceArt,itemArt,resourceArt} from './art.js';
import {createPop} from './pop.js';
import {basicCard} from './basics.js';
import {ruleBody,ruleId} from './rulebook.js';
import {DRAG,dropOn} from './hands.js';
import {danger} from './model.js';
import {schools,levelName,castingTime,spellRange,spellDuration,spellComponents,kinds,properties,masteries,damageType,coins,d20Tax,weaponAttack,equipmentName} from './dnd.js';

const values=items=>(items||[]).filter(item=>item!=null);
const names=(items,name=ruleName)=>values(items).map(name).filter(Boolean).join('、');
const abilityKeys=['strength','dexterity','constitution','intelligence','wisdom','charisma'];
const recoveries={short:'短休恢复','short-one':'短休恢复一次',long:'长休恢复',manual:''};
// What the system leaves to the DM: the player describes it in chat.
const chatLine=()=>h('p.pop-chat',{},'在聊天里描述，由主持裁定。');
const fact=(label,value,act=null)=>value===''||value==null?null:h('div.sheet-fact',{},h('span',{},label),h('b',{},value),act);
const facts=(...pairs)=>{const rows=pairs.filter(Boolean).map(([label,value])=>fact(label,value)).filter(Boolean);return rows.length?h('div.sheet-facts',{},...rows):null;};
const tags=list=>{const items=values(list).filter(Boolean);return items.length?h('div.sheet-tags',{},...items.map(text=>h('span',{},text))):null;};
// An entry opens with a block of "标签：值" lines. A spell shows them as its facts; an item drops them,
// because the sheet already shows this character's own numbers for it.
function splitLead(text){
  const [first,...rest]=String(text).replace(/\r/g,'').split(/\n\s*\n/);
  const lines=first.split('\n'),pairs=lines.map(line=>/^([^：\n]{1,10})：(.+)$/.exec(line.trim()));
  if(!pairs.some(Boolean))return {pairs:[],body:text};
  return {pairs:pairs.filter(Boolean).map(match=>[match[1],match[2]]),body:rest.join('\n\n')};
}
// The opening words of a rule, plain: what a list says under a name. The rest is on the card. Headings, tables and the
// line render_character.py puts first («1级特性») are not its words.
function opening(text){
  const plain=part=>part.replace(/^[>\-\s]+/gm,'').replace(/\*+/g,'').replace(/\s+/g,' ').trim();
  return String(text||'').replace(/\r/g,'').replace(/^\s*(?:[#|].*|\d+级特性)$/gm,'').split(/\n\s*\n/).map(plain).find(Boolean)||'';
}
// Rulebook text arrives a moment after what the page already knows; a missing entry leaves that in place.
function ruleText(rulebook,id,{fallback=()=>[],lead=''}={}){
  const holder=h('div.sheet-rule');
  const show=entry=>{
    if(!entry?.text){holder.replaceChildren(...values(fallback()));return;}
    if(!lead){holder.replaceChildren(ruleBody(entry.text));return;}
    const {pairs,body}=splitLead(entry.text);
    holder.replaceChildren(...values([lead==='facts'?facts(...pairs):null,body.trim()?ruleBody(body):null]));
  };
  const known=rulebook?.peek(id);
  if(known!==undefined||!rulebook)show(known);else{show(null);rulebook.get(id).then(entry=>{if(entry)show(entry);});}
  return holder;
}

// portrait: the character's drawn portrait (a node) to head the sheet instead of the class emblem.
export function playerSheet(character,{elapsedSeconds=0,section='overview',rules=null,view=null,catalog=null,rulebook=null,operations=null,itemActions=null,spellActions=null,loadoutActions=null,portrait=null,hands:pass=null,picked='',onPick=null,placed='',onPlace=null,fresh=[]}={}){
  const ch=character||{},m=ch.buildMechanics,identity=ch.build?.identity;
  const classId=ch.build?.classId||String(ch.className||'').toLowerCase(),speciesId=ch.build?.speciesId||String(ch.species||'').toLowerCase();
  const equipmentOf=id=>catalog?.equipment.find(e=>e.id===id||e.id===({'scholars-pack':'scholar-s-pack','dungeoneers-pack':'dungeoneer-s-pack'})[id]);
  const ability=key=>values(ch.abilities).find(a=>a.name===key);
  const modifier=key=>{const a=ability(key);return a?a.modifier??Math.floor((a.score-10)/2):null;};
  const resources=values(ch.resources);
  const chatSpells=new Set(values(view?.chatSpells));
  const slots=resources.map(r=>({r,level:/^(?:Spell|Pact) Slots \((\d+)/.exec(r.name||'')?.[1]})).filter(x=>x.level);

  // What weighs on the character now: a name each, the rule text on hover.
  function statusItems(){
    const left=effect=>Number.isFinite(effect?.expiresAtSeconds)?Math.max(0,effect.expiresAtSeconds-elapsedSeconds):null;
    const timed=name=>values(ch.effects).find(e=>e.id==='condition/'+name);
    return [...values(ch.conditions).map(name=>({name:ruleName(name),sub:left(timed(name))?'剩 '+Math.ceil(left(timed(name))/60)+' 分钟':'',
      card:()=>ruleText(rulebook,ruleId.condition(name))})),
      ch.concentration?{name:'专注 · '+buildName('spell',ch.concentration.spellId),sub:'剩 '+Math.max(0,Math.ceil((ch.concentration.expiresAtSeconds-elapsedSeconds)/60))+' 分钟'}:null,
      ...values(ch.effects).filter(e=>!/^(condition|potion-fragile)\//.test(e.id)).map(effect=>{
        // An effect that lasts until a Long Rest (Prayer of Healing's mark) never runs out on the clock.
        const restful=effect.expiresAtSeconds>=Number.MAX_SAFE_INTEGER;
        const remaining=!restful&&Number.isFinite(effect.expiresAtSeconds)?Math.max(0,effect.expiresAtSeconds-elapsedSeconds):null;
        return {name:ruleName(effect.name||effect.id),sub:restful?'至长休':remaining!=null?remaining?'剩 '+Math.ceil(remaining/60)+' 分钟':'已到期':'',
          card:effect.description?()=>h('p',{},effect.description):null};
      }),
      ch.exhaustion>0?{name:'力竭 '+ch.exhaustion+' 级',sign:'hourglass',card:()=>ruleText(rulebook,'condition:xphb:exhaustion')}:null,
      ch.ordeal>0?{name:'复生磨难 −'+ch.ordeal,sign:'skull',card:()=>h('p',{},'死而复生的代价：每次 d20 检定 −'+ch.ordeal+'，每完成一次长休减轻 1 点。')}:null].filter(Boolean);
  }
  // A small tile that tells more on hover.
  function tip(tag,children,card){
    const el=h(tag,{tabindex:'0'},...children);
    if(card)pop.hover(el,card);
    return el;
  }

  // ── 属性：身上的状态，四个数，再是六行——左边属性，右边豁免和归它的技能；下方熟练与感官、设定 ──
  const stat=(label,value)=>h('div.sheet-stat',{},h('strong',{},value),h('span',{},label));
  const proficiency=(state,text)=>state==='is-expert'?'专精':state==='is-on'?text:'';
  const skillRow=(name,mod,state,cls='',id='')=>{
    const el=h('div.sheet-skill'+cls+(state?'.'+state:''),id?{}:{title:proficiency(state,'熟练')},h('i'),h('span',{},name),h('b',{},signed(mod)));
    if(id)pop.hover(el,()=>basicCard(id,proficiency(state,'熟练')));
    return el;
  };
  // Names in a list that each have a rule to read.
  const ruled=(items,name,id)=>{const list=values(items);return list.length?list.flatMap((item,i)=>[i?'、':null,tip('span.sheet-ruled',[name(item)],()=>ruleText(rulebook,id(item)))]):'';};
  function overview(){
    const saves=new Map(values(m?.savingThrows).map(s=>[s.ability,s])),skills=values(m?.skills);
    const rows=abilityKeys.map(key=>{
      const a=ability(key),save=saves.get(key);
      return h('section.sheet-ab',{},
        tip('div.sheet-ab-head',[h('span',{},abilityName(key)),h('b',{},signed(modifier(key))),h('small',{},a?String(a.score):'')],()=>basicCard(key)),
        h('div.sheet-ab-rows',{},
          save?skillRow('豁免',save.modifier,save.proficient?'is-on':'','.is-save'):null,
          ...skills.filter(s=>s.ability===key).map(s=>skillRow(ruleName(s.name||s.id),s.modifier,s.expertise?'is-expert':s.proficient?'is-on':'','',s.id||s.name))));
    });
    const traits=facts(['被动察觉',Number.isFinite(m?.passivePerception)?String(m.passivePerception):''],
      ['护甲',names(m?.armorTraining,trainingName)],['武器',names(m?.weaponTraining,trainingName)],
      ['工具',names(m?.tools,id=>buildName('equipment',id))],['语言',names(m?.languages,id=>buildName('language',id))],
      ['专长',ruled(m?.feats,id=>buildName('feat',id),ruleId.feat)],['武器精通',ruled(m?.masteries,id=>buildName('equipment',id),ruleId.equipment)],['抗性',names(m?.resistances)]);
    const story=identity&&(identity.appearance||identity.personality||identity.backstory||identity.alignment)?facts(
      ['阵营',identity.alignment?buildName('alignment',identity.alignment):''],['称谓',identity.pronouns],['外貌',identity.appearance],['性格',identity.personality],['背景故事',identity.backstory]):null;
    const states=statusItems().map(x=>tip('span.sheet-chip.is-state',[wordGlyph(x.name,'',x.sign),h('b',{},x.name),x.sub?h('small',{},x.sub):null],x.card?()=>card(x.name,'',null,[x.card()]):null));
    return h('div.sheet-over',{},states.length?h('div.sheet-chips',{},...states):null,
      h('div.sheet-stats',{},stat('护甲等级',number(ch.armorClass)),Number.isFinite(m?.initiativeBonus)?stat('先攻',signed(m.initiativeBonus)):null,
        m?.speed?stat('速度（尺）',m.speed):null,stat('熟练加值',signed(ch.proficiencyBonus))),
      h('div.sheet-abs',{},...rows),
      traits?h('section.sheet-block',{},h('h4',{},'熟练与感官'),traits):null,story?h('section.sheet-block',{},h('h4',{},'设定'),story):null);
  }

  // ── 动作：资源一行小牌，手里的武器，再按动作 / 附赠动作 / 反应 / 不占动作列出能做的事；说明都在悬停里 ──
  const strike=attack=>[h('span.sheet-pill.is-hit',{title:'攻击加值'},signed(attack.hit)),h('span.sheet-pill',{title:'伤害'},attack.damage+(attack.type?' '+attack.type:''))];
  const economies=[['action','动作'],['bonus','附赠动作'],['reaction','反应'],['free','不占动作']];
  function actionsPage(){
    const inHand=values(ch.inventory).filter(i=>hands.has(i.id)).map(i=>({item:i,equipment:equipmentOf(i.id)})).filter(w=>w.equipment?.weaponCategory);
    const card=(name,kind,note,extra=[],pic=null)=>[pic?h('header.pop-head',{},pic,h('p.pop-title',{},name)):h('p.pop-title',{},name),kind?h('p.pop-kicker',{},kind):null,note?h('p',{},note):null,...extra];
    const pools=resources.map(r=>{const name=resourceName(r.name),picture=resourceArt(r.name)||glyph(/^hit dice/i.test(r.name)?'die':'spark');return tip('span.sheet-chip',[picture,h('span',{},/^Free: /.test(r.name)?name.replace(/（.*$/,''):name),pips(r.current,r.maximum)],
      ()=>card(name,[r.current+' / '+r.maximum,recoveries[r.recovery]??r.recovery].filter(Boolean).join(' · '),r.description||''));});
    // Spells cast as a bonus action or reaction join those groups; the rest are the Magic action.
    const spellsBy=new Map();
    for(const spell of values(ch.spellcasting?.spells).filter(x=>x.prepared!==false)){
      const info=catalog?.spells.find(x=>x.id===spell.id),when=castingTime(info?.casting);
      const economy=when==='附赠动作'?'bonus':when==='反应'?'reaction':null;
      if(economy)spellsBy.set(economy,[...(spellsBy.get(economy)||[]),{id:spell.id,name:buildName('spell',spell.id,spell.name||spell.id),
        note:info?.summary||spell.summary||'',chat:chatSpells.has(spell.id),kind:[Number.isFinite(info?.level??spell.level)?levelName(info?.level??spell.level):'',when].filter(Boolean).join(' · ')}]);
    }
    const all=values(view?.actions);
    const groups=economies.map(([key,label])=>{
      const tiles=[...all.filter(a=>a.economy===key).map(a=>{
        const weapons=a.id==='attack'?inHand.map(({item,equipment})=>{const at=weaponAttack(ch,equipment);
          return h('p.pop-line',{},h('span',{},equipmentName(item.id,item.name)),h('b',{},signed(at.hit)+' · '+at.damage+(at.type?' '+at.type:'')));}):[];
        return tip('div.sheet-act'+(a.maximum>0&&a.current<=0?'.is-spent':''),[art('action',a.id,a.name),h('span',{},a.name),a.maximum>0?pips(a.current,a.maximum):null],
          ()=>card(a.name,[label,a.resource?resourceName(a.resource)+' '+a.current+' / '+a.maximum:''].filter(Boolean).join(' · '),a.note,[...weapons,a.chat?chatLine():null],art('action',a.id,a.name)));
      }),...(spellsBy.get(key)||[]).map(x=>tip('div.sheet-act.is-spell',[art('spell',x.id,x.name),h('span',{},x.name)],()=>card(x.name,x.kind,x.note,[x.chat?chatLine():null],art('spell',x.id,x.name))))];
      return tiles.length?h('section.sheet-block',{},h('h4',{'data-kind':key},key==='free'?null:h('i.pl-gem',{'aria-hidden':'true'}),label),h('div.sheet-acts',{},...tiles)):null;
    });
    const bag=new Map(inHand.length?inventory().map(row=>[row.key,row]):[]);
    return h('div.sheet-actions',{},
      pools.length?h('div.sheet-chips',{},...pools):null,
      inHand.length?h('section.sheet-block',{},h('h4',{},'手中武器'),h('div.sheet-arms',{},...inHand.map(({item,equipment})=>{const name=equipmentName(item.id,item.name);
        return tip('div.sheet-arm',[art('equipment',itemArt(item),name),h('span',{},name),...strike(weaponAttack(ch,equipment))],bag.get('item:'+item.id).card);}))):null,
      ...groups);
  }

  // ── 列表（能力、法术、背包）：名字下面一句话，全文在悬停卡上 ──
  const references=new Map(values(rules?.featureDetails).map(detail=>[detail.index,detail]));
  const groupOrder=['物种能力','职业能力','专长','其他能力'];
  const features=()=>(ch.features||[]).map((raw,index)=>({raw,index,label:m?.feats?.includes(raw)?buildName('feat',raw):featureText(raw)})).filter(item=>item.raw!=null&&!/^(语言|体型|豁免熟练)：/.test(item.label))
    .map(item=>{
      const full=references.get(item.index);
      return {key:'feature:'+item.index,...(fresh.includes(item.raw)?{pills:[h('span.sheet-pill.is-hit',{},'新')]}:{}),label:item.label===item.raw&&full?.name||item.label,group:full?.group||'其他能力',
        note:full?.text?opening(full.text):'规则书里没有找到这项能力的正文',
        card:()=>full?.text?[h('p.pop-title',{},full.name||item.label),h('p.pop-kicker',{},full.group||''),ruleBody(full.text.replace(/^\s*\d+级特性\s*$/m,''))]:[]};
    }).sort((a,b)=>groupOrder.indexOf(a.group)-groupOrder.indexOf(b.group));

  function spells(){
    const map=new Map(values(ch.spellcasting?.spells).map(spell=>[spell.id,spell]));
    for(const grant of values(m?.spellGrants))if(!map.has(grant.id))map.set(grant.id,{id:grant.id});
    return [...map.values()].map(spell=>({spell,info:catalog?.spells.find(s=>s.id===spell.id)}))
      .sort((a,b)=>((a.spell.level??a.info?.level??99)-(b.spell.level??b.info?.level??99))).map(({spell,info})=>{
        const level=spell.level??info?.level,name=buildName('spell',spell.id,spell.name||spell.id);
        const grants=values(m?.spellGrants).filter(g=>g.id===spell.id);
        return {key:'spell:'+spell.id,label:name,group:Number.isFinite(level)?levelName(level):'其他来源',art:art('spell',spell.id,name),...castable(spell.id,name),
          dim:spell.prepared===false,
          note:[castingTime(info?.casting),spellRange(info?.range),info?.concentration?'专注':'',info?.ritual?'仪式':'',spell.prepared===false?'未准备':''].filter(Boolean).join(' · ')||spell.summary||'',
          card:()=>h('div.sheet-entry-body',{},h('header.pop-head',{},art('spell',spell.id,name),h('p.pop-title',{},name)),
            h('p.sheet-kicker',{},[Number.isFinite(level)?levelName(level):'',schools[info?.school]?schools[info.school]+'系':'',spell.prepared===false?'未准备':''].filter(Boolean).join(' · ')),
            tags([info?.ritual?'可仪式施放':'',...grants.map(g=>featureText(g.source)+(g.freeUses>0?' · 免费 '+g.freeUses+' 次':''))]),
            ruleText(rulebook,ruleId.spell(spell.id),{lead:'facts',fallback:()=>[
              info?.casting?facts(['施法时间',castingTime(info.casting)],['距离',spellRange(info.range)],['成分',spellComponents(info.components)],
                ['持续',spellDuration(info.duration,info.concentration)]):null,
              info?.summary||spell.summary?h('p.sheet-summary',{},info?.summary||spell.summary):null]}),
            chatSpells.has(spell.id)?chatLine():null)};
      }).concat(itemSpells());
  }
  // A spell that can be cast from here says so, and opens on what to cast it at and with.
  function castable(id,name){
    const cast=spellActions?.(id);
    return cast?{pills:[h('span.sheet-pill.is-hit',{},'施放')],menu:()=>[h('p.pop-menu-title',{},name),...cast()]}:{};
  }
  // Spells cast from a magic item's charges or read from a scroll, listed under that item.
  function itemSpells(){
    const bySource=new Map();
    for(const o of values(view?.spells).filter(o=>/^(charges|scroll):/.test(o.resource||''))){
      const k=o.source+'\u0000'+o.spellId;
      if(!bySource.has(k))bySource.set(k,[]);
      bySource.get(k).push(o);
    }
    return [...bySource.values()].map(list=>{
      const o=list[0],info=catalog?.spells.find(s=>s.id===o.spellId),name=buildName('spell',o.spellId,o.name||o.spellId);
      const scroll=o.resource.startsWith('scroll:'),costs=list.map(x=>Number(x.resource.split(':')[2])).filter(Number.isFinite);
      // "scroll:<item>:<level>" or "charges:<item>:<cost>:<level>": the lowest level it is cast at.
      const level=info?.level??Math.min(...list.map(x=>Number(x.resource.split(':').at(-1))));
      const cost=scroll?'读后卷轴消失':costs.length>1?costs[0]+'–'+costs[costs.length-1]+' 发充能':costs[0]+' 发充能';
      // A scroll above the reader's levels: the check rolled as it is cast.
      const check=scroll&&o.readDc;
      return {key:'item-spell:'+o.id,label:name,group:o.source,art:art('spell',o.spellId,name),...castable(o.spellId,name),dim:!list.some(x=>x.available),
        note:[castingTime(info?.casting),spellRange(info?.range),info?.concentration?'专注':'',cost].filter(Boolean).join(' · '),
        card:()=>h('div.sheet-entry-body',{},h('header.pop-head',{},art('spell',o.spellId,name),h('p.pop-title',{},name)),
          h('p.sheet-kicker',{},[Number.isFinite(level)?levelName(level):'',schools[info?.school]?schools[info.school]+'系':''].filter(Boolean).join(' · ')),
          tags([cost,check?'先过施法检定 DC '+check:'','豁免 DC '+o.saveDc,'法术攻击 '+signed(o.attackBonus-d20Tax(ch)),...list.filter(x=>!x.available).map(x=>x.reason).filter((r,i,a)=>r&&a.indexOf(r)===i)]),
          ruleText(rulebook,ruleId.spell(o.spellId),{lead:'facts',fallback:()=>[info?.summary?h('p.sheet-summary',{},info.summary):null]}))};
    });
  }
  function spellHead(){
    const casting=ch.spellcasting;
    if(!casting)return null;
    return h('div.sheet-band',{},
      casting.ability!=='multiple'?[fact('施法属性',abilityName(casting.ability)),fact('法术攻击',signed(casting.attackBonus-d20Tax(ch))),fact('豁免 DC',number(casting.saveDc))]:null,
      ...slots.map(({r,level})=>h('div.sheet-fact',{},h('span',{},level+' 环法术位'),pips(r.current,r.maximum))));
  }

  const details=new Map(values(view?.itemDetails).map(d=>[d.id,d]));
  // What sort of thing an item is: things of a kind lie side by side in the bag.
  const shelves=['武器','护甲','魔法物品','工具','冒险装备'];
  function shelf(equipment,detail){
    if(equipment?.weaponCategory||equipment?.kind==='A'||detail?.category==='weapon')return '武器';
    if(['LA','MA','HA','S'].includes(equipment?.kind)||detail?.category==='armor')return '护甲';
    if(detail?.category==='magic')return '魔法物品';
    if(detail?.category==='tool'||['AT','T','INS','GS'].includes(equipment?.kind))return '工具';
    return '冒险装备';
  }
  // The weapons in hand (the active melee set's two hands and the ranged one). What is held or worn is lit; the word is on its card.
  const hands=new Set([ch.playState?.loadout?.meleeMainHandId,ch.playState?.loadout?.meleeOffHandId,ch.playState?.loadout?.rangedMainHandId].filter(Boolean));
  function inventory(){
    return values(ch.inventory).filter(item=>item.quantity>0&&!/-piece$/.test(item.id)).map(item=>{
      const name=equipmentName(item.id,item.name),equipment=equipmentOf(item.id),detail=details.get(item.id);
      const attack=equipment?.weaponCategory?weaponAttack(ch,equipment):null;
      const inHand=hands.has(item.id);
      // A bundle of ammunition counts in pieces: 箭 20, not one 箭(20).
      return {key:'item:'+item.id,label:detail?.pieces?equipmentName(detail.piece,name):name,art:art('equipment',itemArt(item),name),count:item.quantity*(detail?.pieces||1),on:inHand||item.equipped&&!attack,
        shelf:shelf(equipment,detail),shared:item.shared?'共用':'',worn:inHand||item.equipped&&!attack?'已装备':'',item,
        menu:()=>{const acts=[...(itemActions?values(itemActions(item.id)):[]),...(pass?.forItem(item)||[])].filter((node,i,all)=>!node.matches?.('p')||!all.some(x=>x.matches?.('button')));return acts;},
        card:()=>[h('header.pop-head',{},art('equipment',itemArt(item),name),h('p.pop-title',{},name)),
          h('p.pop-kicker',{},[kinds[equipment?.kind]||({weapon:'武器',armor:'护甲',tool:'工具',magic:'魔法物品',gear:'冒险装备'})[detail?.category]||'',
            equipment?.weaponCategory?({simple:'简易',martial:'军用'})[equipment.weaponCategory]:'',slotsOf(item.id)||(inHand||item.equipped?'已装备':''),item.shared?'全队共用':''].filter(Boolean).join(' · ')),
          facts(attack?['攻击',signed(attack.hit)]:null,
            attack?['伤害',attack.damage+(attack.type?' '+attack.type:'')+(attack.versatile?'（双手 '+attack.versatile+'）':'')]:null,
            equipment?.properties.length?['属性',equipment.properties.map(p=>properties[p]||p).join('、')]:null,
            equipment?.mastery.length?['精通',equipment.mastery.map(x=>masteries[x]||x).join('、')+(attack?.mastery.length?'':'（未掌握）')]:null,
            equipment?.armorClass?['护甲等级',equipment.kind==='S'?'+'+equipment.armorClass:equipment.armorClass+({LA:' + 敏捷',MA:' + 敏捷（至多 2）'})[equipment.kind]||String(equipment.armorClass)]:null,
            equipment?.strength?['力量要求',equipment.strength]:null,equipment?.stealthDisadvantage?['隐匿','劣势']:null,
            detail?.hasWeight||equipment?.weightPounds?['重量',(detail?.hasWeight?detail.weightPounds:equipment.weightPounds)+' 磅']:null,
            detail?.hasPrice||equipment?.price?['价格',coins(detail?.hasPrice?detail.priceCp:equipment.price)]:null),
          detail?.text?h('div.sheet-rule',{},ruleBody(splitLead(detail.text).body)):ruleText(rulebook,ruleId.equipment(item.id),{lead:'drop',fallback:()=>[item.description?h('p.sheet-summary',{},item.description):null]})]};
    }).sort((a,b)=>b.on-a.on||shelves.indexOf(a.shelf)-shelves.indexOf(b.shelf));
  }
  // What teammates keep for everybody comes after one's own things.
  const common=()=>(pass?.shared()||[]).map(({holder,holderName,item})=>{
    const name=equipmentName(item.id,item.name);
    return {key:'shared:'+holder+':'+item.id,label:name,art:art('equipment',itemArt(item),name),count:item.quantity,shared:'在'+holderName+'那里',
      menu:()=>pass.forShared(holder,item),
      card:()=>[h('header.pop-head',{},art('equipment',itemArt(item),name),h('p.pop-title',{},name)),h('p.pop-kicker',{},'在'+holderName+'那里'),ruleText(rulebook,ruleId.equipment(item.id),{lead:'drop'})]};
  });
  // The hands and places a thing is held or worn in.
  const worn=[...values(view?.loadout?.slots),...values(view?.wearables?.slots)];
  const slotsOf=id=>worn.filter(slot=>slot.itemId===id||slot.occupiedBy===id).map(slot=>slot.label).join('、');
  // Coins, what is carried, why nothing can be changed now, and the switch of hands: one line over the bag.
  function bagTop(){
    const weight=view?.weight,status=worn.length?null:ch.equipmentStatus,lock=operations?.lock?.()||'';
    const pounds=Math.round(weight?.totalPounds||0),capacity=weight?.hasCapacity?weight.capacityPounds:0;
    return h('div.bag-top',{},
      Number.isFinite(m?.currencyCp)?fact('钱币',coins(m.currencyCp),m.currencyCp>0?pass?.split?.():null):null,
      weight?h('div.bag-load'+(capacity&&weight.totalPounds>capacity?'.is-over':''),{},h('span',{},'负重'),capacity?h('progress',{max:String(capacity),value:String(Math.min(weight.totalPounds,capacity)),'aria-label':'负重'}):null,
        h('b',{},capacity?pounds+' / '+capacity+' 磅':pounds+' 磅')):null,
      loadoutActions?.()||null,
      lock?h('p.bag-lock',{role:'status'},icon('lock'),h('span',{},lock)):null,
      // Someone else's character (the host's reader) has no slot view: the server's equipment summary stands in.
      ...(status?[fact('护甲',status.armor),fact('持握',status.current),fact('备用',status.reserve),
        values(status.armorClassSources).length?h('p.sheet-summary',{},'护甲等级：'+values(status.armorClassSources).join('；')):null,
        ...values(status.issues).map(issue=>h('p.sheet-summary',{},'待处理：'+issue))]:[]));
  }
  // The bag: one square a thing, empty ones to the end of the page, and beside them the one picked: its numbers, its text and
  // what can be done with it.
  // Several places to keep things: one's own bag, and whatever the party has besides. A tab for each, a thing dropped on it goes in.
  function bagTabs(at,go){
    const list=pass?.stores?.()||[];if(!list.length)return null;
    const tab=(id,sign,label,hint='')=>h('button.bag-place'+(id===(at?.id||'')?'.is-on':''),{type:'button',role:'tab','aria-selected':String(id===(at?.id||'')),'data-hint':hint||null,onclick:()=>go(id)},glyph(sign),h('span',{},label));
    return h('div.bag-places',{role:'tablist','aria-label':'放东西的地方'},tab('','bag','背包'),...list.map(s=>{
      const node=tab(s.id,s.kind,s.name,s.here?'':'在'+s.place);if(!s.here)node.dataset.away='true';
      if(s.here)dropOn(node,id=>{const item=values(ch.inventory).find(i=>i.id===id);if(item)return item.quantity>1?pop.menuAt(node,pass.forStow(item,s)):pass.stow(item,s);});
      return node;
    }),at?h('span.bag-where',{},at.withParty?'跟着队伍':at.here?'':at.place):null,at?pass.carry(at):null);
  }
  const stored=store=>store.items.map(item=>{
    const name=item.itemId?equipmentName(item.itemId,item.name):item.name,thing={id:item.itemId||item.id,name:item.name,look:item.look};
    return {key:'stored:'+item.id,label:name,art:art('equipment',itemArt(thing),name),count:item.quantity,
      menu:()=>pass.forStored(store,item),
      card:()=>[h('header.pop-head',{},art('equipment',itemArt(thing),name),h('p.pop-title',{},name)),h('p.pop-kicker',{},item.unit?item.quantity+' '+item.unit:'×'+item.quantity),item.itemId?ruleText(rulebook,ruleId.equipment(item.itemId),{lead:'drop'}):null].filter(Boolean)};
  });
  function bagPage(){
    const box=h('div.bag-page');
    const go=id=>{placed=id;onPlace?.(id);draw();};
    function draw(){const at=(pass?.stores?.()||[]).find(s=>s.id===placed)||null,tabs=bagTabs(at,go);box.replaceChildren(...(tabs?[tabs]:[]),bagOf(at?stored(at):[...inventory(),...common()],at));}
    draw();return box;
  }
  function bagOf(rows,at){
    const cells=new Map();
    const pane=h('section.bag-pane',{'aria-label':'所选物品'}),grid=h('div.bag-grid',{role:'group','aria-label':'背包'});
    function pick(key){
      const row=rows.find(r=>r.key===key)||rows[0];
      if(!row){pane.replaceChildren(h('p.sheet-none',{},at?'里面是空的':'背包是空的'));return;}
      picked=row.key;
      for(const [id,node] of cells)node.setAttribute('aria-pressed',String(id===row.key));
      const acts=row.menu();
      pane.replaceChildren(h('div.bag-read',{},...values(row.card())),...(acts.length?[h('div.bag-acts',{},...acts)]:[]));
    }
    for(const row of rows){
      const node=h('button.bag-cell'+(row.on?'.is-on':''),{type:'button','data-sheet-entry':row.key,'data-hint':row.label,'aria-pressed':'false',
        'aria-label':[row.label,row.count>1?'×'+row.count:'',row.worn,row.shared].filter(Boolean).join('，'),onclick:()=>{pick(row.key);onPick?.(row.key);}},
        row.art,row.count>1?h('b',{'aria-hidden':'true'},String(row.count)):null,row.shared?glyph('people'):null);
      if(row.item&&(pass?.mates().length||pass?.near?.().length)){
        node.draggable=true;
        node.addEventListener('dragstart',event=>{pop.hide();event.dataTransfer.setData(DRAG,row.item.id);event.dataTransfer.effectAllowed='move';root.classList.add('is-dragging');});
        node.addEventListener('dragend',()=>root.classList.remove('is-dragging'));
      }
      // The commands beside the bag, at the pointer.
      pop.menu(node,()=>{const acts=row.menu();if(!acts.length)return [];pick(row.key);onPick?.(row.key);return [h('p.pop-menu-title',{},row.label),...acts];},{click:false});
      cells.set(row.key,node);grid.append(node);
    }
    const empty=n=>{for(const node of [...grid.querySelectorAll('.bag-none')])node.remove();for(let i=0;i<n;i++)grid.append(h('i.bag-none',{'aria-hidden':'true'}));};
    function fill(){
      const style=getComputedStyle(grid),columns=style.gridTemplateColumns.split(' '),size=parseFloat(columns[0])+parseFloat(style.columnGap);
      if(!(size>0))return;
      const lines=Math.max(Math.ceil(rows.length/columns.length),Math.floor((grid.clientHeight+parseFloat(style.rowGap)+1)/size));
      if(lines*columns.length!==grid.children.length)empty(lines*columns.length-rows.length);
    }
    empty(Math.max(0,24-rows.length));
    if(typeof ResizeObserver==='function')new ResizeObserver(fill).observe(grid);
    pick(picked);
    return h('div.bag',{},grid,pane);
  }

  const pages={overview:{label:'属性',sign:'person',page:overview},actions:{label:'动作',sign:'sword',page:actionsPage},
    features:{label:'能力',sign:'star',rows:features},spells:{label:'法术',sign:'spark',rows:spells,head:spellHead},
    inventory:{label:'背包',sign:'bag',page:bagPage,head:bagTop}};
  const SIGNS={recovery:'hourglass',growth:'up'};
  // The teammates, to drop an item on: they stand at the foot of the page while something is dragged.
  function mates(){
    const list=pass?.mates()||[];
    if(!list.length)return null;
    return h('div.sheet-mates',{},...list.map(mate=>{
      const node=h('button.sheet-mate',{type:'button','aria-label':'交给'+mate.name},mate.face||faceArt(mate.speciesId,mate.classId)||art('person'),h('span',{},mate.name));
      dropOn(node,id=>{const item=values(ch.inventory).find(i=>i.id===id);if(item)return item.quantity>1?pop.menuAt(node,pass.forDrop(item,mate)):pass.give(item,mate.id);});
      return node;
    }));
  }
  // A character without spells has no spell page to open.
  const tabs=[...Object.entries(pages).filter(([id])=>id!=='spells'||spells().length).map(([id,p])=>[id,p.label]),...(operations?.tabs||[])];
  const nav=h('nav.rail.sheet-tabs',{'aria-label':'角色资料分类'}),controls=new Map();
  const head=h('div.sheet-section-head'),body=h('div.sheet-body'),custom=h('div.sheet-custom'),actions=h('div.sheet-operations',{hidden:true});
  let active='overview';
  function showTab(id){
    const other=active!==id;active=id;pop?.hide();
    for(const [key,button] of controls)button.setAttribute('aria-pressed',String(key===id));
    const page=pages[id],panel=operations?.render(id)||null,rows=page?.rows?.()||[];
    actions.replaceChildren(...(panel?[panel]:[]));actions.hidden=!panel;
    body.dataset.section=id;sheetPage.classList.toggle('is-bag',id==='inventory');
    head.replaceChildren(...values([page?.head?.()].flat()));head.hidden=!head.childNodes.length;
    const own=page?.page?.()||(page?.rows&&!rows.length?h('p.sheet-none',{},page.empty||'暂无记录'):null);
    custom.replaceChildren(...(own?[own]:[]));custom.hidden=!own;
    body.hidden=!rows.length;
    let group='';const nodes=[];
    for(const row of rows){
      if(row.group&&row.group!==group){group=row.group;nodes.push(h('h4.sheet-group',{},group));}
      // What has a menu (a spell to cast) is a button; the rest is only read, and a click keeps its card.
      const node=h((row.menu?'button':'div')+'.sheet-entry'+(row.dim?'.is-dim':''),{...(row.menu?{type:'button'}:{tabindex:'0'}),'data-sheet-entry':row.key},
        row.art||null,h('span.sheet-entry-text',{},h('span.sheet-entry-name',{},row.label),
          row.note?h('span.sheet-entry-note',{},row.note):null),...(row.pills||[]));
      pop.hover(node,row.card);if(row.menu)pop.menu(node,row.menu);
      nodes.push(node);
    }
    body.replaceChildren(...nodes);
    if(other)sheetPage.scrollTop=0;
  }
  // A marked tab (成长 with a level to take) carries a dot.
  for(const [id,label,marked] of tabs){const button=h('button.rail-tab'+(marked?'.is-marked':''),{type:'button','data-sheet-tab':id,onclick:()=>showTab(id)},glyph(pages[id]?.sign||SIGNS[id]),h('span',{},label));controls.set(id,button);nav.append(button);}

  const hp=Number.isFinite(ch.hitPoints)&&ch.maxHitPoints>0?Math.max(0,Math.min(1,ch.hitPoints/ch.maxHitPoints)):0;
  const meter=h('progress.sheet-hp-bar',{max:'1',value:String(hp)});
  const header=h('header.sheet-head',{},portrait?h('span.art.is-portrait',{'aria-hidden':'true'},portrait):faceArt(speciesId,classId)||art('class',classId,ruleName(ch.className)),
    h('div.sheet-identity',{},h('h2',{},ch.name||'角色'),
      h('p',{},...[ruleName(ch.species),classLine(ch),backgroundName(ch.background),m?.size?sizeName(m.size):''].filter(Boolean).map(word=>h('span',{},word)))),
    h('div.sheet-hp',{'data-level':danger(hp)},h('div',{},h('strong',{},number(ch.hitPoints)),h('span',{},'/ '+number(ch.maxHitPoints)),
      ch.temporaryHitPoints>0?h('em',{},'+'+ch.temporaryHitPoints+' 临时'):null),meter));
  const sheetPage=h('div.sheet-page',{},head,custom,actions,body);
  const root=h('section.character-sheet',{'data-species':speciesId},header,nav,sheetPage,mates());
  const pop=createPop(root);
  showTab(tabs.some(tab=>tab[0]===section)?section:'overview');
  return root;
}
