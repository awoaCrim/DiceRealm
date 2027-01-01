// The table's one layer (spec/frontend/visual-game.md): every window is a tile, and together the open ones share the page.
// The page keeps one build: the party on the left, the stage in the middle (the story, or the map of a fight), and on the
// right what goes with it (the goal and the events, or the story of the fight). None lies over another: a window that closes gives
// its room to its neighbours, and the seams between the columns are dragged to share it out differently. The widths and
// which windows are open stay on this browser (a convenience).
import {h} from '../dom.js';
import {icon} from '../icons.js';

const M=24,G=16,TOP=104,LEAST=320,TABS=48,GOAL=240,LOG=128,WIDE=1200,ROOMY=1680;
const clamp=(value,least,most)=>Math.round(Math.max(least,Math.min(value,Math.max(least,most))));
function load(key){try{return JSON.parse(globalThis.localStorage?.getItem(key)||'null');}catch{return null;}}
function save(key,value){try{globalThis.localStorage?.setItem(key,JSON.stringify(value));}catch{/* kept for this visit only */}}

// The three columns of a page wide enough for them.
function columns({vw,vh,has,host,fighting,sizes,party,goal}){
  const rects={},seams=[],roomy=vw>=ROOMY,log=host||fighting||has('map'),beside=has('map')&&has('story'),under=host?'host':log?'':'events';
  const left=has('party')||log&&has('events'),right=has('goal')||beside||has(under),talk=beside?'talk':'right';
  const l=left?clamp(sizes.left??(roomy?320:280),280,400):0,r=right?clamp(sizes[talk]??(beside?roomy?440:344:roomy||host?360:288),280,Math.min(560,vw-2*M-(l?l+G:0)-G-LEAST)):0;
  const x=vw-M-r,room=vw-2*M-(r?r+G:0),column=vh-TOP-M;
  if(l)seams.push({id:'left',x:M+l,y:TOP,h:column,size:l});
  if(r)seams.push({id:talk,x:x-G,y:M,h:vh-2*M,size:r});
  const stage={x:M+(l?l+G:0),y:TOP,w:room-(l?l+G:0),h:column};
  if(has('map'))rects.map=stage;else if(has('story'))rects.story=stage;
  if(l&&has('party'))rects.party={x:M,y:TOP,w:l,h:column-(log&&has('events')?LOG+G:0)};
  if(l&&log&&has('events')){const y=TOP+(has('party')?Math.min(party,rects.party.h)+G:0);rects.events={x:M,y,w:l,h:Math.max(LOG,vh-M-y)};}
  let y=M;
  if(has('goal')){rects.goal={x,y,w:r,h:GOAL};y+=goal+G;}
  if(beside){const all=vh-M-y,w=has(under)?Math.round((all-G)*.58):all;rects.story={x,y,w:r,h:w};y+=w+G;}
  if(has(under))rects[under]={x,y,w:r,h:Math.max(LOG,vh-M-y)};
  return {rects,seams,room};
}

// In a fight the board has the page, edge to edge (user 2026-12-29): the toolbar stands at its left as a rail, whose 队伍 and 事件
// take the one column on its right in turns with the story. The turn order already says who is there and how they fare.
export const RAIL=64;
const TALK=['story','party','events','host'];
function battle({vw,vh,has,sizes,front}){
  const turns=TALK.filter(has),at=turns.includes(front)?front:turns[0]||'',r=at?clamp(sizes.talk??(vw>=ROOMY?440:vw<1100?288:360),280,Math.min(560,vw-RAIL-LEAST)):0;
  const x=vw-r,room=x-RAIL,rects={map:{x:RAIL,y:0,w:room,h:vh}};
  if(at)rects[at]={x,y:0,w:r,h:vh};
  return {rects,seams:r?[{id:'talk',x:x-G/2,y:0,h:vh,size:r}]:[],room,tabs:[],at,turns,rail:true};
}

// Where each open window stands. open: the ids; sizes: what the player dragged ({left,right,talk; story,side} in px);
// party, goal: how tall the party window and the goal's plate above it are; spread: the map has the whole page.
// front: on a page too narrow for its columns, the one of them being looked at; `tabs` then names those that share the place.
export function tile({vw,vh,open,host=false,fighting=false,spread=false,sizes={},party=0,goal=0,front=''}){
  const has=id=>open.has(id),rects={},seams=[];
  const under=host?'host':'events',sideShown=!spread&&(has('party')||has(under));
  const middle=has('map')||host&&has('events');
  if(fighting&&has('map')&&!spread&&vw>=800)return battle({vw,vh,has,sizes,front});
  if(vw>=WIDE&&!spread)return {...columns({vw,vh,has,host,fighting,sizes,party,goal}),tabs:[]};
  // A phone's width holds one column at a time: the story, the map, and the party's side take turns.
  if(vw<2*M+280+G+LEAST&&!spread){
    const all=[has('story')&&'story',middle&&(has('map')?'map':'events'),(has('party')||has(under))&&(has('party')?'party':under)].filter(Boolean);
    const wanted=front===under&&!all.includes(under)?'party':front,at=all.includes(wanted)?wanted:fighting&&all.includes('map')?'map':all[0],w=vw-2*M;let y=TOP+(all.length>1?TABS:0),h=vh-y-M;
    if(has('goal')&&(at==='party'||at===under)){rects.goal={x:M,y,w,h:GOAL};y+=goal+G;h-=goal+G;}
    if(at==='party'){rects.party={x:M,y,w,h:has(under)?Math.round(h*.6):h};if(has(under)){const top=party?Math.min(party,rects.party.h)+G:rects.party.h+G;rects[under]={x:M,y:y+top,w,h:Math.max(0,h-top)};}}
    else if(at)rects[at]={x:M,y,w,h};
    return {rects,seams,room:w,tabs:all.length>1?all:[],at,strip:{x:M,y:TOP,w}};
  }
  const beside=!spread&&middle&&has('story')?2*LEAST+G:LEAST;
  const side=!sideShown?0:clamp(sizes.side??(host?360:320),280,Math.min(480,vw-2*M-G-LEAST));
  const x=vw-M-side,room=vw-2*M-(side?side+G:0);
  if(side)seams.push({id:'side',x:x-G,y:M,h:vh-2*M,size:side});
  if(spread){rects.map={x:0,y:0,w:vw,h:vh};return {rects,seams,room};}
  const column=vh-TOP-M;
  let from=M,left=room;
  // On a page too narrow for three columns the story and the map take turns in the middle.
  const shared=has('story')&&middle&&room<beside?['story',has('map')?'map':'events']:[],at=shared.length?shared.includes(front)?front:fighting?shared[1]:'story':'';
  if(at){
    rects[at]={x:M,y:TOP+TABS,w:room,h:column-TABS};
  }else if(has('story')){
    const w=middle?clamp(sizes.story??(fighting?host?440:400:room*.6),LEAST,room-G-LEAST):room;
    rects.story={x:M,y:TOP,w,h:column};
    if(middle)seams.push({id:'story',x:M+w,y:TOP,h:column,size:w});
    from+=w+G;left-=w+G;
  }
  if(middle&&!at){
    const both=has('map')&&host&&has('events'),top=both?Math.round((column-G)*.62):column;
    if(has('map'))rects.map={x:from,y:TOP,w:left,h:top};
    if(host&&has('events'))rects.events={x:from,y:TOP+(both?top+G:0),w:left,h:both?column-top-G:column};
  }
  // What the party is after stands over its side, whatever of it is open.
  const top=side&&has('goal')?M+goal+G:M;if(top>M)rects.goal={x,y:M,w:side,h:GOAL};
  if(has('party'))rects.party={x,y:top,w:side,h:Math.max(160,Math.min(Math.round(vh*.64),vh-M-top-(has(under)?LOG+G:0)))};
  if(has(under)){const y=has('party')&&party?top+party+G:top;rects[under]={x,y,w:side,h:Math.max(LOG,vh-M-y)};}
  return {rects,seams,room,tabs:shared,at,strip:{x:M,y:TOP,w:room}};
}

// onLayout: after the tiles have moved (what sits over the map follows it; the toolbar keeps clear of the side).
export function createWindows({onToggle=()=>{},onLayout=()=>{},host=false}={}){
  const key='pl-tiles:'+(host?'host':'seat'),saved=load(key)||{};
  const wins=new Map(),sizes={...saved.sizes},closed=new Set(saved.closed||[]);
  let fighting=false,spread=false,front='';
  const tall={party:0,goal:0},observers=[];
  const seams=new Map(['left','right','talk','story','side'].map(id=>[id,seam(id)]));
  // Which of the windows that share one place is on top, where the page is too narrow for all.
  const turns=h('div.pl-win-tabs',{role:'tablist','aria-label':'切换窗口',hidden:true}),fresh=new Set();
  const element=h('div.pl-wins',{},...seams.values(),turns);
  const show=id=>{front=id;fresh.delete(id);layout();};
  const persist=()=>save(key,{sizes,closed:[...wins.values()].filter(w=>!w.transient&&!w.open).map(w=>w.id)});
  // id, title (text or node; label names it when it is a node), head (extra nodes beside the title), body (nodes).
  // fit: only as tall as what it holds. bare: a plate with neither title nor close button. transient: whether it is open is the page's to decide, not remembered.
  function add(id,{title,label=title,head=[],body,fit=false,bare=false,transient=false}){
    const close=h('button.pl-win-close',{type:'button','aria-label':'关闭',title:'关闭',onclick:()=>toggle(id,false)},icon('x'));
    const heading=typeof title==='string'?h('h2.pl-win-title',{},title):title;
    const node=h('section.pl-win',{'data-win':id,'aria-label':label},bare?null:h('header.pl-win-head',{},heading,...head,close),h('div.pl-win-body',{},...body));
    node.addEventListener('wheel',e=>e.stopPropagation(),{passive:true});
    wins.set(id,{id,label,element:node,fit,bare,transient,open:!transient&&!closed.has(id),unread:false});
    element.append(node);
    // What stands under the goal and the party starts where they end, and follows them as they grow.
    if(id in tall&&globalThis.ResizeObserver){
      const observer=new ResizeObserver(()=>{const height=Math.round(node.getBoundingClientRect().height);if(height&&height!==tall[id]){tall[id]=height;layout();}});observer.observe(node);observers.push(observer);
    }
    return node;
  }
  // A seam between two columns: dragged, or moved with the arrow keys; a double click gives back the page's own share.
  function seam(id){
    const node=h('div.pl-seam',{role:'separator','aria-orientation':'vertical','aria-label':'调整宽窄',tabindex:'0',hidden:true});
    let start=null;
    const set=size=>{sizes[id]=Math.round(size);layout();sizes[id]=Number(node.dataset.size);};
    const wider=dx=>id==='story'||id==='left'?dx:-dx;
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
    const {rects,seams:shown,room,tabs=[],at='',strip,turns:shares=[],rail=false}=tile({vw:globalThis.innerWidth||1440,vh:globalThis.innerHeight||900,open,host,fighting,spread,sizes,...tall,front});
    turns.hidden=!tabs.length;element.classList.toggle('is-railed',rail);top=rail?at:'';behind=new Set([...open].filter(id=>!rects[id]));
    if(tabs.length){
      turns.replaceChildren(...tabs.map(id=>h('button.pl-win-tab',{type:'button',role:'tab','aria-selected':String(id===at),onclick:()=>show(id)},wins.get(id).label,fresh.has(id)?h('i.pl-unread',{'aria-hidden':'true'}):null)));
      Object.assign(turns.style,{left:strip.x+'px',top:strip.y+'px',width:strip.w+'px'});
    }
    for(const win of wins.values()){
      const r=rects[win.id],s=win.element.style;win.element.hidden=!r;if(!r)continue;
      s.left=r.x+'px';s.top=r.y+'px';s.width=r.w+'px';s.height=win.fit?'':r.h+'px';s.maxHeight=win.fit?r.h+'px':'';
    }
    for(const [id,node] of seams){
      const at=shown.find(x=>x.id===id);node.hidden=!at;if(!at)continue;
      Object.assign(node.style,{left:at.x+'px',top:at.y+'px',height:at.h+'px'});node.dataset.size=String(at.size);
    }
    onLayout({map:rects.map||null,story:rects.story||null,room,spread,tabs,rail,shares,at,fresh,shown:new Set(Object.keys(rects))});
  }
  let behind=new Set(),top='';
  function toggle(id,open){
    const win=wins.get(id);if(!win)return;
    // On the rail a second press gives the column back to the story.
    if(top&&top===id&&id!==TALK[0]&&open===undefined)return show(TALK[0]);
    // One that waits behind another is brought up, not closed.
    const up=behind.has(id),was=win.open;win.open=open??(up||!win.open);if(win.open){win.unread=false;if(!win.bare&&(up||!was)){front=id;fresh.delete(id);}}
    persist();onToggle(id,win.open);layout();
  }
  // Something new arrived in a closed window: its toolbar button shows a dot until it is opened. A fight's dice fall all the
  // time and land on the board as well: their tab stays quiet.
  function mark(id){const win=wins.get(id);if(win&&!win.open&&!win.unread){win.unread=true;onToggle(id,false);}else if(behind.has(id)&&!fresh.has(id)&&!(fighting&&id==='events')){fresh.add(id);layout();}}
  const state=id=>{const win=wins.get(id);return {open:!!win?.open,unread:!!win?.unread};};
  // Every window open again, at the page's own shares.
  const moved=()=>Object.keys(sizes).length>0||[...wins.values()].some(w=>!w.transient&&!w.open);
  function reset(){for(const id of Object.keys(sizes))delete sizes[id];for(const w of wins.values())if(!w.transient&&!w.open)toggle(w.id,true);persist();layout();}
  const resized=()=>layout();
  globalThis.addEventListener?.('resize',resized);
  return {element,add,layout,toggle,mark,state,moved,reset,
    fight(on){if(on!==fighting){fighting=on;front='';layout();}},
    spread(on){if(on!==spread){spread=on;layout();}},
    dispose(){globalThis.removeEventListener?.('resize',resized);for(const o of observers)o.disconnect();}};
}
