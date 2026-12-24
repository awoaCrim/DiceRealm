import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom,settle} from './dom-shim.mjs';
installDom();
const {renderPartyRest,renderAward,renderAdjust,renderCorrection}=await import('../src/host-commands.js');
const {renderRoomSettings}=await import('../src/room-settings.js');

const character={name:'林雨',level:1,maxHitPoints:14,build:{},resources:[{name:'Lay On Hands',current:5,maximum:5}],inventory:[{id:'longsword',name:'Longsword',quantity:1}]};
const snapshot=()=>({version:7,party:{isHost:true,selfActorId:'host',members:[{id:'p1',character}]}});
function context(reads={}){
  const sent=[];
  const ctx={snapshot:snapshot(),read:async(endpoint,payload)=>reads[endpoint](payload),submit:async(endpoint,payload)=>{sent.push([endpoint,payload]);}};
  return {ctx,sent};
}
async function open(render){
  const body=document.createElement('div');let closed=false;
  await render({body,isDisposed:()=>closed,close:()=>{closed=true;}});
  return {body,closed:()=>closed};
}
const button=(root,label)=>root.querySelectorAll('button').find(b=>b.textContent===label);
const set=(root,label,value)=>{const el=root.querySelector(`[aria-label="${label}"]`);el.value=String(value);el.dispatchEvent({type:'input'});el.dispatchEvent({type:'change'});};

test('party rest offers the server options and sends the chosen kind at the read version',async()=>{
  const {ctx,sent}=context({'party-rest-options':()=>({version:7,participants:['林雨'],options:[
    {kind:'short',label:'全队短休',seconds:3600,available:true,reason:''},{kind:'long',label:'全队长休',seconds:28800,available:true,reason:''},
    {kind:'wait',label:'度过长休间隔',seconds:0,available:false,reason:'已经可以开始长休'}]})});
  const view=await open(renderPartyRest(ctx));
  assert.equal(button(view.body,'度过长休间隔').disabled,true);assert.match(view.body.textContent,/已经可以开始长休/);
  button(view.body,'全队长休').dispatchEvent({type:'click'});await settle();
  assert.equal(sent[0][0],'party/rest');assert.equal(sent[0][1].kind,'long');assert.equal(sent[0][1].expectedVersion,7);assert.ok(view.closed());
});

test('an award sends kind, number and rationale; a milestone must exceed the current level',async()=>{
  const {ctx,sent}=context();
  const view=await open(renderAward(ctx,'p1'));
  const kind=view.body.querySelector('select');kind.value='milestone';kind.dispatchEvent({type:'change'});
  assert.equal(view.body.querySelector('[aria-label="数值"]').min,'2');
  set(view.body,'数值',3);set(view.body,'依据','章节完成');
  view.body.querySelector('form').onsubmit({preventDefault(){}});await settle();
  assert.deepEqual({...sent[0][1],requestId:undefined},{requestId:undefined,expectedVersion:7,actorId:'p1',kind:'milestone',value:3,rationale:'章节完成'});
});

test('an adjustment applies exactly the previewed payload and editing after preview requires a new one',async()=>{
  const previews=[];
  const {ctx,sent}=context({'characters/adjust-preview':p=>{previews.push(p);return {version:7,actorId:'p1',changes:[{label:'HP',before:'14',after:'11'}],warnings:['先扣临时 HP']};}});
  const view=await open(renderAdjust(ctx,'p1',null));
  assert.equal(button(view.body,'移除').hidden,true);
  set(view.body,'数值',3);set(view.body,'理由','坠落');set(view.body,'规则依据','PHB');
  button(view.body,'预览').dispatchEvent({type:'click'});await settle();
  assert.match(view.body.textContent,/14 → 11/);assert.equal(button(view.body,'确认调整').disabled,false);
  set(view.body,'理由','坠落伤害');assert.equal(button(view.body,'确认调整').disabled,true);
  button(view.body,'预览').dispatchEvent({type:'click'});await settle();
  button(view.body,'确认调整').dispatchEvent({type:'click'});await settle();
  assert.equal(sent[0][0],'characters/adjust');assert.equal(sent[0][1],previews[1]);
  assert.deepEqual(sent[0][1].changes,[{operation:'damage',key:'',value:3,name:''}]);
});

test('a correction starts from the shown narration and sends text and reason for that record',async()=>{
  const {ctx,sent}=context();
  const view=await open(renderCorrection(ctx,12,'原叙述'));
  assert.equal(view.body.querySelector('textarea').value,'原叙述');
  set(view.body,'更正后的叙述','新叙述');set(view.body,'理由','校对');
  view.body.querySelector('form').onsubmit({preventDefault(){}});await settle();
  assert.deepEqual([sent[0][0],sent[0][1].originSequence,sent[0][1].text,sent[0][1].reason],['adventure/correct',12,'新叙述','校对']);
});

test('revoking a seat takes a second click and the roster redraws without that member',async()=>{
  const {ctx,sent}=context({room:()=>({version:7,enabled:true,roomNumber:'12345678'})});
  ctx.submit=async(endpoint,payload)=>{sent.push([endpoint,payload]);ctx.snapshot={...ctx.snapshot,party:{...ctx.snapshot.party,members:[{id:'p1',revoked:true,character}]}};};
  const mount=document.createElement('div');await renderRoomSettings(mount,ctx);await settle();
  button(mount,'撤销席位').dispatchEvent({type:'click'});assert.equal(sent.length,0);
  button(mount,'确认撤销').dispatchEvent({type:'click'});await settle();
  assert.equal(sent[0][0],'seats/revoke');assert.equal(sent[0][1].actorId,'p1');
  assert.equal(mount.querySelector('.room-members').hidden,true);
});
