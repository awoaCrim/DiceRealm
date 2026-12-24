// The names the story marks, and what their cards tell.
import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';
installDom();
const {storyTerms,termCard}=await import('../src/story-terms.js');
const {storyParagraphs}=await import('../src/story-dialogue.js');
const {h}=await import('../src/dom.js');

const snapshot={party:{members:[{id:'a',character:{name:'铁锋'}}]},
  world:{npcs:[{id:'n',name:'艾尔玛·巴森',summary:'巴森补给的店主。',factionId:'f',sceneId:'town'}],factions:[{id:'f',name:'矿业联盟'}],quests:[{title:'护送补给',status:'active',summary:'把货送到。'}]},
  map:{nodes:[{id:'town',title:'凡达林（白天）',state:'visited'},{id:'x',title:'陌生的地方',state:'unknown'}]},
  worldMemory:[{kind:'npc',name:'守卫',summary:'某个守卫'},{kind:'clue',name:'黑蜘蛛的信',summary:'落款是一只蜘蛛。'},{kind:'npc',name:'铁锋',summary:'自己人'}]};
const marks=nodes=>nodes.flatMap(n=>n.querySelectorAll('.story-term')).map(n=>n.dataset.kind+':'+n.textContent);
test('people, places and threads are marked once in a paragraph; the party, the unnamed and the unknown are not',()=>{
  const terms=storyTerms(snapshot);
  const nodes=storyParagraphs('铁锋在凡达林找到艾尔玛·巴森。巴森看着凡达林的守卫，递来黑蜘蛛的信。\n\n凡达林起风了，陌生的地方没有路。',{terms});
  assert.deepEqual(marks(nodes),['place:凡达林','person:艾尔玛·巴森','thing:黑蜘蛛的信','place:凡达林']);
  assert.equal(nodes.map(n=>n.textContent).join(''),'铁锋在凡达林找到艾尔玛·巴森。巴森看着凡达林的守卫，递来黑蜘蛛的信。凡达林起风了，陌生的地方没有路。');
});
test('a name met by its part opens the same card, with only what the table knows',()=>{
  const seen=[];storyParagraphs('巴森笑了。',{terms:storyTerms(snapshot),onTerm:(_,term)=>seen.push(term)});
  assert.equal(h('div',{},...termCard(seen[0])).textContent,'艾尔玛·巴森矿业联盟 · 凡达林巴森补给的店主。');
});
