// A hover card with a rulebook entry's own text under what the page knows: the title, a line of facts, then the rule
// once it arrives (the card grows and is placed again).
import {h} from '../dom.js';
import {ruleBody} from './rulebook.js';

export function ruleCard(rulebook,id,title,facts=''){
  const lines=[h('p.pop-title',{},title),facts?h('p.pop-facts',{},facts):null];
  if(!id||!rulebook)return lines;
  const body=h('div.sheet-rule'),show=entry=>{if(entry?.text)body.replaceChildren(ruleBody(entry.text));};
  const known=rulebook.peek(id);if(known!==undefined)show(known);else void rulebook.get(id).then(show);
  return [...lines,body];
}
