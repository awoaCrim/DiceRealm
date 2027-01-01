import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';

installDom();
const {createSkip,pressed}=await import('../src/play/skip.js');
const {seatsModel}=await import('../src/play/model.js');

const names=id=>({a:'铁锋',b:'岚音',c:'阿瓜'})[id]||'';
const past=new Date(Date.now()-1000).toISOString(),later=new Date(Date.now()+60000).toISOString();

test('going on without somebody is offered once the server allows it, with how many agree',()=>{
  const asked=[],skip=createSkip(ids=>asked.push(ids)),read=(seats,more={})=>seatsModel(seats,{names,self:'a',...more})[0].skip;
  skip.update(read([{actorId:'b',state:'turn',skipAt:later,skipNeed:2}]),'a');assert.equal(skip.button.hidden,true,'not yet');
  skip.update(read([{actorId:'b',state:'turn',skipAt:past,skipNeed:2}]),'a');
  assert.equal(skip.button.hidden,false);assert.equal(skip.button.textContent,'跳过 0/2');assert.match(skip.button.dataset.hint,/替岚音行动/);
  skip.button.listeners.click[0]({});assert.deepEqual(asked,[['b']]);
  skip.update(read([{actorId:'b',state:'turn',skipAt:past,skipNeed:2,skipVotes:['a']}]),'a');
  assert.equal(skip.button.textContent,'跳过 1/2');assert.equal(skip.button.disabled,true,'one voice each');
  skip.update(read([{actorId:'b',state:'turn',skipAt:past,skipNeed:1}]),'a');assert.equal(skip.button.textContent,'跳过','alone with them, one’s own word does it');
  skip.update([],'a');assert.equal(skip.button.hidden,true);
  // Nobody votes on themselves; somebody away in a fight has the button that acts for them at once.
  assert.deepEqual(read([{actorId:'a',state:'initiative',skipAt:past},{actorId:'b',state:'initiative',skipAt:past}]).map(x=>x.id),['b']);
  assert.deepEqual(read([{actorId:'b',state:'turn',skipAt:past}],{away:()=>true}),[]);
});

test('whoever is waited for hears each voice once, for as long as it is the same wait',()=>{
  const seat=(votes,since='1')=>[{actorId:'b',state:'turn',since,skipNeed:2,skipVotes:votes}];
  assert.deepEqual(pressed(seat(undefined),seat(['a']),'b',names),[{by:'a',name:'铁锋',votes:1,need:2}]);
  assert.deepEqual(pressed(seat(['a']),seat(['a']),'b',names),[]);
  assert.deepEqual(pressed(seat(['a']),seat(['a'],'2'),'b',names).length,1,'another wait, another vote');
  assert.deepEqual(pressed(seat([]),seat(['a']),'c',names),[]);
});
