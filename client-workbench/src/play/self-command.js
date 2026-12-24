// Words that are only one's own hands at work (拆开背包, 把长剑收起来, 穿上斗篷) are done at once by the server as the
// character sheet would do them: no host reads them and nobody waits. Only a sentence that is nothing else, and
// names exactly one thing on offer; anything more is the host's.
import {equipmentName} from './dnd.js';
import {ruleText} from '../rule-labels.js';

const VERBS=[
  ['unpack',/^(?:把|将|从)?(.*?)(?:里面|里边|里|中)?(?:的)?(?:东西|内容|物品)?(?:都|全都|全部|全)?(?:拿出来|取出来|倒出来|掏出来|拆开|打开|取出)$/],
  ['unpack',/^(?:拆开|打开|取出|倒出|清空)(.+?)(?:里面|里边|里|中)?(?:的)?(?:东西|内容|物品)?$/],
  ['off',/^(?:把|将)?(.+?)(?:脱下来?|卸下来?|摘下来?|收起来?|收回去?|放回去)$/],['off',/^(?:脱下|脱掉|卸下|摘下|收起|收回|放下)(.+)$/],
  ['on',/^(?:把|将)?(.+?)(?:装备上|装备起来|装备好|穿上|戴上|披上|换上|拿在手[上里]|握在手[上里]|拔出来|抽出来)$/],['on',/^(?:装备上?|穿上|戴上|披上|换上|拔出|抽出)(.+)$/]];
const CONTAINER=/^(?:背包|包|袋子|袋|包裹|行囊|行李|套装|套组)$/;
const plain=text=>String(text??'').replace(/[\s·「」“”"']/g,'');

function parse(text){
  const words=plain(text).replace(/[。！!～~]+$/,'').replace(/^(?:我|咱)(?:就|先|想|要|来|再)*/,'').replace(/(?:吧|啊|了|一下)$/,'');
  if(!words||words.length>24||/[，,；;。？?！!：:、]|然后|接着|并且|顺便|再/.test(words))return [];
  return VERBS.map(([verb,shape])=>{const m=shape.exec(words);return m&&{verb,name:m[1].replace(/^(?:我|自己)?的?(?:那|这)?[把件个顶双面副只]?/,'')};}).filter(Boolean);
}
export const maybeSelf=text=>parse(text).length>0;

// view: what the character sheet offers now (character/sheet). Returns the command to send, or null for the host.
export function selfCommand(text,view){
  for(const {verb,name} of parse(text)){
    const called=(id,label='')=>{const full=plain(equipmentName(id)),shown=plain(ruleText(label));return !!name&&[full,shown].some(n=>n===name||n.replace(/（.*$/,'')===name);};
    const found=verb==='unpack'
      ?(packs=>{const named=packs.filter(p=>called(p.itemId));return (named.length?named:CONTAINER.test(name)?packs:[]).map(p=>({operation:'unpack',key:p.key}));})((view?.packs||[]).filter(p=>p.available))
      :[...(view?.equipment||[]).filter(e=>e.available&&!!e.equipped===(verb==='off')&&called(e.id,e.name)).map(e=>({operation:'equip',key:e.id,value:verb==='on'?1:0})),
        ...(verb==='on'?(view?.wearables?.options||[]).filter(o=>o.available&&o.itemId&&called(o.itemId,o.label)).map(o=>({operation:'wear',key:o.key})):[])];
    if(found.length===1)return found[0];
  }
  return null;
}
