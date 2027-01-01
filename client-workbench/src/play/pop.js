// Hover cards and context menus. Both are popovers, so they sit in the top layer above any dialog and never take
// room in the page. A card opens after the pointer rests on its target and closes when it leaves. Holding Alt keeps
// it, and so does a click where a click does nothing else: the pointer may go into it, scroll it, stretch it by its corner, or pin it, which leaves a card of its own that is
// moved by its head and stays until it is closed. A menu opens on right-click (or a plain click, for touch and for
// those who don't think of right-clicking) and closes on a choice, Esc or a press elsewhere. It closes itself: the
// browser's light dismiss would take the release of the right button that opened it (macOS opens context menus on
// press) as a click outside.
import {h,legible,squeezed,touching} from '../dom.js';
import {icon} from '../icons.js';
import {hold as heldDown} from './hold.js';

// Long enough that a pointer on its way across the page opens nothing.
export const HOVER_MS=700;
const CLOSE_MS=80,GAP=12,WIDTH_KEY='dicerealm.pop.width';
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
// A press outside something small and open (a menu, a light card) puts it away. On the map that press does nothing else:
// a square under it is a place to walk to, and closing a menu must not send anybody there. through: what it does count for all the same.
export function pressAway(inside,away,through=()=>false){
  const down=event=>{
    if(inside(event.target))return;
    const counts=through(event.target);away();
    if(counts||!event.target.closest?.('.pl-map'))return;
    event.preventDefault();event.stopPropagation();
    const eat=click=>{click.preventDefault();click.stopPropagation();};
    doc.addEventListener('click',eat,true);
    doc.addEventListener('pointerup',()=>setTimeout(()=>doc.removeEventListener('click',eat,true)),{capture:true,once:true});
  };
  doc?.addEventListener?.('pointerdown',down,true);
  return ()=>doc?.removeEventListener?.('pointerdown',down,true);
}
const store=(value)=>{try{if(value===undefined)return Number(localStorage.getItem(WIDTH_KEY))||0;localStorage.setItem(WIDTH_KEY,String(value));}catch{/* no storage */}return 0;};
const open=el=>{try{el.showPopover?.();}catch{/* already open */}};
const close=el=>{try{el.hidePopover?.();}catch{/* already closed */}};
const place=(el,x,y)=>Object.assign(el.style,{left:Math.round(Math.max(8,Math.min(x,innerWidth-8-el.offsetWidth)))+'px',top:Math.round(Math.max(8,Math.min(y,innerHeight-8-el.offsetHeight)))+'px'});

// More below than there is room for: the lower edge fades until it has been scrolled to.
const cut=el=>el.classList.toggle('is-clipped',el.scrollTop+el.clientHeight<el.scrollHeight-1);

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
  pin.addEventListener('scroll',()=>cut(pin),{passive:true});if(typeof ResizeObserver==='function')new ResizeObserver(()=>cut(pin)).observe(pin);cut(pin);
  if(home!==doc.body)home.addEventListener('close',()=>{if(gone)return;doc.body.append(pin);open(pin);},{once:true});
}

// A card is for what its target does not already say. One whose words all stand there in full (its name, the line under it, the
// heading it is listed under) has nothing to add and does not open.
export function adds(target,nodes){
  const box=h('div',{},...nodes);
  if(box.querySelector('img:not(.art img),button,input,dl,svg.map'))return true;
  const here=legible(target);if(!here)return true;
  let head=target.previousElementSibling;while(head&&!head.matches('h4'))head=head.previousElementSibling;
  const seen=here+squeezed(head?.textContent)+squeezed(target.closest('section')?.querySelector(':scope>h4')?.textContent);
  // Words are read where they stand: from an element with text of its own, whole; else from what is in it.
  const said=node=>{
    if(node.classList.contains('art'))return [];
    const text=squeezed(node.textContent),inner=[...node.children].filter(child=>child.tagName);
    return text.length>inner.reduce((n,child)=>n+squeezed(child.textContent).length,0)?[text]:inner.flatMap(said);
  };
  return said(box).some(text=>!seen.includes(text));
}

export function createPop(host){
  const card=h('div.pop-card',{popover:'manual','aria-hidden':'true'});
  const tools=h('div.pop-tools',{},h('button.pop-tool',{type:'button','aria-label':'固定',title:'固定',onclick:()=>{tools.remove();pinned(card);hideCard();}},icon('thumbtack')));
  const menu=h('div.pop-menu',{popover:'manual',role:'menu'});
  host.append(card,menu);
  let timer=0,over=null,held=false,kept=false,again=null;
  const isShown=()=>!!card.matches?.(':popover-open');

  // side: 'beside' its target (right, else left), 'under' it, or 'over' it.
  // clear: what the card may not cover either (the bar its target stands in).
  function settle(target,side){
    const box=target.getBoundingClientRect(),w=card.offsetWidth,hh=card.offsetHeight,top=clear?clear.getBoundingClientRect().top:box.top;
    if(side==='under')place(card,box.left,box.bottom+8);
    else if(side==='over')place(card,box.left+box.width/2-w/2,top-8-hh>=8?top-8-hh:box.bottom+8);
    else place(card,box.right+GAP+w<=innerWidth-8?box.right+GAP:box.left-GAP-w,box.top);
  }
  function hideCard(){
    clearTimeout(timer);over=null;held=kept=false;card.classList.remove('is-held');doc.removeEventListener?.('pointerdown',letGo,true);
    if(card.style.width&&!card.classList.contains('is-slim'))store(parseInt(card.style.width,10)||0);card.style.height='';
    close(card);if(shown===api)shown=null;doc.removeEventListener?.('pointermove',orphan);
  }
  // A page that redraws under the pointer takes the target away without a pointerleave; the next move
  // closes a card whose target has gone.
  function orphan(){if(!held&&over&&!over.isConnected)hideCard();}
  // Rule text can arrive after the card is placed; a card that grows is placed again.
  let side='beside',clear=null;
  if(typeof ResizeObserver==='function')new ResizeObserver(()=>{if(!isShown())return;if(!held&&over?.isConnected)settle(over,side);cut(card);}).observe(card);
  card.addEventListener('scroll',()=>cut(card),{passive:true});
  // Let go of Alt with the pointer still on its target, and the card stays until the pointer leaves.
  function hold(on){
    if(!isShown()||held===on||kept&&!on)return;
    held=on;card.classList.toggle('is-held',on);
    if(!on&&!over)hideCard();
  }
  const api={hold};
  // Held by a click, it goes with a press anywhere else.
  function letGo(event){if(!card.contains(event.target)&&!over?.contains(event.target))hideCard();}
  function keep(){if(!isShown()||kept)return;hold(true);kept=true;doc.addEventListener?.('pointerdown',letGo,true);}

  // delay: how long the pointer rests first; side: where the card stands; clear: what it must stay off; slim: a narrow card, for what stands beside the map.
  // tap: what a finger does to a target that is itself pressed for something — 'also' shows the card as well, 'first' shows it and
  // leaves the press for the next tap. Anything else shows its card at a tap and keeps it till the next one.
  // build(asked): asked says that somebody held a finger there for it, and nothing else would come of it.
  function hover(target,build,{delay:rest=HOVER_MS,side:at='beside',slim=false,clear:off=null,tap=''}={}){
    const show=(event,delay=rest,asked=false)=>{
      if(held)return;
      clearTimeout(timer);over=target;
      const now=()=>{
        if(over!==target||!target.isConnected||menu.matches?.(':popover-open'))return;
        const nodes=[build(asked)].flat().filter(Boolean);if(!nodes.length||!asked&&!adds(target,nodes)){if(shown===api)hideCard();return;}
        const width=slim?0:store();card.style.width=width?width+'px':'';card.classList.toggle('is-slim',slim);
        side=at;clear=off;card.replaceChildren(...nodes,tools);open(card);settle(target,side);
        if(shown!==api)shown?.away();shown=api;
        again=()=>{const fresh=[build(asked)].flat().filter(Boolean);if(!fresh.length)hideCard();else if(!held)card.replaceChildren(...fresh,tools);};
        doc.addEventListener?.('pointermove',orphan,{passive:true});
        card.scrollTop=0;cut(card);
      };
      if(delay)timer=setTimeout(now,delay);else now();
    };
    const leave=()=>{if(over!==target||kept)return;clearTimeout(timer);over=null;if(!held)timer=setTimeout(()=>{if(!held)hideCard();},CLOSE_MS);};
    // Of a target within a target, the inner one speaks.
    target.addEventListener('pointermove',event=>{
      if(event.popTold)return;event.popTold=true;
      // So does a sign inside it that has a name of its own to show (hint.js).
      const sign=event.target?.closest?.('[data-hint]');if(sign&&sign!==target&&target.contains(sign)){leave();return;}
      if(over!==target&&pointed())show();
    });target.addEventListener('pointerleave',leave);
    target.addEventListener('focus',show);target.addEventListener('blur',leave);
    // A finger held on something that is pressed for something else opens its card and keeps it, to be read and scrolled; the
    // press itself is then no choice.
    target.addEventListener('pointerdown',event=>{
      if(event.pointerType!=='touch'||event.popHeld||menus.has(target))return;
      event.popHeld=true;
      heldDown(event,()=>{if(kept)hideCard();show(event,0,true);if(!isShown())return;keep();
        const eat=click=>{click.preventDefault();click.stopPropagation();};
        doc.addEventListener('click',eat,true);doc.addEventListener('contextmenu',eat,true);
        doc.addEventListener('pointerup',()=>setTimeout(()=>{doc.removeEventListener('click',eat,true);doc.removeEventListener('contextmenu',eat,true);}),{capture:true,once:true});
      });
    });
    if(tap)target.addEventListener('click',event=>{
      if(!touching())return;
      if(tap==='first'&&over===target&&kept){hideCard();return;}
      show(event,0);if(!isShown())return;
      keep();if(tap==='first'){event.preventDefault();event.stopImmediatePropagation();}
    },true);
    if(!tap&&!target.matches?.('button,a,input,select,summary,[role=button],[role=option]'))target.addEventListener('click',event=>{if(!event.target?.closest?.('button,a,input,select')&&!menus.has(target)){if(touching())show(event,0);keep();}});
  }
  api.away=hideCard;

  // items: nodes (buttons do the work); a click on any button inside closes the menu.
  const menus=new WeakSet();
  // over: it opens above its target, which stands at the foot of the page. through: a press there closes it and counts as well.
  // click: false where a plain click already does something of its own (a square of the bag picks its item).
  function contextMenu(target,build,{over=false,through,click=true}={}){
    menus.add(target);
    const show=(x,y)=>{
      const nodes=[build()].flat().filter(Boolean);if(!nodes.length)return false;
      hideCard();closeMenu();menu.replaceChildren(...nodes);open(menu);place(menu,x+2,y+2);watch(through);
      menu.querySelector('button:not([disabled])')?.focus({preventScroll:true});
      return true;
    };
    target.addEventListener('contextmenu',event=>{if(show(event.clientX,event.clientY))event.preventDefault();});
    if(click)target.addEventListener('click',()=>{const box=target.getBoundingClientRect();show(box.left+24,box.bottom+4);if(over&&isOpen())place(menu,box.left+box.width/2-menu.offsetWidth/2,box.top-menu.offsetHeight-20);});
  }
  // A choice closes the menu, unless it led to another or was no choice yet (prevented).
  menu.addEventListener('click',event=>{const was=menu.firstChild;if(event.target.closest?.('button'))setTimeout(()=>{if(menu.firstChild===was&&!event.defaultPrevented)closeMenu();});},{capture:true});
  const isOpen=()=>!!menu.matches?.(':popover-open');
  let unwatch=null,closed=null;
  function closeMenu(){close(menu);const over=closed;closed=null;over?.();if(!unwatch)return;unwatch();unwatch=null;document.removeEventListener('keydown',escape,true);}
  // Esc closes the menu only, not the window under it.
  function escape(event){if(event.key==='Escape'&&isOpen()){event.preventDefault();event.stopPropagation();closeMenu();}}
  // A press outside the menu (any button) closes it; the press that opened it has already happened.
  const watch=through=>{unwatch?.();unwatch=pressAway(node=>menu.contains(node),closeMenu,through);document.addEventListener('keydown',escape,true);};

  // A menu under a target that something else opened (an item dropped there). done: it is closed, by a choice or without one.
  function menuAt(target,nodes,done=null){const box=target.getBoundingClientRect();hideCard();closeMenu();closed=done;menu.replaceChildren(...nodes);open(menu);place(menu,box.left,box.bottom+4);watch();menu.querySelector('input,button')?.focus({preventScroll:true});}
  return {hover,menu:contextMenu,menuAt,refresh:()=>{if(isShown()&&over?.isConnected)again?.();},hide:()=>{hideCard();closeMenu();}};
}
