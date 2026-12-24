import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom,settle} from './dom-shim.mjs';
installDom();
const {dialogueParts,storyParagraphs,proseText,speakerOf}=await import('../src/story-dialogue.js');
const {playerSheet}=await import('../src/play/sheet.js');
const {renderStory,storyMessages}=await import('../src/story.js');
const {createHostTasks,openIntentTask}=await import('../src/pending-panel.js');
const {createDialogHost}=await import('../src/workspace-dialog.js');
const {initial}=await import('../src/dom.js');
const click=(root,label)=>{const b=root.querySelectorAll('button').find(b=>b.textContent===label);assert.ok(b,label);b.dispatchEvent({type:'click'});};
const character={id:'c1',name:'同名旅人',species:'Human',className:'Wizard',background:'Sage',level:2,hitPoints:9,maxHitPoints:15,armorClass:13,
  abilities:[{name:'intelligence',score:16,modifier:3}],features:['奥术恢复'],conditions:['poisoned'],temporaryHitPoints:3,
  concentration:{spellId:'bless',source:'XPHB',expiresAtSeconds:180},effects:[{id:'aid',name:'Aid',expiresAtSeconds:120}],
  resources:[{name:'Hit Dice (d6)',current:1,maximum:2,recovery:'long'}],inventory:[{id:'dagger',name:'Dagger',quantity:2,equipped:true}],
  spellcasting:{ability:'intelligence',attackBonus:5,saveDc:13,spells:[{id:'light',name:'Light',level:0,prepared:true,summary:'权威说明',castingTime:'动作',source:'XPHB'}]},
  buildMechanics:{skills:[{id:'arcana',name:'Arcana',modifier:5,proficient:true}],savingThrows:[{ability:'wisdom',modifier:2,proficient:true}],
    spellGrants:[{id:'light',source:'物种特性',ability:'charisma',mode:'cantrip',attackBonus:3,saveDc:11}]},
  build:{identity:{name:'同名旅人',appearance:'灰斗篷',personality:'谨慎',backstory:'来自海港'}}};
const references=(s,actorId)=>({version:s.version,actorId,characterId:'c1',notice:'',featureDetails:[{index:0,name:'奥术恢复',text:'完整规则正文 <b>不是HTML</b>',notice:'',group:'职业能力'}]});
test('ability rules use original feature indices, stable keys, acquired groups and safe full text',()=>{
  const rules={notice:'',featureDetails:[{index:2,name:'机智',text:'# 机智\n**完整** <img src=x> 正文',notice:'',group:'物种能力'},
    {index:0,name:'战斗风格',text:'职业正文',notice:'',group:'职业能力'}]};
  const root=playerSheet({...character,features:['Fighting Style',null,'Resourceful','unknown']},{rules,section:'features',selection:'feature:2'});
  assert.equal(root.querySelector('.sheet-body').dataset.entry,'feature:2');
  assert.match(root.querySelector('.sheet-reader').textContent,/<img src=x> 正文/);assert.ok(root.querySelector('.sheet-reader').querySelectorAll('b').some(b=>b.textContent==='完整'));
  assert.equal(root.querySelectorAll('img').length,0);assert.doesNotMatch(root.querySelector('.sheet-reader').textContent,/#|\*\*/);
  assert.deepEqual(root.querySelectorAll('.sheet-entry').map(b=>b.dataset.sheetEntry),['feature:2','feature:0','feature:3']);
  root.querySelectorAll('.sheet-entry').find(b=>b.dataset.sheetEntry==='feature:3').dispatchEvent({type:'click'});
  assert.match(root.querySelector('.sheet-reader').textContent,/没有找到/);
});

const entry={sequence:1,actionId:'a1',actorId:'p1',origin:{actorName:'同名旅人',input:'看看码头'},narrative:'守卫抬头。“说吧。”他放下笔。',status:'completed'};
const snapshot=()=>({id:'test',version:1,elapsedSeconds:60,party:{isHost:true,members:[{id:'p1',character:structuredClone(character)},{id:'p2',character:{...structuredClone(character),hitPoints:4}}]},pendingRulings:[]});

test('ruling reader keeps the current pending action visible as literal text without writing',async()=>{
  const ruling={id:'reader-ruling',actorId:'p1',status:'pending',text:'我查看 <b>箱子</b>。\n先不打开。',reason:'移动箱子会不会惊动守卫？'};
  const state=snapshot();state.pendingRulings=[ruling];
  const ctx={snapshot:state,read:()=>assert.fail('legacy action has no trace to load'),submit:()=>assert.fail('opening must not submit')};
  let body;const host={open:({render})=>{body=document.createElement('div');render({body,isDisposed:()=>false});}};
  openIntentTask(ctx,()=>false,{...ruling,text:'旧内容'},null,host);
  assert.equal(body.querySelector('.ruling-intent-text').textContent,ruling.text);
  assert.equal(body.querySelectorAll('b').length,0);
  assert.ok(body.textContent.includes(ruling.reason));
  assert.ok(body.querySelector('form'));
  ruling.originSequence=1;ctx.read=async()=>({origin:{input:ruling.text},initialResult:{},legacy:false});
  openIntentTask(ctx,()=>false,ruling,null,host);await settle();
  assert.equal(body.textContent.split(ruling.text).length-1,1,'the traced action must not be duplicated');
  ruling.status='resolved';
  openIntentTask(ctx,()=>false,ruling,null,host);
  assert.equal(body.querySelector('form'),null);assert.match(body.textContent,/请求状态已变化/);
});

test('matched quotations preserve literal source; incomplete quotes stay plain',()=>{
  for(const text of ['他说：“<b>不是HTML</b>。”然后走开。','「一」『二』"three"','没有结束的“引号','a\n\nb','']){
    const parts=dialogueParts(text);assert.equal(parts.map(p=>p.text).join(''),text);
    if(text==='没有结束的“引号')assert.ok(parts.every(p=>!p.dialogue));
  }
  const root=document.createElement('div');root.append(...storyParagraphs('他说：“<img src=x>”\n\n「第二段」'));
  assert.equal(root.querySelectorAll('p').length,2);assert.equal(root.querySelectorAll('.story-dialogue').length,2);
  assert.equal(root.querySelectorAll('img').length,0);assert.match(root.textContent,/<img src=x>/);
});

test('a quotation is spoken by the name before it, after it, or the previous paragraph\'s subject',()=>{
  const names=['林澄','陶叔','明灯'];
  assert.equal(speakerOf('林澄抬起头，问道：“见过信使吗？”',names),'林澄');
  assert.equal(speakerOf('“好。”明灯点头。',names),'明灯');
  // Someone's son speaking is not that someone.
  assert.equal(speakerOf('不过林澄的小儿子皮普在一旁插嘴道：“我见过！”',names),null);
  assert.equal(speakerOf('“你见过他吗？”她直接问道。',names,'驿站站长林澄抬起头，望向刚进门的明灯。'),'林澄');
  // The subject, not a name the sentence mentions: the nearest sentence that names anyone.
  assert.equal(speakerOf('明灯说是林澄派来的，神色松缓了些。她看了看脚踝“能走。”',names),'明灯');
  // A sentence led by 她 names its object, not its speaker: the subject is named before it.
  assert.equal(speakerOf('她停顿了一下，抬头看着明灯，语气直接：“你能去找找吗？”',names,'林澄听见明灯没见过人，眉头微蹙。'),'林澄');
  // An unnamed subject is no one known, though someone was named sentences before.
  assert.equal(speakerOf('明灯走进石屋。听见脚步声，年轻人扶着墙站起身，先开口问道：“你是谁？”',names),null);
  // A name later in the sentence is who the unnamed speaker looks at.
  assert.equal(speakerOf('一个上了年纪的摆渡人从候船屋里探出头来，打量了明灯一眼，开口说道：“进来歇歇脚。”',names),null);
  assert.equal(speakerOf('这时，林澄看着明灯说：“去吧。”',names),'林澄');
  assert.equal(speakerOf('林澄坐在门边，脚踝肿着。听见脚步声，她抬起头，开口问道：“你是谁？”',names),'林澄');
  assert.equal(speakerOf('“能走。”他伸手搭在明灯的肩上，“有劳。”',names,'林澄松了口气，点点头。'),'林澄');
  assert.equal(speakerOf('她抬起头，打量着来人，开口问道：“见过信使吗？”',names,'明灯来到驿站时，站长林澄正站在门厅里。'),'林澄');
  assert.equal(speakerOf('听明灯答应帮忙寻找，林澄点了点头，向他道了谢：“那就拜托你了。”',names),'林澄');
  assert.equal(speakerOf('只见林澄抬起头：“谁？”',names),'林澄');
  assert.equal(speakerOf('雨很大。',names),null);
  assert.equal(speakerOf('“谁？”',names),null);
  assert.equal(speakerOf('“谁！”它嗓子劈了，一只手往弯刀摸去。',names,'林澄半垂的眼皮抬起来。墙根那五只里，最靠着入口的一只撑起半边身子，眯着眼往这边看。'),null);
  assert.equal(speakerOf('“手挺稳。”倚墙那个把锤子提起来，掂了掂。',names,'林澄喉咙里咕噜了一声，又松回木板。'),null);
  assert.equal(speakerOf('“……肉。”它的喉咙里其实没出声，“给我的？”',names,'林澄的话音还没落，石柱后头那团灰色的影子就挪过来，离干粮还有两步就停住。'),null);
  assert.equal(speakerOf('“……肉。”它的喉咙里其实没出声，“给我的？”',names,'林澄放下干粮。那东西的鼻翼抽了一下，肩膀绷起来。'),null);
  assert.equal(speakerOf('它把刀一撂：“拿来。”',names,'林澄数完金币，点了点头。'),'林澄');
  // An unnamed subject keeps the line its own, whoever it stands near; a modifier ending in 的 still leads to the name.
  assert.equal(speakerOf('领头的恶霸缩在明灯身后不远处，压低声音说道：“就是这扇门后面。”',names),null);
  assert.equal(speakerOf('站在门边的林澄开口道：“进来。”',names),'林澄');
  assert.equal(speakerOf('明灯话音落下，跪在地上的林澄低着头连连点头：“我绝不乱动。”',names),'林澄');
  assert.equal(speakerOf('明灯和林澄刚一踏入洞窟，在无人开口的情况下，一阵笑声钻进了两人的脑海：“又回来了……”',names),null);
  // 她 after someone unnamed is that someone, not whoever was named before them.
  assert.equal(speakerOf('阴影里那个卓尔信使到这时才动。她往前半步，声音还是那样平：“定金也付过了。”',names,'林澄把地图卷好塞进衣襟。'),null);
  // Someone's voice or eyes are theirs; their man or their pack is not.
  assert.equal(speakerOf('林澄的声音没抬高，也没让：“他来过没有？”',names),'林澄');
  assert.equal(speakerOf('“红标帮……”林澄的喉结动了一下，声音压得又低又快，“他们签了契的。”',names,'明灯把话摆开。'),'林澄');
  assert.equal(speakerOf('林澄的手下抬起头：“谁？”',names),null);
  // Two people talking in one paragraph are heard apart.
  const two=document.createElement('div');
  two.append(...storyParagraphs('林澄说：“定金付过了。”明灯扭过头去，只盯着门口：“钱我收了，走。”',{speakers:names.map(name=>({name,face:()=>''}))}));
  assert.deepEqual([...two.querySelectorAll('.story-who')].map(n=>n.textContent),['林澄','明灯']);
  const root=document.createElement('div');
  root.append(...storyParagraphs('林澄抬起头。\n\n“你见过他吗？”她问。',{speakers:[{name:'林澄',face:()=>''}]}));
  const said=root.querySelector('.story-said');
  assert.equal(said.querySelector('.story-who').textContent,'林澄');assert.equal(root.querySelectorAll('.story-said').length,1);
});
test('prose hides paired bold markers without rewriting player input or interpreting HTML',()=>{
  const raw='伤势 **5/10**。他说：“**<img src=x>**”\n\n未闭合 **标记';
  const record={...entry,narrative:raw,privateText:'**仅本人**',origin:{...entry.origin,input:'**我的原话**'}};
  const root=document.createElement('div');root.append(...storyMessages(record,snapshot()));
  assert.match(root.querySelector('.msg-player').textContent,/\*\*我的原话\*\*/);
  assert.match(root.querySelector('.msg-dm').textContent,/伤势 5\/10/);
  assert.match(root.querySelector('.msg-dm').textContent,/<img src=x>/);
  assert.equal(root.querySelectorAll('img').length,0);
  assert.match(root.querySelector('.msg-private').textContent,/仅本人/);
  assert.equal(record.narrative,raw);
  assert.equal(proseText("**保留\\**"),"**保留\\**");
  for(const text of ['**未闭合','***不是双星***','\\**保留**','**跨\n行**'])assert.equal(proseText(text),text);
});

test('an answer to the host follows the player\'s words; a place\'s arrival reads as narration',()=>{
  const asked={...entry,origin:{...entry.origin,clarifications:[{question:'',answer:'那我跟上去，先不进门。'}]}};
  const rows=storyMessages(asked,snapshot());
  assert.deepEqual(rows.filter(r=>r.classList.contains('msg-player')).map(r=>r.textContent.replace(/\d\d:\d\d$/,'')),
    ['同名旅人：看看码头','同名旅人：回答主持那我跟上去，先不进门。']);
  const travel={sequence:2,actionId:'a2',actorId:'p1',kind:'travel',status:'completed',narrative:'',origin:{actorName:'同名旅人',input:'',label:'前往下游浅滩'},
    initialResult:{kind:'travel',status:'resolved',summary:'水面淹过原先露出的踏脚石。'}};
  const arrival=storyMessages(travel,snapshot());
  assert.equal(arrival.filter(r=>r.classList.contains('msg-system')).length,0);
  assert.match(arrival.find(r=>r.classList.contains('msg-narrative')).textContent,/水面淹过原先露出的踏脚石/);
  // Any other summary-only result stays a system line.
  const rest=storyMessages({...travel,initialResult:{kind:'rest.short',status:'resolved',summary:'短休完成。'}},snapshot());
  assert.equal(rest.filter(r=>r.classList.contains('msg-system')).length,1);
  // A board placement is seen on the map, not as a line.
  assert.equal(storyMessages({...travel,initialResult:{kind:'board.spawn',status:'resolved',summary:'已保存棋盘操作；未验证地形或支付资源。'}},snapshot()).length,1);
});

test('portrait resolves actor id, never a duplicate name; missing/revoked seats are disabled',()=>{
  const s=snapshot(),opened=[];
  const rows=storyMessages(entry,s,[],id=>opened.push(id));const avatar=rows[0].querySelector('button');
  assert.equal(avatar.dataset.actor,'p1');avatar.dispatchEvent({type:'click'});assert.deepEqual(opened,['p1']);
  for(const actorId of ['missing','p2']){
    s.party.members[1].revoked=true;
    const disabled=storyMessages({...entry,actorId},s,[],()=>assert.fail('unavailable'))[0].querySelector('button');
    assert.equal(disabled.hasAttribute('disabled'),true);
  }
  const emoji=storyMessages({...entry,origin:{actorName:'👩‍🚀旅人',input:'hello'}},s,[],()=>{})[0].querySelector('button');
  assert.equal(emoji.textContent,'👩‍🚀旅人','the speaker name opens the reader');
  assert.equal(initial('👩‍🚀旅人'),'👩‍🚀','seals keep a whole grapheme');
});

test('the host reads a seat with the player sheet: five sections and no owner operations',()=>{
  const root=playerSheet(character,{elapsedSeconds:60});
  assert.deepEqual(root.querySelector('.sheet-tabs').children.map(b=>b.textContent),['属性','动作','能力','法术','背包']);
  assert.match(root.textContent,/9/);assert.match(root.textContent,/15/);
  click(root,'动作');assert.match(root.textContent,/生命骰（d6）/,'resources are with the actions');
  click(root,'能力');assert.match(root.textContent,/奥术恢复/);
  click(root,'背包');assert.equal(root.querySelectorAll('.sheet-entry').length,1);
  assert.equal(root.querySelectorAll('input').length,0);assert.equal(root.querySelectorAll('select').length,0);
  assert.equal(root.querySelectorAll('.sheet-item-actions,.sheet-operations:not([hidden])').length,0);
});

test('without the owner\'s slot view the bag shows the server equipment summary as literal text',()=>{
  const root=playerSheet({...character,equipmentStatus:{armor:'皮甲',current:'短剑＋盾牌',reserve:'短弓',
    armorClassSources:['皮甲 11＋敏捷 2','防护披风 +1'],issues:['防护戒指未同调','<b>复杂能力尚未自动结算</b>']}},{section:'inventory'});
  const head=root.querySelector('.sheet-section-head');
  assert.match(head.textContent,/皮甲/);assert.match(head.textContent,/短剑＋盾牌/);
  assert.match(head.textContent,/皮甲 11＋敏捷 2；防护披风 \+1/);
  assert.match(head.textContent,/待处理：防护戒指未同调/);assert.match(head.textContent,/<b>复杂能力尚未自动结算<\/b>/);
  assert.equal(head.querySelectorAll('button').length,0);
  assert.doesNotMatch(playerSheet(character,{section:'inventory'}).querySelector('.sheet-section-head').textContent,/护甲/);
});

test('task strip shows only real tasks and errors, and a failed error read waits for explicit recovery',async()=>{
  document.body.replaceChildren();const owner=document.createElement('div'),column=document.createElement('aside');document.body.append(owner);owner.append(column);
  let requests=[],failure=false;
  const ctx={snapshot:snapshot(),read:async key=>{assert.equal(key,'model-requests');if(failure)throw Error('读取中断');return {requests,nextBefore:null};}};
  const pane={open:o=>{column.replaceChildren();o.render({body:column,foot:document.createElement('div'),errorSlot:document.createElement('div'),isDisposed:()=>false,close(){}});},currentKey:()=>''};
  const tasks=createHostTasks(ctx,{isDisposed:()=>false,pane});owner.append(tasks.element);
  await tasks.refresh();assert.equal(tasks.element.hidden,true);assert.equal(tasks.element.querySelectorAll('.todo-row').length,0);
  assert.doesNotMatch(owner.textContent,/无待确认|没有待确认/);
  requests=[{id:1,finished:true,status:503,error:'上游失败',attempt:1}];await tasks.reloadErrors();
  assert.equal(tasks.element.hidden,false);assert.match(tasks.element.textContent,/1 个模型请求失败/);
  requests=[];await tasks.reloadErrors();assert.equal(tasks.element.hidden,true);
  failure=true;await tasks.reloadErrors();assert.equal(tasks.element.hidden,false);assert.match(tasks.element.textContent,/读取中断/);
  failure=false;await tasks.reloadErrors();assert.match(tasks.element.textContent,/读取中断/,'failed polling waits for explicit recovery');
  click(tasks.element,'重试读取错误日志');await settle();assert.equal(tasks.element.hidden,true);
  ctx.snapshot.pendingRulings=[{id:'r',text:'等待检定',status:'awaiting_roll',actorId:'p1'}];tasks.draw();
  assert.equal(tasks.element.hidden,false);assert.match(tasks.element.textContent,/等待检定/);
  click(tasks.element,'查看');assert.match(column.textContent,/等待检定/);assert.equal(column.querySelectorAll('form').length,0,'a roll the player owes is read-only');
  owner.dispatchEvent(new Event('dispose'));
});

test('story exposes failed log reads and recovers through a task window',async()=>{
  document.body.replaceChildren();const mount=document.createElement('div');document.body.append(mount);
  let failed=true;
  const ctx={snapshot:snapshot(),read:async(key,p)=>{
    if(key==='activity')return {nextAfter:p.through,hasMore:false,entries:[]};
    if(key==='adventure-progress')return {runs:[]};
    if(key==='model-requests'){if(failed)throw Error('隔离日志断线');return {requests:[],nextBefore:null};}
    throw Error(key);
  }};
  try{
    await renderStory(mount,ctx);
    assert.equal(document.body.querySelector('dialog'),null);
    assert.match(mount.querySelector('[aria-label="待处理"]').textContent,/错误日志读取失败/);
    failed=false;click(mount,'重试读取错误日志');await settle();
    assert.equal(document.body.querySelector('dialog').getAttribute('aria-label'),'失败的模型请求');
    assert.equal(mount.querySelector('[aria-label="待处理"]').hidden,true);
    document.body.querySelector('button[aria-label="关闭失败的模型请求"]').dispatchEvent({type:'click'});
    assert.equal(document.body.querySelector('dialog'),null);
  }finally{mount.dispatchEvent(new Event('dispose'));}
});

test('a host task opens in a window over the table and its row stays marked while open',async()=>{
  document.body.replaceChildren();const mount=document.createElement('div');document.body.append(mount);
  const s=snapshot();s.id='switch';s.timelineId='t';s.pendingRulings=[{id:'r',text:'等待检定',status:'awaiting_roll',actorId:'p1'}];
  const overview={campaignId:'switch',timelineId:'t',version:1,party:[],scene:{id:'s',title:'码头',summary:'',npcs:[],records:[]},encounter:{version:1,encounter:null,roster:[]},board:null};
  const ctx={snapshot:s,hasPending:()=>false,read:async(key,p)=>{
    if(key==='activity')return {nextAfter:p.through,hasMore:false,entries:[entry]};
    if(key==='adventure-progress')return {runs:[]};if(key==='model-requests')return {requests:[],nextBefore:null};
    if(key==='dm-overview')return overview;throw Error(key);
  }};
  try{
    await renderStory(mount,ctx);
    assert.ok(mount.querySelector('.pl-stage.is-host'),'the host reads the room on the game table');
    const hostWin=mount.querySelector('[data-win="host"]'),overviewPane=hostWin.querySelector('.pane-overview');
    click(mount,'查看');
    const dialog=document.body.querySelector('dialog');assert.match(dialog.textContent,/等待检定/);
    assert.equal(overviewPane.hidden,false,'the host window stays as it is');
    assert.equal(mount.querySelector('.todo-row').classList.contains('is-open'),true);
    [...dialog.querySelectorAll('button')].find(b=>b.getAttribute('aria-label')?.startsWith('关闭等待掷骰')).dispatchEvent({type:'click'});
    assert.equal(document.body.querySelector('dialog'),null);
    assert.equal(mount.querySelector('.todo-row').classList.contains('is-open'),false);
  }finally{mount.dispatchEvent(new Event('dispose'));}
});


test('late rules respect dialog identity and preserve reading selection',async()=>{
  document.body.replaceChildren();const mount=document.createElement('div');document.body.append(mount);
  const s=snapshot(),pending=[];
  const ctx={snapshot:s,read:async(key,p)=>{
    if(key==='character-references')return new Promise(resolve=>pending.push({actor:p.actorId,resolve}));
    if(key==='activity')return {nextAfter:p.through,hasMore:false,entries:[entry]};
    if(key==='adventure-progress')return {runs:[]};if(key==='model-requests')return {requests:[],nextBefore:null};throw Error(key);
  }};
  try{
    await renderStory(mount,ctx);mount.querySelector('.msg-speaker').dispatchEvent({type:'click'});
    const read=()=>mount.querySelector('.pl-detail').children.at(-1),old=read();click(old,'能力');
    mount.querySelector('.msg-speaker').dispatchEvent({type:'click'});
    let dialog=read();assert.notEqual(dialog,old);click(dialog,'能力');
    pending[0].resolve({...references(s,'p1'),featureDetails:[{index:0,name:'过期名称',text:'旧内容',group:'职业能力',notice:''}]});await settle();
    assert.doesNotMatch(dialog.textContent,/过期名称|旧内容/);
    const reader=dialog.querySelector('.sheet-reader');reader.scrollTop=42;
    pending[1].resolve(references(s,'p1'));await settle();assert.equal(pending.length,2);
    assert.equal(dialog.querySelector('.sheet-body').dataset.entry,'feature:0');
    assert.equal(dialog.querySelector('.sheet-reader').scrollTop,42);assert.match(dialog.textContent,/完整规则正文/);
  }finally{mount.dispatchEvent(new Event('dispose'));}
});

test('story removes permanent right cards, reads only authorized member and closes on revoke',async()=>{
  document.body.replaceChildren();const mount=document.createElement('div');document.body.append(mount);
  const timers=[],original=globalThis.setTimeout;globalThis.setTimeout=(fn,delay,...args)=>delay===2500?(timers.push(fn),{unref(){}}):original(fn,delay,...args);
  let ctx,errors=[],reads=[];
  ctx={snapshot:snapshot(),report:e=>{throw e;},liveConnection:()=>({snapshot:async()=>ctx.snapshot}),read:async(key,p)=>{
    reads.push(key);if(key==='activity')return {nextAfter:p.through,hasMore:false,entries:[entry]};
    if(key==='adventure-progress')return {runs:[]};if(key==='model-requests')return {requests:errors,nextBefore:null};
    if(key==='character-references')return references(ctx.snapshot,p.actorId);
    throw Error('unexpected '+key);
  }};
  try{
    await renderStory(mount,ctx);assert.equal(document.body.querySelector('dialog'),null);
    assert.doesNotMatch(mount.textContent,/队伍状态|无待确认|房间与席位/);assert.ok(!reads.includes('room'));
    mount.querySelector('.msg-speaker').dispatchEvent({type:'click'});assert.match(mount.querySelector('.pl-detail').textContent,/9\/ 15/);
    errors=[{id:2,status:500,finished:true,error:'同版本错误',attempt:1}];timers.shift()();await settle();
    assert.equal(document.body.querySelector('dialog[aria-label="失败的模型请求"]'),null,'a reminder does not open the task');
    assert.equal(mount.querySelector('[aria-label="待处理"]').hidden,false);assert.match(mount.querySelector('[aria-label="待处理"]').textContent,/1 个模型请求失败/);
    const dialog=mount.querySelector('.pl-detail');click(dialog,'法术');
    ctx.snapshot.party.members[0].character.hitPoints=8;ctx.snapshot.version++;timers.shift()();await settle();
    assert.equal(dialog.querySelector('.sheet-body').dataset.section,'spells');assert.equal(dialog.querySelector('.sheet-body').dataset.entry,'spell:light');
    assert.match(dialog.querySelector('.sheet-reader').textContent,/权威说明/);
    assert.equal(reads.filter(key=>key==='character-references').length,1,'HP sync does not refetch fixed rules');
    ctx.snapshot.party.members[0].revoked=true;ctx.snapshot.version++;timers.shift()();await settle();
    assert.equal(mount.querySelector('.pl-detail').children.length,0);assert.ok(reads.every(key=>!key.includes('character-play')));
  }finally{mount.dispatchEvent(new Event('dispose'));globalThis.setTimeout=original;}
});

test('a result the server only summarised is shown once, and never over a narration or a wait',()=>{
  const rest={...entry,kind:'party.rest.short',status:'completed',origin:null,narrative:'',narrativeSource:'system',
    initialResult:{status:'resolved',kind:'party.rest.short',summary:'DM 发起的全队短休已完成，共经过 1 小时。',check:null}};
  const root=document.createElement('div');root.append(...storyMessages(rest,snapshot()));
  assert.equal(root.querySelector('.msg-result').textContent,'DM 发起的全队短休已完成，共经过 1 小时。');
  const die={...entry,kind:'roll.request',status:'completed',narrative:'',origin:{...entry.origin,input:'',label:'再花 1 颗生命骰'},
    initialResult:{status:'resolved',kind:'rest.hit_die',summary:'花费 1 颗生命骰：d10 [6] + CON 2，实际恢复 5 HP。',check:null}};
  const rows=document.createElement('div');rows.append(...storyMessages(die,snapshot()));
  assert.match(rows.querySelector('.msg-player').textContent,/再花 1 颗生命骰/);
  assert.match(rows.querySelector('.msg-result').textContent,/实际恢复 5点生命/);
  for(const quiet of [{...die,narrative:'米洛喘了口气。'},{...die,status:'awaiting_roll'}]){
    const r=document.createElement('div');r.append(...storyMessages(quiet,snapshot()));
    assert.equal(r.querySelector('.msg-result'),null);
  }
});

test('what was paid or used up is told once, by its own record',()=>{
  const result={status:'resolved',kind:'party.pay',summary:'岚音 用掉 Rations ×7。',check:null};
  const fed={...entry,status:'completed',narrative:'她撒了一路干粮。',initialResult:result,
    steps:[{result,origin:{changes:[{operation:'inventory',actorId:'p1',key:'blanket',label:'Blanket',before:'0',after:'1'},{operation:'inventory',actorId:'p1',key:'gold-piece',label:'Gold Piece',before:'9',after:'5'}]}}]};
  const root=document.createElement('div');root.append(...storyMessages(fed,snapshot()));
  assert.equal(root.querySelectorAll('.msg-loot').length,0);
  assert.deepEqual([...root.querySelectorAll('.msg-result')].map(n=>n.textContent),['岚音 用掉 口粮 ×7。']);
});

test('what a spell or a rest did is an event even when the host tells it',()=>{
  for(const [kind,summary,shown] of [
    ['character.execute','岚音施放Healing Word（class:cleric），消耗Spell Slots (1st) ×1：阿瓜恢复10HP（2d4 [4,4] +3）。',/岚音施放治愈真言（牧师）.*阿瓜恢复10点生命/],
    ['party.rest.short','全队短休了 1 小时，短休能力已恢复。',/全队短休了 1 小时/]]){
    const result={status:'resolved',kind,summary,check:null},root=document.createElement('div');
    root.append(...storyMessages({...entry,status:'completed',narrative:'暖光渗进血污的衣襟。',initialResult:result,steps:[{result,origin:{changes:[]}}]},snapshot()));
    assert.equal(root.querySelectorAll('.msg-result').length,1);assert.match(root.querySelector('.msg-result').textContent,shown);
  }
});

test('arms given back are told once',()=>{
  const result={status:'resolved',kind:'party.gear',summary:'岚音拿回了Shield、Mace。',check:null};
  const back={...entry,status:'completed',narrative:'她夺回了锤子。',initialResult:result,
    steps:[{result,origin:{changes:[{operation:'inventory',actorId:'p1',key:'mace',label:'Mace',before:'0',after:'1'}]}}]};
  const root=document.createElement('div');root.append(...storyMessages(back,snapshot()));
  assert.equal(root.querySelectorAll('.msg-loot').length,0);
  assert.deepEqual([...root.querySelectorAll('.msg-result')].map(n=>n.textContent),['岚音拿回了盾牌、钉锤。']);
});

test('arms taken and hands bound are each an event, told or not',()=>{
  const settled=(kind,summary)=>({result:{status:'resolved',kind,summary,check:null}});
  const taken={...entry,status:'completed',narrative:'地精收走了锤子。',initialResult:settled('party.condition','岚音陷入束缚：双手被反绑。').result,
    steps:[settled('party.gear','岚音的Shield、Mace被缴走了，在地精手里。'),settled('party.condition','岚音陷入束缚：双手被反绑。')]};
  for(const one of [taken,{...taken,narrative:''}]){
    const root=document.createElement('div');root.append(...storyMessages(one,snapshot()));
    assert.deepEqual([...root.querySelectorAll('.msg-result')].map(n=>n.textContent),['岚音的盾牌、钉锤被缴走了，在地精手里。','岚音陷入束缚：双手被反绑。']);
  }
});

test('who the table waits on stands in the player page top bar, not in the story; the host page names them',()=>{
  const seat={...snapshot(),party:{...snapshot().party,isHost:false,selfActorId:'p1'}};
  seat.party.members[1].character.name='林砚';
  const line=(actorId,status,isHost=false)=>storyMessages({sequence:3,actionId:'a3',actorId,status,origin:{input:'后退两步'}},{...seat,party:{...seat.party,isHost}})
    .find(n=>n.classList.contains('msg-system'))?.textContent;
  assert.equal(line('p2','awaiting_confirmation',true),'等待林砚确认行动');
  assert.equal(line('p2','awaiting_roll',true),'等待林砚投掷');
  assert.equal(line('p2','awaiting_roll'),undefined);
  assert.equal(line('p1','awaiting_confirmation'),undefined,'the seat sees its own wait in the bar above its input');
  assert.equal(line('p2','awaiting_ruling'),'等待裁定');
});

test('a line break is a paragraph, and the quotation opening it belongs to the name right after it',()=>{
  const root=document.createElement('div');root.append(...storyParagraphs('阿瓜睁开眼，胸口起伏转匀。\n“别动，喘匀了再说。”岚音没松手。\n铁锋点点头。',{speakers:[{name:'阿瓜'},{name:'岚音'},{name:'铁锋'}]}));
  assert.equal(root.querySelector('.story-who').textContent,'岚音');assert.equal(root.querySelectorAll('.story-said').length,1);
  assert.equal([...root.querySelectorAll('p')].at(-1).textContent,'铁锋点点头。');
});

test('someone who goes on talking over several paragraphs as 他 stays the speaker',()=>{
  const whos=text=>{const root=document.createElement('div');root.append(...storyParagraphs(text,{speakers:[{name:'修达'},{name:'哈宾'},{name:'伊阿诺'}]}));return root.querySelectorAll('.story-who').map(n=>n.textContent);};
  assert.deepEqual(whos('修达把肩上那圈布条按了按，才开口。\n“那是我摊上的差事。”他说，“伊阿诺，联盟的人。”\n“活儿是这样：去庄园看看。”他顿了一下，“把人带回来。”\n他又按了按布条。\n过了半口气，他补上钱的事。“两百金币。”'),['修达','修达','修达']);
  // Someone told of in between, or someone unnamed, ends it.
  assert.deepEqual(whos('修达开口：“去庄园。”\n哈宾咳了一声。\n“我没听见。”他说。'),['修达','哈宾']);
  assert.deepEqual(whos('修达开口：“去庄园。”\n那个女人推门进来。\n“都在这儿？”她说。'),['修达']);
});

test('a short bare quotation inside a sentence names something and stays narration',()=>{
  const text='停在镇上最大的贸易站“巴森补给”门前。';
  assert.ok(dialogueParts(text).every(p=>!p.dialogue));
  assert.equal(speakerOf(text,['托比']),null);
  for(const said of ['他大喊“救命”','托比说：“走”','“走吧。”托比说。','「第二段」'])assert.ok(dialogueParts(said).some(p=>p.dialogue),said);
});

test('a speaker is known by a part of their name and past a topic clause',()=>{
  const names=['艾尔玛·巴森','托比','刚铎·寻岩者','南卓·寻岩者'];
  assert.equal(speakerOf('提到镇上的麻烦，巴森摇了摇头，压低声音道：“除了刚铎的事，镇上最近也不太平。”',names),'艾尔玛·巴森');
  // A part two people share names no one.
  assert.equal(speakerOf('寻岩者点点头：“好。”',names),null);
  // A title alone is the one who bears it; borne by nobody known, it is still not whoever was told of before.
  const said=(text,names)=>{const root=document.createElement('div');root.append(...storyParagraphs(text,{speakers:names.map(name=>({name}))}));return root.querySelectorAll('.story-who').map(n=>n.textContent);};
  const shrine='铁锋先是手指抽动，随后睁开眼，说不出整句。\n\n“欠的钱我记在账上了。”修女把账簿搁在祭台边，用布把供盘擦干净。\n\n她把那两件东西放回他们手边，又叹了一声：“那帮红斗篷，我实在压不下去。”';
  assert.deepEqual(said(shrine,['铁锋','加莱尔修女']),['加莱尔修女','加莱尔修女']);
  assert.deepEqual(said(shrine,['铁锋']),[]);
  assert.equal(speakerOf('年轻人站起身问道：“你见过信使吗？”',names),null);
});

test('a place reached while the host is still telling waits for the host\'s narration',()=>{
  const walk={...entry,kind:'intent.request',status:'completed',narrative:'',narrativeSource:'harness',actionId:'a1',
    initialResult:{status:'resolved',kind:'travel',summary:'沉睡的巨人是小镇东端一间摇摇欲坠的酒馆。',check:null}};
  const live=document.createElement('div');live.append(...storyMessages(walk,snapshot(),[],undefined,undefined,undefined,{player:true,telling:true}));
  assert.equal(live.querySelector('.msg-narrative'),null);
  const done=document.createElement('div');done.append(...storyMessages(walk,snapshot(),[],undefined,undefined,undefined,{player:true}));
  assert.match(done.querySelector('.msg-narrative').textContent,/沉睡的巨人/);
});
