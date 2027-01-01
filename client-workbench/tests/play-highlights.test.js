import test from 'node:test';
import assert from 'node:assert/strict';
import {highlights,highlightCards,odds} from '../src/play/highlights.js';

const members=new Map([['a','铁锋'],['b','岚音']]);
// As a player's page is told of a foe: never its hit points, only what a record took from it and whether it is down.
const log=(sequence,kind,actorId,change=0,{down=false,...more}={})=>({sequence,round:1,kind,actorId,text:more.text||'',
  presentation:{combatId:'f1',units:[{id:'a',hitPoints:20},{id:'g',name:'地精',hitPoints:0,...(change?{change}:{}),...(down?{wound:'down'}:{})}]},...more});
const entry=(sequence,...combatLog)=>({sequence,actorId:'a',initialResult:{status:'resolved',combatLog}});
const attack=(selected,modifier,armorClass,hit,damage,mode='normal')=>({rolls:[selected],selected,modifier,total:selected+modifier,armorClass,mode,hit,critical:selected===20,damageRolls:[],damage});

test('damage counts whoever was acting, spells and terrain included, and the last blow is named',()=>{
  const m=highlights([entry(1,log(1,'turn','a'),log(2,'attack','a',0,{attack:attack(12,5,0,true,6)}),log(3,'damage','g',-6,{text:'地精承受6点伤害'})),
    entry(2,log(4,'turn','b'),log(5,'combat.cast','b'),log(6,'damage','g',-4,{down:true,text:'地精承受4点Radiant伤害'}))],members);
  assert.equal(m.mvp.name,'铁锋');assert.equal(m.mvp.damage,6);
  assert.deepEqual([m.last.who,m.last.damage,m.last.foe],['岚音',4,'地精']);
  assert.equal(m.odd,null,'an Armor Class that is not told makes no odds');
});
test('natural ones find the unlucky, and the least likely success is the talk of the table',()=>{
  const m=highlights([entry(1,log(1,'turn','a',0),log(2,'attack','a',0,{attack:attack(1,5,13,false,0)}),log(3,'attack','a',0,{attack:attack(1,5,13,false,0)}),
    log(4,'turn','b',0),log(5,'attack','b',0,{attack:attack(20,2,20,true,9,'disadvantage')}))],members);
  assert.equal(m.unlucky.name,'铁锋');assert.equal(m.unlucky.ones,2);
  assert.equal(m.odd.who,'岚音');assert.equal(m.odd.won,true);
  const cards=highlightCards(m);assert.ok(cards.some(c=>c.title==='最离谱操作'&&c.value==='2%'));
});
test('another fight and an empty one leave no card',()=>{
  const e=[entry(1,log(1,'attack','a',0,{attack:attack(1,5,13,false,0)}))];
  assert.equal(highlightCards(highlights(e,members,{fight:'other'})).length,0);
  assert.equal(highlightCards(highlights([],members)).length,0);
});
test('odds follow the die and how it was rolled',()=>{
  assert.equal(odds(11),.5);assert.equal(odds(11,'advantage'),.75);assert.equal(odds(11,'disadvantage'),.25);
  assert.equal(odds(30,'normal',{critical:true}),.05);assert.equal(odds(30),0);
});
