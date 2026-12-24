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
// A square picture, or the first character of `label` on a plain tile when there is none.
export function art(kind,id,label=''){
  if(kind==='equipment'&&String(id).includes('@'))id=String(id).split('@')[0]||id;
  const name=kind==='ability'?abilities[id]||id:alias[id]||id;
  if(!index[kind]?.includes(name))return h('span.art.is-empty',{'data-kind':kind,'aria-hidden':'true'},initial(label,''));
  return h('span.art',{'data-kind':kind,'aria-hidden':'true'},h('img',{src:'/art/'+kind+'/'+name+'.png',alt:'',loading:'lazy',decoding:'async',draggable:'false'}));
}
