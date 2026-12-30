// What a token on the map shows. A party member: their portrait when it is ready, else the face
// of their species. An enemy: its painted portrait when ready, else the weapon its stat block leads with (the
// server names it as an equipment id).
// Otherwise the first character of the name. Portraits are read once and kept as object URLs: a small copy for the pieces
// and rows, where a browser shrinking the painting itself leaves it rough, and the painting for where it is looked at.
import {h} from '../dom.js';
import {hasArt,kindOf} from './art.js';

const SMALL=128;
async function small(blob){
  const picture=await createImageBitmap(blob,{resizeWidth:SMALL,resizeHeight:SMALL,resizeQuality:'high'}),canvas=new OffscreenCanvas(SMALL,SMALL);
  canvas.getContext('2d').drawImage(picture,0,0);picture.close();
  return canvas.convertToBlob({type:'image/webp',quality:.92});
}
const slug=v=>String(v||'').trim().toLowerCase().replace(/\s+/g,'-');

export function createFaces(read,onReady){
  const portraits=new Map();
  function painting(key,endpoint,payload){
    let item=portraits.get(key);
    if(!item){
      item={url:'',large:''};portraits.set(key,item);
      item.read=Promise.resolve(read(endpoint,payload)).then(async blob=>{const copy=await small(blob);item.large=URL.createObjectURL(blob);item.url=URL.createObjectURL(copy);onReady();}).catch(()=>{});
    }
    return item;
  }
  const portrait=(actorId,p)=>painting(actorId+':'+p.id+':'+p.contentHash,'portrait-image',{actorId,portraitId:p.id,contentHash:p.contentHash});
  // members: the snapshot's party members; unit: {id, team, name, weapon}; large: the painting itself.
  function face(unit,members,large=false){
    const ch=(members||[]).find(m=>m.id===unit.id&&!m.revoked)?.character;
    const url=ch?.portrait?.status==='ready'?portrait(unit.id,ch.portrait)[large?'large':'url']:'';
    if(url)return {kind:'portrait',node:h('img',{src:url,alt:'',draggable:'false'})};
    const own=ch?kindOf(slug(ch.species),slug(ch.className)):null;
    if(own)return {kind:'emblem',node:h('img.is-emblem',{src:'/art/'+own[0]+'/'+own[1]+'.png',alt:'',draggable:'false'})};
    const painted=unit.team==='enemy'?npc(unit):'';
    if(painted)return {kind:'portrait',node:h('img',{src:painted,alt:'',draggable:'false'})};
    if(unit.team==='enemy'&&unit.weapon&&hasArt('equipment',unit.weapon))return {kind:'weapon',node:h('img.is-weapon',{src:'/art/equipment/'+unit.weapon+'.png',alt:'',draggable:'false'})};
    return null;
  }
  // A module NPC's painted portrait (world.npcs[].portrait), or '' until it is read.
  function npc(n){
    const p=n?.portrait;
    return p?painting('npc:'+p.id+':'+p.contentHash,'npc-portrait',{id:p.id,contentHash:p.contentHash}).url:'';
  }
  // The same as a picture of its own, filled in when it has been read; null for somebody nobody painted.
  function person(n){
    const url=npc(n);if(!n?.portrait)return null;
    const picture=h('img',{src:url||null,alt:'',draggable:'false'});
    if(!url)portraits.get('npc:'+n.portrait.id+':'+n.portrait.contentHash).read.then(()=>{const now=npc(n);if(now)picture.src=now;});
    return picture;
  }
  function dispose(){for(const {url,large} of portraits.values())if(url){URL.revokeObjectURL(url);URL.revokeObjectURL(large);}portraits.clear();}
  return {face,npc,person,dispose,key:()=>[...portraits.values()].filter(i=>i.url).length};
}

// What a foe fights with, beside its face: an archer is told from a blade at a glance.
export const armBadge=unit=>unit.team==='enemy'&&unit.weapon&&hasArt('equipment',unit.weapon)?h('b.pl-arm',{'aria-hidden':'true'},h('img',{src:'/art/equipment/'+unit.weapon+'.png',alt:'',draggable:'false'})):null;

// How full a token's bar is: a party member's own hit points; a foe's only as far as the words the table
// is told (完好, 轻伤, 浴血).
export function barShare(unit){
  if(unit.wound)return {unhurt:1,hurt:.75,bloodied:.5,down:0}[unit.wound]??null;
  const hp=unit.hitPoints,max=unit.maxHitPoints;
  if(!Number.isFinite(hp)||!(max>0))return null;
  if(hp<=0)return 0;
  if(unit.team!=='enemy')return Math.min(1,hp/max);
  return hp>=max?1:hp*2<=max?.5:.75;
}
