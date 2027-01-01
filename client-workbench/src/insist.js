// Asks again, a little later each time, while `lost` says the answer never came. Only for what may safely be asked twice:
// a read, or a command that carries its own request id.
export async function insist(ask,{lost=()=>true,waits=[400,1500,4000],pause=ms=>new Promise(done=>setTimeout(done,ms))}={}){
  for(let i=0;;i++)try{return await ask();}catch(error){if(i>=waits.length||!lost(error))throw error;await pause(waits[i]);}
}
// The server gave no answer at all (it is starting, or the line dropped): worth asking again before anybody is told.
export const unreached=error=>!error.status;
