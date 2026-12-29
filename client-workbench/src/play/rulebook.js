// Rulebook text by exact entry id, read once per page for a seat (campaign + token) or for someone
// holding a room's number and password. A server without a rules pack answers with nothing.
import {h} from '../dom.js';

export const ruleId={
  spell:id=>'spell:xphb:'+id,
  equipment:id=>'equipment:xphb:'+({'scholars-pack':'scholar-s-pack','dungeoneers-pack':'dungeoneer-s-pack'}[id]||id),
  condition:name=>'condition:xphb:'+String(name).toLowerCase(),
  feat:id=>'feat:xphb:'+id,class:id=>'class:xphb:'+id,species:id=>'species:xphb:'+id,background:id=>'background:xphb:'+id
};

export function createRulebook({fetchImpl=globalThis.fetch.bind(globalThis),auth}){
  const known=new Map();   // id → entry | null
  let waiting=new Map(),timer=0;
  async function flush(){
    const batch=waiting;waiting=new Map();timer=0;
    const ids=[...batch.keys()];
    let entries=[];
    try{
      // A room that was loaded or restarted takes its timeline on every POST, reads included.
      const {accessToken,timelineId,...where}=auth();
      for(let i=0;i<ids.length;i+=80){
        const response=await fetchImpl('/api/v1/rules/entries',{method:'POST',cache:'no-store',credentials:'omit',
          headers:{'Content-Type':'application/json',...(accessToken?{Authorization:'Bearer '+accessToken}:{}),...(timelineId?{'X-DiceRealm-Timeline':timelineId}:{})},body:JSON.stringify({ids:ids.slice(i,i+80),...where})});
        if(response.ok)entries.push(...(await response.json()).entries);
      }
    }catch{/* No text; the facts the page already has stay. */}
    const found=new Map(entries.map(e=>[e.id,e]));
    for(const [id,resolvers] of batch){known.set(id,found.get(id)||null);resolvers.forEach(resolve=>resolve(known.get(id)));}
  }
  return {
    peek:id=>known.get(id),
    // Requests made in the same moment travel together.
    get(id){
      if(known.has(id))return Promise.resolve(known.get(id));
      return new Promise(resolve=>{
        waiting.set(id,[...(waiting.get(id)||[]),resolve]);
        timer||=setTimeout(flush,30);
      });
    }
  };
}

const inline=text=>{
  const parts=String(text).split(/\*\*([^*\n]+)\*\*/);
  return parts.map((part,i)=>i%2?h('b',{},part):part).filter(part=>part!=='');
};
// The rules pack's light Markdown (headings, lists, tables, bold) as elements; never innerHTML.
export function ruleBody(text){
  const root=h('div.rule-body'),lines=String(text||'').replace(/\r/g,'').replace(/：：/g,'：').split('\n');
  let list=null,table=null,paragraph=null;
  const close=()=>{list=table=paragraph=null;};
  for(const raw of lines){
    const line=raw.trimEnd();
    if(!line.trim()){paragraph=null;if(table)table=null;continue;}
    const heading=/^(#{1,6})\s+(.*)$/.exec(line);
    if(heading){close();root.append(h(heading[1].length<=2?'h4':'h5',{},...inline(heading[2])));continue;}
    if(/^\|.*\|$/.test(line.trim())){
      const cells=line.trim().slice(1,-1).split('|').map(c=>c.trim());
      if(cells.every(c=>/^:?-+:?$/.test(c)))continue;
      if(!table){close();table=h('table');root.append(h('div.rule-table',{},table));table.append(h('tr',{},...cells.map(c=>h('th',{},...inline(c)))));}
      else table.append(h('tr',{},...cells.map(c=>h('td',{},...inline(c)))));
      continue;
    }
    table=null;
    const item=/^\s*[-*]\s+(.*)$/.exec(line);
    if(item){paragraph=null;if(!list){list=h('ul');root.append(list);}list.append(h('li',{},...inline(item[1])));continue;}
    // An indented line continues the list item above it.
    if(list&&/^\s{2,}\S/.test(raw)&&list.lastChild){list.lastChild.append(' ',...inline(line.trim()));continue;}
    list=null;
    // "标签：值" lines at the top of an entry read as facts, one per line.
    if(paragraph&&!/^[^：]{1,12}：/.test(line))paragraph.append(h('br'),...inline(line));
    else{paragraph=h('p',{},...inline(line));root.append(paragraph);}
  }
  return root;
}
