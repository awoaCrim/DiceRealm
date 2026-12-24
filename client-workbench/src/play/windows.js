// The table's one layer (spec/frontend/visual-game.md): every window is a tile, and together the open ones share the page —
// the story on the left, the map in the middle, the party's side on the right, and one place for whatever is read in
// detail, which takes the side's room while it is open. Nothing ever lies over anything else: a window that closes gives
// its room to its neighbours, and the seams between the columns are dragged to share it out differently. The widths and
// which windows are open stay on this browser (a convenience).
import {h} from '../dom.js';
import {icon} from '../icons.js';

const M=24,G=16,TOP=104,LEAST=320;
const clamp=(value,least,most)=>Math.round(Math.max(least,Math.min(value,Math.max(least,most))));
function load(key){try{return JSON.parse(globalThis.localStorage?.getItem(key)||'null');}catch{return null;}}
function save(key,value){try{globalThis.localStorage?.setItem(key,JSON.stringify(value));}catch{/* kept for this visit only */}}

// Where each open window stands. open: the ids; sizes: what the player dragged ({story,side,detail} in px);
// party: how tall the party window is; spread: the map has the whole page but for what is read in detail.
export function tile({vw,vh,open,host=false,fighting=false,spread=false,sizes={},party=0}){
  const has=id=>open.has(id),rects={},seams=[];
  const under=host?'host':'events',sideShown=has('detail')||!spread&&(has('party')||has(under));
  const which=has('detail')?'detail':'side';
  const middle=has('map')||host&&has('events');
  const beside=!spread&&middle&&has('story')?2*LEAST+G:LEAST;
  const side=!sideShown?0:which==='detail'?clamp(sizes.detail??vw*.36,420,Math.min(760,vw-2*M-G-beside)):clamp(sizes.side??(host?360:320),280,480);
  const x=vw-M-side,room=vw-2*M-(side?side+G:0);
  if(side)seams.push({id:which,x:x-G,y:M,h:vh-2*M,size:side});
  if(has('detail'))rects.detail={x,y:M,w:side,h:vh-2*M};
  if(spread){rects.map={x:0,y:0,w:side?x-G:vw,h:vh};return {rects,seams:side?seams:[],room};}
  const column=vh-TOP-M;
  let from=M,left=room;
  // On a page too narrow for three columns, the map stays and the story gives way.
  if(has('story')&&!(middle&&room<beside)){
    const w=middle?clamp(sizes.story??(fighting?host?440:400:room*.6),LEAST,room-G-LEAST):room;
    rects.story={x:M,y:TOP,w,h:column};
    if(middle)seams.push({id:'story',x:M+w,y:TOP,h:column,size:w});
    from+=w+G;left-=w+G;
  }
  if(middle){
    const both=has('map')&&host&&has('events'),top=both?Math.round((column-G)*.62):column;
    if(has('map'))rects.map={x:from,y:TOP,w:left,h:top};
    if(host&&has('events'))rects.events={x:from,y:TOP+(both?top+G:0),w:left,h:both?column-top-G:column};
  }
  if(!has('detail')){
    if(has('party'))rects.party={x,y:M,w:side,h:Math.round(vh*.64)};
    if(has(under)){const y=has('party')&&party?M+party+G:M;rects[under]={x,y,w:side,h:Math.max(160,vh-M-y)};}
  }
  return {rects,seams,room};
}

// onLayout: after the tiles have moved (what sits over the map follows it; the toolbar keeps clear of the side).
export function createWindows({onToggle=()=>{},onLayout=()=>{},host=false}={}){
  const key='pl-tiles:'+(host?'host':'seat'),saved=load(key)||{};
  const wins=new Map(),sizes={...saved.sizes},closed=new Set(saved.closed||[]);
  let fighting=false,spread=false,party=0,observer=null;
  const seams=new Map(['story','side','detail'].map(id=>[id,seam(id)]));
  const element=h('div.pl-wins',{},...seams.values());
  const persist=()=>save(key,{sizes,closed:[...wins.values()].filter(w=>!w.transient&&!w.open).map(w=>w.id)});
  // id, title (text or node; label names it when it is a node), head (extra nodes beside the title), body (nodes).
  // fit: only as tall as what it holds. transient: whether it is open is the page's to decide, not remembered.
  function add(id,{title,label=title,head=[],body,fit=false,transient=false,onClose=()=>toggle(id,false)}){
    const close=h('button.pl-win-close',{type:'button','aria-label':'关闭',title:'关闭',onclick:onClose},icon('x'));
    const heading=typeof title==='string'?h('h2.pl-win-title',{},title):title;
    const node=h('section.pl-win',{'data-win':id,'aria-label':label},h('header.pl-win-head',{},heading,...head,close),h('div.pl-win-body',{},...body));
    node.addEventListener('wheel',e=>e.stopPropagation(),{passive:true});
    wins.set(id,{id,element:node,fit,transient,open:!transient&&!closed.has(id),unread:false});
    element.append(node);
    // The window under the party starts where the party ends, and follows it as it grows.
    if(id==='party'&&globalThis.ResizeObserver){
      observer=new ResizeObserver(()=>{const height=Math.round(node.getBoundingClientRect().height);if(height&&height!==party){party=height;layout();}});observer.observe(node);
    }
    return node;
  }
  // A seam between two columns: dragged, or moved with the arrow keys; a double click gives back the page's own share.
  function seam(id){
    const node=h('div.pl-seam',{role:'separator','aria-orientation':'vertical','aria-label':'调整宽窄',tabindex:'0',hidden:true});
    let start=null;
    const set=size=>{sizes[id]=Math.round(size);layout();sizes[id]=Number(node.dataset.size);};
    const wider=dx=>id==='story'?dx:-dx;
    node.addEventListener('pointerdown',event=>{
      if(event.button!==0)return;
      start={id:event.pointerId,x:event.clientX,size:Number(node.dataset.size)};node.setPointerCapture(event.pointerId);node.classList.add('is-moving');event.preventDefault();
    });
    node.addEventListener('pointermove',event=>{if(start?.id===event.pointerId)set(start.size+wider(event.clientX-start.x));});
    const end=()=>{if(!start)return;start=null;node.classList.remove('is-moving');persist();};
    for(const name of ['pointerup','pointercancel','lostpointercapture'])node.addEventListener(name,end);
    node.addEventListener('dblclick',()=>{delete sizes[id];layout();persist();});
    node.addEventListener('keydown',event=>{
      const dx=event.key==='ArrowLeft'?-16:event.key==='ArrowRight'?16:0;if(!dx)return;
      event.preventDefault();event.stopPropagation();set(Number(node.dataset.size)+wider(dx));persist();
    });
    return node;
  }
  function layout(){
    const open=new Set([...wins.values()].filter(w=>w.open).map(w=>w.id));
    const {rects,seams:shown,room}=tile({vw:globalThis.innerWidth||1440,vh:globalThis.innerHeight||900,open,host,fighting,spread,sizes,party});
    for(const win of wins.values()){
      const r=rects[win.id],s=win.element.style;win.element.hidden=!r;if(!r)continue;
      s.left=r.x+'px';s.top=r.y+'px';s.width=r.w+'px';s.height=win.fit?'':r.h+'px';s.maxHeight=win.fit?r.h+'px':'';
    }
    for(const [id,node] of seams){
      const at=shown.find(x=>x.id===id);node.hidden=!at;if(!at)continue;
      Object.assign(node.style,{left:at.x+'px',top:at.y+'px',height:at.h+'px'});node.dataset.size=String(at.size);
    }
    onLayout({map:rects.map||null,room,spread,shown:new Set(Object.keys(rects))});
  }
  function toggle(id,open){
    const win=wins.get(id);if(!win)return;
    win.open=open??!win.open;if(win.open)win.unread=false;
    persist();onToggle(id,win.open);layout();
  }
  // Something new arrived in a closed window: its toolbar button shows a dot until it is opened.
  function mark(id){const win=wins.get(id);if(win&&!win.open&&!win.unread){win.unread=true;onToggle(id,false);}}
  const state=id=>{const win=wins.get(id);return {open:!!win?.open,unread:!!win?.unread};};
  // Every window open again, at the page's own shares.
  const moved=()=>Object.keys(sizes).length>0||[...wins.values()].some(w=>!w.transient&&!w.open);
  function reset(){for(const id of Object.keys(sizes))delete sizes[id];for(const w of wins.values())if(!w.transient&&!w.open)toggle(w.id,true);persist();layout();}
  const resized=()=>layout();
  globalThis.addEventListener?.('resize',resized);
  return {element,add,layout,toggle,mark,state,moved,reset,
    fight(on){if(on!==fighting){fighting=on;layout();}},
    spread(on){if(on!==spread){spread=on;layout();}},
    dispose(){globalThis.removeEventListener?.('resize',resized);observer?.disconnect();}};
}
