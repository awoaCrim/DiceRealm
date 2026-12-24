// The names worth stopping at in the story — a person, a place, a thing or thread the journal keeps — and what the party
// knows of each, for the card a name shows. Everything here is what the reader's own snapshot already holds, so a name
// never tells more than the journal does.
import {h} from './dom.js';

const bare=name=>String(name||'').replace(/[（(][^）)]*[）)]/g,'').trim();
// One of many (守卫, 一个地精) is part of the scenery, not someone to remember.
export const UNNAMED=/^(?:[一两几这那某]\S?[个名位群]|.*(?:甲|乙|丙|丁|[0-9]+)$)|^(?:信使|守卫|卫兵|士兵|店主|老板|老人|老妇|老头|少年|姑娘|男人|女人|男子|女子|孩子|年轻人|陌生人|醉汉|路人|村民|镇民|强盗|地精|兽人)$/;

export function storyTerms(s){
  const terms=new Map(),memory=s?.worldMemory||[];
  const add=(name,kind,text,facts='')=>{
    name=bare(name);if(name.length<2||name.length>16||name==='陌生的地方'||kind==='person'&&UNNAMED.test(name))return;
    const known=terms.get(name)||{name,kind,facts:'',texts:[]};
    if(facts&&!known.facts)known.facts=facts;
    text=String(text||'').trim();if(text&&!known.texts.some(t=>t.includes(text)||text.includes(t)))known.texts.push(text);
    terms.set(name,known);
  };
  const party=new Set((s?.party?.members||[]).map(m=>m?.character?.name));
  const factions=new Map((s?.world?.factions||[]).map(f=>[f?.id,f?.name]));
  const places=new Map((s?.map?.nodes||[]).map(n=>[n.id,bare(n.title)]));
  for(const n of s?.world?.npcs||[])if(n?.name)add(n.name,'person',n.summary,[factions.get(n.factionId),places.get(n.sceneId)].filter(x=>x&&x!=='陌生的地方').join(' · '));
  for(const n of s?.map?.nodes||[])add(n.title,'place','',n.state==='current'?'就在这里':n.state==='visited'?'去过':'');
  for(const q of s?.world?.quests||[])if(q?.title)add(q.title,'thing',q.summary,q.status==='completed'?'任务 · 已完成':'任务');
  for(const m of memory)if(m?.name)add(m.name,{npc:'person',place:'place'}[m.kind]||'thing',m.summary);
  for(const name of party)terms.delete(name);
  // A person in parts (艾尔玛·巴森) is also met by one part no other name holds.
  for(const term of [...terms.values()])if(term.kind==='person')for(const part of term.name.split('·'))
    if(part.length>1&&!terms.has(part)&&!party.has(part)&&[...terms.keys()].filter(name=>name.split('·').includes(part)).length===1)terms.set(part,{...term,said:part});
  return [...terms.entries()].map(([word,term])=>({...term,word})).sort((a,b)=>b.word.length-a.word.length);
}
export const termCard=term=>[h('p.pop-title',{},term.name),term.facts?h('p.pop-facts',{},term.facts):null,...term.texts.map(t=>h('p.pl-hc-text',{},t))].filter(Boolean);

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
