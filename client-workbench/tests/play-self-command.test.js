// One's own hands at work are done without the host; everything else is the host's.
import test from 'node:test';
import assert from 'node:assert/strict';
import {maybeSelf,selfCommand} from '../src/play/self-command.js';

const view={packs:[{key:'unpack:explorers-pack',itemId:'explorers-pack',available:true}],
  equipment:[{id:'longsword',available:true,equipped:false},{id:'shield',available:true,equipped:true},{id:'dagger',available:false,equipped:false}],
  wearables:{options:[{key:'wear:cloak-of-protection',itemId:'cloak-of-protection',label:'防护斗篷',available:true}]}};

test('words about one\'s own things become the sheet\'s command',()=>{
  const all=text=>selfCommand(text,view);
  for(const text of ['我把袋子里的东西拿出来','把背包里的东西都拿出来。','拆开背包吧','我要打开套装'])assert.deepEqual(all(text),{operation:'unpack',key:'unpack:explorers-pack'},text);
  for(const text of ['装备长剑','我把长剑拿在手里','我拔出长剑'])assert.deepEqual(all(text),{operation:'equip',key:'longsword',value:1},text);
  for(const text of ['把盾牌收起来','我卸下盾牌'])assert.deepEqual(all(text),{operation:'equip',key:'shield',value:0},text);
  assert.deepEqual(all('穿上防护斗篷'),{operation:'wear',key:'wear:cloak-of-protection'});
});

test('anything more, or not on offer, goes to the host',()=>{
  for(const text of ['我把长剑收起来，然后和守卫说话','打开门','打开箱子里的东西看看','我拔出匕首','收起盾牌再往前走','把长剑递给守卫','你能把长剑收起来吗？'])
    assert.equal(maybeSelf(text)&&selfCommand(text,view),maybeSelf(text)?null:false,text);
  assert.equal(selfCommand('拆开背包',{packs:[]}),null);
});
