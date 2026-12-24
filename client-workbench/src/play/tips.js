// A first game's guide (spec/frontend/visual-game.md): one bubble at a time beside what it explains —
// where to say what the character does, the map, and in a fight how to attack and end the turn. Each
// shows once on this browser; 「知道了」 or doing the thing puts it away.
import {h} from '../dom.js';

const KEY='dicerealm.play.tips.v1';

export function createTips(storage,{onDone=()=>{}}={}){
  let seen;
  try{seen=new Set(JSON.parse(storage.getItem(KEY)||'[]'));}catch{seen=new Set();}
  const text=h('p.pl-tip-text'),step=h('span.pl-tip-step');
  const element=h('div.pl-tip',{hidden:true,role:'status'},text,h('div.pl-tip-foot',{},step,h('button.pl-tip-ok',{type:'button',onclick:()=>done(current)},'知道了')));
  let current='',anchor=null,side='';
  const save=()=>{try{storage.setItem(KEY,JSON.stringify([...seen]));}catch{/* Shown again next time. */}};
  // Above the anchor, centred or ('start') lined up with its left edge, when there is room, else below;
  // kept inside the window.
  function place(){
    if(!anchor?.isConnected){element.hidden=true;return;}
    const box=anchor.getBoundingClientRect(),w=element.offsetWidth,hgt=element.offsetHeight;
    if(!box.width&&!box.height){element.hidden=true;return;}
    const left=side==='start'?box.left:box.left+box.width/2-w/2;
    element.style.left=Math.round(Math.max(16,Math.min(left,innerWidth-16-w)))+'px';
    element.style.top=Math.round(box.top-12-hgt>=16?box.top-12-hgt:Math.min(box.bottom+12,innerHeight-16-hgt))+'px';
  }
  // `steps`: [id, anchor element or null, text, number, side] in order; the first not yet seen with an anchor on screen shows.
  function update(steps){
    const next=steps.find(([id,node])=>!seen.has(id)&&node?.isConnected&&node.getClientRects().length);
    if(!next){current='';anchor=null;element.hidden=true;return;}
    const [id,node,words,n,where='']=next;side=where;
    if(id!==current){current=id;text.textContent=words;step.textContent=n?n+' / 3':'';}
    anchor=node;element.hidden=false;place();
  }
  function done(id){if(!id||seen.has(id))return;seen.add(id);save();if(id===current){current='';anchor=null;element.hidden=true;onDone();}}
  addEventListener('resize',place);
  element.addEventListener('dispose',()=>removeEventListener('resize',place),{once:true});
  return {element,update,done,seen:id=>seen.has(id)};
}
