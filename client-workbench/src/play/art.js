// Pictures for classes, species, abilities, spells and equipment. They live in a local art folder the
// server may or may not have; the page asks once what exists and never requests a missing file.
import {h,initial} from '../dom.js';

let index={};
export async function loadArt(fetchImpl=globalThis.fetch){
  try{const response=await fetchImpl('/art/index.json',{cache:'no-store'});index=response.ok?await response.json():{};}
  catch{index={};}
}
// Runtime item ids drop the apostrophe dash the catalogue keeps.
const alias={'scholars-pack':'scholar-s-pack','dungeoneers-pack':'dungeoneer-s-pack'};
const abilities={str:'strength',dex:'dexterity',con:'constitution',int:'intelligence',wis:'wisdom',cha:'charisma'};
export function hasArt(kind,id){
  return !!index[kind]?.includes(kind==='ability'?abilities[id]||id:alias[id]||id);
}
// An adventure's magic item is drawn as what it is: its base weapon or armor ("longsword@talon-…"),
// or a common picture for a potion, a scroll, a wand or what it is worn as.
const worn={ring:'magic_item_xdmg_ring-of-protection',feet:'magic_item_xdmg_boots-of-elvenkind',neck:'amulet',cloak:'magic_item_xdmg_cloak-of-protection',
  head:'magic_item_xdmg_hat-of-disguise',hands:'magic_item_xdmg_gloves-of-thievery',wrists:'magic_item_xdmg_bracers-of-defense',waist:'magic_item_xdmg_belt-of-dwarvenkind'};
export function itemArt(item){
  const magic=item?.magic;
  if(!magic)return item?.id;
  return magic.base||(magic.potion?'vial':magic.scroll?'parchment':worn[magic.slot]||(magic.charges?'wand':'trinket'));
}
// The picture of a resource (Second Wind, Spell Slots (1st), Channel Divinity [cleric]): the action it pays for; null without one.
export function resourceArt(name){
  const id=String(name).toLowerCase().replace(/[[\]]/g,'').replace(/\s+/g,'-'),free=/^Free: ([a-z0-9-]+) \[/.exec(name)?.[1];
  const [kind,file]=free?['spell',free]:/^(?:spell|pact)-slots/.test(id)?['action','spell-slots']:/^hit-dice/.test(id)?['interface','dice']:['action',id];
  return hasArt(kind,file)?art(kind,file):null;
}
// A picture already on the page is drawn again in the same frame; loading it lazily again would blank it for a moment.
const shown=new Set();
// A square picture, or the first character of `label` on a plain tile when there is none.
export function art(kind,id,label=''){
  if(kind==='equipment'&&String(id).includes('@'))id=String(id).split('@')[0]||id;
  const name=kind==='ability'?abilities[id]||id:alias[id]||id;
  if(!index[kind]?.includes(name))return h('span.art.is-empty',{'data-kind':kind,'aria-hidden':'true'},initial(label,''));
  const src='/art/'+kind+'/'+name+'.png',again=shown.has(src);shown.add(src);
  return h('span.art',{'data-kind':kind,'aria-hidden':'true'},h('img',{loading:again?'eager':'lazy',decoding:again?'sync':'async',src,alt:'',draggable:'false'}));
}
