import test from 'node:test';
import assert from 'node:assert/strict';
import {sharedEdge,edgeText,actionHint} from '../src/play/combat.js';

const shot=(edge,edgeWhy='',available=true)=>({label:'Shortbow / X',available,hitChance:available?20:null,hitWhy:available?'d20+4':'',edge,edgeWhy,details:{cost:'1 个 Attack 动作'}});
test('an attack says before the click that it has Disadvantage, and why',()=>{
  const worse=shot('disadvantage','中毒');
  assert.equal(edgeText(worse),'劣势：中毒');
  assert.equal(edgeText(shot('','目标倒地；中毒：优势劣势抵消')),'目标倒地；中毒：优势劣势抵消');
  assert.equal(sharedEdge([worse,worse,shot('','',false)]),'disadvantage');
  assert.equal(sharedEdge([worse,shot('')]),'');
  assert.equal(sharedEdge([]),'');
  assert.deepEqual(actionHint({kind:'combat.attack',name:'攻击',available:true,options:[worse]}).rows.at(-1),['劣势','中毒']);
});
