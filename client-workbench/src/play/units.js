// Who is who among a fight's units, and which of them the table is looking at (spec/frontend/visual-game.md). The turn
// order, the party window, the map and the fight's records all name and light a unit through here.

// A fight's units under their own names.
export const nameUnits=units=>new Map((units||[]).map(u=>[u.id,{name:String(u.name??'').trim(),kind:u.kind||''}]));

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
