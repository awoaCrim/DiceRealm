import {h,closeButton} from './dom.js';
import {attachDialogDrag} from './dialog-drag.js';

// A view owns its tool window. Closing the view invalidates late reads and closes the
// window; opening another tool replaces it without expanding the document flow.
export function createDialogHost(owner,options={}){
  let disposed=false,current=null;
  function finish(state){
    if(state.closed)return;
    state.closed=true;
    if(current===state)current=null;
    state.body.dispatchEvent(new Event('dispose'));
    state.dialog.close();state.dialog.remove();
    state.onClose?.();
    const target=state.returnFocus?.()||state.opener;
    if(target?.isConnected)target.focus({preventScroll:true});
  }
  function close(){if(current)finish(current);}
  owner.addEventListener('dispose',()=>{disposed=true;close();},{once:true});
  function open({title,render,wide=true,returnFocus,onClose}){
    if(disposed)return;
    close();
    // head: the title's place in the draggable head, which a view may fill with its own (a character's name and numbers).
    const body=h('div.workspace-dialog-body'),opener=document.activeElement,head=h('div.modal-title',{},h('h3',{},title));
    const dialog=h('dialog.modal.workspace-dialog',{'aria-label':title},
      h('div.modal-head',{},head,closeButton('关闭'+title,()=>finish(state))),body);
    if(wide)dialog.classList.add('workspace-dialog-wide');
    const state={dialog,body,opener,returnFocus,onClose,closed:false};current=state;
    const isDisposed=()=>disposed||state.closed;
    dialog.addEventListener('close',()=>{if(!state.closed)finish(state);},{once:true});
    document.body.append(dialog);attachDialogDrag(dialog);dialog.showModal();
    try{
      // A form starts at its first field, not at the close button showModal picked before it rendered.
      const field=()=>{if(!isDisposed())body.querySelector('input:not([type=hidden]):not([disabled]),select,textarea')?.focus();};
      Promise.resolve(render({body,head,isDisposed,close:()=>finish(state)})).then(field,error=>{
        if(!isDisposed())body.append(h('p.error-box',{role:'alert'},error.message||'暂时无法读取，请关闭后重试。'));
      });
    }catch(error){if(!isDisposed())body.append(h('p.error-box',{role:'alert'},error.message||'暂时无法读取，请关闭后重试。'));}
  }
  function button(label,render,{note='',wide=true,className='btn btn-ghost'}={}){
    return h('button',{type:'button',class:className,onclick:()=>open({title:label,render,wide})},
      note?h('strong',{},label):label,note?h('span.small',{},note):null);
  }
  return {open,button,close};
}
