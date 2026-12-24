// Who is who among a fight's units, and which of them the table is looking at (spec/frontend/visual-game.md). The turn
// order, the party window, the map and the fight's records all name and light a unit through here.

// What tells foes of a kind apart: the end of the name (红标帮恶霸甲, 地精2), or, when several bear the very same
// name, a number in the order the fight lists them.
const END=/[^\d](\d{1,2}|[甲乙丙丁戊己庚辛壬癸])$/;
export function nameUnits(units){
  const list=(units||[]).map(u=>({id:u.id,name:String(u.name??'').trim()})),taken=new Set(list.map(u=>u.name)),next=new Map(),named=new Map();
  for(const {id,name} of list){
    if(!name||list.filter(u=>u.name===name).length<2){named.set(id,{name,mark:END.exec(name)?.[1]||''});continue;}
    let n=next.get(name)||1;while(taken.has(name+n)||taken.has(name+' '+n))n++;
    next.set(name,n+1);named.set(id,{name:name+' '+n,mark:String(n)});
  }
  return named;
}

// Everything that stands for a unit carries data-unit. Pointing at one of them lights them all; an area aimed on the map
// lights whoever it reaches; a unit picked from a list stays lit until a press elsewhere.
export function linkUnits(root){
  let over='',area=[],picked='',lit=[];
  const paint=()=>{for(const node of root.querySelectorAll('[data-unit]'))node.classList.toggle('is-linked',lit.includes(node.dataset.unit));};
  // The table is redrawn under a resting pointer: what is new is lit too.
  const watcher=typeof MutationObserver==='function'?new MutationObserver(paint):null;
  function settle(){
    const now=over?[over]:area.length?area:picked?[picked]:[];
    if(now.join('\n')===lit.join('\n'))return;
    lit=now;paint();watcher?.disconnect();if(lit.length)watcher?.observe(root,{childList:true,subtree:true});
  }
  const at=event=>event.target?.closest?.('[data-unit]')?.dataset.unit||'';
  const point=event=>{over=at(event);settle();},leave=()=>{over='';settle();};
  root.addEventListener('pointerover',point);root.addEventListener('pointerleave',leave);
  root.addEventListener('focusin',point);root.addEventListener('focusout',leave);
  root.addEventListener('pointerdown',event=>{if(picked&&!at(event)){picked='';settle();}});
  root.addEventListener('dispose',()=>watcher?.disconnect());
  return {area(ids){area=ids||[];settle();},pick(id){picked=id||'';settle();}};
}
