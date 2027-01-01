// What teammates do among themselves (spec/frontend/visual-game.md): who can be handed something, what the party keeps in
// common, and the few words that cross the table without the host. Everything is settled by the server at once.
import {h} from '../dom.js';
import {equipmentName} from './dnd.js';

// What a bag item is dragged as.
export const DRAG='application/x-dicerealm-item';

export const WORDS={wait:'等等',agree:'赞成',hold:'先别动',first:'我先上'};
const members=s=>(s.party?.members||[]).filter(m=>m?.role==='player'&&!m.revoked&&m.character);
const dead=c=>(c.conditions||[]).includes('Dead');
export const matesOf=s=>members(s).filter(m=>m.id!==s.party?.selfActorId&&!dead(m.character)).map(m=>({id:m.id,name:m.character.name,classId:String(m.character.build?.classId||m.character.className||'').toLowerCase(),speciesId:String(m.character.build?.speciesId||m.character.species||'').toLowerCase()}));
// What teammates hold for everybody.
export const sharedOf=s=>members(s).filter(m=>m.id!==s.party?.selfActorId).flatMap(m=>(m.character.inventory||[]).filter(i=>i.shared&&i.quantity>0).map(item=>({holder:m.id,holderName:m.character.name,item})));

export const money=cp=>[[Math.floor(cp/100),'金'],[Math.floor(cp/10)%10,'银'],[cp%10,'铜']].filter(([n])=>n).map(([n,c])=>n+' '+c).join(' ');
export const handedText=x=>x.cp?money(x.cp):equipmentName(x.itemId,x.name)+' ×'+x.quantity;
// What has been put into this seat's hands since `before` was read.
export function handedSince(before,after){
  const last=Math.max(0,...(before.handed||[]).map(x=>x.sequence),before.version||0);
  return (after.handed||[]).filter(x=>x.sequence>last);
}

// A place a bag item can be dropped on; take gets the item's id.
export function dropOn(node,take){
  const over=on=>event=>{if(![...event.dataTransfer?.types||[]].includes(DRAG))return false;event.preventDefault();event.stopPropagation();node.classList.toggle('is-over',on);return true;};
  node.addEventListener('dragenter',over(true));node.addEventListener('dragover',over(true));node.addEventListener('dragleave',over(false));
  node.addEventListener('drop',event=>{if(over(false)(event))take(event.dataTransfer.getData(DRAG));});
}

// The giving, taking and sharing offered on the bag's things and beside the teammates. send: one party/hand operation.
export function createHands({snapshot,send,portrait}){
  const button=(label,run)=>h('button.btn.btn-sm',{type:'button',onclick:run},label);
  // Settles the fields above it, so it looks like a button among them, not like one more row of a menu.
  const settle=(label,run)=>h('button.btn.btn-sm.pop-settle',{type:'button',onclick:run},label);
  const count=(label,max,value=1)=>h('label.pop-amount',{},h('span',{},label),h('input',{type:'number',min:'0',max:String(max),value:String(value),inputmode:'numeric'}));
  const read=node=>Math.max(0,Math.floor(Number(node.querySelector('input').value)||0));
  // In a fight things change hands on one's own turn.
  const free=()=>{const s=snapshot(),c=s.combat;return !s.archived&&!dead(s.character||{})&&(c?.status!=='active'||c.activeActorId===s.party?.selfActorId);};
  const mates=()=>free()?matesOf(snapshot()).map(m=>({...m,face:portrait(m.id)?.cloneNode(true)||null})):[];
  const give=(item,to,quantity=1)=>send({operation:'give',itemId:item.id,quantity,to});
  // How many, then whom: one number for the whole list.
  function some(item,list,label,run){
    const n=item.quantity>1?count('数量',item.quantity):null;
    return [n,...list.map(x=>button(label(x),()=>{const quantity=n?Math.min(read(n),item.quantity):1;if(quantity)run(x,quantity);}))];
  }
  const givable=item=>!(item.equipped&&item.quantity===1);
  // What the party keeps outside its packs: a wagon, a camp, a chest (server: Domain/StoryStores.cs). Not while they fight.
  const stores=()=>snapshot().stores||[],calm=()=>free()&&snapshot().combat?.status!=='active',near=()=>calm()?stores().filter(s=>s.here):[];
  const stow=(item,store,quantity=1)=>send({operation:'stow',itemId:item.id,quantity,to:store.id});
  return {mates,give,stores,near,stow,
    forStow:(item,store)=>some(item,[store],s=>'放进'+s.name,(s,n)=>stow(item,s,n)),
    forStored:(store,item)=>near().some(s=>s.id===store.id)?some(item,[store],()=>'拿走',(s,quantity)=>send({operation:'fetch',itemId:item.id,quantity,from:s.id})):[],
    carry:store=>near().some(s=>s.id===store.id)&&(store.moves||store.withParty)?button(store.withParty?'留在这里':'带着走',()=>send({operation:'carry',to:store.id,on:!store.withParty})):null,
    forItem(item){
      if(!free()||!givable(item))return [];
      const whom=[...mates().map(m=>[m.name,n=>give(item,m.id,n),'交给']),...(item.magic?[]:near()).map(s=>[s.name,n=>stow(item,s,n),'放进'])];
      return [...some(item,whom,([name,,word])=>word+name,([,go],n)=>go(n)),
        matesOf(snapshot()).length&&!item.equipped?button(item.shared?'收回自用':'放进共用',()=>send({operation:'share',itemId:item.id,on:!item.shared})):null].filter(Boolean);
    },
    forDrop:(item,mate)=>some(item,[mate],m=>'交给'+m.name,(m,n)=>give(item,m.id,n)),
    shared:()=>sharedOf(snapshot()),
    forShared:(holder,item)=>free()?some(item,[holder],()=>'拿走',(from,quantity)=>send({operation:'take',itemId:item.id,quantity,from})):[],
    forPurse(mate){
      const parts=[['金',100],['银',10],['铜',1]].map(([name,cp])=>[count(name,9999,0),cp]);
      return [h('div.pop-coins',{},...parts.map(([node])=>node)),settle('给钱',()=>{const cp=parts.reduce((sum,[node,worth])=>sum+read(node)*worth,0);if(cp)send({operation:'give',to:mate.id,cp});})];
    },
    split:(label='平分')=>snapshot().combat?.status!=='active'&&mates().length?h('button.btn.btn-sm.btn-ghost',{type:'button',onclick:()=>send({operation:'split'})},label):null,
    // The party window's own menu: the money shared out, or a teammate, and then what to hand them (`to` opens it).
    menu(to){
      if(!matesOf(snapshot()).length)return [];
      const list=mates();if(!list.length)return [h('p.pco-note',{},'轮到自己时才能递东西')];
      return [this.split('平分金币'),...list.map(m=>button('给'+m.name+'…',()=>to(m)))];
    },
    forMate(mate){
      const items=(snapshot().character?.inventory||[]).filter(i=>i.quantity>0&&givable(i));
      const pick=h('select',{'aria-label':'物品'},...items.map(i=>h('option',{value:i.id},equipmentName(i.id,i.name)+(i.quantity>1?' ×'+i.quantity:'')))),n=count('数量',9999);
      const chosen=()=>items.find(i=>i.id===pick.value)||items[0],fit=()=>{const max=chosen().quantity-(chosen().equipped?1:0);n.hidden=max<2;n.querySelector('input').max=String(max);n.querySelector('input').value='1';};
      if(items.length){pick.addEventListener('change',fit);fit();}
      return [h('p.pop-menu-title',{},'给'+mate.name),...(items.length?[pick,n,settle('递过去',()=>{const max=Number(n.querySelector('input').max),quantity=Math.min(read(n),max);if(quantity)give(chosen(),mate.id,quantity);})]:[]),...this.forPurse(mate)];
    }};
}
