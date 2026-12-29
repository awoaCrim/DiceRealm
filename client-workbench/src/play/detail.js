// The one place for what is read in detail — a character, the journal, the report, a teammate: a large window over the
// table with a tab for each. Another tab takes the place of the last and the window stays as it is. Its views are drawn
// like a tool window's ({body, head, isDisposed, close}).
import {h,closeButton} from '../dom.js';
import {attachDialogDrag} from '../dialog-drag.js';

// tabs: [{id,title,key,open}], always there; what opens under another id has its own tab for as long as it is read.
export function createDetail(){
  let host=null,current=null,dialog=null,bar=null,opener=null,tabs=[],told=false;
  function draw(){
    const list=[...tabs,...(tabs.some(t=>t.id===current.id)?[]:[current])];
    bar.replaceChildren(...list.map(t=>h('button',{type:'button',role:'tab','aria-selected':String(t.id===current.id),onclick:()=>{if(t.id!==current.id)t.open();}},t.title)),
      // The story went on behind the window: the way back to it, only then.
      ...(told?[h('button.pl-detail-news',{type:'button',onclick:close},h('i',{'aria-hidden':'true'}),'剧情')]:[]));
  }
  function finish(state){
    if(!state||state.closed)return;
    state.closed=true;if(current===state)current=null;
    state.body.dispatchEvent(new Event('dispose'));state.onClose?.();
  }
  function close(){
    if(!dialog)return;
    const shut=dialog,focus=opener;dialog=null;opener=null;told=false;finish(current);
    shut.close();shut.remove();
    if(focus?.isConnected)focus.focus({preventScroll:true});
  }
  // The keys that open a page turn to it here, and close the window from it.
  function onKey(event){
    if(event.ctrlKey||event.metaKey||event.altKey||event.target?.matches?.('input,select,textarea'))return;
    const tab=tabs.find(t=>t.key&&t.key===event.key?.toLowerCase());if(!tab)return;
    event.preventDefault();event.stopPropagation();
    if(tab.id===current?.id)close();else tab.open();
  }
  function outside(event){
    if(event.target!==dialog)return;
    const box=dialog.getBoundingClientRect();
    if(event.clientX<box.left||event.clientX>box.right||event.clientY<box.top||event.clientY>box.bottom)close();
  }
  function show(){
    opener=document.activeElement;bar=h('div.pl-detail-tabs',{role:'tablist','aria-label':'详情'});
    const mine=dialog=h('dialog.modal.workspace-dialog.pl-detail',{'aria-label':'详情',tabindex:'-1',onkeydown:onKey,onpointerdown:outside},
      h('div.modal-head',{},bar,closeButton('关闭',close)));
    mine.addEventListener('close',()=>{if(dialog===mine)close();});
    host.append(mine);attachDialogDrag(mine);
  }
  function open({id,title,render,onClose}){
    const fresh=!dialog;finish(current);if(fresh)show();
    const body=h('div.workspace-dialog-body'),head=h('div.modal-title');
    const state=current={id,title,body,onClose,closed:false,open(){}};
    const isDisposed=()=>state.closed,failed=error=>{if(!isDisposed())body.append(h('p.error-box',{role:'alert'},error.message||'暂时无法读取，请关闭后重试。'));};
    dialog.replaceChildren(dialog.children[0],head,body);draw();if(fresh){dialog.showModal();dialog.focus();}
    try{Promise.resolve(render({body,head,isDisposed,close:()=>{if(!state.closed)close();}})).catch(failed);}catch(error){failed(error);}
  }
  return {open,close,
    news(){if(dialog&&!told){told=true;draw();}},
    // The page it stands over, and the tabs that are always there.
    attach(element,list){host=element;tabs=list;},
    dispose:close};
}
