// The status strip and the alerts: who the host is on, who is waited on for what, and what calls a player back.
import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';

installDom();
const {seatsModel}=await import('../src/play/model.js');
const {attention,news}=await import('../src/play/alerts.js');
const names=id=>({a:'铁锋',b:'岚音',c:'阿瓜'})[id]||'';

test('the strip names whose words the host is on and who is waited on for what',async()=>{
  assert.deepEqual(seatsModel([{actorId:'a',state:'roll',what:'Perception'},{actorId:'b',state:'roll',what:'Perception'}],{names:id=>({a:'阿瓜',b:'岚音'})[id]}).map(x=>x.name+'|'+x.label),['察觉|未掷 阿瓜、岚音'],'the same roll is one plate');
  const read=(seats,more={})=>seatsModel(seats,{names,...more}).map(x=>[x.name,x.label,x.text||''].join('|'));
  assert.deepEqual(read([{actorId:'a',state:'host'},{actorId:'b',state:'roll',what:'perception'},{actorId:'c',state:'asked'}],
    {words:[{actorId:'a',state:'heard',text:'看看情况'},{actorId:'b',state:'waiting',text:'我也去'}]}),['铁锋|主持在回应|看看情况','岚音|等投掷：察觉|','阿瓜|等回答|']);
  assert.deepEqual(read([{actorId:'a',state:'initiative',done:true},{actorId:'b',state:'initiative'}]),['先攻|已掷 铁锋 · 未掷 岚音|']);
  assert.deepEqual(read([{actorId:'a',state:'roll',what:'Stealth',done:true},{actorId:'b',state:'roll',what:'Stealth'},{actorId:'c',state:'host'}]),['隐匿|已掷 铁锋 · 未掷 岚音|','阿瓜|主持在回应|'],'a check made together names who has rolled');
  const each=seatsModel([{actorId:'a',state:'consent'},{actorId:'b',state:'consent'},{actorId:'c',state:'host'}],{names,words:[{actorId:'c',state:'heard',text:'我去看看'}]}).flatMap(x=>x.each);
  assert.deepEqual(each.map(x=>[x.name,x.label,x.text||''].join('|')),['铁锋|等点头|','岚音|等点头|','阿瓜|主持在回应|我去看看'],'the hover card goes seat by seat');
  assert.deepEqual(read([{actorId:'b',state:'roll',what:'dexterity',save:true}]),['岚音|等投掷：敏捷豁免|']);
  assert.deepEqual(read([{actorId:'a',state:'roll',what:'death'},{actorId:'b',state:'roll',what:'death'}],{self:'a'}),['死亡豁免|未掷 铁锋、岚音|']);
  assert.deepEqual(read([{actorId:'a',state:'roll',what:'death'},{actorId:'b',state:'choice'}],{self:'a'}),['岚音|等选择|'],'what is asked of oneself is on the card');
  assert.deepEqual(read([{actorId:'a',state:'initiative'}],{self:'a'}),[]);
  // Who can be reminded, and since when the table waits: not oneself, whoever is away, or who has rolled.
  const late=seatsModel([{actorId:'a',state:'initiative',since:'2026-01-01T00:00:05Z'},{actorId:'b',state:'initiative',since:'2026-01-01T00:00:01Z'},{actorId:'c',state:'initiative',done:true}],{names,self:'a'})[0];
  assert.deepEqual([late.ids,late.since],[['b'],'2026-01-01T00:00:01Z']);
  assert.deepEqual(seatsModel([{actorId:'b',state:'turn'}],{names,away:()=>true})[0].ids,[]);
  assert.deepEqual(seatsModel([{actorId:'a',state:'initiative'},{actorId:'b',state:'initiative'}],{names,away:id=>id==='b'}).map(x=>[x.ids,x.gone,x.label]),[[['a'],true,'未掷 铁锋、岚音（离线）']],'one of two is away: the line stays where it can say so');
  const {saidAloud}=await import('../src/story-dialogue.js');
  assert.equal(saidAloud('我朝闻砚一挥手：“现在！”我拦住狼，“别追。”'),'现在！ 别追。','what is called out, without what is done');
  assert.equal(saidAloud('我退后两步。'),'');
  // A check whose matter is hidden says only that a roll is awaited.
  assert.deepEqual(read([{actorId:'b',state:'roll'}]),['岚音|等投掷|']);
  // A proposal waits for the others: whoever made it is no longer the host's business.
  assert.deepEqual(read([{actorId:'a',state:'proposed'},{actorId:'b',state:'consent'},{actorId:'c',state:'consent'}]),['岚音、阿瓜|等点头|']);
  assert.deepEqual(read([{actorId:'a',state:'proposed'},{actorId:'b',state:'roll',what:'persuasion',nod:true}]),['岚音|等投掷：游说，还要点头|']);
  assert.deepEqual(read([{actorId:'b',state:'roll',what:'persuasion'}],{away:()=>true}),['岚音|等投掷：游说（离线）|']);
  // Somebody else's turn is theirs to think over; a closed page says so. One's own is said by the bar.
  assert.deepEqual(read([{actorId:'a',state:'turn'}]),['铁锋|在想|']);assert.deepEqual(read([{actorId:'a',state:'turn'}],{self:'a'}),[]);
  assert.deepEqual(read([{actorId:'a',state:'turn'}],{away:()=>true}),['铁锋|离线|']);
  assert.deepEqual(read([{actorId:'a',state:'initiative',done:true},{actorId:'b',state:'initiative'}],{away:()=>true}),['先攻|已掷 铁锋 · 未掷 岚音（离线）|']);
  assert.deepEqual(read([]),[]);
  assert.deepEqual(read([],{telling:true}),['主持|在写|']);
});

const snap=more=>({version:3,archived:false,party:{selfActorId:'a',members:[{id:'a',role:'player',character:{name:'铁锋',hitPoints:9,maxHitPoints:12}},{id:'b',role:'player',character:{name:'岚音',hitPoints:8,maxHitPoints:8}}]},...more});
test('a player is called once for each turn that comes to them',()=>{
  const fight=(activeActorId,turnSerial)=>({snapshot:snap({combat:{id:'x',status:'active',round:1,activeActorId,standard:{turnSerial}}}),session:null});
  assert.equal(attention(fight('b',1)),null);
  const mine=attention(fight('a',2));assert.equal(mine.text,'轮到你了');
  assert.notEqual(attention(fight('a',5)).key,mine.key);
  assert.equal(attention({snapshot:snap(),session:{sessionId:'s',phase:'needsAnswer',question:'走哪条路？'}}).text,'主持在问你');
});

test('what changes the game is told apart from the events',()=>{
  const down=snap();down.party=structuredClone(down.party);down.party.members[1].character.hitPoints=0;
  assert.deepEqual(news(snap(),down).map(n=>n.title),['岚音倒下了']);
  assert.deepEqual(news(down,snap()).map(n=>n.title),['岚音醒过来了']);
  const quest=(status,done)=>snap({world:{quests:[{id:'q',title:'救出商人',status,objectives:[{text:'找到据点',complete:done}]}]}});
  assert.deepEqual(news(snap(),quest('active',false)).map(n=>n.title+n.text),['新任务救出商人']);
  assert.deepEqual(news(quest('active',false),quest('active',true)).map(n=>n.title+n.text),['目标达成找到据点']);
  assert.deepEqual(news(quest('active',true),quest('completed',true)).map(n=>n.title),['任务完成']);
  assert.deepEqual(news(quest('active',true),quest('active',true)),[]);
});
test('what the world will remember is announced once, and what the host keeps hidden is not',()=>{
  const with_=(...deeds)=>({...snap(),worldMemory:deeds});
  const burnt={id:'d1',kind:'deed',name:'一把火烧了酒馆',summary:'镇上的人都知道'};
  assert.deepEqual(news(with_(),with_(burnt)).map(n=>n.title+' '+n.text),['世界会记得 一把火烧了酒馆']);
  assert.deepEqual(news(with_(burnt),with_(burnt)),[]);
  assert.deepEqual(news(with_(),with_({...burnt,hidden:true},{id:'n1',kind:'npc',name:'老板'})),[]);
});
