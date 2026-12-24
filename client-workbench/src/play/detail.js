// The one place for what is read in detail — a character, the journal, the report, a teammate: a tile on the right of
// the table with a tab for each. Another tab takes the place of the last; nothing opens over anything. Its views are
// drawn like a tool window's ({body, head, isDisposed, close}), so a page can stand here or in a dialog.
import {h} from '../dom.js';

// tabs: [{id,title,open}], always there; what opens under another id has its own tab for as long as it is read.
export function createDetail({onChange=()=>{}}={}){
  let current=null,windows=null,tabs=[];
  const bar=h('div.pl-detail-tabs',{role:'tablist','aria-label':'详情'}),holder=h('div.pl-detail.workspace-dialog');
  function draw(){
    const list=[...tabs,...(current&&!tabs.some(t=>t.id===current.id)?[current]:[])];
    bar.replaceChildren(...list.map(t=>h('button',{type:'button',role:'tab','aria-selected':String(t.id===current?.id),onclick:()=>{if(t.id!==current?.id)t.open();}},t.title)));
  }
  function finish(state){
    if(!state||state.closed)return;
    state.closed=true;if(current===state)current=null;
    state.body.dispatchEvent(new Event('dispose'));state.onClose?.();
  }
  function close(){
    if(!current)return;
    const focus=current.opener;finish(current);holder.replaceChildren();windows.toggle('detail',false);draw();onChange('');
    if(focus?.isConnected)focus.focus({preventScroll:true});
  }
  function open({id,title,render,onClose}){
    const opener=current?.opener||document.activeElement;finish(current);
    const body=h('div.workspace-dialog-body'),head=h('div.modal-title');
    const state=current={id,title,body,onClose,opener,closed:false,open(){}};
    const isDisposed=()=>state.closed,failed=error=>{if(!isDisposed())body.append(h('p.error-box',{role:'alert'},error.message||'暂时无法读取，请关闭后重试。'));};
    holder.replaceChildren(h('div.modal-head',{},head),body);draw();windows.toggle('detail',true);onChange(id);
    try{Promise.resolve(render({body,head,isDisposed,close:()=>{if(!state.closed)close();}})).catch(failed);}catch(error){failed(error);}
  }
  return {open,close,
    // The table's windows this tile is one of, and the tabs that are always there.
    attach(table,list){windows=table;tabs=list;windows.add('detail',{title:bar,label:'详情',body:[holder],transient:true,onClose:close});draw();},
    get at(){return current?.id||'';},
    dispose(){finish(current);}};
}
