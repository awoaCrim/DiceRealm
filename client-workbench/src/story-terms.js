// The names worth stopping at in the story — a person, a place, a thing or thread the journal keeps — and what the party
// knows of each, for the card a name shows. Everything here is what the reader's own snapshot already holds, so a name
// never tells more than the journal does.
import {h} from './dom.js';

const bare=name=>String(name||'').replace(/[（(][^）)]*[）)]/g,'').trim();

// `portrait(person)`: their picture, for whoever has one.
export function storyTerms(s,portrait=()=>null){
  const terms=new Map(),memory=s?.worldMemory||[];
  const add=(name,kind,text,facts='',person=null)=>{
    name=bare(name);if(name.length<2||name.length>16)return;
    const known=terms.get(name)||{name,kind,facts:'',texts:[],picture:null};
    if(person?.portrait)known.picture??=()=>portrait(person);
    if(facts&&!known.facts)known.facts=facts;
    text=String(text||'').trim();if(text&&!known.texts.some(t=>t.includes(text)||text.includes(t)))known.texts.push(text);
    terms.set(name,known);
  };
  const party=new Set((s?.party?.members||[]).map(m=>m?.character?.name));
  const factions=new Map((s?.world?.factions||[]).map(f=>[f?.id,f?.name]));
  // A place nobody has a name for yet is no name.
  const nodes=(s?.map?.nodes||[]).filter(n=>!n.unnamed),places=new Map(nodes.map(n=>[n.id,bare(n.title)]));
  for(const n of s?.world?.npcs||[])if(n?.name)add(n.name,'person',n.summary,[factions.get(n.factionId),places.get(n.sceneId)].filter(Boolean).join(' · '),n);
  for(const f of s?.world?.faces||[])add(f.name,'person','',f.kind,f);
  for(const n of nodes)add(n.title,'place','');
  for(const q of s?.world?.quests||[])if(q?.title)add(q.title,'quest',q.summary,q.status==='completed'?'任务 · 已完成':'任务');
  // Someone the host recorded without a name of their own (守卫, 铁匠) is part of the scenery, not someone to remember.
  for(const m of memory)if(m?.name&&(m.kind!=='npc'||m.named))add(m.name,{npc:'person',place:'place',quest:'quest'}[m.kind]||'thing',m.summary);
  // What the party came by in the story, or that has magic in it; the plain gear anybody carries is no name.
  for(const item of (s?.party?.members||[]).flatMap(m=>m?.character?.inventory||[]))
    if(item.magic||item.id?.startsWith('story-item:'))add(item.name,'thing',item.magic?.text);
  for(const name of party)terms.delete(name);
  // What a person is called for short (巴森 for 艾尔玛·巴森), as the adventure has it.
  for(const n of s?.world?.npcs||[])for(const short of n?.shortNames||[]){const term=terms.get(bare(n.name));if(term&&!terms.has(short)&&!party.has(short))terms.set(short,term);}
  // Whoever is in the fight is on the map too: the name lights the piece (units.js).
  const fighting=new Map((s?.combat?.status==='active'?s.combat.units||[]:[]).filter(u=>!party.has(u.name)).map(u=>[bare(u.name),u.id]));
  for(const name of fighting.keys())if(!terms.has(name))add(name,'person','');
  return [...terms.entries()].map(([word,term])=>({...term,word,unit:fighting.get(term.name)||null})).sort((a,b)=>b.word.length-a.word.length);
}
// Only a name with something known about it has a card.
export const termCard=term=>!term.facts&&!term.texts.length&&!term.picture?[]:[h('div.term-head',{},term.picture?.(),h('div',{},h('p.pop-title',{},term.name),term.facts?h('p.pop-facts',{},term.facts):null)),...term.texts.map(t=>h('p.pl-hc-text',{},t))];

// A stretch of text cut at the names it holds; each name once in a paragraph (`told`).
export function termParts(text,terms,told){
  const out=[];let rest=String(text);
  while(rest){
    let at=-1,hit=null;
    for(const term of terms){
      if(told.has(term.name))continue;
      const i=rest.indexOf(term.word);if(i>=0&&(at<0||i<at)){at=i;hit=term;}
    }
    if(!hit)break;
    if(at)out.push({text:rest.slice(0,at)});
    out.push({text:hit.word,term:hit});told.add(hit.name);rest=rest.slice(at+hit.word.length);
  }
  if(rest)out.push({text:rest});
  return out;
}
