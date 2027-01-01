// The player's own character window (docs/character-play.md): the shared character reader plus the
// operations the server lists for this seat right now. A button sends one exact command through the
// page's durable request; the server checks it again. Nothing here changes a number by itself.
import {h,number} from '../dom.js';
import {playerSheet} from './sheet.js';
import {bookModel} from './model.js';
import {buildName,ruleText,optionName,abilityName} from '../rule-labels.js';
import * as growthDraft from './growth.js';
import {payText,detailLines} from './wording.js';
import {createPop} from './pop.js';
import {ruleId} from './rulebook.js';
import {ruleCard} from './rule-card.js';

const seconds=s=>s>0?'（'+(s>=60?Math.round(s/60)+' 分钟':s+' 秒')+'）':'';
const itemName=(id,name)=>id?buildName('equipment',id,name||id):'';

// Which section shows an effect: spells by their source, items by their item, the rest under status.
export const effectSection=effect=>effect.spellSource?'spells':effect.itemId?'inventory':'status';
// Classes that keep a preparation list; a class without one says nothing rather than "not available".
export function preparations(view){
  const list=view.classPreparations?.length?view.classPreparations:[view.preparation];
  return list.filter(p=>p&&(p.available||p.count>0||p.options.length>0));
}
// A full selection of exactly `count` listed ids, sorted so a retry is byte-identical.
export function choiceRequest(operation,key,count,options,values){
  const ids=new Set(options.map(o=>o.id)),chosen=[...new Set(values)].filter(id=>ids.has(id));
  return chosen.length===count?{operation,key,value:1,choices:chosen.sort()}:null;
}

export function createCharacterWindow({dialogs,rulebook,catalog,read,snapshot,busy,status,send,onClose,portrait=()=>null,hands=null}){
  // The thing picked in the bag, kept while the window is drawn again.
  let picked='',placed='';
  let open=null,view=null,loading=false,error='',rules=null,rulesKey='',rulesStatus='',drafts=new Map(),growth=null;
  // What the character could do before the levels taken in this visit: whatever has come since is marked.
  let known=null,leaving=0;

  function show(section='overview'){
    dialogs.open({title:'角色',render:state=>{
      open={...state,section,signature:''};
      state.body.addEventListener('dispose',()=>{open=null;known=null;onClose?.();},{once:true});
      update();
    }});
  }
  // Called after every page render: re-read the operations when the campaign moved on, redraw on change.
  function update(){
    if(!open||open.isDisposed())return;
    const s=snapshot();
    if(!s.character)return;
    if(view?.version!==s.version&&!loading&&!error)void readView();
    const key=JSON.stringify([s.party?.selfActorId,s.character.id,s.character.features,s.character.advancement,s.character.build?.selections]);
    if(key!==rulesKey){rulesKey=key;rules=null;rulesStatus='读取中…';void readRules(key);}
    const signature=JSON.stringify([s.character,s.version,s.elapsedSeconds,view,loading,error,rulesStatus,busy(),status(),!!catalog(),[...drafts],portrait()?.src,
      growth&&[growth.view,growth.error,growth.draft,growth.preview,growth.previewed]]);
    if(signature===open.signature)return;
    open.signature=signature;draw();
  }
  async function readView(){
    loading=true;
    try{view=await read('character/sheet');error='';}
    catch(e){error='读取失败：'+e.message;}
    finally{loading=false;update();}
  }
  async function readRules(key){
    const s=snapshot();
    try{
      const value=await read('character-references',{actorId:s.party.selfActorId});
      if(key!==rulesKey)return;
      rules=value;rulesStatus='';
    }catch(e){if(key===rulesKey)rulesStatus='能力规则读取失败：'+e.message;}
    finally{if(key===rulesKey){if(open)open.signature='';update();}}
  }
  function draw(){
    const body=open.body,old=body.querySelector('.sheet-body');
    // The last level earned is taken: the page turns to what the levels brought.
    const taken=leaving>0&&snapshot().character.level>leaving;if(taken)leaving=0;
    const section=taken&&!bookModel(snapshot()).levelUp?'features':old?.dataset.section||open.section,top=body.querySelector('.sheet-page')?.scrollTop||0;
    // 成长 appears once the character has earned a level it has not taken yet; without one pending,
    // a newer campaign version (an experience award) is read again.
    if(growth?.view&&growth.asked!==snapshot().version&&growth.view.maximumLevel<=growth.view.level){clearTimeout(growth.timer);growth=null;}
    if(!growth)readGrowth();
    // While growth is read again the tab stays where the player is reading it.
    const earned=growth?.view?growth.view.maximumLevel>growth.view.level:section==='growth';
    const s=snapshot(),tabs=[...(view?.restChoices?.length?[['recovery','恢复']]:[]),...(earned?[['growth','成长',true]]:[])];
    const sheet=playerSheet(s.character,{elapsedSeconds:s.elapsedSeconds,section,rules,view,catalog:catalog(),rulebook,
      operations:{tabs,render:panel,lock:()=>view&&(!view.enabled?view.reason||'当前不能操作角色。':view.actionBlock)||''},picked,onPick:key=>{picked=key;},placed,onPlace:id=>{placed=id;},fresh:known?(s.character.features||[]).filter(f=>!known.includes(f)):[],itemActions,spellActions,loadoutActions,portrait:portrait()?.cloneNode(true)||null,hands});
    // The character's name and numbers head the window, where its title would be.
    open.head.replaceChildren(sheet.querySelector('.sheet-head'));
    body.replaceChildren(sheet);
    sheet.querySelector('.sheet-page').scrollTop=top;
  }

  // ── operations ──
  function ready(){
    const s=snapshot();
    return view&&view.enabled&&!view.actionBlock&&view.version===s.version&&!busy()&&!loading;
  }
  const act=(label,payload,disabled=false,primary=false)=>h('button.btn.btn-sm'+(primary?'.btn-primary':''),{type:'button',disabled:disabled||!payload||!ready(),onclick:()=>{if(payload&&ready())send('character-command',payload);}},label);
  const row=(name,note,...controls)=>h('div.pco-row',{},h('div.pco-row-text',{},h('b',{},name),note?h('span',{},note):null),...controls);
  const group=(title,...children)=>{const items=children.flat().filter(Boolean);return items.length?h('section.pco-group',{},h('h4',{},title),...items):null;};

  function panel(section){
    if(section==='features')return null;
    // What the character can do at once from its features (Second Wind…), under its numbers.
    if(section==='overview')return null;
    if(section==='actions'){const rows=view?effects('status'):[];return rows.length?h('div.pco',{},group('可直接执行',rows)):null;}
    if(section==='growth')return growthPanel();
    const head=[status()?h('p.pco-status',{role:'status'},ruleText(status())):null];
    if(!view)return h('div.pco',{},...head,h('p.pco-note',{},error||'读取中…'),
      error?h('button.btn.btn-sm',{type:'button',onclick:()=>{error='';update();}},'重新读取'):null);
    // The bag says it over its own page.
    if(section!=='inventory')head.push(!view.enabled?h('p.pco-note',{},view.reason||'当前不能操作角色。'):view.actionBlock?h('p.pco-note',{},view.actionBlock):null);
    head.push(error?h('p.pco-note',{},error,' ',h('button.btn.btn-sm',{type:'button',onclick:()=>{error='';update();}},'重新读取')):null);
    const content=({inventory,spells,recovery})[section]?.()||[];
    const parts=[...head,...content].filter(Boolean);
    return parts.length?h('div.pco',{},...parts):null;
  }
  function effects(section){
    // The server names a feature in both languages (回气 Second Wind); translated, the name stands once.
    const once=text=>ruleText(text).replace(/(\S+) \1(?=\s|$)/g,'$1');
    return (view.effects||[]).filter(e=>effectSection(e)===section).map(e=>{
      const name=once(e.label);
      return row(name,detailLines(name,e.details).map(once).filter(text=>text!==name).join(' · '),act('使用',{operation:'execute',key:e.key}));
    });
  }
  // What can be done with one item, shown where the item is read.
  function itemActions(id){
    if(!view)return [];
    const item=(view.equipment||[]).find(e=>e.id===id);
    const slotName=o=>[...(view.loadout?.slots||[]),...(view.wearables?.slots||[])].find(slot=>slot.id===o.slot)?.label||ruleText(o.label);
    const hands=(view.loadout?.options||[]).filter(o=>o.available&&o.itemId===id);
    // Several hands to choose from are the choice; one is simply 装备.
    const several=!item?.equipped&&hands.length>1;
    return [item?.available&&!several?act((item.equipped?'卸下':'装备')+seconds(item.seconds),{operation:'equip',key:item.id,value:item.equipped?0:1}):null,
      ...(item?.available&&!item.equipped&&hands.length===1?[]:hands).map(o=>act(slotName(o)+seconds(o.seconds),{operation:'loadout',key:o.key})),
      ...(view.wearables?.options||[]).filter(o=>o.available&&o.itemId===id).map(o=>act('穿戴'+seconds(o.seconds),{operation:'wear',key:o.key})),
      // Drinking a potion, or giving it to someone at hand.
      ...(view.effects||[]).filter(e=>e.itemId===id&&!e.spellSource).map(e=>act(ruleText(e.label),{operation:'execute',key:e.key})),
      // What locks the whole bag is said once, at its top.
      item&&!item.available&&item.reason&&!view.actionBlock?h('p.pco-note',{},item.reason):null,
      // A pack is read like any item (its rulebook text lists what it holds): taking it out, or why not.
      ...(view.packs||[]).filter(p=>p.itemId===id).map(p=>p.available?act('取出内容',{operation:'unpack',key:p.key}):view.actionBlock?null:h('p.pco-note',{},p.reason))];
  }
  // Switching to the other set (when it holds something) or the grip: under the slots they change.
  // Emptying a hand is 卸下 on what it holds.
  function loadoutActions(){
    if(!view)return null;
    const holds=set=>(view.loadout?.slots||[]).some(slot=>slot.id.startsWith(set+'-')&&slot.itemId);
    const useful=o=>!o.key.startsWith('clear:')&&!(o.key.startsWith('set:')&&!holds(o.key.slice(4)));
    const options=[...(view.loadout?.options||[]).map(o=>['loadout',o]),...(view.wearables?.options||[]).map(o=>['wear',o])].filter(([,o])=>o.available&&!o.itemId&&useful(o));
    return options.length?h('div.sheet-loadout',{},...options.map(([operation,o])=>act(ruleText(o.label)+seconds(o.seconds),{operation,key:o.key}))):null;
  }
  function inventory(){
    const wear=view.wearables;
    return [
      wear?.attunementOptions?.length?group('同调 · 已用 '+wear.attunementUsed+' / '+wear.attunementLimit,
        wear.attunementOptions.map(o=>row(ruleText(o.label),o.available?'短休 1 小时':o.reason,o.available?act('确认',{operation:'attunement',key:o.key}):null))):null];
  }
  function chooser(kind,key,count,options,selected,available,reason,submitLabel,note=''){
    const draftKey=kind+':'+key,chosen=drafts.get(draftKey)??selected,request=choiceRequest(kind,key,count,options,chosen);
    const toggle=id=>{
      const next=chosen.includes(id)?chosen.filter(v=>v!==id):count===1?[id]:chosen.length<count?[...chosen,id]:chosen;
      drafts.set(draftKey,next);open.signature='';update();
    };
    return [h('p.pco-note',{},available?(note?note+' · ':'')+'选择 '+count+' 项 · 已选 '+chosen.length:reason),
      available?h('div.pco-options',{},...options.map(o=>h('button.pco-option'+(chosen.includes(o.id)?'.is-on':''),
        {type:'button','aria-pressed':String(chosen.includes(o.id)),onclick:()=>toggle(o.id)},ruleText(o.label)))):null,
      available?h('div.pco-actions',{},act(submitLabel,request,!request||JSON.stringify(request.choices)===JSON.stringify([...selected].sort()),true),
        drafts.has(draftKey)?h('button.btn.btn-sm.btn-ghost',{type:'button',onclick:()=>{drafts.delete(draftKey);open.signature='';update();}},'撤销改动'):null):null];
  }
  // The list to prepare from, on the days it may change.
  function spells(){
    return preparations(view).filter(p=>p.available).map(p=>group('准备法术'+(p.classId?' · '+buildName('class',p.classId):''),
      chooser('prepare',p.classId,p.count,p.options,p.selected,p.available,p.reason,'确认准备清单',p.maxChanges?'本次最多更换 '+p.maxChanges+' 个':'')));
  }
  // What casts a spell from its row's menu (the server lists one choice per target, pick and slot): a picker for each
  // thing its choices differ in, and 施放. Null for a spell that cannot be cast this way now.
  function spellActions(id){
    const list=(view?.effects||[]).filter(e=>e.cast?.spellId===id).map(e=>({key:e.key,who:e.cast.target,pick:e.cast.pick,pay:payText(e.cast.pay)}));
    if(!list.length)return null;
    return ()=>{
      const axes=[['who','目标'],['pick','选项'],['pay','消耗']].map(([k,label])=>[k,label,[...new Set(list.map(x=>x[k]))]]).filter(([,,options])=>options.length>1);
      const pickers=axes.map(([,label,options])=>h('select',{'aria-label':label},...options.map(v=>h('option',{value:v},ruleText(v)))));
      const chosen=()=>list.find(x=>axes.every(([k],i)=>x[k]===pickers[i].value));
      const cast=h('button.btn.btn-sm',{type:'button',disabled:!ready(),onclick:()=>{const choice=chosen();if(choice&&ready())send('character-command',{operation:'execute',key:choice.key});}},'施放');
      const fit=()=>{cast.disabled=!chosen()||!ready();};pickers.forEach(p=>p.addEventListener('change',fit));fit();
      return [...pickers,cast];
    };
  }
  function recovery(){
    return (view.restChoices||[]).map(c=>group(ruleText(c.label),chooser('rest-choice',c.key,c.count,c.options,c.selected,c.available,c.reason,'确认选择')));
  }

  // ── growth (升级与成长) ──
  // One draft, bound to the level it leaves. The table never stands still, so whenever anything has happened at it the same
  // choices are weighed again, and stay on the page meanwhile.
  function readGrowth(){
    const s=snapshot();
    growth={view:null,error:'',draft:growthDraft.newDraft(s.character),groups:[],preview:null,previewed:'',serial:0,timer:0,asked:snapshot().version};
    lookUp(growth);
  }
  function lookUp(mine){
    read('character/advancement').then(value=>{
      if(growth!==mine)return;
      mine.view=value;mine.error='';
      if(value.available)schedulePreview(0);
    }).catch(e=>{if(growth===mine)mine.error='成长机会读取失败：'+e.message;}).finally(()=>{if(growth===mine)redraw();});
  }
  function redraw(){if(open){open.signature='';update();}}
  function editGrowth(draft,groups){
    Object.assign(growth,{draft,groups,preview:null,previewed:''});redraw();schedulePreview();
  }
  function weighAgain(){
    growth.asked=snapshot().version;
    if(growth.view.available)schedulePreview(0);else lookUp(growth);
  }
  function schedulePreview(delay=220){
    const mine=growth;clearTimeout(mine.timer);
    mine.timer=setTimeout(async()=>{
      const serial=++mine.serial,sent=JSON.stringify(mine.draft);
      try{
        const value=await read('character/advancement/preview',{draft:mine.draft});
        if(growth!==mine||serial!==mine.serial||sent!==JSON.stringify(mine.draft))return;
        // Taken on another page of the same player: what was chosen here was for the level before.
        if(value.level!==mine.view.level){growth=null;return;}
        Object.assign(mine,{view:value,preview:value.preview,groups:value.preview.groups,previewed:sent,error:''});
      }catch(e){if(growth===mine&&serial===mine.serial)mine.error='还不能升级：'+e.message;}
      finally{if(!growth||growth===mine&&serial===mine.serial)redraw();}
    },delay);
  }
  function optionLabel(group,option){
    // An ability option's label carries its bonus ("str +1 / dex +1"); its id alone would drop it.
    if(group.key==='feat:ability')return option.label.replace(/\b[a-z]+\b/g,abilityName);
    const name=optionName(group.key,option.id);
    return name===option.id?ruleText(option.label):name;
  }
  // A growth choice's rules, on its hover card: feats from the feat text, weapon masteries from the weapon.
  function optionRule(group,option){
    const id=group.key==='feat'?ruleId.feat(option.id):/mastery/.test(group.key)?ruleId.equipment(option.id):'';
    if(!id||!rulebook)return null;
    return ()=>ruleCard(rulebook,id,optionLabel(group,option));
  }
  function growthPanel(){
    const s=snapshot(),head=status()?[h('p.pco-status',{role:'status'},ruleText(status()))]:[];
    if(!growth)readGrowth();
    const g=growth,again=h('button.btn.btn-sm',{type:'button',onclick:()=>{clearTimeout(g.timer);growth=null;redraw();}},'重新开始');
    if(!g.view)return h('div.pco',{},...head,h('p.pco-note',{},g.error||'正在读取成长机会…'),g.error?again:null);
    if(g.asked!==s.version)weighAgain();
    const v=g.view,p=g.preview,current=!!p&&g.previewed===JSON.stringify(g.draft);
    // Not having earned the next level is what the first line already says; other reasons are news.
    const earned=v.maximumLevel>v.level;
    // The level, the XP gathered through it, and what the next level asks.
    const span=Math.max(1,v.nextLevelExperience-v.levelExperience),toward=Math.max(0,Math.min(1,(v.experience-v.levelExperience)/span));
    // Earned levels are taken one after another: each is a step, confirming one moves straight on to the next.
    const steps=earned?Array.from({length:v.maximumLevel-v.level},(_,i)=>v.level+1+i):[];
    const level=earned?h('section.pco-level',{},
      h('div.pco-level-line',{},h('b',{},v.level+' → '+(v.level+1)+' 级'),h('span',{},number(v.experience)+' 经验')),
      steps.length>1?h('ol.pco-steps',{'aria-label':'可升等级'},...steps.map((n,i)=>h('li'+(i===0?'.is-now':''),{},n+' 级'))):null)
    :h('section.pco-level',{},
      h('div.pco-level-line',{},h('b',{},v.level+' 级'),v.nextLevelExperience?h('span',{},number(v.experience)+' / '+number(v.nextLevelExperience)+' 经验'):h('span',{},number(v.experience)+' 经验')),
      v.nextLevelExperience?h('progress.pco-xp',{max:'1',value:String(toward)}):null,
      h('small',{},v.nextLevelExperience?'再获得 '+number(Math.max(0,v.nextLevelExperience-v.experience))+' 经验升到 '+(v.level+1)+' 级':'已到最高等级'));
    const cards=[];
    const parts=[...head,level,
      !v.available&&earned?h('p.pco-note',{},v.reason||'暂时不能升级。'):null,
      g.error?h('p.pco-note',{},g.error):null];
    if(v.available){
      parts.push(group('本级提升的职业',h('div.pco-options',{},...v.classes.filter(c=>c.eligible).map(c=>h('button.pco-option'+(g.draft.classId===c.id?'.is-on':''),
        {type:'button','aria-pressed':String(g.draft.classId===c.id),
          onclick:()=>{if(g.draft.classId!==c.id)editGrowth(growthDraft.chooseClass(g.draft,c.id),[]);}},
        buildName('class',c.id,c.name)+(c.level?' '+c.level+' 级':''))))));
      const short=[];
      for(const grp of g.groups){
        const chosen=growthDraft.selectedIn(g.draft,grp),label=ruleText(grp.label);
        if(chosen.length<grp.count)short.push(label+' '+(grp.count-chosen.length)+' 项');
        parts.push(group(h('span',{},label,h('i.pco-count'+(chosen.length<grp.count?'.is-short':''),{},chosen.length+' / '+grp.count)),h('div.pco-options',{},...grp.options.map(o=>{
          const node=h('button.pco-option'+(chosen.includes(o.id)?'.is-on':''),
          {type:'button','aria-pressed':String(chosen.includes(o.id)),onclick:()=>{
            const next=growthDraft.select(g.draft,g.groups,grp,o.id);
            if(next)editGrowth(next.draft,next.groups);
          }},optionLabel(grp,o));
          const card=optionRule(grp,o);if(card)cards.push([node,card]);
          return node;}))));
      }
      // What this level changes, or what it still wants, and its one button stay at the bottom of the page while the choices scroll.
      parts.push(h('div.pco-actions.pco-commit',{},h('span',{},short.length?'还差 '+short.join('、'):!current?'正在预览…':p.issues.length?ruleText(p.issues[0].message):p.character?'升到 '+p.toLevel+' 级后：生命上限 '+s.character.maxHitPoints+' → '+p.character.maxHitPoints:''),
        h('button.btn.btn-primary.btn-sm',{type:'button',
        disabled:!current||!p.canApply||busy(),onclick:()=>{if(current&&p.canApply&&!busy()){known??=[...s.character.features||[],...s.character.buildMechanics?.feats||[]];leaving=s.character.level;send('character/advancement/apply',{draft:g.draft});}}},
        '确认升到 '+(p?.toLevel||v.level+1)+' 级')));
    }
    const root=h('div.pco',{},...parts.filter(Boolean));
    if(cards.length){const pop=createPop(root);for(const [node,card] of cards)pop.hover(node,card);}
    return root;
  }

  return {show,update,get isOpen(){return !!open;},
    // After a command the operations are read again; choices waiting to be sent survive only a refusal.
    settled(accepted){if(accepted){drafts.clear();if(growth)clearTimeout(growth.timer);growth=null;}error='';if(open&&!loading)void readView();}};
}
