// What a card may say, and what a thing without a picture of its own is drawn as.
import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';
installDom();
const {adds}=await import('../src/play/pop.js');
const {loadArt,art,itemArt}=await import('../src/play/art.js');
const {h}=await import('../src/dom.js');
const {storyParagraphs}=await import('../src/story-dialogue.js');

test('a card that only repeats what its target shows in full does not open',()=>{
  const list=h('div.sheet-entry',{},h('span',{},'天生隐匿'),h('span',{},'你能躲在比你大的生物后面。')),row=list;
  const card=text=>[h('p',{},'天生隐匿'),h('div',{},h('p',{},text))];
  assert.equal(adds(row,card('你能躲在比你大的生物后面。')),false);
  assert.equal(adds(row,card('你能躲在比你大的生物后面。只要它至少大一个体型。')),true,'the rest of a text cut short');
  assert.equal(adds(row,[...card('你能躲在比你大的生物后面。'),h('p',{},'射程 30 尺')]),true,'a fact the row does not have');
  Object.assign(row.childNodes[1],{clientWidth:80,scrollWidth:200});globalThis.getComputedStyle=()=>({overflowX:'hidden',overflowY:'hidden'});
  assert.equal(adds(row,card('你能躲在比你大的生物后面。')),true,'cut off on the page');
});
test('every thing has a picture or a sign, never a letter',async()=>{
  await loadArt(async()=>({ok:true,json:async()=>({equipment:['trinket','gp','parchment','shovel'],action:['magic']})}));
  const src=node=>node.querySelector('img')?.getAttribute('src');
  assert.equal(src(art('equipment',itemArt({id:'story-item:1',look:'parchment'}))),'/art/equipment/parchment.png');
  assert.equal(src(art('equipment',itemArt({id:'story-item:1'}))),'/art/equipment/trinket.png');
  assert.equal(src(art('equipment',itemArt({id:'story-item:1',name:'铁锹'}))),'/art/equipment/shovel.png');
  assert.equal(src(art('equipment','gold-piece')),'/art/equipment/gp.png');
  assert.equal(src(art('spell','nobody-drew-this')),'/art/action/magic.png');
  await loadArt(async()=>({ok:false}));
  for(const kind of ['equipment','spell','action','class','person'])assert.equal(art(kind,'x').textContent,'');
});
test('only the words of somebody who speaks are coloured as speech',()=>{
  const said=text=>storyParagraphs(text).flatMap(n=>n.querySelectorAll('.story-dialogue')).map(n=>n.textContent);
  // Straight marks are quotes too; words never closed end with their paragraph and turn nothing after them.
  assert.deepEqual(said('〔巴克〕"不打？"他问，"那走吧。"'),['"不打？"','"那走吧。"']);
  assert.deepEqual(said('〔巴克〕他压低声音，“别回头\n〔巴克〕他又走了两步，“现在跑。”'),['“别回头','“现在跑。”']);
  assert.deepEqual(said('〔巴克〕一块 6" 的木板，他说：“拿着。”'),['“拿着。”']);
  assert.deepEqual(said('〔巴克〕他锯下 6" 长的一截。'),[]);
  assert.deepEqual(said('他们发现了“大宝贝”，便先走一步。'),[]);
  assert.deepEqual(said('〔巴克〕巴克头也没抬，“不打？”'),['“不打？”']);
  assert.deepEqual(said('〔主持〕那过个“察觉”。'),[]);
  // Corner marks too, a quotation inside the words with them; and what is only words says whose, whatever stands before them.
  assert.deepEqual(said('〔巴克〕他摇头，「我没见过『黑蜘蛛』。」说完就走。'),['「我没见过『黑蜘蛛』。」']);
  assert.deepEqual(said('〔巴克〕“他说「别来」。”'),['“他说「别来」。”']);
  assert.equal(storyParagraphs('〔巴克〕 “不打？”')[0].textContent,'巴克：“不打？”');
  // 「他」 needs no name before it when the same one had the paragraph above.
  assert.deepEqual(storyParagraphs('〔巴克〕巴克跪了下来。“别打！”\n\n〔巴克〕他咽了口唾沫，“我说。”').map(n=>n.textContent),['巴克跪了下来。“别打！”','他咽了口唾沫，“我说。”']);
});
