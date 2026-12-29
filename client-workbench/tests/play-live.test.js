import test from 'node:test';
import assert from 'node:assert/strict';
import {createLive,PACE,RENEW,FORGET} from '../src/play/live.js';

function table(){
  let clock=0,next=1;const timers=new Map(),sockets=[],heard=[];
  const live=createLive({campaignId:'c1',accessToken:'t',origin:'https://dnd.test',now:()=>clock,
    after:(run,ms=0)=>{timers.set(next,{at:clock+ms,run});return next++;},cancel:id=>timers.delete(id),
    open:url=>{const s={url,sent:[],send:m=>s.sent.push(JSON.parse(m)),close(){s.closed=true;}};sockets.push(s);return s;},
    onHand:(id,hand)=>heard.push([id,hand&&hand.at])});
  const pass=ms=>{const until=clock+ms;for(;;){const due=[...timers].filter(([,t])=>t.at<=until).sort((a,b)=>a[1].at-b[1].at)[0];if(!due)break;clock=due[1].at;timers.delete(due[0]);due[1].run();}clock=until;};
  return {live,sockets,heard,pass};
}
const at=(x,plan=null)=>({map:'m',at:[x,.5],plan});

test('a hand goes out at a steady pace, only when it changed, and is said again while it rests',()=>{
  const {live,sockets,pass}=table();live.on(true);live.on(true);
  const [s]=sockets;assert.equal(sockets.length,1);assert.equal(s.url,'wss://dnd.test/api/v1/campaigns/c1/table/live');
  s.onopen();assert.deepEqual(s.sent,[{token:'t'}]);
  for(let i=1;i<=9;i++){live.tell(at(i/10));pass(PACE/10);}
  pass(PACE);assert.ok(s.sent.length<=4);assert.deepEqual(s.sent.at(-1),at(.9));
  const said=s.sent.length;live.tell(at(.9));pass(PACE);assert.equal(s.sent.length,said);
  pass(RENEW);assert.equal(s.sent.length,said+1);
  live.tell({map:'m',at:null,plan:null});pass(PACE);const quiet=s.sent.length;pass(RENEW*3);assert.equal(s.sent.length,quiet);
});
test('a teammate not heard of for a while, or cut off with the line, is gone; the line is taken up again while the fight lasts',()=>{
  const {live,sockets,heard,pass}=table();live.on(true);const [s]=sockets;s.onopen();
  s.onmessage({data:JSON.stringify({actorId:'b',hand:at(.2)})});pass(FORGET);assert.deepEqual(heard,[['b',[.2,.5]],['b',null]]);
  s.onmessage({data:JSON.stringify({actorId:'b',hand:at(.3)})});s.onclose();assert.deepEqual(heard.at(-1),['b',null]);
  pass(1000);assert.equal(sockets.length,2);live.on(false);assert.ok(sockets[1].closed);sockets[1].onclose();pass(60000);assert.equal(sockets.length,2);
});
