// What the campaign currently knows: where the party is, quests, people, factions, and the
// places/people/clues the system recorded during play.
// Organized into catalog/tabs + details to reuse existing on-demand reading.
import {h,card,kv} from './dom.js';
import {goals,questStatusLabels,sceneLabel} from './tasking.js';
import {worldMemoryCard,worldKindOrder} from './world-memory.js';
import {createDialogHost} from './workspace-dialog.js';

function questsCard(snapshot){
  const quests=goals(snapshot);
  return card('任务','',quests.length?h('ul.goal-list',{},...quests.map(q=>h('li',{},
    h('h4',{},q.title,q.status?h('span.tag',{},questStatusLabels[q.status]||q.status):null),
    q.summary?h('p.small',{},q.summary):null,
    q.objectives.length?h('ul.obj-list',{},...q.objectives.map(o=>h('li',{class:o.complete?'done':''},(o.complete?'✓ ':'○ ')+o.text))):null)))
    :h('p.small.muted',{},'还没有任务'));
}

function peopleCard(snapshot){
  const npcs=(snapshot.world?.npcs||[]).filter(Boolean),factions=(snapshot.world?.factions||[]).filter(Boolean);
  const faction=id=>factions.find(f=>f.id===id)?.name||'';
  return card('人物与阵营','',
    npcs.length?h('ul.plain.people-list',{},...npcs.map(n=>h('li',{},h('strong',{},n.name),
      h('span.small.muted',{},`${n.knownAs?' · 称呼 '+n.knownAs:''} · ${sceneLabel(snapshot,n.sceneId)}${faction(n.factionId)?' · '+faction(n.factionId):''} · ${n.met?'已见过':'尚未见过'}`),
      n.summary?h('p.small',{},n.summary):null))):h('p.small.muted',{},'还没有人物'),
    factions.length?h('div',{},h('h4',{},'阵营好感'),kv(factions.map(f=>[f.name,String(f.score??0)]))):null);
}

// Shown inside a titled window (the player's journal, the host's world record), so it has no page head.
// One page: the adventure's quests and people, then what the host recorded along the way (when there is any).
export function renderWorld(mount,ctx){
  let disposed=false;
  mount.addEventListener('dispose',()=>{disposed=true;},{once:true});
  const snapshot=ctx.snapshot,dialogs=createDialogHost(mount);
  const recorded=(snapshot.worldMemoryPaging?.total??(snapshot.worldMemory||[]).length)>0||!!snapshot.party?.isHost;
  mount.append(h('div.view',{},
    h('div.world-grid',{},questsCard(snapshot),peopleCard(snapshot)),
    recorded?h('section.world-recorded',{'aria-label':'记录'},h('h3',{},'记录'),worldMemoryCard(ctx,()=>disposed,{dialogs,
      selectedKind:worldKindOrder.find(kind=>(snapshot.worldMemory||[]).some(m=>m.kind===kind))})):null));
}
