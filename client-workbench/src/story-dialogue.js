import {h} from './dom.js';
import {termParts} from './story-terms.js';

// Only matched quotations get presentation. All input is appended as text nodes;
// even HTML-looking dialogue remains literal. Joining the ranges preserves the source.
// A quotation is speech when it carries punctuation, runs long, or follows a colon or a verb of
// saying, or is the whole paragraph; a short bare one inside a sentence names something
// (停在“巴森补给”门前) and stays prose.
const TITLES='修女|修士|牧师|神父|祭司|镇长|队长|船长|法师|爵士|夫人|先生|大师|长老|掌柜',TITLED=new RegExp('.('+TITLES+')$');
const UNNAMED=new RegExp('[那这一另][个名位团]|[那这][一二两三四五六七八九十几]?只|[那这](?:东西|家伙|怪物|生物|影子)|(?:信使|守卫|卫兵|士兵|店主|老板|老人|老妇|老头|少年|姑娘|男人|女人|男子|女子|孩子|年轻人|陌生人|'+TITLES+')');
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
// `before` is who the paragraphs before it leave in mind (leaves): told, last told of; him, who 他/她 would be.
const NOBODY={told:null,him:null};
export const speakerOf=(paragraph,names,previous='')=>{const read=reader(names);return read.speaker(paragraph,read.leaves(previous));};
function reader(names){
  const sentences=text=>text.split(/(?<=[。！？!?])/).filter(s=>s.trim()).reverse();
  // A sentence's speaker is its subject, found in its first clause past lead-ins: short ones (这时，听见脚步声，),
  // time clauses (阿芦来到驿站时，) and clauses about someone else (听阿芦答应，): a name there, or 他/她
  // standing for the subject of an earlier sentence, past a topic (提到镇上的麻烦，). A name right after a verb or preposition (看着阿芦，
  // 打量了阿芦，向阿芦) is someone looked at or spoken to, and one owning something (托布伦的儿子) is not the one talking.
  // Their voice, their eyes, their hands (哈宾的眼睛往旁边一滑，修达的声音没抬高) are still them.
  const THEIRS=/^的(?:声音|嗓[子音门]|语气|语调|口气|话[音声]|目光|视线|眼|眉|脸|嘴|唇|喉|下巴|额|胡子|呼吸|笑|表情|神[情色]|肩|胸|拳头|身子|手(?![下杖套斧弩])|头(?![领目儿盔]))/;
  const PRONOUN={};
  const OBJECT=/[听见看望等让被对向朝冲跟给替叫问把将扶搀拉带领陪着了]$/;
  // A name in parts (艾尔玛·巴森) is also called by one part (巴森) that no one else in the story shares.
  // So is one with a title by the title alone (加莱尔修女 is 修女).
  const parts=names.flatMap(name=>[...name.split('·'),TITLED.exec(name)?.[1]||''].filter(part=>part.length>1&&part!==name).map(part=>[part,name]));
  const aliases=[...names.map(name=>[name,name]),...parts.filter(([part])=>parts.filter(([other])=>other===part).length===1&&!names.includes(part))];
  const mentions=clause=>aliases.flatMap(([alias,name])=>{
    const found=[];for(let at=clause.indexOf(alias);at>=0;at=clause.indexOf(alias,at+1)){
      // The subject opens its clause: past a short lead-in (这时, 一旁的) or a modifier ending in 的 (站在门边的),
      // never deep inside one whose subject is someone unnamed (领头的恶霸缩在铁锋身后).
      const before=clause.slice(0,at),opening=before.trim().length<=4||before.endsWith('的');
      found.push({name,at,object:!opening||OBJECT.test(before)&&!/[只但却][见听]$/.test(before)||clause[at+alias.length]==='的'&&!THEIRS.test(clause.slice(at+alias.length))});
    }
    return found;
  }).sort((a,b)=>a.at-b.at);
  const leadIn=clause=>/(?:时|时候|之后|以后|之前|后)\s*$/.test(clause)||/(?:刚一|才一|一踏入|一走进|一进门|话音(?:[刚未一才]|还没|还未)?落)/.test(clause)||/^\s*(?:提到|说到|谈到|听到|听了|听完|关于|至于|对于)/.test(clause);
  const subject=sentence=>{
    for(const clause of sentence.split(/[，,；;：:]/)){
      // Time clauses: …时 / …之后, and "as soon as" ones (阿瓜刚一踏入洞窟，阿瓜话音刚落，) whose sentence goes on to someone else.
      if(leadIn(clause))continue;
      if(/^\s*[他她它]/.test(clause))return PRONOUN;
      const found=mentions(clause),who=found.find(n=>!n.object);
      if(who)return who.name;
      if(found.length)continue;
      if(clause.trim().length>5)return null;
    }
    return null;
  };
  // 他/她 is the nearest person before it; one the story gives no name to (那个卓尔信使动了。她往前半步) stays no one known.
  // undefined: these sentences tell of nobody, so whoever came before them still stands.
  const named=sentences=>{for(const sentence of sentences){const s=subject(sentence);if(s&&s!==PRONOUN)return s;if(!s&&UNNAMED.test(sentence.split(/[，,；;：:]/).find(c=>!leadIn(c))||''))return null;}};
  function speaker(paragraph,{told,him}=NOBODY){
    const said=dialogueParts(paragraph).find(p=>p.dialogue),open=said?paragraph.indexOf(said.text):-1;if(open<0||!names.length)return null;
    const [lead,...earlier]=sentences(paragraph.slice(0,open));
    if(lead){const who=subject(lead);if(who!==PRONOUN)return who;const near=named(earlier);return near===undefined?him:near;}
    // A quote that opens the paragraph: the sentence after it (“……”明灯点头 / “……”他说), else the one before.
    const end=open+said.text.length,tail=paragraph.slice(end).replace(/^[\s”」』"，,。]+/,''),after=subject(tail);
    // What follows tells of someone the story gives no name to (“手挺稳。”倚墙那个把锤子提起来): no one known, not whoever was told of last.
    return after===PRONOUN?him:tail.trim()?after:told;
  }
  // Only the narration tells of someone; a paragraph that names nobody (“……”他说) leaves its speaker in mind, or who was there before.
  function leaves(paragraph,before=NOBODY,who=speaker(paragraph,before)){
    const near=named(sentences(dialogueParts(paragraph).map(p=>p.dialogue?'。':p.text).join('')));
    return near===undefined?{told:null,him:who??before.him}:{told:near,him:near};
  }
  return {speaker,leaves};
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
  const read=reader(names);let mind=NOBODY;
  const nodes=list.flatMap((paragraph,index)=>{
    told=new Set();
    const parts=dialogueParts(paragraph);
    const who=read.speaker(paragraph,mind),speaker=who&&speakers.find(s=>s.name===who);
    const tag=index===0?lead:null;mind=read.leaves(paragraph,mind,who);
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
