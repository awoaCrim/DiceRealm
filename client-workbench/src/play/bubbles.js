// What a teammate says or does for this seat, shown at their portrait: over their token on the map, beside their face in the
// party's list, or under it in the turn order, wherever they are in sight. Three kinds, told apart at a glance and never taken
// for the story's lines: words (say), something meant for this seat (nudge: a gift, a bell), and somebody the table waits for (wait).
import {h} from '../dom.js';
import {glyph} from '../glyphs.js';
import {icon} from '../icons.js';
import {createSkip} from './skip.js';

const GAP=12,EDGE=8,SLOW=20,AGAIN=20000;
const lasted=s=>s<60?s+' 秒':Math.floor(s/60)+' 分 '+String(s%60).padStart(2,'0')+' 秒';

const WIDE=320,TIP=4,HALF=8,LIFT=160;
const SIDES=['over','under','beside','before'];
const shared=(a,b)=>Math.max(0,Math.min(a.x+a.w,b.x+b.w)-Math.max(a.x,b.x))*Math.max(0,Math.min(a.y+a.h,b.y+b.h)-Math.max(a.y,b.y));
const rectOf=node=>{const r=node.getBoundingClientRect();return {x:r.left,y:r.top,w:r.width,h:r.height};};
const within=(value,low,high)=>Math.max(low,Math.min(value,Math.max(low,high)));

// Where a bubble of w by tall goes for the portrait at `face`: {side, x, y, tail, reach}, tail being where along the bubble its
// tail leaves it and reach how long that is. It stays inside `area` and hides as little as it can of `others` (portraits) and
// `taken` (bubbles already placed), standing further off with a longer tail when that is what it takes. sides: those it may
// stand on. away: the portrait lies outside the area, and the bubble waits at the edge nearest to it, pointing there.
// last: where it stood, kept unless another place is clearly better.
export function spot({face,w,tall,area,others=[],taken=[],sides=SIDES,away=false,last=''}){
  let from=face;
  if(away){
    const cx=face.x+face.w/2,cy=face.y+face.h/2,px=within(cx,area.x,area.x+area.w),py=within(cy,area.y,area.y+area.h);
    from={x:px,y:py,w:0,h:0};sides=[Math.abs(cx-px)>=Math.abs(cy-py)?cx<px?'beside':'before':cy<py?'under':'over'];
  }
  const midX=from.x+from.w/2,midY=from.y+from.h/2,options=[],all=[...others,...taken];
  const add=(side,x,y,off)=>{
    const flat=side==='over'||side==='under';
    x=flat||away?within(x,area.x+EDGE,area.x+area.w-EDGE-w):x;y=!flat||away?within(y,area.y+EDGE,area.y+area.h-EDGE-tall):y;
    const box={x,y,w,h:tall},reach=side==='over'?from.y-y-tall:side==='under'?y-from.y-from.h:side==='beside'?x-from.x-from.w:from.x-x-w,key=side+Math.sign(off)*Math.round(Math.abs(off)/8);
    // The tail, as it runs from the bubble to the face: across somebody else's it would be theirs.
    const tailBox=flat?{x:midX-HALF,y:side==='over'?y+tall:from.y+from.h,w:2*HALF,h:Math.max(0,reach)}:{x:side==='beside'?from.x+from.w:x+w,y:midY-HALF,w:Math.max(0,reach),h:2*HALF};
    // Off the edge counts as much as over somebody's face; talking over another bubble counts for more; distance for a little.
    options.push({side,x,y,key,reach:Math.max(HALF,reach-TIP),cost:w*tall-shared(box,area)+others.reduce((n,r)=>n+shared(box,r),0)+taken.reduce((n,r)=>n+3*shared(box,r),0)+Math.abs(off)*(away?4:12)+8*others.reduce((n,r)=>n+shared(tailBox,r),0)-(key===last?300:0)});
  };
  for(const side of sides){
    if(side==='over'||side==='under'){
      const up=side==='over',y=up?from.y-GAP-tall:from.y+from.h+GAP;
      for(const x of [midX-w/2,midX-w+24,midX-24])for(const at of [y,...all.map(r=>up?r.y-4-tall:r.y+r.h+4)]){
        const off=up?y-at:at-y;if(off>=0&&off<=LIFT)add(side,x,at,off+(x===midX-w/2?0:1));
      }
    }else{
      const x=side==='beside'?from.x+from.w+GAP:from.x-GAP-w,y=midY-tall/2;
      // Beside a face it stays level with it, as far as the tail can still leave it; at the edge it may slide along.
      for(const at of [y,...all.flatMap(r=>[r.y-4-tall,r.y+r.h+4])])if(Math.abs(at-y)<=(away?area.h:Math.max(0,tall/2-16)))add(side,x,at,Math.abs(at-y));
    }
  }
  const {side,x,y,key,reach}=options.reduce((best,next)=>next.cost<best.cost-1?next:best),flat=side==='over'||side==='under';
  return {side,x,y,key,reach,tail:Math.round(within((flat?midX-x:midY-y),flat?16:14,(flat?w-16:tall-14)))};
}

// portrait(actorId): {node, side, list, away} of the portrait, or null when it is nowhere on show. side is where its bubble goes
// (beside, under), left out on the map, where it goes wherever it hides nobody; list: the window a bubble beside it keeps to;
// away: on the map, but out of the part of it in sight. crowd(): the nodes not to be hidden there; room(): the part of the map
// nothing lies over. face(actorId): a small picture, for a bubble whose portrait is away; onFind(actorId): shows where they are.
export function createBubbles({portrait,crowd=()=>[],room=()=>null,face=()=>null,onFind=()=>{},onCall=()=>{},onSkip=()=>{},self=()=>''}){
  const element=h('div.pl-bubbles',{role:'status','aria-live':'polite'}),live=new Map(),waits=new Map();let frame=0;
  function gone(id){const b=live.get(id);if(!b)return;clearTimeout(b.timer);b.node.remove();live.delete(id);}
  function place(){
    frame=0;const taken=[];let others=null;
    for(const [id,entry] of [...live,...waits]){
      const {node}=entry,at=entry===waits.get(id)&&live.has(id)?null:portrait(id);node.hidden=!at;if(!at)continue;
      const page={x:0,y:0,w:innerWidth,h:innerHeight},from=rectOf(at.node),list=at.list&&rectOf(at.list),area=!at.side&&room()||(list?{...page,w:list.x+list.w+EDGE}:page);
      if(at.away&&!entry.who)node.prepend(entry.who=h('button.pl-bubble-who',{type:'button','aria-label':'看向'+(at.name||'队友'),onclick:()=>onFind(id)},face(id)||icon('user')));
      node.classList.toggle('is-away',!!at.away);
      node.style.maxWidth=Math.round(Math.min(WIDE,at.side==='beside'?area.x+area.w-EDGE-from.x-from.w-GAP:area.w-2*EDGE))+'px';
      others??=crowd().map(rectOf);
      const w=node.offsetWidth,tall=node.offsetHeight,{side,x,y,key,reach,tail}=spot({face:from,w,tall,area,others:at.side?[]:others,taken,...(at.side?{sides:[at.side]}:{}),away:!!at.away,last:entry.last});
      entry.last=key;taken.push({x,y,w,h:tall});
      node.dataset.side=side;node.style.left=Math.round(x)+'px';node.style.top=Math.round(y)+'px';
      node.style.setProperty('--tail',tail+'px');node.style.setProperty('--reach',Math.round(reach)+'px');
    }
    if(live.size||waits.size)frame=requestAnimationFrame(place);
  }
  const start=()=>{if(!frame)place();};
  // sign: marks a nudge. told: about them, not said by them (they have dropped out). act: {label, run} offered with the words. False when the teammate is nowhere in sight: it has to be
  // told another way.
  function say(id,text,{sign='',told=false,act=null,ms=0}={}){
    const at=text&&portrait(id);if(!at)return false;
    gone(id);
    const entry={},rest=()=>{clearTimeout(entry.timer);entry.timer=setTimeout(()=>gone(id),ms||Math.min(12000,4000+text.length*90));};
    entry.node=h('div.pl-bubble',{'data-kind':sign?'nudge':told?'told':'say',onpointerenter:()=>clearTimeout(entry.timer),onpointerleave:rest},sign?glyph(sign):null,told?null:h('b.sr-only',{},(at.name||'队友')+'：'),h('span',{},text),
      act?h('button',{type:'button',onclick:()=>{gone(id);act.run();}},act.label):null);
    live.set(id,entry);element.append(entry.node);rest();start();
    return true;
  }
  // Whom the table waits for: [{id, name, owes, since, skip}]. How long shows once it is long, and then their page can be rung.
  function wait(list){
    const ids=new Set(list.map(w=>w.id));
    for(const [id,w] of waits)if(!ids.has(id)){w.node.remove();waits.delete(id);}
    for(const {id,name,owes,since,skip} of list){
      let w=waits.get(id);
      if(!w){
        const label=h('span'),clock=h('small'),call=h('button',{type:'button',hidden:true,'aria-label':'提醒'+name,'data-hint':'提醒'+name,
          onclick:()=>{onCall([id]);call.disabled=true;setTimeout(()=>{call.disabled=false;},AGAIN);}},icon('bell'));
        const past=createSkip(onSkip);
        w={label,clock,call,past,node:h('div.pl-bubble',{'data-kind':'wait','aria-label':name+'在想'},h('i'),h('i'),h('i'),label,clock,call,past.button),since:Date.now()};
        waits.set(id,w);element.append(w.node);
      }
      if(since)w.since=Date.parse(since);
      w.label.textContent=owes||'';w.past.update(skip,self());
    }
    tick();if(waits.size)start();
  }
  function tick(){for(const w of waits.values()){const s=Math.floor((Date.now()-w.since)/1000);w.clock.textContent=s<SLOW?'':lasted(s);w.call.hidden=s<SLOW;w.past.tick();}}
  const clocks=setInterval(tick,1000);
  return {element,say,wait,dispose(){clearInterval(clocks);cancelAnimationFrame(frame);for(const id of [...live.keys()])gone(id);waits.clear();}};
}
