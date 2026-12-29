import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';
installDom();
const {createStoryFeed}=await import('../src/story.js');

test('same-input beats keep their own prose; failed final read retries at the same version before battle publication',async()=>{
 const snapshot={id:'room',version:8,party:{isHost:false,members:[]}},loaded=[];
 let fail=true,reads=0;
 const entries=[{sequence:2,actionId:'same',actorId:'p',origin:{input:'守住这里'},narrative:'第一位敌人上前。'},
  {sequence:5,continuationOf:2,actionId:'same',actorId:'p',narrative:'第二位敌人绕到侧面。'}];
 const feed=createStoryFeed({snapshot,read:async()=>{reads++;if(fail)throw new Error('临时读取失败');return {entries,nextAfter:8,hasMore:false};}},
  {isDisposed:()=>false,onLoaded:v=>{assert.match(feed.element.textContent,/第一位敌人上前/);assert.match(feed.element.textContent,/第二位敌人绕到侧面/);loaded.push(v);}});
 await feed.loadLatest(8);assert.equal(feed.loadedVersion(),0);assert.deepEqual(loaded,[]);
 assert.match(feed.element.textContent,/临时读取失败/);
 fail=false;await feed.loadLatest(8);assert.equal(feed.loadedVersion(),8);assert.deepEqual(loaded,[8]);
 assert.equal(feed.element.textContent.split('守住这里').length-1,1);
 assert.equal(feed.element.textContent.split('第一位敌人上前。').length-1,1);
 assert.equal(feed.element.textContent.split('第二位敌人绕到侧面。').length-1,1);
 await feed.loadLatest(8);assert.equal(reads,2);assert.deepEqual(loaded,[8]);
});

test('a portrait painted after the words were read is on the card of the name',async()=>{
 const url=URL.createObjectURL;URL.createObjectURL=()=>'blob:face';
 globalThis.createImageBitmap=async()=>({close(){}});globalThis.OffscreenCanvas=class{getContext(){return {drawImage(){}};}async convertToBlob(){return {};}};
 try{
  const ctx={snapshot:{id:'room',version:3,party:{isHost:false,members:[]}},read:async endpoint=>endpoint==='npc-portrait'?{}
   :{entries:[{sequence:2,actionId:'a',actorId:'p',narrative:'〔加鲁〕“三个？”'}],nextAfter:3,hasMore:false}};
  const {storyTerms,termCard}=await import('../src/story-terms.js'),{createFaces}=await import('../src/play/faces.js');
  const faces=createFaces(ctx.read,()=>{}),card=()=>{const term=storyTerms(ctx.snapshot,faces.person).find(t=>t.word==='加鲁');return term&&document.createElement('div').appendChild(termCard(term)[0]);};
  assert.equal(card(),undefined);
  ctx.snapshot={...ctx.snapshot,world:{faces:[{name:'加鲁',portrait:{id:'g',contentHash:'h'}}]}};
  const shown=card();await new Promise(done=>setTimeout(done,0));
  assert.equal(shown.querySelector('img').src,'blob:face');
 }finally{URL.createObjectURL=url;delete globalThis.createImageBitmap;delete globalThis.OffscreenCanvas;}
});
