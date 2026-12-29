// The name of a sign, shown a moment after the pointer (or keyboard focus) rests on it: one small label for
// the whole page, for anything that carries data-hint (and data-key for its shortcut). It is a popover, so it
// also shows over an open dialog.
import {h,legible,squeezed,touching} from '../dom.js';

const OPEN_MS=180;
export function installHints(doc=document){
  if(doc.hintsInstalled||!doc.body||!doc.addEventListener)return;
  doc.hintsInstalled=true;
  const label=h('div.hint-pop',{popover:'manual','aria-hidden':'true'});doc.body.append(label);
  let over=null,timer=0;
  const hide=()=>{clearTimeout(timer);over=null;try{label.hidePopover?.();}catch{/* already closed */}};
  function show(target){
    if(!target.isConnected)return hide();
    // What already stands on it in full is not said again: such a button only tells its key.
    const written=legible(target).includes(squeezed(target.dataset.hint));
    if(written&&!target.dataset.key)return;
    label.replaceChildren(written?'':target.dataset.hint,...(target.dataset.key?[h('kbd',{},target.dataset.key)]:[]));
    try{label.showPopover?.();}catch{/* already open */}
    const box=target.getBoundingClientRect(),w=label.offsetWidth,tall=label.offsetHeight;
    label.style.left=Math.round(Math.max(8,Math.min(box.left+box.width/2-w/2,innerWidth-8-w)))+'px';
    label.style.top=Math.round(box.top-8-tall>=8?box.top-8-tall:box.bottom+8)+'px';
  }
  const rest=target=>{
    if(target===over)return;
    hide();if(!target)return;
    over=target;timer=setTimeout(()=>{if(over===target)show(target);},OPEN_MS);
  };
  doc.addEventListener('pointerover',event=>rest(event.target.closest?.('[data-hint]')||null));
  doc.addEventListener('focusin',event=>{const target=event.target.closest?.('[data-hint]');if(target?.matches(':focus-visible'))rest(target);});
  doc.addEventListener('focusout',hide);
  doc.addEventListener('pointerdown',hide,true);
  // A finger is told at a tap, unless the tap does something.
  doc.addEventListener('click',event=>{
    const target=touching()&&event.target.closest?.('[data-hint]');
    if(!target||target.closest('button:not([aria-disabled=true]),a'))return;
    hide();over=target;show(target);
  });
  doc.addEventListener('scroll',hide,{capture:true,passive:true});
}
