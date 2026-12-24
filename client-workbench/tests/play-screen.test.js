import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';

installDom();
const {turnMark}=await import('../src/play/screen.js');

test('a turn-order face is marked with what tells foes apart',()=>{
  assert.equal(turnMark('托比'),'');
  assert.equal(turnMark('红标帮恶霸甲'),'甲');
  assert.equal(turnMark('艾尔玛·巴森'),'');
  assert.equal(turnMark('Goblin 2'),'2');
});
