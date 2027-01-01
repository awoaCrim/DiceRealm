import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom,settle} from './dom-shim.mjs';
import {h} from '../src/dom.js';
import {stepSummary} from '../src/story-step-summary.js';
import {createStoryProgress} from '../src/story-progress.js';
import {createStoryFeed,storyMessages} from '../src/story.js';
import {createPresentationMotion} from '../src/presentation-motion.js';
installDom();
const tool=(number,name)=>({number,kind:'tool',status:'done',tool:name});
const run={id:'r',actorId:'a',actorName:'琳',actionId:'act',succeeded:true,status:'completed',steps:[tool(1,'dm_reference'),tool(2,'world_record'),tool(3,'world_record')]};
const detail=(step,content,request={},isError=false)=>({...step,runId:'r',actorId:'a',actionId:'act',request,response:{content:JSON.stringify(content),isError}});
const check={ability:'wisdom',skill:'Perception',mode:'normal',rolls:[18],selected:18,modifier:-3,total:15,dc:13,hasDc:true,success:true};

test('timeline uses saved roll results, never proposed DCs or private reasoning as completed dice',()=>{
  let s=tool(1,'check_request');
  const proposed=stepSummary(s,detail(s,{resolution:{status:'awaiting_roll'}},{skill:'Perception',dc:13,reason:'PRIVATE'}),'请求检定');
  assert.match(proposed.text,/DC13/);assert.equal(proposed.state,'已请求');assert.doesNotMatch(proposed.text,/掷骰|成功|PRIVATE/);
  s=tool(2,'checks_result');
  const rolled=stepSummary(s,detail(s,{rolls:[{result:{check}}]}),'读取检定结果');
  assert.equal(rolled.category,'roll');assert.match(rolled.text,/察觉.*DC 13.*掷骰 15.*成功/);
  const model=stepSummary({kind:'model',status:'done'},{response:{text:'PRIVATE',reasoning:'SECRET'}},'模型调用');
  assert.equal(model.text,'模型调用');
  s=tool(4,'rules_read');assert.equal(stepSummary(s,detail(s,{name:'物件 AC',text:'PRIVATE'}),'读取规则').text,'查阅规则：物件 AC');
});

test('the step window reads a step when chosen, names what it did in the list, and shows a rejected tool as an error',async()=>{
  document.body.replaceChildren();const reads=[];
  const ctx={snapshot:{id:'c',timelineId:'t',party:{isHost:true}},read:async(key,p)=>{
    reads.push([key,p]);const s=run.steps[p.number-1];return detail(s,p.number===2?{code:'invalid_world_memory'}:{},p.number===1?{topic:'objects'}:{},p.number===2);
  }};
  const view=createStoryProgress(run,{ctx});document.body.append(view.element);assert.equal(reads.length,0);
  view.element.querySelector('.progress-open').dispatchEvent({type:'click'});await settle();
  const dialog=document.body.querySelector('dialog');assert.deepEqual(reads.map(r=>r[1].number),[3],'opens on the newest step');
  dialog.querySelector('[data-step="1"]').dispatchEvent({type:'click'});await settle();
  assert.match(dialog.querySelector('[data-step="1"]').textContent,/物件 AC 与生命/);
  dialog.querySelector('[data-step="2"]').dispatchEvent({type:'click'});await settle();
  assert.match(dialog.textContent,/工具返回错误/);
  assert.deepEqual(reads.at(-1),['adventure-step',{actorId:'a',actionId:'act',number:2}]);
  assert.equal(view.element.querySelectorAll('pre,ol').length,0);view.dispose();
});

test('a detail from another run is refused in the step window and a late read after disposal is never shown',async()=>{
  document.body.replaceChildren();
  const single={...run,steps:[run.steps[1]]};let bad=true,resolve;
  const ctx={snapshot:{id:'c',timelineId:'t',party:{isHost:true}},read:async()=>bad?{...detail(single.steps[0],{code:'PRIVATE'}, {},true),runId:'foreign'}:new Promise(r=>resolve=r)};
  const view=createStoryProgress(single,{ctx});view.element.querySelector('.progress-open').dispatchEvent({type:'click'});await settle();
  const dialog=document.body.querySelector('dialog');
  assert.match(dialog.textContent,/详情不属于此执行步骤/);assert.doesNotMatch(dialog.textContent,/PRIVATE/);
  bad=false;dialog.querySelectorAll('button').find(b=>b.textContent==='重试读取').dispatchEvent({type:'click'});
  view.dispose();resolve(detail(single.steps[0],{code:'LATE'}, {},true));await settle();assert.doesNotMatch(document.body.textContent||'',/LATE/);
});

test('new messages animate once, initial/history/reconnect stay static; saved verdict colors respect no-DC checks',async()=>{
  const entries=[{sequence:1,actionId:'a',narrative:'历史'}];
  const ctx={snapshot:{version:1,party:{members:[]}},read:async()=>({entries,nextAfter:ctx.snapshot.version,hasMore:false})};
  const feed=createStoryFeed(ctx,{isDisposed:()=>false});await feed.loadLatest(1);
  assert.equal(feed.element.querySelectorAll('.presentation-arrive').length,0);
  entries.push({sequence:2,actionId:'b',narrative:'新结果'});ctx.snapshot.version=2;await feed.loadLatest(2);
  assert.equal(feed.element.querySelectorAll('.presentation-arrive').length,1);assert.match(feed.element.querySelector('.presentation-arrive').textContent,/新结果$/);
  feed.refreshShared();assert.equal(feed.element.querySelectorAll('.presentation-arrive').length,0);
  entries.push({sequence:3,actionId:'c',narrative:'重连结果'});ctx.snapshot.version=3;await feed.loadLatest(3,{live:false});
  assert.equal(feed.element.querySelectorAll('.presentation-arrive').length,0);
  for(const [value,outcome] of [[check,'success'],[{...check,success:false},'failure'],[{...check,hasDc:false},'neutral']]){
    const nodes=storyMessages({initialResult:{check:value}},{});assert.equal(nodes.find(n=>n.classList.contains('msg-roll')).dataset.outcome,outcome);
  }
  feed.element.dispatchEvent({type:'dispose'});
});

test('a fight is one line in the story, and the bargain that ended it stays under the line',async()=>{
  const said=(sequence,narrative)=>({sequence,actionId:'a'+sequence,actorId:'me',narrative});
  const entries=[said(1,'地精围上来。'),said(3,'弯刀砍空。'),said(5,'拿头领的脑袋来换。'),said(6,'成交。'),said(8,'火堆边安静了。')];
  const fight={id:'f',title:'地精',from:1,through:6,status:'truce'},ctx={snapshot:{version:8,fights:[fight],party:{selfActorId:'me',members:[]}},read:async()=>({entries,nextAfter:8,hasMore:false})};
  const read=async talk=>{Object.assign(fight,{talk});const feed=createStoryFeed(ctx,{isDisposed:()=>false,player:true,apart:true});await feed.loadLatest(8);return feed.element.textContent;};
  assert.match(await read(5),/地精围上来。.*停手.*拿头领的脑袋来换。.*成交。.*火堆边安静了。/s);assert.doesNotMatch(await read(5),/弯刀砍空/);
  assert.doesNotMatch(await read(undefined),/脑袋|成交/,'a fight decided by blows leaves only its line');
});

test('a passage written after others were answered stands after them, its words where they were said',async()=>{
  const said=(sequence,actorId,input,narrative,more={})=>({sequence,actionId:'a'+sequence,actorId,origin:{input},narrative,...more});
  const entries=[said(3,'me','我提议动身。','一小时后到了山洞。',{toldAt:7}),said(4,'you','我跨过陷坑。','铁锋跨过陷坑。'),said(8,'you','我听听动静。','洞里有水声。')];
  const ctx={snapshot:{version:8,party:{selfActorId:'me',members:[{id:'me',character:{name:'岚音'}},{id:'you',character:{name:'铁锋'}}]}},read:async()=>({entries,nextAfter:8,hasMore:false})};
  const feed=createStoryFeed(ctx,{isDisposed:()=>false,player:true});await feed.loadLatest(8);
  assert.match(feed.element.textContent,/我提议动身。.*我跨过陷坑。.*铁锋跨过陷坑。.*一小时后到了山洞。.*我听听动静。.*洞里有水声。/s);
});

test('what anyone says stands at once, a waiting word can be taken back, and the record takes its place',async()=>{
  const entries=[{sequence:1,actionId:'a',actorId:'me',narrative:'历史'}],back=[];
  const ctx={snapshot:{version:1,party:{selfActorId:'me',members:[{id:'me',character:{name:'岚音'}},{id:'you',character:{name:'铁锋'}}]}},read:async()=>({entries,nextAfter:ctx.snapshot.version,hasMore:false})};
  const feed=createStoryFeed(ctx,{isDisposed:()=>false,player:true,onTakeBack:w=>back.push(w.id)});await feed.loadLatest(1);
  const word=(id,actorId,text,state)=>({id,actorId,actionId:id,text,state,own:actorId==='me'});
  const count=text=>feed.element.textContent.split(text).length-1;
  feed.setWords([word('w1','you','我撞门！','heard'),word('w2','me','我断后。','turn')],1);
  assert.equal(count('我撞门！'),1);assert.equal(count('队友已听见，轮到你时主持再接'),1);
  const buttons=feed.element.querySelectorAll('.msg-word-back');assert.equal(buttons.length,1,'only one\'s own waiting words');
  buttons[0].dispatchEvent({type:'click'});assert.deepEqual(back,['w2']);feed.takenBack('w2');
  // Off the board but not yet read as a record: the words do not flicker away.
  feed.setWords([],2);assert.equal(count('我撞门！'),1);assert.equal(count('我断后。'),0);
  entries.push({sequence:2,actionId:'x',actorId:'me',origin:{input:'我也推'},voices:[{id:'w1',actorId:'you',text:'我撞门！'}],narrative:'门开了。'});
  ctx.snapshot.version=2;await feed.loadLatest(2);
  assert.equal(count('我撞门！'),1,'once, as the record');assert.equal(count('门开了。'),1);
  feed.element.dispatchEvent({type:'dispose'});
});

test('presentation effects stop on pointer/key, respect reduced motion and release on disposal',()=>{
  const owner=h('div'),node=h('div');owner.append(node);const motion=createPresentationMotion(owner);
  motion(node);assert.ok(node.classList.contains('presentation-arrive'));document.dispatchEvent({type:'pointerdown'});assert.equal(node.className,'');
  motion(node,'slide');document.dispatchEvent({type:'keydown'});assert.equal(node.className,'');
  document.documentElement={dataset:{reduceMotion:'true'}};motion(node);assert.equal(node.className,'');
  document.documentElement.dataset.reduceMotion='false';motion(node,'change');owner.dispatchEvent({type:'dispose'});assert.equal(node.className,'');
  motion(node);assert.equal(node.className,'');delete document.documentElement;
});
