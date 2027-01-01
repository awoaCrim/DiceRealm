// Something held down for a moment (a finger on a piece, on the map, on a line of the bag). A ring fills under the finger while it
// waits, so that whoever holds it sees that holding leads somewhere; where the device can, it taps back once it has.
import {h,svgNode} from '../dom.js';

export const HELD_MS=450;
const SEEN_MS=130;
// done is called when it was held still that long; what comes back lets go of it earlier. slack: how far it may slip.
export function hold(event,done,{slack=10}={}){
  const doc=globalThis.document,from=[event.clientX,event.clientY],id=event.pointerId,finger=event.pointerType==='touch';
  let ring=null;
  const seen=finger?setTimeout(()=>{
    ring=h('div.pl-holding',{popover:'manual','aria-hidden':'true'},svgNode('svg',{viewBox:'0 0 96 96',width:96,height:96}));
    ring.firstChild.append(svgNode('circle',{cx:48,cy:48,r:44,pathLength:1}));
    Object.assign(ring.style,{left:from[0]-48+'px',top:from[1]-48+'px'});doc.body.append(ring);ring.showPopover?.();
  },SEEN_MS):0;
  const wait=setTimeout(()=>{end();if(finger)globalThis.navigator?.vibrate?.(12);done();},HELD_MS);
  const mine=e=>e.pointerId===undefined||e.pointerId===id;
  const move=e=>{if(mine(e)&&Math.hypot(e.clientX-from[0],e.clientY-from[1])>slack)end();},up=e=>{if(mine(e))end();};
  function end(){
    clearTimeout(wait);clearTimeout(seen);ring?.remove();ring=null;
    doc.removeEventListener('pointermove',move,true);doc.removeEventListener('pointerup',up,true);doc.removeEventListener('pointercancel',up,true);
  }
  doc.addEventListener('pointermove',move,true);doc.addEventListener('pointerup',up,true);doc.addEventListener('pointercancel',up,true);
  return end;
}
