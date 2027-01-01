// What the campaign currently knows, one kind to a page: the tasks, the people, the places, clues and deeds. What the
// adventure itself says (its quests, its people and factions) opens the page of its kind; what the host recorded along the
// way follows.
import {h} from './dom.js';
import {briefRows} from './brief.js';
import {goals,questStatusLabels,sceneLabel} from './tasking.js';
import {worldMemoryCard} from './world-memory.js';
import {createDialogHost} from './workspace-dialog.js';

const record=(face,name,label,...rest)=>h('article.world-record'+(face?'.has-face':''),{},face?h('span.world-record-face',{'aria-hidden':'true'},face):null,
  h('header.world-record-head',{},h('h4.world-record-name',{},name),label?h('span.world-record-status',{},label):null),...rest);

// Tasks in hand stand open with what is left of them; one that is over is a line.
function questRecords(snapshot,said){
  const quests=goals(snapshot).filter(q=>said(q.title,q.summary,...q.objectives.map(o=>o.text))),over=quests.filter(q=>q.status&&q.status!=='active');
  // What the party was told before it set out comes before the tasks.
  const brief=(snapshot.opening?.brief||[]).filter(b=>said(b.label,b.text));
  // What the adventure noted at the start about the same errand is in the brief already, until the story changes it.
  const told=!!snapshot.opening?.brief?.length;
  return {covers:entry=>told&&entry.source==='preparation'&&entry.revision===1,first:[...brief.length?[record(null,snapshot.opening.adventure||'委托','',briefRows(brief))]:[],...quests.filter(q=>!over.includes(q)).map(q=>record(null,q.title,'',
      q.summary?h('p.world-record-summary',{},q.summary):null,
      q.objectives.length?h('ul.obj-list',{},...q.objectives.map(o=>h('li',{class:o.complete?'done':''},o.text))):null))],
    last:over.length?h('section.world-over',{},h('h4.sheet-group',{},'已了结'),h('ul.world-over-list',{},...over.map(q=>h('li',{},q.title,h('small',{},questStatusLabels[q.status]||q.status))))):null};
}
function peopleRecords(snapshot,said,face){
  // Whoever the story has written about since has that record, with this same face; not two entries for one person.
  const written=new Set((snapshot.worldMemory||[]).filter(m=>m.kind==='npc').map(m=>m.name));
  const factions=(snapshot.world?.factions||[]).filter(Boolean),shown=factions.filter(f=>said(f.name));
  return {first:(snapshot.world?.npcs||[]).filter(n=>n&&!written.has(n.name)&&said(n.name,n.knownAs,n.summary)).map(n=>record(face(n),n.name,n.met?'':'还没见过',
      n.summary?h('p.world-record-summary',{},n.summary):null,
      h('p.world-record-scene',{},[n.knownAs?'称呼 '+n.knownAs:'',sceneLabel(snapshot,n.sceneId),factions.find(f=>f.id===n.factionId)?.name||''].filter(Boolean).join(' · ')))),
    last:shown.length?h('section.world-over',{},h('h4.sheet-group',{},'阵营好感'),h('ul.world-over-list',{},...shown.map(f=>h('li',{},f.name,h('small',{},String(f.score??0)))))):null};
}

// Where the party has been, in the order they came there; what the host wrote about a place stands in its own record.
function placeRecords(snapshot,said){
  const written=(snapshot.worldMemory||[]).filter(m=>m.kind==='place'),nodes=new Map((snapshot.map?.nodes||[]).map(n=>[n.id,n]));
  return {first:(snapshot.visitedScenes||[]).map(id=>nodes.get(id)).filter(n=>n&&!written.some(m=>m.sceneId===n.id||m.name===n.title)&&said(n.title))
    .map(n=>record(null,n.title,n.state==='current'?'在这里':''))};
}

// Shown inside a titled window (the player's journal, the host's world record), so it has no page head.
// ctx.face(person): the picture of somebody the adventure knows, or null.
export function renderWorld(mount,ctx,kind='quest'){
  let disposed=false;
  mount.addEventListener('dispose',()=>{disposed=true;},{once:true});
  const lead=(kind,query)=>{
    const said=(...texts)=>!query||texts.some(text=>String(text||'').includes(query));
    return kind==='quest'?questRecords(ctx.snapshot,said):kind==='npc'?peopleRecords(ctx.snapshot,said,ctx.face||(()=>null))
      :kind==='place'?placeRecords(ctx.snapshot,said):{};
  };
  mount.append(worldMemoryCard(ctx,()=>disposed,{dialogs:createDialogHost(mount),selectedKind:kind,lead}));
}
