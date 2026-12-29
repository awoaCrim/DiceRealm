import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';

installDom();
const {nameUnits,linkUnits}=await import('../src/play/units.js');
const {h}=await import('../src/dom.js');

test('a foe named in the story lights its piece on the map while the fight is on',async()=>{
  const {storyTerms}=await import('../src/story-terms.js'),{storyParagraphs}=await import('../src/story-dialogue.js');
  const s={party:{members:[{character:{name:'阿瓜'}}]},combat:{status:'active',units:[{id:'g1',name:'古拉什',team:'enemy'},{id:'a',name:'阿瓜',team:'party'}]}};
  const spans=snapshot=>storyParagraphs('古拉什扑向阿瓜。',{terms:storyTerms(snapshot)})[0].querySelectorAll('.story-term').map(n=>n.textContent+'|'+(n.dataset.unit||''));
  assert.deepEqual(spans(s),['古拉什|g1']);assert.deepEqual(spans({...s,combat:{...s.combat,status:'ended'}}),[]);
  assert.equal(nameUnits(s.combat.units).get('g1').name,'古拉什');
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
