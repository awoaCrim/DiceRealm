// A request lost on the way goes again by itself; an answer, even a refusal, is final.
import test from 'node:test';
import assert from 'node:assert/strict';
import {insist} from '../src/insist.js';

test('what got lost is asked again, later each time, and a refusal is not',async()=>{
  const waited=[],pause=async ms=>{waited.push(ms);};let n=0;
  assert.equal(await insist(async()=>{if(++n<3)throw {status:0};return 'done';},{lost:e=>e.status===0,pause}),'done');
  assert.deepEqual([n,waited],[3,[400,1500]]);
  n=0;await assert.rejects(insist(async()=>{n++;throw {status:409};},{lost:e=>e.status===0,pause}));assert.equal(n,1);
  n=0;await assert.rejects(insist(async()=>{n++;throw {status:0};},{pause}));assert.equal(n,4);
});
