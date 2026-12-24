import {h} from './dom.js';
import {termParts} from './story-terms.js';

// Only matched quotations get presentation. All input is appended as text nodes;
// even HTML-looking dialogue remains literal. Joining the ranges preserves the source.
// A quotation is speech when it carries punctuation, runs long, or follows a colon or a verb of
// saying, or is the whole paragraph; a short bare one inside a sentence names something
// (停在“巴森补给”门前) and stays prose.
const UNNAMED=/[那这一另][个名位]|[那这][一二两三四五六七八九十几]?只|(?:信使|守卫|卫兵|士兵|店主|老板|老人|老妇|老头|少年|姑娘|男人|女人|男子|女子|孩子|年轻人|陌生人)/;
const SPOKEN=/[，。！？、…!?,~—]/,SAID=/[：:说道问喊叫答骂吼嚷念]\s*$/;
export function dialogueParts(text){
  text=String(text??'');
  const result=[];let cursor=0;
  for(const match of text.matchAll(/“[^”]*”|「[^」]*」|『[^』]*』|"[^"\r\n]+"/g)){
    const inner=match[0].slice(1,-1);
    if(!SPOKEN.test(inner)&&inner.length<=12&&!SAID.test(text.slice(0,match.index))&&text.trim()!==match[0])continue;
    if(match.index>cursor)result.push({text:text.slice(cursor,match.index),dialogue:false});
    result.push({text:match[0],dialogue:true});cursor=match.index+match[0].length;
  }
  if(cursor<text.length)result.push({text:text.slice(cursor),dialogue:false});
  return result;
}
// Plain prose only: no HTML or arbitrary formatting commands, and no source rewrite.
export function proseText(text){
  return String(text??'').replace(/(?<![\\*])\*\*([^\s*](?:[^*\r\n]*?[^\s*])?)(?<!\\)\*\*(?!\*)/g,'$1');
}
// Who speaks the first quotation of a paragraph. The sentence leading into it says: its first name
// ("林澄抬起头，问道：“…”"); led by 他/她, someone named before it ("余禾听说是林澄派来的。他皱眉“…”"
// is 余禾, "她抬头看着韩锋：“…”" is not 韩锋), back into the paragraph before; with an unnamed subject
// ("年轻人站起身问道：“…”"), no one known. A quotation opening the paragraph is spoken by a name right
// after it ("“…”林澄说。"), else (“…”她问道) the subject of the paragraph before. The DM starts a new
// paragraph for each speaker. null: no one known.
export function speakerOf(paragraph,names,previous=''){
  const said=dialogueParts(paragraph).find(p=>p.dialogue),open=said?paragraph.indexOf(said.text):-1;if(open<0||!names.length)return null;
  const first=(text,list)=>list.filter(name=>text.includes(name)).sort((a,b)=>text.indexOf(a)-text.indexOf(b))[0]||null;
  const sentences=text=>text.split(/(?<=[。！？!?])/).filter(s=>s.trim()).reverse();
  // A sentence's speaker is its subject, found in its first clause past lead-ins: short ones (这时，听见脚步声，),
  // time clauses (阿芦来到驿站时，) and clauses about someone else (听阿芦答应，): a name there, or 他/她
  // standing for the subject of an earlier sentence, past a topic (提到镇上的麻烦，). A name right after a verb or preposition (看着阿芦，
  // 打量了阿芦，向阿芦) is someone looked at or spoken to, and one owning something (托布伦的儿子) is not the one talking.
  const PRONOUN={};
  const OBJECT=/[听见看望等让被对向朝冲跟给替叫问把将扶搀拉带领陪着了]$/;
  // A name in parts (艾尔玛·巴森) is also called by one part (巴森) that no one else in the story shares.
  const parts=names.flatMap(name=>name.split('·').filter(part=>part.length>1&&part!==name).map(part=>[part,name]));
  const aliases=[...names.map(name=>[name,name]),...parts.filter(([part])=>parts.filter(([other])=>other===part).length===1&&!names.includes(part))];
  const mentions=clause=>aliases.flatMap(([alias,name])=>{
    const found=[];for(let at=clause.indexOf(alias);at>=0;at=clause.indexOf(alias,at+1)){
      // The subject opens its clause: past a short lead-in (这时, 一旁的) or a modifier ending in 的 (站在门边的),
      // never deep inside one whose subject is someone unnamed (领头的恶霸缩在铁锋身后).
      const before=clause.slice(0,at),opening=before.trim().length<=4||before.endsWith('的');
      found.push({name,at,object:!opening||OBJECT.test(before)&&!/[只但却][见听]$/.test(before)||clause[at+alias.length]==='的'});
    }
    return found;
  }).sort((a,b)=>a.at-b.at);
  const subject=sentence=>{
    for(const clause of sentence.split(/[，,；;：:]/)){
      // Time clauses: …时 / …之后, and "as soon as" ones (阿瓜刚一踏入洞窟，阿瓜话音刚落，) whose sentence goes on to someone else.
      if(/(?:时|时候|之后|以后|之前|后)\s*$/.test(clause)||/(?:刚一|才一|一踏入|一走进|一进门|话音[刚未一才]?落)/.test(clause)||/^\s*(?:提到|说到|谈到|听到|听了|听完|关于|至于|对于)/.test(clause))continue;
      if(/^\s*[他她它]/.test(clause))return PRONOUN;
      const found=mentions(clause),who=found.find(n=>!n.object);
      if(who)return who.name;
      if(found.length)continue;
      if(clause.trim().length>5)return null;
    }
    return null;
  };
  // 他/她 is the nearest person before it; one the story gives no name to (那个卓尔信使动了。她往前半步) stays no one known.
  const named=sentences=>{for(const sentence of sentences){const s=subject(sentence);if(s&&s!==PRONOUN)return s;if(!s&&UNNAMED.test(sentence.split(/[，,；;：:]/)[0]))return null;}return null;};
  const [lead,...earlier]=sentences(paragraph.slice(0,open));
  if(lead)return subject(lead)===PRONOUN?named([...earlier,...sentences(previous)]):subject(lead);
  // A quote that opens the paragraph: the sentence after it (“……”明灯点头 / “……”他说), else the one before.
  const close=dialogueParts(paragraph).find(p=>p.dialogue),end=close?paragraph.indexOf(close.text)+close.text.length:-1;
  if(end<0)return null;
  const after=subject(paragraph.slice(end).replace(/^[\s”」』"，,。]+/,''));
  return after&&after!==PRONOUN?after:named(sentences(previous));
}
// A paragraph in which someone else takes the word (“…”格罗扭过头去，盯着她：“…”) is read as one per speaker.
function speakerTurns(paragraph,names){
  const parts=dialogueParts(paragraph),turns=[];let text='',who=null,spoken=false;
  parts.forEach((part,i)=>{
    const next=parts[i+1];
    if(!part.dialogue&&spoken&&next?.dialogue&&!/[。！？!?…]\s*$/.test(part.text)){
      const other=speakerOf(part.text+next.text,names);
      if(other&&other!==who){turns.push(text);text='';who=other;}
    }
    text+=part.text;
    if(part.dialogue&&!spoken){spoken=true;who=speakerOf(paragraph,names);}
  });
  return [...turns,text];
}
// `lead` (e.g. a "仅 X 可见" tag) opens the first paragraph instead of standing as its own block.
// `speakers` [{name, face(), self}]: in a paragraph a known speaker talks in, what they say is a chat
// bubble under their face and name (one's own on the right); the narration before the first quotation
// and after the last stays narration around it. Everything else is narration as written.
// `terms` (story-terms.js): the names marked where a paragraph first says them; `onTerm(node,term)` gives each its card.
export function storyParagraphs(text,{lead=null,speakers=[],terms=[],onTerm=()=>{}}={}){
  const names=speakers.map(s=>s.name).filter(Boolean);
  const list=proseText(text).split(/\s*\n\s*/).filter(Boolean).flatMap(paragraph=>names.length?speakerTurns(paragraph,names):[paragraph]);
  let told=new Set();
  const spans=parts=>parts.flatMap(part=>termParts(part.text,terms,told).map(({text,term})=>{
    const node=h('span'+(part.dialogue?'.story-dialogue':'')+(term?'.story-term':''),term?{'data-kind':term.kind}:{},text);
    if(term)onTerm(node,term);
    return node;
  }));
  const nodes=list.flatMap((paragraph,index)=>{
    told=new Set();
    const parts=dialogueParts(paragraph);
    const who=speakerOf(paragraph,names,list[index-1]||''),speaker=who&&speakers.find(s=>s.name===who);
    const tag=index===0?lead:null;
    if(!speaker)return [h('p',{},tag,...spans(parts))];
    const first=parts.findIndex(p=>p.dialogue),last=parts.findLastIndex(p=>p.dialogue);
    // Narration around the bubble drops the punctuation that tied it to the quote, but keeps a lead-in colon ("说道：").
    const aside=list=>list.map(p=>p.text).join('').replace(/^[\s，,：:；;、]+|[\s，,；;、]+$/g,'');
    const before=aside(parts.slice(0,first)),after=aside(parts.slice(last+1)),face=speaker.face?.();
    // Narration stays in spans like the rest, so a reveal (story-reveal.js) types it in order.
    return [before?h('p',{},tag,...spans([{text:before}])):null,
      h('div.story-said'+(speaker.self?'.is-self':''),{'data-tone':String(tone(who))},
        h('span.story-face',{'aria-hidden':'true','data-initial':who.slice(0,1)},face?h('img',{src:face,alt:'',draggable:'false'}):null),
        h('div.story-bubble',{},h('b.story-who',{},who),h('p.story-line',{},before?null:tag,...spans(parts.slice(first,last+1))))),
      after?h('p',{},...spans([{text:after}])):null].filter(Boolean);
  });
  return nodes;
}
// Each speaker keeps one of six muted name colours, from their name.
const tone=name=>[...name].reduce((sum,ch)=>sum+ch.codePointAt(0),0)%6;
