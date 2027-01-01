// The card over the map: consent opens the roll, closing never cancels, results are skippable,
// and the choice card offers only what the server says is available.
import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';

installDom();
const {createCard}=await import('../src/play/card.js');

function setup(){
  const host=document.createElement('div'),calls=[];
  const card=createCard(host,{onRoll:()=>calls.push('roll'),onCancelRoll:()=>calls.push('cancel-roll'),onChoose:id=>calls.push('choose:'+id),
    onCancelIntent:()=>calls.push('cancel-intent'),onSelect:id=>calls.push('select:'+id)});
  return {host,card,calls};
}
// The shim keeps h()'s disabled as an attribute; a browser reflects it to the property.
const disabled=el=>el.disabled||el.getAttribute('disabled')!==null;
const roll={id:'r',label:'行动检定',description:'门框碎石松动',asked:true,d20:true,preview:{ability:'strength',skill:'Athletics',testKind:'ability',modifier:5,mode:'normal',hasDc:true,dc:15}};

test('the roll card asks for consent and closing it is not cancelling',()=>{
  const {host,card,calls}=setup();
  card.show({kind:'roll',roll,ready:true,busy:false,note:''});
  assert.doesNotMatch(host.textContent,/null|undefined/,'absent parts leave no text behind');
  assert.match(host.textContent,/难度15/);assert.match(host.textContent,/d20\+5/);
  assert.match(host.textContent,/骰出 ≥ 10 成功/,'the face the die must show: DC less the modifier');
  assert.equal(host.querySelector('.pl-card-title').textContent,'运动检定');assert.doesNotMatch(host.textContent,/行动检定/);
  assert.equal(card.space(),true);assert.deepEqual(calls,['roll'],'Space rolls while consent is open');
  card.show({kind:'roll',roll,ready:false,busy:false,note:'情况已变化'});
  assert.equal(disabled(host.querySelector('.pl-throw')),true);assert.match(host.textContent,/情况已变化/);
  assert.equal(card.space(),false,'a stale roll is never rolled by a key');
  host.querySelector('.pl-card-link').dispatchEvent('click');assert.deepEqual(calls,['roll','cancel-roll'],'it can still be cancelled');
  card.hide();assert.equal(card.view,null);assert.equal(calls.length,2,'closing sends nothing');
  const save={...roll,available:true,preview:{...roll.preview,testKind:'save',skill:''}};
  card.show({kind:'roll',roll:save,ready:true,busy:false,note:''});assert.equal(host.querySelector('.pl-card-link'),null,'a save is not called off');
  card.show({kind:'roll',roll:{...save,available:false},ready:false,busy:false,note:'情况已变化'});assert.ok(host.querySelector('.pl-card-link'),'unless the story has left it behind');
});

test('put away, a card waits as a plate until it is pressed or something else is asked',()=>{
  const {host,card,calls}=setup(),open=()=>!!host.querySelector('.pl-throw');
  card.show({kind:'roll',roll,ready:true,busy:false,note:''});
  host.querySelector('.pl-card-close').dispatchEvent('click');
  assert.equal(open(),false);assert.equal(host.querySelector('.pl-fold').textContent,'运动检定');assert.equal(card.space(),false,'what is out of sight is not thrown');
  card.show({kind:'roll',roll,ready:true,busy:false,note:''});assert.equal(open(),false,'a refresh leaves it folded');
  host.querySelector('.pl-fold').dispatchEvent('click');assert.equal(open(),true);
  card.fold();card.show({kind:'roll',roll:{...roll,id:'next'},ready:true,busy:false,note:''});assert.equal(open(),true);
  assert.deepEqual(calls,[]);
});

test('the roll card names each term of the modifier',()=>{
  const {host,card}=setup();
  const parts=[{kind:'ability',value:3},{kind:'proficiency',value:2}];
  card.show({kind:'roll',roll:{...roll,preview:{...roll.preview,parts}},ready:true,busy:false,note:''});
  assert.equal(host.querySelector('.pl-formula').textContent,'d20+3力量+2熟练');
});

test('a death save shows how far it has come, and where the throw took it',()=>{
  const {host,card,calls}=setup(),death={id:'d',label:'进行死亡豁免',d20:true,available:true,preview:{ability:'',skill:'Death Saving Throw',testKind:'save',modifier:0,mode:'normal',hasDc:true,dc:10}};
  const lit=()=>host.querySelectorAll('.sheet-pips').map(p=>[...p.children].filter(i=>i.className==='is-on').length);
  card.show({kind:'roll',roll:death,ready:true,busy:false,note:'',saves:[1,2]});
  assert.equal(host.querySelector('.pl-card-title').textContent,'死亡豁免');assert.deepEqual(lit(),[1,2]);
  assert.equal(host.querySelector('.pl-card-link'),null,'there is no way out of it');
  host.querySelector('.pl-throw').dispatchEvent('click');assert.deepEqual(calls,['roll'],'the die itself is thrown');
  card.land({rolls:[14],selected:14,modifier:0,total:14,hasDc:true,dc:10,success:true},[2,2]);
  assert.deepEqual(lit(),[2,2]);assert.equal(host.querySelector('.pl-throw-verdict').textContent,'成功');assert.equal(host.querySelector('.pl-die-face').textContent,'14');
});

test('a thrown die turns the terms into their sum',()=>{
  const {host,card}=setup(),parts=[{kind:'ability',value:3},{kind:'proficiency',value:2}];
  card.show({kind:'roll',roll:{...roll,preview:{...roll.preview,parts}},ready:true,busy:false,note:''});
  card.land({rolls:[12],selected:12,modifier:5,total:17,hasDc:true,dc:15,success:true});
  assert.equal(host.querySelector('.pl-formula').textContent,'12+3力量+2熟练=17');
});

test('a landed die is read for a while; a pointer that only lies there holds nothing up',t=>{
  t.mock.timers.enable({apis:['setTimeout','Date']});
  const {host,card}=setup(),throwOne=()=>{card.show({kind:'roll',roll,ready:true,busy:false,note:''});card.land({rolls:[14],selected:14,modifier:5,total:19,hasDc:true,dc:15,success:true});card.hide();};
  const el=host.querySelector('.pl-card');el.matches=()=>true;
  throwOne();assert.equal(card.falling,true);t.mock.timers.tick(1700);assert.deepEqual([card.falling,card.landing],[false,true],'the fight behind it goes on once the die lies still');
  t.mock.timers.tick(4400);assert.equal(card.landing,false,'the pointer still lies where the die was pressed');
  // Moved over the card, somebody is reading it.
  throwOne();t.mock.timers.tick(5000);el.dispatchEvent('pointermove');t.mock.timers.tick(5000);assert.equal(card.landing,true);t.mock.timers.tick(1100);assert.equal(card.landing,false);
  // It is not held for ever by a hand that will not lie still, and does not vanish under the eyes of somebody still reading.
  throwOne();for(let i=0;i<20;i++){t.mock.timers.tick(1000);el.dispatchEvent('pointermove');}assert.equal(card.landing,false);
  throwOne();t.mock.timers.tick(4000);card.hurry();t.mock.timers.tick(1000);assert.equal(card.landing,true);card.hurry();t.mock.timers.tick(300);assert.equal(card.landing,false);
  // Something else waits to be decided; or the player presses on.
  throwOne();card.hurry();t.mock.timers.tick(2500);assert.equal(card.landing,false);
  throwOne();document.dispatchEvent('pointerdown');assert.equal(card.landing,true,'not while it falls');t.mock.timers.tick(1700);document.dispatchEvent('pointerdown');assert.equal(card.landing,false);
});

test('a proposal is held for teammates at the table, not for one who has left',()=>{
  const host=document.createElement('div'),calls=[],gone=new Set();
  const card=createCard(host,{onAnswer:yes=>calls.push(yes),onCancelIntent(){}});
  const show=()=>card.show({kind:'intent',who:id=>id,away:id=>gone.has(id),canChoose:true,busy:false,
    intent:{id:'i',options:[{label:'前往小径'}],consent:[{actorId:'铁锋',answer:''},{actorId:'岚音',answer:'yes'}]}});
  show();assert.equal(host.querySelector('.pl-option'),null);assert.match(host.textContent,/铁锋 还没表态/);
  gone.add('铁锋');show();assert.match(host.textContent,/铁锋 不在桌前/);
  host.querySelector('.pl-option').dispatchEvent('click');assert.deepEqual(calls,[true]);
});

test('the die is named d20 only when the seat rolls one',()=>{
  const {host,card}=setup();
  card.show({kind:'roll',roll,ready:true,busy:false,note:''});
  assert.equal(host.querySelector('.pl-die-label').textContent,'d20');
  card.show({kind:'roll',roll:{id:'s',label:'神圣火花（光耀） / 张顺',description:'目标：张顺'},ready:true,busy:false,note:''});
  assert.equal(host.querySelector('.pl-die-label'),null,'Divine Spark rolls a d8 and the foe saves');
});

test('the choice card offers only available options and hands the choice back',()=>{
  const {host,card,calls}=setup();
  const intent={id:'i',question:'用哪一种方式？',text:'我想开门',options:[{id:'a',label:'撬锁',details:{cost:'1 次'}},{id:'b',label:'施法',details:{unavailableReason:'法术位不足'}}]};
  card.show({kind:'intent',intent,canChoose:true,busy:false,note:''});
  const [pick,blocked]=host.querySelectorAll('.pl-option');
  assert.equal(disabled(pick),false);assert.equal(disabled(blocked),true);assert.match(blocked.textContent,/法术位不足/);
  pick.dispatchEvent('click');
  card.show({kind:'intent',intent,canChoose:false,busy:false,note:'情况已变化'});
  assert.ok(host.querySelectorAll('.pl-option').every(disabled),'only cancel is left once the choice is stale');
  const links=host.querySelectorAll('.pl-card-link');assert.equal(links.length,1);links[0].dispatchEvent('click');
  assert.deepEqual(calls,['choose:a','cancel-intent']);
});

test('what the player spends is chosen on the roll card and sent with the roll',()=>{
  const host=document.createElement('div'),sent=[];
  const card=createCard(host,{onRoll:use=>sent.push(use),onCancelRoll(){},onChoose(){},onCancelIntent(){},onSelect(){}});
  const aids=[{id:'luck',label:'幸运点 · 优势',onFailure:false},{id:'heroic',label:'英雄激励 · 失败时重掷',onFailure:true}];
  card.show({kind:'roll',roll:{...roll,aids},ready:true,busy:false,note:''});
  const chips=host.querySelectorAll('.pl-aid');
  assert.deepEqual(chips.map(c=>c.textContent),['幸运点 · 优势','英雄激励 · 失败时重掷']);
  chips[1].dispatchEvent({type:'click',currentTarget:chips[1]});
  assert.equal(chips[1].getAttribute('aria-pressed'),'true');
  // A refresh redraws the card; the choice stays with the same roll.
  card.show({kind:'roll',roll:{...roll,aids},ready:true,busy:false,note:''});
  assert.equal(host.querySelectorAll('.pl-aid')[1].getAttribute('aria-pressed'),'true');
  host.querySelector('.pl-throw').dispatchEvent('click');
  assert.deepEqual(sent,[['heroic']]);
  // A new roll starts with nothing chosen.
  card.show({kind:'roll',roll:{...roll,id:'r2',aids},ready:true,busy:false,note:''});
  assert.equal(card.space(),true);assert.deepEqual(sent.at(-1),[]);
  // A teammate's help costs nothing: it is on from the start, and the die says so; what cannot help stays off.
  const help={id:'help:mate',label:'岚音协助 · 优势',onFailure:false},preview={ability:'wisdom',modifier:1,mode:'normal',dc:13,hasDc:true};
  card.show({kind:'roll',roll:{...roll,id:'r3',preview,aids:[help,...aids]},ready:true,busy:false,note:''});
  assert.match(host.querySelector('.pl-formula').textContent,/优势/);
  host.querySelector('.pl-throw').dispatchEvent('click');assert.deepEqual(sent.at(-1),['help:mate']);
  const chip=host.querySelector('.pl-aid');chip.dispatchEvent({type:'click',currentTarget:chip});
  assert.doesNotMatch(host.querySelector('.pl-formula').textContent,/优势/);
  card.show({kind:'roll',roll:{...roll,id:'r4',preview:{...preview,mode:'disadvantage'},aids:[help]},ready:true,busy:false,note:''});
  assert.doesNotMatch(host.querySelector('.pl-formula').textContent,/[优劣]势/);
  card.show({kind:'roll',roll:{...roll,id:'r5',preview,aids:[{...help,off:true}]},ready:true,busy:false,note:''});
  assert.doesNotMatch(host.querySelector('.pl-formula').textContent,/优势/);
});

test('a choice shows the picture of the spell or weapon it uses and keeps its full wording on hover',async()=>{
  const {loadArt}=await import('../src/play/art.js');
  await loadArt(async()=>({ok:true,json:async()=>({spell:['fire-bolt'],equipment:['longsword']})}));
  const {host,card}=setup();
  card.show({kind:'actions',title:'施法',busy:false,options:[
    {kind:'combat.cast',target:'a',label:'火焰箭 / 河匪',subject:'fire-bolt',available:true,details:{targetLabel:'河匪',cost:'1 Magic动作；戏法',range:'120尺',note:'远程法术攻击'}},
    {kind:'combat.attack',target:'b',label:'长剑 / 河匪',subject:'longsword',available:true,details:{targetLabel:'河匪',cost:'1 个动作',range:'5尺',note:'近战'}}]});
  const options=host.querySelectorAll('.pl-option');
  assert.equal(options[0].querySelector('img').getAttribute('src'),'/art/spell/fire-bolt.png');
  assert.equal(options[1].querySelector('img').getAttribute('src'),'/art/equipment/longsword.png');
  assert.equal([...options[0].querySelector('.pl-option-text').children].filter(n=>n.tagName==='SPAN').length,1,'one line on the card');
  assert.match(options[0].getAttribute('title'),/120/);
});
