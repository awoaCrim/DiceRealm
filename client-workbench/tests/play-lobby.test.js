import {installDom} from './dom-shim.mjs';
import test from 'node:test';
import assert from 'node:assert/strict';
import {lobbyModel,createLobby} from '../src/play/lobby.js';
import {partyModel,WOUND} from '../src/play/model.js';

installDom();
const seat=(id,name,extra={})=>({id,role:'player',character:{name},...extra});
const table=(self,members,opening={})=>({name:'房间',party:{selfActorId:self,members},opening:{needed:true,adventure:'失落矿坑',captain:'a',ready:[],...opening}});

test('the table gathers: the captain begins, the others say they are ready, alone one simply goes in',()=>{
  const both=[seat('a','铁锋'),seat('b','阿瓜')];
  assert.equal(lobbyModel(table('a',both)).act,'begin');
  assert.deepEqual([lobbyModel(table('b',both)).act,lobbyModel(table('b',both)).captain],['ready','铁锋']);
  assert.equal(lobbyModel(table('b',both,{ready:['b']})).act,'unready');
  assert.equal(lobbyModel(table('a',[both[0]])).act,'enter');
  assert.equal(lobbyModel(table('host',both)).act,'','whoever holds no seat has nothing to press');
  assert.deepEqual(lobbyModel(table('a',[both[0],seat('b','阿瓜',{online:false})])).seats.map(s=>s.state),['ready','away']);
  assert.equal(lobbyModel({...table('a',both),opening:{needed:false}}),null);
});

test('the lobby shows the brief as written and one button; while the opening is being written there is none',()=>{
  const did=[],lobby=createLobby({onBegin:()=>did.push('begin'),onReady:on=>did.push(on)});
  const model=lobbyModel(table('b',[seat('a','铁锋'),seat('b','阿瓜')],{brief:[{label:'报酬',text:'每人 10 金币'}]}));
  lobby.update(model);assert.match(lobby.element.textContent,/报酬每人 10 金币/);
  lobby.element.querySelector('.pl-lobby-act').dispatchEvent('click');assert.deepEqual(did,[true]);
  lobby.update(model,{writing:true});assert.equal(lobby.element.querySelector('.pl-lobby-act'),null);
  lobby.update(null);assert.equal(lobby.element.hidden,true);
});

test('how hurt someone is has no word: unhurt is no mark, and what the rules turn on wears a sign',()=>{
  const who=(hitPoints,conditions=[])=>partyModel({party:{selfActorId:'x',members:[{id:'b',character:{name:'铁锋',hitPoints,maxHitPoints:20,conditions}}]}})[0];
  assert.deepEqual([who(20).wound,who(15).wound,who(10).wound,who(4).wound,who(0).wound,who(0,['Dead']).wound],['','','hurt','grave','down','dead']);
  assert.deepEqual([who(20).signs,who(4).signs,who(0).signs],[[],[],['倒地']]);
  assert.ok(!who(20).card.rows.some(([label])=>label==='生命'));assert.deepEqual(who(10).card.rows[0],['生命','浴血']);
  assert.equal(WOUND.完好,undefined);
});
