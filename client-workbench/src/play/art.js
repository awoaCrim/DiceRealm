// Pictures for classes, species, abilities, spells and equipment. They live in a local art folder the
// server may or may not have; the page asks once what exists and never requests a missing file.
import {h} from '../dom.js';
import {icon} from '../icons.js';
import {insist} from '../insist.js';
import names from '../rule-names-generated.js';

let index={};
// The drawings of actions and spells come in every colour, with a glow. They are drawn here in one ivory (game.css points
// .art at this filter): the brightest channel of a point, whatever its hue, is how much of it shows, and a curve lets the glow fall away.
function ivory(){
  const doc=globalThis.document;if(!doc?.body||doc.querySelector('#ivory'))return;
  const defs=new DOMParser().parseFromString('<svg xmlns="http://www.w3.org/2000/svg" width="0" height="0" aria-hidden="true"><filter id="ivory" color-interpolation-filters="sRGB" x="0" y="0" width="1" height="1">'
    +['1 0 0','0 1 0','0 0 1'].map((channel,i)=>'<feColorMatrix in="SourceGraphic" result="c'+i+'" values="'+(channel+' 0 0 ').repeat(3)+'0 0 0 0 1"/>').join('')
    +'<feBlend in="c0" in2="c1" mode="lighten" result="m"/><feBlend in="m" in2="c2" mode="lighten"/>'
    +'<feColorMatrix values="0 0 0 0 .863 0 0 0 0 .796 0 0 0 0 .651 1 0 0 0 0"/><feComposite in2="SourceGraphic" operator="in"/><feComponentTransfer><feFuncA type="gamma" amplitude="1.1" exponent="2.4" offset="0"/></feComponentTransfer></filter></svg>','image/svg+xml').documentElement;
  const svg=doc.importNode(defs,true);svg.classList.add('sr-only');doc.body.append(svg);
}
// A picture whose request got lost on the way (a connection dropped after an idle hour) is asked for again; until it comes its
// place is empty, without the browser's torn-picture sign.
function mend(){
  const doc=globalThis.document;if(!doc?.addEventListener||!doc.body||doc.body.dataset.mends)return;
  doc.body.dataset.mends='true';const times=new WeakMap();
  doc.addEventListener('error',event=>{
    const image=event.target;if(image?.tagName!=='IMG'||!image.getAttribute('src')?.startsWith('/art/'))return;
    const n=(times.get(image)||0)+1;times.set(image,n);image.style.visibility='hidden';
    if(n<=4)setTimeout(()=>{if(image.isConnected)image.src=image.getAttribute('src');},400*3**(n-1));
  },true);
  doc.addEventListener('load',event=>{if(event.target?.tagName==='IMG'&&times.delete(event.target))event.target.style.visibility='';},true);
}
export async function loadArt(fetchImpl=globalThis.fetch){
  ivory();mend();
  try{const response=await insist(()=>fetchImpl('/art/index.json',{cache:'no-store'}));index=response.ok?await response.json():{};}
  catch{index={};}
}
// Runtime item ids drop the apostrophe dash the catalogue keeps; the coins are filed under their short names.
const alias={'platinum-piece':'pp','gold-piece':'gp','electrum-piece':'ep','silver-piece':'sp','copper-piece':'cp','scholars-pack':'scholar-s-pack','dungeoneers-pack':'dungeoneer-s-pack'};
export function hasArt(kind,id){
  return !!index[kind]?.includes(alias[id]||id);
}
// An adventure's magic item is drawn as what it is: its base weapon or armor ("longsword@talon-…"),
// or a common picture for a potion, a scroll, a wand or what it is worn as.
const worn={ring:'magic_item_xdmg_ring-of-protection',feet:'magic_item_xdmg_boots-of-elvenkind',neck:'amulet',cloak:'magic_item_xdmg_cloak-of-protection',
  head:'magic_item_xdmg_hat-of-disguise',hands:'magic_item_xdmg_gloves-of-thievery',wrists:'magic_item_xdmg_bracers-of-defense',waist:'magic_item_xdmg_belt-of-dwarvenkind'};
let byName=null;
const called=()=>byName??=new Map(Object.entries(names.build).filter(([key])=>key.startsWith('equipment:')).map(([key,name])=>[name,key.slice(10)]));
export function itemArt(item){
  const magic=item?.magic;
  // A thing out of the story has no entry of its own: it is drawn as whoever booked it said (server: ItemLooks).
  // One booked before that is known by the very name the catalogue has for a thing, or is drawn as a keepsake.
  if(!magic)return item?.look||(String(item?.id).startsWith('story-item:')?called().get(item.name)||'trinket':item?.id);
  return magic.base||(magic.potion?'vial':magic.scroll?'parchment':worn[magic.slot]||(magic.charges?'wand':'trinket'));
}
// Someone without a portrait of their own: the face of their species, else their class's picture, else null.
export function kindOf(speciesId,classId){
  return speciesId&&hasArt('species',speciesId)?['species',speciesId]:classId&&hasArt('class',classId)?['class',classId]:null;
}
export const faceArt=(speciesId,classId)=>{const at=kindOf(speciesId,classId);return at?art(...at):null;};
// The picture of a resource (Second Wind, Spell Slots (1st), Channel Divinity [cleric]): the action it pays for; null without one
// (Hit Dice).
export function resourceArt(name){
  const id=String(name).toLowerCase().replace(/[[\]]/g,'').replace(/\s+/g,'-'),free=/^Free: ([a-z0-9-]+) \[/.exec(name)?.[1];
  const [kind,file]=free?['spell',free]:/^(?:spell|pact)-slots/.test(id)?['action','spell-slots']:['action',id];
  return hasArt(kind,file)?art(kind,file):null;
}
// A picture already on the page is drawn again in the same frame; loading it lazily again would blank it for a moment.
const shown=new Set();
// What stands in where a picture is missing: another of its kind, else the sign of the kind. Never a letter, which reads as a hole.
const spare={equipment:['equipment','trinket'],spell:['action','magic']},signs={equipment:'backpack',spell:'sparkles',action:'sparkles',background:'book-open'};
export function art(kind,id){
  if(kind==='equipment'&&String(id).includes('@'))id=String(id).split('@')[0]||id;
  let name=alias[id]||id;
  if(!index[kind]?.includes(name)){
    const other=spare[kind];
    if(!other||!index[other[0]]?.includes(other[1]))return h('span.art.is-empty',{'data-kind':kind,'aria-hidden':'true'},icon(signs[kind]||'user'));
    [kind,name]=other;
  }
  const src='/art/'+kind+'/'+name+'.png',again=shown.has(src);shown.add(src);
  return h('span.art',{'data-kind':kind,'aria-hidden':'true'},h('img',{loading:again?'eager':'lazy',decoding:again?'sync':'async',src,alt:'',draggable:'false'}));
}
