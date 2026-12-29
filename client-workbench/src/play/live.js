// Hands over the battle map as they are now: this seat's goes out, the others' come in (server: TableLive). Each message is
// the whole hand, so a lost one is put right by the next; nothing is kept, and a hand unheard of for a while is gone.
export const PACE=100,RENEW=5000,FORGET=12000;
const RETRY=[1000,2000,5000,15000,30000];

export function createLive({campaignId,accessToken,onHand,origin=globalThis.location?.origin||'',open=url=>new WebSocket(url),
  now=()=>Date.now(),after=setTimeout,cancel=clearTimeout}){
  let socket=null,wanted=false,ready=false,tries=0,retry=0,timer=0,renew=0,hand=null,sent='',at=-Infinity;
  const heard=new Map();
  function gone(actorId){cancel(heard.get(actorId));heard.delete(actorId);onHand(actorId,null);}
  function push(again=false){
    timer=0;const word=JSON.stringify(hand);
    if(!ready||!hand||!again&&word===sent)return;
    socket.send(word);sent=word;at=now();
    // A plan or a pointer that rests is said again, so that the others do not take it for gone.
    cancel(renew);renew=hand.at||hand.plan?after(()=>push(true),RENEW):0;
  }
  function connect(){
    retry=0;const mine=socket=open(origin.replace(/^http/,'ws')+'/api/v1/campaigns/'+encodeURIComponent(campaignId)+'/table/live');
    mine.onopen=()=>{if(mine!==socket)return;mine.send(JSON.stringify({token:accessToken}));ready=true;sent='';push();};
    mine.onmessage=event=>{
      if(mine!==socket)return;tries=0;
      const {actorId,hand:theirs}=JSON.parse(event.data);if(!theirs)return gone(actorId);
      cancel(heard.get(actorId));heard.set(actorId,after(()=>gone(actorId),FORGET));onHand(actorId,theirs);
    };
    mine.onclose=()=>{if(mine!==socket)return;drop();if(wanted)retry=after(connect,RETRY[Math.min(tries++,RETRY.length-1)]);};
  }
  function drop(){
    const old=socket;socket=null;ready=false;cancel(timer);cancel(renew);cancel(retry);timer=renew=retry=0;
    for(const id of [...heard.keys()])gone(id);
    old?.close();
  }
  return {
    // Only a fight has hands over it.
    on(value){if(value===wanted)return;wanted=value;tries=0;if(value)connect();else{hand=null;drop();}},
    tell(next){hand=next;if(!timer)timer=after(push,Math.max(0,PACE-(now()-at)));},
    dispose(){wanted=false;drop();}
  };
}

const KEY='dicerealm.play.cursors.v1';
let shown=true;try{shown=globalThis.localStorage?.getItem(KEY)!=='off';}catch{/* For this visit only. */}
export const cursorsOn=()=>shown;
export function setCursors(on){shown=on;try{localStorage.setItem(KEY,on?'on':'off');}catch{/* For this visit only. */}}
