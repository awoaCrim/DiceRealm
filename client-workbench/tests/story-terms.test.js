// The names the story marks, and what their cards tell.
import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';
installDom();
const {storyTerms,termCard}=await import('../src/story-terms.js');
const {storyParagraphs}=await import('../src/story-dialogue.js');
const {h}=await import('../src/dom.js');

const snapshot={party:{members:[{id:'a',character:{name:'铁锋',inventory:[{id:'story-item:1',name:'银镜（镶宝石）'},{id:'rope',name:'绳子'},{id:'x@staff',name:'防护法杖',magic:{text:'举着它护甲加一。'}}]}}]},
  world:{npcs:[{id:'n',name:'艾尔玛·巴森',shortNames:['巴森'],summary:'巴森补给的店主。',factionId:'f',sceneId:'town'}],factions:[{id:'f',name:'矿业联盟'}],quests:[{title:'护送补给',status:'active',summary:'把货送到。'}]},
  map:{nodes:[{id:'town',title:'凡达林（白天）',state:'visited'},{id:'x',title:'陌生的地方',state:'visited',unnamed:true}]},
  worldMemory:[{kind:'npc',name:'守卫',summary:'某个守卫'},{kind:'npc',name:'铁匠',summary:'打铁的'},{kind:'npc',name:'老甲',named:true,summary:'赶车的'},{kind:'clue',name:'黑蜘蛛的信',summary:'落款是一只蜘蛛。'},{kind:'npc',name:'铁锋',summary:'自己人'}]};
const marks=nodes=>nodes.flatMap(n=>n.querySelectorAll('.story-term')).map(n=>n.dataset.kind+':'+n.textContent);
test('people, places and threads are marked once in a paragraph; the party, the unnamed and the unknown are not',()=>{
  const terms=storyTerms(snapshot);
  const nodes=storyParagraphs('铁锋在凡达林找到艾尔玛·巴森。巴森看着凡达林的守卫，递来黑蜘蛛的信。\n\n凡达林起风了，陌生的地方没有路。铁匠找老甲。',{terms});
  assert.deepEqual(marks(nodes),['place:凡达林','person:艾尔玛·巴森','thing:黑蜘蛛的信','place:凡达林','person:老甲']);
  assert.equal(nodes.map(n=>n.textContent).join(''),'铁锋在凡达林找到艾尔玛·巴森。巴森看着凡达林的守卫，递来黑蜘蛛的信。凡达林起风了，陌生的地方没有路。铁匠找老甲。');
});
test('things the story gave the party and things of magic are marked, plain gear is not; a foe with a face opens their card',()=>{
  const portrait={id:'g',contentHash:'h'},terms=storyTerms({...snapshot,world:{...snapshot.world,faces:[{name:'加鲁',kind:'红标帮恶霸',portrait}]}},()=>h('img',{src:'/g.png'}));
  assert.deepEqual(marks(storyParagraphs('加鲁盯着银镜、绳子和防护法杖。\n\n〔加鲁〕“拿来。”',{terms})),['person:加鲁','thing:银镜','thing:防护法杖','person:加鲁']);
  const card=h('div',{},...termCard(terms.find(t=>t.word==='加鲁')));
  assert.equal(card.textContent,'加鲁红标帮恶霸');assert.equal(card.querySelector('img').getAttribute('src'),'/g.png');
});
test('a person called by a short name opens the same card, with only what the table knows',()=>{
  const seen=[];storyParagraphs('巴森笑了。',{terms:storyTerms(snapshot),onTerm:(_,term)=>seen.push(term)});
  assert.equal(h('div',{},...termCard(seen[0])).textContent,'艾尔玛·巴森矿业联盟 · 凡达林巴森补给的店主。');
});
