// The host's own controls on the player page, for whoever runs the room and plays in it too: saving and loading, moving on,
// resting, and going on past a player who does not answer. Each is a host command sent with the host's sign-in; the seat
// keeps playing with its own, and neither sees what the other may not (docs/adventure-sessions.md).
import {h} from '../dom.js';
import {newUuid} from '../api.js';
import {timelineOf} from '../campaign-state.js';
import {renderSaves} from '../game-saves.js';
import {renderPartyRest} from '../host-commands.js';
import {offeredChoices} from './combat.js';

// Whom the table waits on, by the seats' own states (adventure board): any but this seat may be moved past.
export function waitedOn(s,seats=[]){
  const me=s.party?.selfActorId,ids=new Set(seats.filter(x=>x.state!=='host'&&!x.done).map(x=>x.actorId));
  return (s.party?.members||[]).filter(m=>m?.role==='player'&&!m.revoked&&m.character&&m.id!==me&&ids.has(m.id)).map(m=>({id:m.id,name:m.character.name}));
}
export function createHostControls({api,connection,snapshot,seats,timeline,dialogs,refresh,report}){
  if(!connection.hostToken)return null;
  const own={...connection,accessToken:connection.hostToken};
  const ask=(endpoint,payload)=>api.request(endpoint,own,payload,{timelineId:timeline()});
  async function run(endpoint,payload){
    try{await ask(endpoint,{requestId:newUuid(),...payload});}catch(error){report(error);}
    await refresh();
  }
  // The pages shared with the workbench read the host's own snapshot.
  async function open(title,render,wide){
    let view;try{view=await api.request('snapshot',own);}catch(error){report(error);return;}
    const ctx={get snapshot(){return view;},read:ask,hasPending:()=>false,report,
      submit:async(endpoint,payload)=>{
        const at=timelineOf(view),result=await ask(endpoint,payload);if(result?.snapshot)view=result.snapshot;void refresh();
        // Loaded or restarted: another game is on the table, and that is where to look.
        if(timelineOf(view)!==at)dialogs.close();
        return result;
      }};
    dialogs.open({title,wide,render:render(ctx)});
  }
  const row=(label,run)=>h('button.btn.btn-sm',{type:'button',onclick:run},label);
  const saves=()=>void open('存档',ctx=>({body})=>renderSaves(body,ctx),true);
  return Object.assign(()=>{
    const s=snapshot(),fight=s.combat?.status==='active';
    const ways=fight||s.archived?[]:offeredChoices(s,a=>a.kind==='travel').filter(o=>o.available!==false&&!o.target.startsWith('beyond:'));
    // What is always there keeps its place; whom to go on past comes and goes below it.
    return [row('存档',saves),
      fight?null:row('休整',()=>void open('全队休整',renderPartyRest,false)),
      ...waitedOn(s,seats()).map(m=>row('跳过'+m.name,()=>void run('party/skip',{actorId:m.id}))),
      ...ways.map(o=>row('前往'+(o.details?.targetLabel||o.label),()=>void run('party/travel',{expectedVersion:s.version,target:o.target})))].filter(Boolean);
  },{saves});
}
