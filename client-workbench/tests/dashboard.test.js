import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';
installDom();
const {watchDashboard}=await import('../src/dashboard-sync.js');
const button=(mount,text)=>mount.querySelectorAll('button').find(b=>b.textContent===text);

test('watch dashboard is sequential, tries again when out of reach, stops on a refusal, and ignores disposed responses',async()=>{
  const mount=document.createElement('div'),seen=[],tasks=[];let calls=0,resolve,fail=null;
  const watcher=watchDashboard(mount,{snapshot:()=>{calls++;if(fail)return Promise.reject(fail);return new Promise(r=>{resolve=r;});}},value=>seen.push(value),{schedule:fn=>{tasks.push(fn);return tasks.length;},cancel:()=>{}});
  const first=watcher.poll();await watcher.poll();assert.equal(calls,1);resolve({version:1});await first;assert.equal(seen.length,1);
  // The server restarting: the next read is already scheduled, and there is nothing to press.
  tasks.length=0;fail=Error('断网');await watcher.poll();assert.match(mount.textContent,/连接中断，正在重试/);assert.equal(tasks.length,1);assert.equal(button(mount,'重新连接看板').hidden,true);
  tasks.length=0;fail=Object.assign(Error('无权查看'),{status:403});await watcher.poll();assert.equal(tasks.length,0);assert.match(mount.textContent,/实时同步已暂停/);assert.equal(button(mount,'重新连接看板').hidden,false);
  fail=null;const last=watcher.poll();mount.dispatchEvent({type:'dispose'});resolve({version:2});await last;assert.equal(seen.length,1);
  await watcher.poll();assert.equal(calls,4);
});
