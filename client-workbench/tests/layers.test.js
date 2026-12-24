import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';
import {h,confirmDialog} from '../src/dom.js';
import {setupTopbarPanels} from '../src/topbar.js';

const click=element=>element.dispatchEvent({type:'click'});
test('only the explicit confirmation accepts; × and native dismissal restore the opener',async()=>{
  const doc=installDom();let restored=0;
  doc.activeElement={isConnected:true,focus(){restored++;}};
  const declined=confirmDialog({title:'确认外发？',confirmText:'确认外发',lines:['可能产生费用']});
  let dialog=doc.body.querySelector('dialog');
  assert.equal(dialog.querySelector('.close-button').textContent,'×');
  assert.equal(dialog.querySelector('.close-button').getAttribute('aria-label'),'关闭确认');
  const firstTitle=dialog.getAttribute('aria-labelledby');
  click(dialog.querySelector('.close-button'));
  assert.equal(await declined,false);assert.equal(restored,1);
  const escaped=confirmDialog({title:'确认启用？'});
  dialog=doc.body.querySelector('dialog');
  assert.notEqual(dialog.getAttribute('aria-labelledby'),firstTitle);
  dialog.close();assert.equal(await escaped,false);assert.equal(restored,2);
  const accepted=confirmDialog({title:'确认发布？',confirmText:'确认发布'});
  click(doc.body.querySelector('.btn-primary'));
  assert.equal(await accepted,true);assert.equal(restored,3);
  assert.equal(doc.body.querySelector('dialog'),null);
});

test('the account menu closes by its button, by Escape outside a modal, and after an action',()=>{
  const doc=installDom();let keydown;
  const body=h('div.topbar-panel');body.prepend=element=>{body.children.unshift(element);};
  const summary=h('summary',{'aria-label':'账户菜单'},'账户菜单');summary.focus=()=>{doc.activeElement=summary;};
  body.append(h('button.btn',{},'修改密码'));
  const menu=h('details',{id:'account-controls'},summary,body);
  doc.getElementById=id=>id==='account-controls'?menu:null;doc.addEventListener=(event,handler)=>{if(event==='keydown')keydown=handler;};
  let modal=false;doc.querySelector=()=>modal?{}:null;
  setupTopbarPanels(doc);
  menu.open=true;click(menu.querySelector('.close-button'));assert.equal(menu.open,false);
  assert.equal(doc.activeElement,summary);
  menu.open=true;
  const event={key:'Escape',preventDefault(){this.prevented=true;}};
  modal=true;keydown(event);assert.equal(menu.open,true);
  modal=false;keydown({...event,isComposing:true});assert.equal(menu.open,true);
  keydown(event);assert.equal(menu.open,false);assert.equal(event.prevented,true);
  menu.open=true;click(menu.querySelector('.btn'));
  assert.equal(menu.open,false,'account action dismisses its menu');
  assert.equal(doc.activeElement,summary);
});
