import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom,settle} from './dom-shim.mjs';
installDom();
const {createDialogHost}=await import('../src/workspace-dialog.js');
const {h}=await import('../src/dom.js');

test('a closing tool window tells its opener, also when another replaces it',()=>{
  document.body.replaceChildren();const owner=h('div'),dialogs=createDialogHost(owner);let closed=[];
  dialogs.open({title:'裁定',render:()=>{},onClose:()=>closed.push('裁定')});
  dialogs.open({title:'掷骰',render:()=>{},onClose:()=>closed.push('掷骰')});assert.deepEqual(closed,['裁定']);
  dialogs.close();assert.deepEqual(closed,['裁定','掷骰']);owner.dispatchEvent({type:'dispose'});
});

test('tool windows never mount in-flow, and queued old close cannot dispose replacement',async()=>{
  document.body.replaceChildren();const owner=h('div'),dialogs=createDialogHost(owner);let firstDisposed=false,secondDisposed=false;
  dialogs.open({title:'第一个工具',render:({body})=>{body.append(h('p',{},'第一条'));body.addEventListener('dispose',()=>firstDisposed=true);}});
  const old=document.body.querySelector('dialog');old.close=()=>setTimeout(()=>old.dispatchEvent({type:'close'}),0);
  dialogs.open({title:'第二个工具',render:({body})=>{body.append(h('p',{},'第二条'));body.addEventListener('dispose',()=>secondDisposed=true);}});
  await settle();assert.equal(owner.textContent,'');assert.equal(document.body.querySelectorAll('dialog').length,1);
  assert.match(document.body.querySelector('dialog').textContent,/第二条/);assert.equal(firstDisposed,true);assert.equal(secondDisposed,false);
  owner.dispatchEvent({type:'dispose'});assert.equal(secondDisposed,true);assert.equal(document.body.querySelector('dialog'),null);
  dialogs.open({title:'迟到打开',render:()=>assert.fail('disposed owner')});assert.equal(document.body.querySelector('dialog'),null);
});
test('nested record window closes with its source tool and late failure stays detached',async()=>{
  document.body.replaceChildren();const owner=h('div'),dialogs=createDialogHost(owner);let reject,dead;
  dialogs.open({title:'世界手记',render:({body})=>{
    const records=createDialogHost(body);
    records.open({title:'记录详情',render:({isDisposed})=>{dead=isDisposed;return new Promise((_,r)=>reject=r);}});
  }});
  assert.equal(document.body.querySelectorAll('dialog').length,2);owner.dispatchEvent({type:'dispose'});
  assert.equal(dead(),true);reject(Error('late read'));await settle();assert.equal(document.body.querySelector('dialog'),null);
});
