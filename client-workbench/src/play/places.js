// Known places (snapshot.map, the server's own list): where the party is, where the routes from here
// lead, and the places found but not reachable from here, each with the server's own note. Going is the
// host's: players only read the names; the DM workbench passes onTravel and gets a 前往 on each reachable place,
// and only it hears which routes are open or blocked. It opens from a button at the top of the table, with or
// without a map. Never in a fight.
import {h} from '../dom.js';
import {glyph} from '../glyphs.js';

const RANKS=['current','travel','visited','discovered'];

// The first place on the way to a place no route from here reaches: the shortest walk over the known
// roads (map.edges, either way) from where the party stands, cut at the last place it can go to now.
export function firstStop(map,travel,to){
  const here=(map?.nodes||[]).find(n=>n.state==='current')?.id;if(!here||here===to)return null;
  const next=new Map();
  for(const e of map.edges||[]){for(const [a,b] of [[e.from,e.to],[e.to,e.from]]){if(!next.has(a))next.set(a,[]);next.get(a).push(b);}}
  // Breadth-first with parents.
  const parent=new Map([[here,'']]),order=[here];
  for(let i=0;i<order.length&&!parent.has(to);i++)for(const b of next.get(order[i])||[])if(!parent.has(b)){parent.set(b,order[i]);order.push(b);}
  if(!parent.has(to))return null;
  const path=[];for(let at=to;at&&at!==here;at=parent.get(at))path.unshift(at);
  const stop=[...path].reverse().find(id=>travel.get(id)?.available);
  const node=stop&&map.nodes.find(n=>n.id===stop);
  return node?{id:stop,title:node.title,go:travel.get(stop)}:null;
}
// How many roads away each known place is from where the party stands.
function steps(map){
  const here=(map?.nodes||[]).find(n=>n.state==='current')?.id,far=new Map(here?[[here,0]]:[]);
  for(const [at,n] of far)for(const e of map.edges||[])for(const [a,b] of [[e.from,e.to],[e.to,e.from]])if(a===at&&!far.has(b))far.set(b,n+1);
  return id=>far.get(id)??Infinity;
}
// Here first, then the places a route reaches, then the rest; within a rank, the nearest first.
// A place out of reach names the first stop on the way there (`via`), as a button.
export function placeRows(map,travel){
  const away=steps(map);
  return (map?.nodes||[]).map(n=>{
    const go=n.state==='current'?null:travel.get(n.id)||null;
    const rank=n.state==='current'?'current':go?'travel':n.state==='visited'?'visited':'discovered';
    // Where the party stands, and where it has been, shows in the row's colour; only a blocked route explains itself.
    return {id:n.id,title:n.title,note:go&&!go.available?'暂不能前往：'+go.reason:'',rank,go,via:rank==='current'||go?.available?null:firstStop(map,travel,n.id)};
  }).sort((a,b)=>(travel.size?RANKS.indexOf(a.rank)-RANKS.indexOf(b.rank):0)||(away(a.id)===away(b.id)?0:away(a.id)-away(b.id)));
}

// `onSay`: a player's way to go somewhere — the words are put in the input; going stays the host's.
export function createPlaces(slot,{onTravel=null,onSay=null}={}){
  let rows=[],shown=false,open=false,drawn='';
  const toggle=h('button.pl-entry.pl-places-toggle',{type:'button',hidden:true,'aria-expanded':'false'},glyph('sign'),h('span.pl-entry-label',{},'地点'));
  // In the top layer: the toolbar folds up and cuts off whatever hangs out of it. The browser closes it on Esc or a click elsewhere.
  const panel=h('section.pl-places',{popover:'auto','aria-label':'地点'});
  toggle.popoverTargetElement=panel;
  // The Esc that closes it is not for the page too.
  const onKey=event=>{if(event.key==='Escape')event.stopImmediatePropagation();};
  panel.addEventListener('beforetoggle',event=>{
    open=event.newState==='open';toggle.setAttribute('aria-expanded',String(open));
    document[open?'addEventListener':'removeEventListener']('keydown',onKey,true);if(!open)return;
    draw();const box=toggle.getBoundingClientRect();
    panel.style.left=Math.round(Math.max(12,Math.min(box.left,innerWidth-12-Math.min(360,innerWidth-24))))+'px';panel.style.top=Math.round(box.bottom+16)+'px';
  });
  const close=()=>{if(open)panel.hidePopover?.();};
  // The list scrolls and takes its own clicks; the map under it neither pans nor zooms.
  for(const node of [toggle,panel])for(const type of ['pointerdown','wheel'])node.addEventListener(type,e=>e.stopPropagation(),{passive:true});
  slot.append(toggle,panel);

  // show: whether the corner button is offered at all (not in a fight, not while the map loads).
  function update(map,travel,show){
    rows=placeRows(map,travel);
    shown=show;if(!shown||!rows.length)close();
    draw();
  }
  function draw(){
    const key=JSON.stringify([rows,shown,open]);
    if(key===drawn)return;
    drawn=key;
    toggle.hidden=!shown||!rows.length;
    panel.replaceChildren(
      h('ul.pl-places-list',{},...rows.map(r=>h('li.pl-loc',{'data-rank':r.rank},
        h('div',{},h('p.pl-loc-name',{},r.title),onTravel&&r.note&&!r.go?.available?h('p.pl-loc-note',{},r.note):null),
        r.go?.available?go(onTravel?'前往':'提议前往',r.title,r.go):r.via?go((onTravel?'先去':'提议先去')+r.via.title,r.via.title,r.via.go):null))));
  }
  function go(label,title,option){
    if(!onTravel&&!onSay)return null;
    return h('button.btn.btn-sm.pl-loc-go',{type:'button',onclick:()=>{close();if(onTravel)onTravel(option);else onSay('前往'+title);}},label);
  }
  return {update};
}
