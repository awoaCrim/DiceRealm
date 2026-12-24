import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';

installDom();
const {nameUnits,linkUnits}=await import('../src/play/units.js');
const {h}=await import('../src/dom.js');
const marks=names=>{const named=nameUnits(names.map((name,i)=>({id:'u'+i,name})));return names.map((_,i)=>named.get('u'+i).name+'|'+named.get('u'+i).mark);};

test('combatants are told apart by the end of their name, or by a number when they share it',()=>{
  assert.deepEqual(marks(['托比','红标帮恶霸甲','艾尔玛·巴森','Goblin 2']),['托比|','红标帮恶霸甲|甲','艾尔玛·巴森|','Goblin 2|2']);
  assert.deepEqual(marks(['烤火地精','烤火地精','耶米克','烤火地精','烤火地精']),['烤火地精 1|1','烤火地精 2|2','耶米克|','烤火地精 3|3','烤火地精 4|4']);
  assert.deepEqual(marks(['地精','地精 1','地精']),['地精 2|2','地精 1|1','地精 3|3'],'a number someone already bears is not given twice');
});
test('pointing at one of a unit lights all of it; an area and a pick light theirs until something else is pointed at',()=>{
  const [face,row,token,other]=['a','a','a','b'].map(id=>h('p',{'data-unit':id}));for(const node of [face,row,token,other])node.closest=()=>node;
  const root=h('div',{},face,row,token,other),lit=()=>[face,row,token,other].map(n=>n.classList.contains('is-linked')?1:0).join(''),link=linkUnits(root),bare={closest:()=>null};
  root.dispatchEvent({type:'pointerover',target:row});assert.equal(lit(),'1110');
  root.dispatchEvent({type:'pointerover',target:bare});assert.equal(lit(),'0000');
  link.area(['a','b']);assert.equal(lit(),'1111');link.area([]);
  link.pick('b');assert.equal(lit(),'0001');
  root.dispatchEvent({type:'pointerover',target:face});assert.equal(lit(),'1110');
  root.dispatchEvent({type:'pointerleave'});assert.equal(lit(),'0001');
  root.dispatchEvent({type:'pointerdown',target:bare});assert.equal(lit(),'0000');
});
