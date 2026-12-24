// What a token on the map shows. A party member: their portrait when it is ready, else their class's
// picture. An enemy: its painted portrait when ready, else the weapon its stat block leads with (the
// server names it as an equipment id).
// Otherwise the first character of the name. Portraits are read once and kept as object URLs.
import {h} from '../dom.js';
import {hasArt} from './art.js';

const slug=v=>String(v||'').trim().toLowerCase().replace(/\s+/g,'-');

export function createFaces(read,onReady){
  const portraits=new Map();
  function portrait(actorId,p){
    const key=actorId+':'+p.id+':'+p.contentHash;
    let item=portraits.get(key);
    if(!item){
      item={url:''};portraits.set(key,item);
      Promise.resolve(read('portrait-image',{actorId,portraitId:p.id,contentHash:p.contentHash}))
        .then(blob=>{item.url=URL.createObjectURL(blob);onReady();}).catch(()=>{});
    }
    return item.url;
  }
  // members: the snapshot's party members; unit: {id, team, name, weapon}.
  function face(unit,members){
    const ch=(members||[]).find(m=>m.id===unit.id&&!m.revoked)?.character;
    const url=ch?.portrait?.status==='ready'?portrait(unit.id,ch.portrait):'';
    if(url)return {kind:'portrait',node:h('img',{src:url,alt:'',draggable:'false'})};
    const cls=ch?slug(ch.className):'';
    if(cls&&hasArt('class',cls))return {kind:'emblem',node:h('img',{src:'/art/class/'+cls+'.png',alt:'',draggable:'false'})};
    const painted=unit.team==='enemy'?npc(unit):'';
    if(painted)return {kind:'portrait',node:h('img',{src:painted,alt:'',draggable:'false'})};
    if(unit.team==='enemy'&&unit.weapon&&hasArt('equipment',unit.weapon))return {kind:'weapon',node:h('img.is-weapon',{src:'/art/equipment/'+unit.weapon+'.png',alt:'',draggable:'false'})};
    return null;
  }
  // A module NPC's painted portrait (world.npcs[].portrait), or '' until it is read.
  function npc(n){
    const p=n?.portrait;if(!p)return '';
    const key='npc:'+p.id+':'+p.contentHash;
    let item=portraits.get(key);
    if(!item){
      item={url:''};portraits.set(key,item);
      Promise.resolve(read('npc-portrait',{id:p.id,contentHash:p.contentHash}))
        .then(blob=>{item.url=URL.createObjectURL(blob);onReady();}).catch(()=>{});
    }
    return item.url;
  }
  function dispose(){for(const item of portraits.values())if(item.url)URL.revokeObjectURL(item.url);portraits.clear();}
  return {face,npc,dispose,key:()=>[...portraits.values()].filter(i=>i.url).length};
}

// How full a token's bar is: a party member's own hit points; a foe's only as far as the words the table
// is told (完好, 轻伤, 浴血).
export function barShare(unit){
  const hp=unit.hitPoints,max=unit.maxHitPoints;
  if(!Number.isFinite(hp)||!(max>0))return null;
  if(hp<=0)return 0;
  if(unit.team!=='enemy')return Math.min(1,hp/max);
  return hp>=max?1:hp*2<=max?.5:.75;
}
