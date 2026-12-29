// The host's direct commands on the party: a whole-party rest, a character's growth award and
// a recorded correction of a character's state. Each renders into a workspace dialog body;
// the server computes every effect, the dialog only gathers the host's choice and shows the preview.
import {h,errorBox,field,choice} from './dom.js';
import {newUuid} from './api.js';
import {ruleName} from './rule-labels.js';
import {equipmentName} from './play/dnd.js';

const CONDITIONS=['Blinded','Charmed','Deafened','Frightened','Grappled','Incapacitated','Invisible','Paralyzed','Petrified','Poisoned','Prone','Restrained','Stunned','Unconscious'];
// The five coins and what each is worth in copper.
export const COINS=[['platinum-piece','铂金币',1000],['gold-piece','金币',100],['electrum-piece','银金币',50],['silver-piece','银币',10],['copper-piece','铜币',1]];
const memberOf=(ctx,actorId)=>(ctx.snapshot.party?.members||[]).find(m=>m.id===actorId&&!m.revoked&&m.character);
const inCombat=ctx=>ctx.snapshot.combat?.status==='active';

async function run(status,controls,work){
  controls.forEach(c=>{c.disabled=true;});status.replaceChildren();
  try{await work();}
  catch(error){status.replaceChildren(errorBox(error.message));}
  finally{controls.forEach(c=>{c.disabled=c.dataset.disabledBase==='true';});}
}

export function renderPartyRest(ctx){
  return async({body,isDisposed,close})=>{
    const view=await ctx.read('party-rest-options');if(isDisposed())return;
    const status=h('div',{'aria-live':'polite'});
    const rows=view.options.map(option=>{
      const button=h('button.btn',{type:'button','data-write':'true',disabled:!option.available,onclick:()=>run(status,buttons,async()=>{
        await ctx.submit('party/rest',{requestId:newUuid(),expectedVersion:view.version,kind:option.kind});
        if(!isDisposed())close();
      })},option.label);
      button.dataset.disabledBase=String(!option.available);
      return h('div.host-option',{},button,option.available?null:h('span.small.muted',{},option.reason));
    });
    const buttons=rows.map(row=>row.querySelector('button'));
    body.append(h('p',{},view.participants.length?view.participants.join('、'):'没有可休整的角色'),h('div.host-options',{},...rows),status);
  };
}

export function renderAward(ctx,actorId){
  return({body,isDisposed,close})=>{
    const character=memberOf(ctx,actorId)?.character;if(!character)return;
    const kind=choice([['experience','经验值'],['milestone','里程碑']],'experience');
    const value=h('input',{type:'number',min:'1',max:'355000',step:'1',required:true,'aria-label':'数值'});
    const rationale=h('input',{type:'text',maxLength:1000,required:true,'aria-label':'依据'});
    const unit=h('span.small.muted');
    const sync=()=>{
      const milestone=kind.value==='milestone';
      value.min=String(milestone?character.level+1:1);value.max=String(milestone?20:355000);
      unit.textContent=milestone?'级':'点';
    };
    kind.addEventListener('change',sync);sync();
    const status=h('div',{'aria-live':'polite'});
    const submit=h('button.btn.btn-primary',{type:'submit','data-write':'true'},'授予');
    const form=h('form.host-form',{},field('类型',kind),h('label.f',{},h('span',{},'数值'),h('span.host-unit',{},value,unit)),field('依据',rationale),h('div.btn-row',{},submit),status);
    form.onsubmit=event=>{event.preventDefault();void run(status,[submit],async()=>{
      await ctx.submit('characters/advancement/award',{requestId:newUuid(),expectedVersion:ctx.snapshot.version,actorId,kind:kind.value,value:Number(value.value),rationale:rationale.value.trim()});
      if(!isDisposed())close();
    });};
    body.append(h('p',{},`${character.level} 级`),form);
  };
}

// One row per field the host corrects; operations and keys are only those the server accepts.
function adjustRow(character,catalog,onChange,onRemove){
  const operation=choice([['damage','伤害'],['heal','治疗'],['hp','设定生命值'],['temporary-hp','临时生命值'],['exhaustion','力竭等级'],
    ['condition','状态'],['resource','资源'],['resource.define','新增计数器'],['inventory','物品数量'],['item.define','新增记录物品']],'damage');
  operation.setAttribute('aria-label','调整项');
  const key=h('select',{'aria-label':'对象'}),name=h('input',{type:'text',maxLength:60,'aria-label':'名称'});
  const value=h('input',{type:'number',step:'1',min:'0','aria-label':'数值'}),presence=choice([['1','添加'],['0','移除']],'1');
  presence.setAttribute('aria-label','添加或移除');
  const remove=h('button.btn.btn-ghost.host-remove',{type:'button',onclick:()=>onRemove(row)},'移除');
  const row=h('div.host-adjust-row',{},operation,key,name,value,presence,remove);
  function options(){
    const op=operation.value;
    const groups=op==='condition'?[[null,CONDITIONS.map(c=>[c,ruleName(c)])]]
      :op==='resource'?[[null,(character.resources||[]).map(r=>[r.name,ruleName(r.name)+` (${r.current}/${r.maximum})`])]]
      :op==='inventory'?[['背包',(character.inventory||[]).map(i=>[i.id,equipmentName(i.id,i.name)+' ×'+i.quantity])],
        ['货币',COINS.filter(([id])=>!(character.inventory||[]).some(i=>i.id===id))],
        ['装备目录',(catalog?.equipment||[]).filter(e=>!(character.inventory||[]).some(i=>i.id===e.id)).map(e=>[e.id,equipmentName(e.id,e.name)])]]
      :[];
    key.replaceChildren(...groups.flatMap(([label,pairs])=>{
      const items=pairs.map(([v,t])=>h('option',{value:v},t));
      return label?(items.length?[h('optgroup',{label},...items)]:[]):items;
    }));
    key.hidden=!groups.length;name.hidden=!op.endsWith('.define');presence.hidden=op!=='condition';value.hidden=op==='condition';
    const max={damage:9999,heal:9999,hp:character.maxHitPoints,'temporary-hp':9999,exhaustion:6,'resource.define':9999,inventory:9999,'item.define':9999}[op];
    const resource=op==='resource'?(character.resources||[]).find(r=>r.name===key.value):null;
    value.max=String(resource?resource.maximum:max??9999);value.min=String(['damage','heal','resource.define','item.define'].includes(op)?1:0);
  }
  operation.addEventListener('change',()=>{options();onChange();});
  for(const control of [key,name,value,presence])control.addEventListener('input',onChange);
  key.addEventListener('change',()=>{options();onChange();});
  options();
  row.change=()=>{
    const op=operation.value;
    return {operation:op,key:key.hidden?'':key.value,value:op==='condition'?Number(presence.value):Number(value.value),name:name.hidden?'':name.value.trim()};
  };
  return row;
}

export function renderAdjust(ctx,actorId,catalog){
  return({body,isDisposed,close})=>{
    const character=memberOf(ctx,actorId)?.character;if(!character)return;
    let preview=null;
    const rows=h('div.host-adjust-rows');
    const stale=()=>{preview=null;result.replaceChildren();apply.disabled=true;apply.dataset.disabledBase='true';};
    const add=h('button.btn.btn-ghost',{type:'button',onclick:()=>{rows.append(adjustRow(character,catalog,stale,removeRow));tidy();stale();}},'添加一项');
    // A row's remove button shows only when another row remains.
    const tidy=()=>{for(const row of rows.children)row.querySelector('.host-remove').hidden=rows.children.length<2;add.hidden=rows.children.length>=16;};
    function removeRow(row){if(rows.children.length>1){row.remove();tidy();stale();}}
    rows.append(adjustRow(character,catalog,stale,removeRow));tidy();
    const rationale=h('input',{type:'text',maxLength:1000,'aria-label':'理由'}),source=h('input',{type:'text',maxLength:240,'aria-label':'规则依据'});
    rationale.addEventListener('input',stale);source.addEventListener('input',stale);
    const status=h('div',{'aria-live':'polite'}),result=h('div.host-preview');
    const check=h('button.btn',{type:'button',onclick:()=>run(status,[check,apply],async()=>{
      const payload={requestId:newUuid(),expectedVersion:ctx.snapshot.version,actorId,rulingId:'',rationale:rationale.value.trim(),ruleSource:source.value.trim(),
        changes:[...rows.children].map(row=>row.change())};
      const view=await ctx.read('characters/adjust-preview',payload);if(isDisposed())return;
      preview=payload;
      result.replaceChildren(h('ul.plain',{},...view.changes.map(c=>h('li',{},h('b',{},ruleName(c.label)),` ${c.before} → ${c.after}`))),
        ...view.warnings.map(w=>h('p.small.muted',{},w)));
      apply.dataset.disabledBase='false';
    })},'预览');
    const apply=h('button.btn.btn-primary',{type:'button','data-write':'true',disabled:true,onclick:()=>run(status,[check,apply],async()=>{
      if(!preview)return;
      await ctx.submit('characters/adjust',preview);
      if(!isDisposed())close();
    })},'确认调整');
    apply.dataset.disabledBase='true';
    const blocked=inCombat(ctx);check.disabled=blocked;check.dataset.disabledBase=String(blocked);
    body.append(h('div.host-form',{},rows,add,field('理由',rationale),field('规则依据',source),
      h('div.btn-row',{},check,apply),blocked?h('p.small.muted',{},'战斗中由战斗流程结算'):null,result,status));
  };
}

// A later correction of one narrated event; the original text stays in the record.
export function renderCorrection(ctx,sequence,original){
  return({body,isDisposed,close})=>{
    const text=h('textarea',{rows:8,maxLength:4096,required:true,'aria-label':'更正后的叙述'});text.value=original||'';
    const reason=h('input',{type:'text',maxLength:1000,required:true,'aria-label':'理由'});
    const status=h('div',{'aria-live':'polite'});
    const submit=h('button.btn.btn-primary',{type:'submit','data-write':'true'},'保存更正');
    const form=h('form.host-form',{},field('更正后的叙述',text),field('理由',reason),h('div.btn-row',{},submit),status);
    form.onsubmit=event=>{event.preventDefault();void run(status,[submit],async()=>{
      await ctx.submit('adventure/correct',{requestId:newUuid(),expectedVersion:ctx.snapshot.version,originSequence:sequence,text:text.value.trim(),reason:reason.value.trim()});
      if(!isDisposed())close();
    });};
    body.append(form);
  };
}
