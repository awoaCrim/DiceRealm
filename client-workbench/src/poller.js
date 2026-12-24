// One read at a time on a fixed interval. A background tab skips its turn and resumes within one
// interval of becoming visible. step(alive) does one read and returns true to keep polling, 'away' to try again
// in a moment (the server is out of reach, or restarting); false pauses until poll() is called again (the
// caller's retry). Disposing the mount stops it.
const AWAY_MS=2500;
// Out of reach for now, rather than a refusal that would only repeat.
export const isAway=error=>!error?.status||error.status>=500||error.status===429||error.status===408;
export function createPoller(mount,step,{schedule=setTimeout,cancel=clearTimeout,delay}){
  let disposed=false,loading=false,timer=null;
  const alive=()=>!disposed;
  function later(wait=delay){if(!disposed)timer=schedule(()=>{timer=null;if(globalThis.document?.hidden)later(wait);else poll();},wait);}
  async function poll(){
    if(disposed||loading)return;
    if(timer!=null){cancel(timer);timer=null;}
    loading=true;
    try{const next=await step(alive);if(next&&!disposed)later(next==='away'?Math.max(delay,AWAY_MS):delay);}
    finally{loading=false;}
  }
  mount.addEventListener('dispose',()=>{disposed=true;if(timer!=null)cancel(timer);},{once:true});
  return {poll,later};
}
