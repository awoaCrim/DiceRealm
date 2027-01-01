import {h,spoken} from './dom.js';
import {termParts} from './story-terms.js';

// The story reads as running text. It is on record in blocks (server: Domain/StoryBlocks.cs), one paragraph each; one in which
// somebody speaks says who, 〔巴克〕巴克头也没抬，“不打？”, and one marked 〔主持〕 is the host talking to the players across the
// table, set apart from the story. All of it is appended as text nodes; even HTML-looking dialogue remains literal.
const MARKED=/^〔([^〔〕]+)〕\s*(.+)$/,HOST='主持';
export function storyBlocks(text){
  return proseText(text).split(/\s*\n\s*/).filter(p=>p.trim()).map(paragraph=>{
    const marked=MARKED.exec(paragraph.trim());
    return marked?{speaker:marked[1],text:marked[2]}:{text:paragraph};
  });
}
// Plain prose only: no HTML or arbitrary formatting commands, and no source rewrite.
export function proseText(text){
  return String(text??'').replace(/(?<![\\*])\*\*([^\s*](?:[^*\r\n]*?[^\s*])?)(?<!\\)\*\*(?!\*)/g,'$1');
}
// A stretch in which somebody speaks, cut at their words. Elsewhere quotation marks only set a word apart: a nickname, a sign.
// Every kind of mark counts alike, and closes as it opened: a quotation within the words is part of them. Words opened and never closed run to the end of their paragraph and no further; a lone
// straight mark, which opens as well as it closes, is only a mark.
const CLOSES={'“':'”"','"':'"”','「':'」','『':'』'};
function cutAtWords(text){
  const parts=[],put=(from,to,said)=>{if(to>from)parts.push({text:text.slice(from,to),said});};
  text=String(text);let from=0,open=-1;
  for(let i=0;i<text.length;i++){
    const c=text[i];
    // A straight mark that another kind follows was no beginning, and one that begins over again leaves the first unclosed.
    const opens=c!=='"'&&Object.hasOwn(CLOSES,c);
    if(open<0?opens||c==='"':opens&&(text[open]==='"'||c===text[open])){put(from,i,false);from=open=i;}
    else if(open>=0&&CLOSES[text[open]].includes(c)){put(open,i+1,true);from=i+1;open=-1;}
  }
  put(from,text.length,open>=0&&text[open]!=='"');
  return parts;
}
// What a player wrote at the table: the bubble says whose it is, and only what they put in quotes is spoken; the rest is what they do.
export const ownWords=text=>h('span',{},...cutAtWords(text).map(part=>h('span'+(part.said?'.story-dialogue':''),{},spoken(part.text))));
// Only what they say aloud, without the marks.
export const saidAloud=text=>cutAtWords(text).filter(part=>part.said).map(part=>part.text.slice(1,CLOSES[part.text[0]].includes(part.text.at(-1))?-1:undefined)).join(' ');
const nameOf=text=>h('span.story-name',{},text);
// The host in their own voice: a question, a refusal, a reminder. `to`: the teammate it was put to.
export const hostVoice=(text,to='')=>h('p.story-host',{},nameOf(to?HOST+'问'+to+'：':HOST+'：'),h('span',{},spoken(text)));
// `lead` (e.g. a "仅 X 可见" tag) opens the first paragraph instead of standing as its own block.
// `terms` (story-terms.js): the names marked where a paragraph first says them; `onTerm(node,term)` gives each its card.
export function storyParagraphs(text,{lead=null,terms=[],onTerm=()=>{}}={}){
  return storyBlocks(text).map(({speaker,text},index,blocks)=>{
    const told=new Set();
    // A name in its kind's colour, spoken words in theirs.
    const spans=(words,className='')=>termParts(words,terms,told).map(({text,term})=>{
      const node=h('span'+className+(term?'.story-term':''),term?{'data-kind':term.kind,'data-unit':term.unit||null}:{},spoken(text));
      if(term)onTerm(node,term);
      return node;
    });
    const parts=speaker&&speaker!==HOST?cutAtWords(text):[{text,said:false}];
    const prose=parts.flatMap(part=>spans(part.text,part.said?'.story-dialogue':''));
    const tag=index===0?lead:null;
    if(speaker===HOST)return h('p.story-host',{},tag,nameOf(HOST+'：'),...prose);
    // Words with nothing around them do not say whose they are, nor does 「他盯着铁锋看了两秒」, unless the same one had the paragraph before.
    const goesOn=index>0&&blocks[index-1].speaker===speaker&&!parts[0]?.said;
    const whose=speaker&&speaker!==HOST&&!goesOn&&!parts.some(part=>!part.said&&speaker.split(/[·\s]/).some(name=>name&&part.text.includes(name)))?[...spans(speaker,'.story-name'),nameOf('：')]:[];
    return h('p',{},tag,...whose,...prose);
  });
}
