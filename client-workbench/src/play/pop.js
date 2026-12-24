// Hover cards and context menus. Both are popovers, so they sit in the top layer above any dialog and never take
// room in the page. A card opens after the pointer rests on its target and closes when it leaves. Holding Alt keeps
// it, and so does a click where a click does nothing else: the pointer may go into it, scroll it, stretch it by its corner, or pin it, which leaves a card of its own that is
// moved by its head and stays until it is closed. A menu opens on right-click (or a plain click, for touch and for
// those who don't think of right-clicking) and closes on a choice, Esc or a press elsewhere. It closes itself: the
// browser's light dismiss would take the release of the right button that opened it (macOS opens context menus on
// press) as a click outside.
import {h} from '../dom.js';
import {icon} from '../icons.js';

const OPEN_MS=320,CLOSE_MS=80,GAP=12,WIDTH_KEY='dicerealm.pop.width';
// A page that changes under a resting pointer also tells of a pointer there; only one that moved is asking.
let last='',moved=true;
globalThis.document?.addEventListener?.('pointermove',event=>{const at=event.screenX+','+event.screenY;moved=at!==last;last=at;},{capture:true,passive:true});
export const pointed=()=>moved;

// The one card on show, whichever window it belongs to: Alt holds it.
let shown=null;
const doc=globalThis.document;
doc?.addEventListener?.('keydown',event=>{if(event.key==='Alt'&&shown){event.preventDefault();shown.hold(true);}});
doc?.addEventListener?.('keyup',event=>{if(event.key==='Alt'&&shown){event.preventDefault();shown.hold(false);}});
globalThis.addEventListener?.('blur',()=>shown?.hold(false));
const store=(value)=>{try{if(value===undefined)return Number(localStorage.getItem(WIDTH_KEY))||0;localStorage.setItem(WIDTH_KEY,String(value));}catch{/* no storage */}return 0;};
const open=el=>{try{el.showPopover?.();}catch{/* already open */}};
const close=el=>{try{el.hidePopover?.();}catch{/* already closed */}};
const place=(el,x,y)=>Object.assign(el.style,{left:Math.round(Math.max(8,Math.min(x,innerWidth-8-el.offsetWidth)))+'px',top:Math.round(Math.max(8,Math.min(y,innerHeight-8-el.offsetHeight)))+'px'});

// A card kept on the table: moved by its head, stretched by its corner, closed by its button. One pinned from a
// window that then closes stays on the page.
function pinned(card){
  const box=card.getBoundingClientRect(),home=card.closest?.('dialog')||doc.body;
  const body=h('div.pop-pinned-body',{},...card.childNodes);
  const pin=h('section.pop-card.is-pinned',{popover:'manual','aria-label':body.querySelector('.pop-title,h3,.pl-hc-name')?.textContent||'详情'},
    h('header.pop-pinned-head',{},h('button.pop-tool',{type:'button','aria-label':'关闭',onclick:()=>{gone=true;close(pin);pin.remove();}},icon('x'))),body);
  let gone=false,from=null;
  const head=pin.firstChild;
  head.addEventListener('pointerdown',event=>{
    if(event.button||event.target.closest('button'))return;
    const at=pin.getBoundingClientRect();from={x:event.clientX-at.left,y:event.clientY-at.top};head.setPointerCapture(event.pointerId);event.preventDefault();
  });
  head.addEventListener('pointermove',event=>{if(from)place(pin,event.clientX-from.x,event.clientY-from.y);});
  for(const end of ['pointerup','pointercancel','lostpointercapture'])head.addEventListener(end,()=>{from=null;});
  home.append(pin);open(pin);
  Object.assign(pin.style,{width:box.width+'px',height:Math.min(box.height+32,innerHeight-16)+'px'});place(pin,box.left,box.top);
  if(home!==doc.body)home.addEventListener('close',()=>{if(gone)return;doc.body.append(pin);open(pin);},{once:true});
}

export function createPop(host){
  const card=h('div.pop-card',{popover:'manual','aria-hidden':'true'});
  const tools=h('div.pop-tools',{},h('kbd',{},'Alt'),h('button.pop-tool',{type:'button','aria-label':'固定',title:'固定',onclick:()=>{tools.remove();pinned(card);hideCard();}},icon('pin')));
  const menu=h('div.pop-menu',{popover:'manual',role:'menu'});
  host.append(card,menu);
  let timer=0,over=null,held=false,kept=false;
  const isShown=()=>!!card.matches?.(':popover-open');

  // side: 'beside' its target (right, else left), 'under' it, or 'over' it.
  function settle(box,side){
    const w=card.offsetWidth,hh=card.offsetHeight;
    if(side==='under')place(card,box.left,box.bottom+8);
    else if(side==='over')place(card,box.left+box.width/2-w/2,box.top-8-hh>=8?box.top-8-hh:box.bottom+8);
    else place(card,box.right+GAP+w<=innerWidth-8?box.right+GAP:box.left-GAP-w,box.top);
  }
  function hideCard(){
    clearTimeout(timer);over=null;held=kept=false;card.classList.remove('is-held');doc.removeEventListener?.('pointerdown',letGo,true);
    if(card.style.width)store(parseInt(card.style.width,10)||0);card.style.height='';
    close(card);if(shown===api)shown=null;doc.removeEventListener?.('pointermove',orphan);
  }
  // A page that redraws under the pointer takes the target away without a pointerleave; the next move
  // closes a card whose target has gone.
  function orphan(){if(!held&&over&&!over.isConnected)hideCard();}
  // Rule text can arrive after the card is placed; a card that grows is placed again.
  let side='beside';
  if(typeof ResizeObserver==='function')new ResizeObserver(()=>{if(!held&&over?.isConnected&&isShown())settle(over.getBoundingClientRect(),side);}).observe(card);
  // Let go of Alt with the pointer still on its target, and the card stays until the pointer leaves.
  function hold(on){
    if(!isShown()||held===on||kept&&!on)return;
    held=on;card.classList.toggle('is-held',on);
    if(!on&&!over)hideCard();
  }
  const api={hold};
  // Held by a click, it goes with a press anywhere else.
  function letGo(event){if(!card.contains(event.target))hideCard();}
  function keep(){if(!isShown()||kept)return;hold(true);kept=true;doc.addEventListener?.('pointerdown',letGo,true);}

  // delay: how long the pointer rests first; side: where the card stands.
  function hover(target,build,{delay=OPEN_MS,side:at='beside'}={}){
    const show=()=>{
      if(held)return;
      clearTimeout(timer);over=target;
      const now=()=>{
        if(over!==target||!target.isConnected||menu.matches?.(':popover-open'))return;
        const nodes=[build()].flat().filter(Boolean);if(!nodes.length)return;
        const width=store();if(width)card.style.width=width+'px';
        side=at;card.replaceChildren(...nodes,tools);open(card);settle(target.getBoundingClientRect(),side);
        if(shown!==api)shown?.away();shown=api;
        doc.addEventListener?.('pointermove',orphan,{passive:true});
        // Only a card cut short by its height fades out at the bottom.
        card.classList.toggle('is-clipped',card.scrollHeight>card.clientHeight+1);
      };
      if(delay)timer=setTimeout(now,delay);else now();
    };
    const leave=()=>{if(over!==target)return;clearTimeout(timer);over=null;if(!held)timer=setTimeout(()=>{if(!held)hideCard();},CLOSE_MS);};
    // Of a target within a target, the inner one speaks.
    target.addEventListener('pointermove',event=>{if(event.popTold)return;event.popTold=true;if(over!==target&&pointed())show();});target.addEventListener('pointerleave',leave);
    target.addEventListener('focus',show);target.addEventListener('blur',leave);
    if(!target.matches?.('button,a,input,select,summary,[role=button],[role=option]'))target.addEventListener('click',event=>{if(!event.target?.closest?.('button,a,input,select')&&!menus.has(target))keep();});
  }
  api.away=hideCard;

  // items: nodes (buttons do the work); a click on any button inside closes the menu.
  const menus=new WeakSet();
  function contextMenu(target,build){
    menus.add(target);
    const show=(x,y)=>{
      const nodes=[build()].flat().filter(Boolean);if(!nodes.length)return false;
      hideCard();closeMenu();menu.replaceChildren(...nodes);open(menu);place(menu,x+2,y+2);watch();
      menu.querySelector('button:not([disabled])')?.focus({preventScroll:true});
      return true;
    };
    target.addEventListener('contextmenu',event=>{if(show(event.clientX,event.clientY))event.preventDefault();});
    target.addEventListener('click',()=>{const box=target.getBoundingClientRect();show(box.left+24,box.bottom+4);});
  }
  // A choice closes the menu, unless it led to another.
  menu.addEventListener('click',event=>{const was=menu.firstChild;if(event.target.closest?.('button'))setTimeout(()=>{if(menu.firstChild===was)closeMenu();});},{capture:true});
  const isOpen=()=>!!menu.matches?.(':popover-open');
  let watching=false;
  function closeMenu(){close(menu);if(!watching)return;watching=false;document.removeEventListener('pointerdown',outside,true);document.removeEventListener('keydown',escape,true);}
  // A press outside the menu (any button) closes it; the press that opened it has already happened.
  function outside(event){if(!menu.contains(event.target))closeMenu();}
  // Esc closes the menu only, not the window under it.
  function escape(event){if(event.key==='Escape'&&isOpen()){event.preventDefault();event.stopPropagation();closeMenu();}}
  const watch=()=>{watching=true;document.addEventListener('pointerdown',outside,true);document.addEventListener('keydown',escape,true);};

  // A menu under a target that something else opened (an item dropped there).
  function menuAt(target,nodes){const box=target.getBoundingClientRect();hideCard();closeMenu();menu.replaceChildren(...nodes);open(menu);place(menu,box.left,box.bottom+4);watch();menu.querySelector('input,button')?.focus({preventScroll:true});}
  return {hover,menu:contextMenu,menuAt,hide:()=>{hideCard();closeMenu();}};
}
