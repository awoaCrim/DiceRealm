// The map window: the current scene's published player map lies in it. Dragging it pans, the wheel over it zooms around the
// pointer, and the corner buttons zoom or reset. In a fight the plate lays the tactical grid over the
// battle's frozen map (docs/maps.md); when that exact
// image is not readable the grid stands alone. Cells and targets come only from combat.js's view.
import {h} from '../dom.js';
import {skyLight} from './sky.js';
import {icon} from '../icons.js';
import {glyph} from '../glyphs.js';
import {createPlaces} from './places.js';
import {createFaces,barShare} from './faces.js';
import {hasArt} from './art.js';
import {createPop} from './pop.js';
import {nameUnits} from './units.js';
import {health,danger} from './model.js';
import {playerText} from './wording.js';
import {combatUnitConditions} from '../combat-reader.js';
import {EDGES,edgeText,sharedEdge} from './combat.js';

const CELL=64; // pixels per cell when the grid stands alone
const DRAG=4;  // pointer travel before a press becomes a pan instead of a click
// How long each record of a fight holds the stage while it is played back, in milliseconds.
const STEP={move:240,attack:1000,turn:650,other:320};

// Only the current scene's published player edition belongs here; other places' maps are elsewhere, and
// the blank battle grid is no map: outside a fight its scene is text only.
export function currentSceneMap(library){
  const maps=(library?.maps||[]).filter(m=>m&&m.published&&m.edition==='player'&&m.status==='ready'&&m.currentScene);
  return library?.selectedMapId?maps.find(m=>m.id===library.selectedMapId)||null:maps[0]||null;
}
// A battle keeps the image it started on; a changed or withdrawn image is never swapped for another.
export function battleMap(library,layout){
  return (library?.maps||[]).find(m=>m&&m.id===layout.mapId&&m.published&&m.edition==='player'&&m.status==='ready'
    &&m.contentHash===layout.contentHash)||null;
}
// Pins (visual-v3 §3, §5): the map's public place, person and quest markers plus the records the
// server anchors to a place. Markers on one spot share a pin, led by the place. The server already
// drops what a player may not see; a host's seat also gets GM pins, which this page never shows.
const KINDS={scene:'地点',npc:'人物',quest:'任务',memory:'记录'};
const STATES={current:'当前所在',visited:'去过',discovered:'已知',met:'见过',known:'听说过',active:'进行中',completed:'已完成',failed:'已失败'};
export function mapPins(map){
  const spots=new Map();
  for(const m of [...(map?.markers||[]),...(map?.automaticMarkers||[])]){
    if(!m||m.visibility!=='player'||m.state==='hidden'||m.state==='unavailable')continue;
    const key=m.x.toFixed(4)+','+m.y.toFixed(4);
    if(!spots.has(key))spots.set(key,[]);
    spots.get(key).push(m);
  }
  return [...spots.values()].map(list=>{
    const lead=list.find(m=>m.kind==='scene')||list[0];
    return {x:lead.x,y:lead.y,lead,others:list.filter(m=>m!==lead)};
  });
}
// Image pixels of cell (0,0) and the cell size: the frozen layout on its own map, else a plain grid.
export function gridFrame(layout,onImage){
  const g=layout?.grid;
  return onImage&&g?.cellPixels>0?{left:g.offsetX+layout.firstColumn*g.cellPixels,top:g.offsetY+layout.firstRow*g.cellPixels,cell:g.cellPixels}
    :{left:0,top:0,cell:CELL};
}

// placesSlot: where the places button and list sit (the toolbar, so they stay when there is no map).
// table: the game table under every window, painted with the table picture once the art index has it.
// hold: while true the fight's playback waits to start (a die still landing on its card over the map).
// Ground a fight can use, marked on every map: the sign and what it does (the server's StandardCombatGround).
const USABLE={fire:['fire','火：踏进或被推进去，受 1d10 火焰伤害'],topple:['barrel','杂物堆：可以推倒砸人，1d10 钝击并倒地'],gap:['pit','边缘：被推下去受 2d6 钝击伤害并倒地']};
// What the marks on a battle map mean, for the legend: only those that are on it now are listed.
const LEGEND=[['move','走得到'],['risk','走过去会引来借机攻击'],['melee','近战够得着'],['normal','正常射程'],['long','远射程，攻击有劣势'],['worse','攻击它有劣势'],['better','攻击它有优势'],['difficult','困难地形，移动耗费加倍'],['blocked','不可通行'],
  ...Object.entries(USABLE).map(([kind,[,text]])=>[kind,text]),['retreat','走到这圈边缘可撤退']];
const LEGEND_KEY='dicerealm.map.legend';
export function createMapPane(slot,{read,onMove,onTarget,onPick,onTravel=null,onSay=null,onMapless,inset=()=>0,members=()=>[],people=()=>[],onPlaying=()=>{},onFaces=()=>{},onPing=null,onArea=()=>{},onNatural=()=>{},hold=()=>false,placesSlot=slot,zoomSlot=slot,table:tableTop=null}){
  // A token is a piece standing on the map: its face, its side's ring, a shadow and a thin health bar.
  const faces=createFaces(read,()=>{redraw();onFaces();});
  // Called again once the art index arrives (the workbench reads it after building the pane).
  function redraw(){drawn='';partyKey='';table();drawGrid();drawParty();}
  function tokenBody(unit,mark='',edge=''){
    const face=faces.face(unit,members()),share=barShare(unit),bar=share==null?null:h('s');
    if(bar){bar.style.width=Math.round(share*100)+'%';if(unit.team!=='enemy')bar.dataset.level=danger(share);}
    return [h('i',{'data-face':face?.kind||null},face?face.node:(unit.name||'?').slice(0,1)),
      face?.kind==='weapon'?h('em.pl-token-tag',{},(unit.name||'?').slice(0,1)):null,mark?h('b.pl-token-mark',{'aria-hidden':'true'},mark):null,edge?h('b.pl-token-edge',{'data-edge':edge,'aria-hidden':'true'}):null,bar?h('b.pl-token-hp',{},bar):null];
  }
  const image=h('img.pl-map-img',{alt:'',draggable:'false',hidden:true});
  const table=()=>{if(tableTop&&hasArt('interface','table'))tableTop.style.backgroundImage='url("/art/interface/table.png")';};table();
  const wash=h('div.pl-map-wash');
  // The hour's light lies on the map under the tokens; rain and fog fall over the whole window.
  const skyLayer=h('div.pl-map-sky',{'aria-hidden':'true'}),weatherLayer=h('div.pl-weather',{'aria-hidden':'true'});
  const grid=h('div.pl-grid',{hidden:true});
  const pinLayer=h('div.pl-pins'),partyLayer=h('div.pl-map-party'),signLayer=h('div.pl-signs',{'aria-live':'polite'});
  const layer=h('div.pl-map-layer',{},image,wash,skyLayer,pinLayer,partyLayer,grid,signLayer);
  // Known places panned out of view get a chip on the edge; the pin under the pointer, its card.
  const edges=h('div.pl-edges');
  const empty=h('p.pl-map-empty'),note=h('p.pl-map-note',{hidden:true},'战斗底图暂不可读，只显示格位。');
  const hint=h('p.pl-map-hint',{hidden:true});
  // An area spell's reach from the centre under the pointer (or keyboard focus) while picking.
  const footprint=h('div.pl-area',{hidden:true}),tokens=new Map();
  const banner=h('div.pl-banner',{hidden:true,'aria-live':'polite'});
  // The legend stays folded behind its button until asked for; the choice stays on this browser.
  let legendOpen=false;try{legendOpen=localStorage.getItem(LEGEND_KEY)==='open';}catch{/* Folded. */}
  const legend=h('ul.pl-legend',{hidden:true,'aria-label':'图例'}),legendButton=h('button.pl-legend-btn',{type:'button',hidden:true,onclick:()=>{
    legendOpen=!legendOpen;try{localStorage.setItem(LEGEND_KEY,legendOpen?'open':'folded');}catch{/* This visit only. */}drawLegend();}},'图例');
  let marks=new Set();
  // Zoom in, out, and back to the framing the view opened with (the wheel and a pinch do the same).
  const zoomer=h('div.pl-zoom',{hidden:true},legendButton,
    h('button',{type:'button','aria-label':'放大',title:'放大',onclick:()=>zoomBy(1)},icon('plus')),
    h('button',{type:'button','aria-label':'缩小',title:'缩小',onclick:()=>zoomBy(-1)},icon('minus')),
    h('button',{type:'button','aria-label':'复位',title:'复位',onclick:()=>{if(view?.combat){fitted='';drawGrid();}else if(!image.hidden)frameExplore();}},icon('target')));
  function drawLegend(){
    const list=view?.combat?LEGEND.filter(([kind])=>marks.has(kind)):[];
    legendButton.hidden=!list.length;legendButton.setAttribute('aria-pressed',String(legendOpen));legend.hidden=!legendOpen||!list.length;
    legend.replaceChildren(...list.map(([kind,text])=>h('li',{},h('i',{'data-mark':kind,'aria-hidden':'true'},USABLE[kind]?glyph(USABLE[kind][0]):null),h('span',{},text))));
    if(!legend.hidden)legend.style.top=room().top+'px';
  }
  for(const type of ['pointerdown','wheel'])for(const node of [zoomer,legend])node.addEventListener(type,e=>e.stopPropagation(),{passive:true});
  slot.append(layer,weatherLayer,banner,edges,empty,note,hint,legend);zoomSlot.append(zoomer);
  const pop=createPop(slot);
  // Known places as a list: the pane's content without a map image, a corner button over one.
  const places=createPlaces(placesSlot,{onTravel,onSay});
  // targeting: {hint, verb, targets: unit id -> choices, foes}; picking: an area spell's centres.
  let library=null,view=null,targeting=null,picking=null,busy=false,hover=null,cell=CELL,going=null;
  // Exploration: who the engine has set down on this place's map ({mapId, tokens}): the party and whoever the story has shown.
  let pins=[],pinKey='',travel=new Map(),known=null,party=null,partyKey='';
  let shown=null,loading=false,url='',scale=1,x=0,y=0,press=null,moved=false,pointing=0,fitted='',drawn='',framing=null,followed='';
  // Pins keep their screen size at any zoom (--inv), and the edge chips follow every pan.
  const place=()=>{zoomer.hidden=image.hidden&&grid.hidden;clamp();layer.style.transform=`translate(${x}px,${y}px) scale(${scale})`;layer.style.setProperty('--inv',String(1/scale));
    placeEdges();};
  const size=(w,hgt)=>{layer.style.width=w+'px';layer.style.height=hgt+'px';};
  const onImage=()=>!!view?.layout&&!image.hidden&&shown===view.layout.mapId+':'+view.layout.contentHash;
  // The open part of the plate: right of the left column (the edge layer spans it) and, in a fight, above
  // the actions floating at its bottom.
  function open(low=0){const box=slot.getBoundingClientRect(),left=edges.offsetLeft;return {box,left,width:box.width-left,height:box.height-low};}
  // The place's map is on screen (exploring, or a fight laid on it), not a bare battle grid.
  const onMapImage=()=>!image.hidden&&(!view||onImage());
  // The map window's plate, above `low`.
  function room(low=0){
    // In a fight the turn order hangs over the top of the plate: the battle starts below it.
    const b=slot.getBoundingClientRect(),gap=16,turns=slot.closest('.pl-stage')?.querySelector('.pl-turns:not([hidden])');
    const t=Math.max(16,turns?Math.round(turns.getBoundingClientRect().bottom-b.top+12):0);
    return {left:gap,top:t,width:Math.max(120,b.width-2*gap),height:Math.max(120,b.height-gap-low-t)};
  }
  // One size for every map: in a fight 5 feet is 48 screen pixels where there is room (each map by its own grid);
  // exploring, the whole map fits the window, never cropped. Zoom moves through a few fixed steps of that.
  const STEPS={fight:[.75,1,1.5,2],whole:[1,1.5,2,3]},START={fight:1,whole:0};
  const spread=()=>!!slot.closest('.pl-stage')?.classList.contains('is-map-open');
  let mode='whole',step=0,framedLow=0;
  function base(){
    if(view?.combat){
      // The whole field shows where it can: a square shrinks to 36 pixels at most, and grows past 48 only when the map is
      // spread over the table.
      const {cell}=gridFrame(view.layout,onImage()),free=room(inset());
      return Math.max(36,Math.min(spread()?104:48,free.width/view.combat.width,free.height/view.combat.height))/cell;
    }
    const box=slot.getBoundingClientRect();
    return image.naturalWidth?Math.min(box.width/image.naturalWidth,box.height/image.naturalHeight):1;
  }
  const stepScale=()=>base()*STEPS[mode][step];
  // What is drawn: the map image, or a bare battle grid.
  const content=()=>{const w=parseFloat(layer.style.width)||0,hgt=parseFloat(layer.style.height)||0;return {w:w*scale,h:hgt*scale};};
  // Smaller than the window it stays wholly inside; larger, it can be dragged but never shows an edge.
  function clamp(){
    const box=slot.getBoundingClientRect(),c=content();
    const keep=(at,size,room)=>size<=room?Math.min(room-size,Math.max(0,at)):Math.min(0,Math.max(room-size,at));
    x=keep(x,c.w,box.width);y=keep(y,c.h,box.height);
  }
  // Put a box of image pixels in the middle of the free part of the window at the starting step: the whole
  // map exploring, the battle grid in a fight. The view follows the window's size until the player pans or zooms.
  function fit(left,top,w,hgt,how){
    framing=[left,top,w,hgt,how];
    mode=how==='fight'?'fight':'whole';step=START[mode];
    const r=how==='whole'?(({width,height})=>({left:0,top:0,width,height}))(slot.getBoundingClientRect()):room(how==='fight'?inset():0);
    scale=stepScale();
    x=Math.round(r.left+r.width/2-(left+w/2)*scale);y=Math.round(r.top+r.height/2-(top+hgt/2)*scale);
    place();
  }
  // Exploration lays the place's map over the whole window.
  function frameExplore(){
    size(image.naturalWidth,image.naturalHeight);
    fit(0,0,image.naturalWidth,image.naturalHeight,'whole');
  }
  function clear(text){
    if(url)URL.revokeObjectURL(url);
    url='';image.hidden=true;image.removeAttribute('src');empty.textContent=text;empty.hidden=!text;
  }
  // A battle without a frozen layout has no place on any image: its grid stands alone.
  function wanted(){
    if(view){const map=view.layout&&battleMap(library,view.layout);return map?{map,key:view.layout.mapId+':'+view.layout.contentHash}:null;}
    const map=currentSceneMap(library);return map?{map,key:map.id+':'+map.contentHash}:null;
  }
  async function load(){
    const want=wanted(),key=want?.key||'';
    if(key===shown)return;
    shown=key;
    if(!want){clear('');drawGrid();return;}
    loading=true;
    try{
      const blob=await read('map-image',{mapId:want.map.id,contentHash:want.map.contentHash});
      if(shown!==key)return;
      clear('');url=URL.createObjectURL(blob);image.src=url;
      await image.decode().catch(()=>{});
      if(shown!==key)return;
      loading=false;image.hidden=false;fitted='';
      if(!view)frameExplore();
      drawGrid();drawPins();
    }catch(error){if(shown===key){shown=null;loading=false;clear(view?'':'地图暂时无法读取：'+error.message);drawGrid();drawPins();}}
  }

  // Exploration only: in a fight the grid and tokens own the map. A pin says whether the party can go there;
  // going is the host's, from the story.
  function drawPins(){
    const map=!view&&!image.hidden?currentSceneMap(library):null;
    const list=map&&shown===map.id+':'+map.contentHash?mapPins(map):[];
    const key=JSON.stringify([list,[...travel.values()].map(o=>[o.target,o.available,o.reason])]);
    if(key!==pinKey){
      pinKey=key;pins=list;
      pinLayer.replaceChildren(...list.map(pin=>{
        // Whether a route leads there is the host's concern; a player's pin only names the place.
        const go=onTravel&&pin.lead.kind==='scene'?travel.get(pin.lead.targetId)||null:null;
        const node=h('button.pl-pin',{type:'button','data-kind':pin.lead.kind,'data-state':pin.lead.state,'data-go':go?String(go.available):null,
          'aria-label':pinWords(pin,go).join('，')},h('i'),pin.lead.kind==='scene'?h('span',{},pin.lead.label):null);
        node.style.left=pin.x*image.naturalWidth+'px';node.style.top=pin.y*image.naturalHeight+'px';
        pop.hover(node,()=>pinLines(pin,go),{delay:120,side:'over'});
        return node;
      }));
    }
    placeEdges();
    drawParty();
    places.update(known,travel,!view&&!loading);
    empty.hidden=!empty.textContent;
    // Without a map image or a fight the scene's picture is the background instead.
    onMapless(!view&&!loading&&image.hidden);
  }
  function pinWords(pin,go){
    return [KINDS[pin.lead.kind]||'',pin.lead.label,STATES[pin.lead.state]||'',...pin.others.map(m=>(KINDS[m.kind]||'')+' '+m.label),
      go?(go.available?'可前往':'暂不能前往：'+go.reason):''].filter(Boolean);
  }
  function pinLines(pin,go){
    const lead=pin.lead;
    return [h('p.pl-pin-kind',{},[KINDS[lead.kind],STATES[lead.state]].filter(Boolean).join(' · ')),
      h('p.pl-pin-title',{},lead.label),lead.summary?h('p.pl-pin-text',{},lead.summary):null,
      pin.others.length?h('ul.pl-pin-more',{},...pin.others.map(m=>h('li',{},h('b',{},KINDS[m.kind]||''),m.label))):null,
      go?h('p.pl-pin-go',{},go.available?'可前往':'暂不能前往：'+go.reason):null];
  }
  let trail=[];
  function hidePath(){for(const n of trail)n.remove();trail=[];}
  function showPath(option){
    hidePath();
    if(!option.available||!option.path?.length||!cell)return;
    const risk=/^会引发借机攻击/.test(option.details?.note||'');
    trail=option.path.slice(0,-1).map(([x,y])=>{const n=h('div.pl-trail'+(risk?'.is-risk':''),{'aria-hidden':'true'});
      n.style.left=x*cell+'px';n.style.top=y*cell+'px';n.style.width=n.style.height=cell+'px';return n;});
    grid.append(...trail);
  }
  // "1d8+3 Force伤害" out of the choice's note.
  const damageOf=o=>playerText(o.damage||/\d+d\d+(?:\s*[+-]\s*\d+)?[^，。；（）]*伤害/.exec(o.details?.note||'')?.[0]||'');
  // A token's card: who it is and how it stands, and for a foe on the seat's own turn each attack and spell that can be
  // aimed at it, with what it does and its chance to hit; what is out of reach says why.
  function targetLines(unit,options,why,name=unit.name){
    // One line per way, at its lowest price.
    const ways=options.filter((o,i)=>options.findIndex(x=>x.label.split(' / ')[0]===o.label.split(' / ')[0])===i);
    const standing=unit.standard?.dead?['死亡']:[health(unit.hitPoints,unit.maxHitPoints),...combatUnitConditions(unit)];
    return [h('p.pl-pin-title',{},name),h('p.pl-pin-state',{},standing.join(' · ')),
      ways.length?h('ul.pl-pin-more.pl-odds',{},...ways.map(o=>h('li',{},h('span',{},playerText(o.label.split(' / ')[0]),h('small',{},[o.hitWhy,damageOf(o)].filter(Boolean).join(' · ')),edgeText(o)?h('small.pl-odds-edge',{'data-edge':o.edge||null},edgeText(o)):null),o.hitChance==null?null:h('b',{},o.hitChance+'%')))):null,
      why?h('p.pl-pin-state',{},why):null];
  }
  function placeEdges(){
    const chips=[];
    if(!view&&!image.hidden&&pins.length){
      const o=open(),mx=72,my=22;
      for(const pin of pins){
        if(pin.lead.kind!=='scene')continue;
        // Chips sit on the open part's edges; a pin under the left column is out of view too.
        const px=pin.x*image.naturalWidth*scale+x-o.left,py=pin.y*image.naturalHeight*scale+y;
        // A pin whose point is on the plate is in view (its label may be clipped); only one off it gets a chip.
        if(px>=0&&px<=o.width&&py>=0&&py<=o.height)continue;
        const cx=Math.min(o.width-mx,Math.max(mx,px)),cy=Math.min(o.height-my,Math.max(my,py));
        const arrow=h('i');arrow.style.transform=`rotate(${Math.atan2(py-cy,px-cx)}rad)`;
        const chip=h('button.pl-edge',{type:'button','aria-label':'画外地点 '+pin.lead.label+'，点击移到视野中',onclick:()=>centre(pin)},arrow,h('span',{},pin.lead.label));
        chip.style.left=Math.round(cx)+'px';chip.style.top=Math.round(cy)+'px';
        chips.push(chip);
      }
    }
    edges.replaceChildren(...chips);
  }
  function centre(pin){
    const o=open();
    x=Math.round(o.left+o.width/2-pin.x*image.naturalWidth*scale);y=Math.round(o.height/2-pin.y*image.naturalHeight*scale);framing=null;place();
  }

  function drawGrid(){
    const combat=view?.combat;
    grid.hidden=!combat;
    note.hidden=!combat||!view.layout||onImage()||loading;
    if(!combat){drawn='';marks=new Set();drawLegend();return;}
    const framed=onImage(),f=gridFrame(view.layout,framed),w=combat.width*f.cell,hgt=combat.height*f.cell;
    if(!framed)size(w,hgt);else size(image.naturalWidth,image.naturalHeight);
    // A new battle (or its map arriving) pushes in once; afterwards the player's pan and zoom stay.
    const fitKey=combat.id+':'+framed;
    const low=inset();
    if(fitted!==fitKey||framing&&mode==='fight'&&low!==framedLow){
      fitted=fitKey;framedLow=low;
      // The whole battle grid lies in the free part of the table; where that has no room for it, those still in the fight do.
      fit(f.left,f.top,w,hgt,'fight');
      const free=room(low),here=(combat.units||[]).filter(u=>!u.withdrawn&&!u.standard?.dead);
      const span=(whole,least,at)=>{if(!here.length||whole*scale<=least)return [0,whole];const all=here.map(at),low=Math.min(...all);return [low*f.cell,(Math.max(...all)-low+1)*f.cell];};
      const [left,wide]=span(w,free.width,u=>u.x),[top,high]=span(hgt,free.height,u=>u.y);
      fit(f.left+left,f.top+top,wide,high,'fight');
      followed='';
    }
    // The view goes along with the turn: whoever acts now is in sight.
    if(followed!==combat.activeActorId){followed=combat.activeActorId;bring(followed);}
    const key=JSON.stringify([f,combat.width,combat.height,combat.cells,combat.standard?.zones,combat.activeActorId,
      (combat.units||[]).map(u=>[u.id,u.x,u.y,u.team,u.name,u.withdrawn,u.standard?.dead,u.standard?.zeroHitPointUnconscious,u.hitPoints,u.maxHitPoints,u.weapon,u.strike]),
      [...view.moves.values()].map(m=>[m.target,m.available,m.details?.cost,m.details?.note]),
      targeting&&[targeting.hint,[...targeting.targets].map(([id,list])=>[id,list.map(o=>o.available)])],
      (view.groups||[]).flatMap(g=>g.options).filter(o=>o.aim).map(o=>[o.target,o.edge,o.hitChance]),
      [...view.attacks].map(([id,list])=>[id,list.map(o=>[o.available,o.reason,o.edge,o.edgeWhy,o.hitChance])]),
      view.self,busy,going,picking?.options.map(o=>[o.target,o.available,o.area])]);
    if(key===drawn)return;
    drawn=key;
    grid.style.left=f.left+'px';grid.style.top=f.top+'px';grid.style.width=w+'px';grid.style.height=hgt+'px';
    grid.style.setProperty('--cell',f.cell+'px');grid.classList.toggle('is-bare',!framed);
    const at=(node,cx,cy)=>{node.style.left=cx*f.cell+'px';node.style.top=cy*f.cell+'px';node.style.width=node.style.height=f.cell+'px';return node;};
    // Where each token stood before this drawing, so a moved one slides from there (FLIP).
    const was=new Map([...tokens].map(([id,t])=>[id,[t.offsetLeft,t.offsetTop]]));
    const nodes=[],named=nameUnits(combat.units);cell=f.cell;tokens.clear();marks=new Set();
    for(const cell of combat.cells||[])
      // A drawn map shows its walls and furniture itself; ground that slows is marked on it too.
      if(cell.terrain&&cell.terrain!=='normal'&&cell.terrain!=='open'&&(cell.terrain==='difficult'||USABLE[cell.terrain]||!framed))marks.add(cell.terrain),nodes.push(at(h('div.pl-cell',{'data-terrain':cell.terrain,...USABLE[cell.terrain]?{title:USABLE[cell.terrain][1]}:{}},USABLE[cell.terrain]?glyph(USABLE[cell.terrain][0]):null),cell.x,cell.y));
    // Entangle's vines: difficult ground while the spell lasts.
    for(const zone of combat.standard?.zones||[])
      for(const [x,y] of zone.cells)if(x>=0&&y>=0&&x<combat.width&&y<combat.height)marks.add('difficult'),nodes.push(at(h('div.pl-cell',{'data-terrain':'difficult'}),x,y));
    // The reach of this turn's movement is outlined: a cell draws the sides that face a cell it cannot walk to.
    const reach=new Set([...view.moves.values()].filter(o=>o.available).map(o=>o.target));
    const stand=(combat.units||[]).find(u=>u.id===view.self);if(stand)reach.add(stand.x+','+stand.y);
    if(view.mine&&!targeting&&!picking)for(const option of view.moves.values()){
      const [cx,cy]=option.target.split(',').map(Number);
      if(!Number.isInteger(cx)||!Number.isInteger(cy))continue;
      const cost=option.details?.cost||'',risk=/^会引发借机攻击[^。]*/.exec(option.details?.note||'')?.[0]||'';
      if(option.available)marks.add(risk?'risk':'move');
      // aria-disabled, not disabled: a closed cell still shows the server's reason on hover.
      nodes.push(at(h('button.pl-cell.is-move',{type:'button','aria-disabled':busy||!option.available?'true':null,'data-risk':risk?'true':null,
        title:option.available?[cost,risk].filter(Boolean).join(' · '):option.reason,'aria-label':option.label+(option.available?'':'，'+option.reason),
        onclick:()=>{if(!busy&&option.available){if(!risk)going=[cx,cy];onMove(option);}},
        // The way the engine will walk, drawn while pointing at the cell.
        onpointerenter:()=>showPath(option),onpointerleave:hidePath,onfocus:()=>showPath(option),onblur:hidePath},
        h('span',{},(cost.replace(/移动$/,'')||'移动')+(risk?' · 借机':''))),cx,cy));
      if(option.available)nodes.at(-1).dataset.edge=[[0,-1,'t'],[1,0,'r'],[0,1,'b'],[-1,0,'l']].filter(([dx,dy])=>!reach.has((cx+dx)+','+(cy+dy))).map(e=>e[2]).join('');
    }
    // On the seat's own turn the board's edge stands out: from an edge cell the party can leave the fight.
    if(view.mine&&!targeting&&!picking)marks.add('retreat'),nodes.push(h('div.pl-retreat-edge',{'aria-hidden':'true'},h('span',{},'走到边缘可撤退')));
    // The click shows at once: a faint self stands where it is going until the server's move plays.
    if(!busy)going=null;
    const self=going&&(combat.units||[]).find(u=>u.id===view.self);
    if(self)nodes.push(at(h('div.pl-token.pl-going',{'data-team':self.team,'data-self':'true','aria-hidden':'true'},...tokenBody(self,named.get(self.id).mark)),going[0],going[1]));
    // On the seat's turn its weapon's reach stands around it: melee as far as it strikes, a ranged weapon
    // to its normal range and, fainter, its long range. Distances count every square as 5 feet.
    const me=(combat.units||[]).find(u=>u.id===view.self),strike=view.mine&&!picking?me?.strike:null;
    if(strike&&me){
      const feet=combat.cellFeet||5;
      for(const [range,kind] of [[strike.long,'long'],[strike.normal,'normal'],[strike.reach,'melee']]){
        if(!(range>0))continue;
        marks.add(kind);
        const r=Math.floor(range/feet),x0=Math.max(0,me.x-r),y0=Math.max(0,me.y-r),x1=Math.min(combat.width-1,me.x+r),y1=Math.min(combat.height-1,me.y+r);
        const box=h('div.pl-reach',{'data-kind':kind,'data-aiming':String(!!targeting),'aria-hidden':'true'});
        Object.assign(box.style,{left:x0*f.cell+'px',top:y0*f.cell+'px',width:(x1-x0+1)*f.cell+'px',height:(y1-y0+1)*f.cell+'px'});
        nodes.push(box);
      }
    }
    const unitName=id=>{const u=(combat.units||[]).find(u=>u.id===id);return !u?'':named.get(id).name+(u.id===view.self?'（你）':u.team==='enemy'?'':'（同伴）');};
    // One cell per place: a spell castable with several slots offers each at the same place, and the
    // card after the click asks which slot pays.
    const places=new Map();
    for(const option of picking?.options||[])if(option.area){const k=option.area.x+','+option.area.y;places.set(k,[...(places.get(k)||[]),option]);}
    // A few places are dots; many (a long-range area) are one region outlined like the move reach.
    const many=places.size>12,openPlaces=new Set([...places].filter(([,list])=>list.some(o=>o.available)).map(([k])=>k));
    for(const list of places.values()){
      const first=list.find(o=>o.available)||list[0],a=first.area,open=!!first.available&&!busy;
      const reach=first.available?'波及：'+(a.targets.map(unitName).filter(Boolean).join('、')||'无人'):first.reason;
      const show=()=>{hover=a;showArea();onArea(a.targets);},leave=()=>{if(hover===a){hover=null;showArea();onArea([]);}};
      nodes.push(at(h('button.pl-cell.is-center',{type:'button','aria-disabled':open?null:'true',title:reach,'aria-label':'位置 '+a.x+','+a.y+'，'+reach,
        onpointerenter:show,onpointerleave:leave,onfocus:show,onblur:leave,onclick:()=>{if(open)onPick(list);}}),a.x,a.y));
      if(many){const cell=nodes.at(-1);cell.dataset.many='true';
        if(first.available)cell.dataset.edge=[[0,-1,'t'],[1,0,'r'],[0,1,'b'],[-1,0,'l']].filter(([dx,dy])=>!openPlaces.has((a.x+dx)+','+(a.y+dy))).map(e=>e[2]).join('');}
    }
    nodes.push(footprint);
    // Targeting rings the units it offers; an attack also rings every other enemy with its reason.
    for(const unit of combat.units||[]){
      if(unit.withdrawn)continue;
      const options=targeting?.targets.get(unit.id)||[],open=options.some(o=>o.available);
      const aim=!!targeting&&!unit.standard?.dead&&(options.length>0||targeting.foes&&unit.team==='enemy');
      const why=open?'':options[0]?.reason||'当前不能攻击这个目标';
      // On the seat's own turn an enemy is attacked by clicking it; its hover says why when it cannot be.
      const strike=!targeting&&!picking&&view.mine&&unit.team==='enemy'&&!unit.standard?.dead?view.attacks.get(unit.id)||[]:[];
      const struck=strike.some(o=>o.available)&&!busy;
      const {name,mark}=named.get(unit.id);
      const spells=view.mine&&unit.team==='enemy'&&!unit.standard?.dead?(view.groups||[]).flatMap(g=>g.options).filter(o=>o.aim===unit.id&&o.available&&o.hitChance!=null):[];
      // Attacking it now would be with Advantage or Disadvantage: an arrow on its token says so before the click.
      const edge=unit.team==='enemy'?sharedEdge(aim?options:struck?strike:spells):'';
      if(edge)marks.add(edge==='advantage'?'better':'worse');
      const token=at(h('button.pl-token',{type:'button','data-unit':unit.id,'data-team':unit.team,
        'data-self':String(unit.id===view.self),'data-current':String(unit.id===combat.activeActorId),'data-dead':String(!!unit.standard?.dead),'data-yielded':String(!!unit.standard?.yielded),
        'data-down':String(!!unit.standard?.zeroHitPointUnconscious&&!unit.standard?.dead),
        'data-aim':aim?(open?'open':'closed'):null,'data-strike':struck?'open':null,'aria-disabled':aim&&open&&!busy||struck?null:'true',
        'aria-label':name+(aim?(open?'，可'+targeting.verb:'，'+why):struck?'，可攻击':'')+(edge?'，'+EDGES[edge]:''),
        onclick:()=>{if(aim&&open&&!busy)onTarget(unit.id,options);else if(struck)onTarget(unit.id,strike);}},...tokenBody(unit,mark,edge)),unit.x,unit.y);
      token.style.fontSize=Math.round(f.cell*.36)+'px';
      const ways=[...(aim&&open?options:strike).filter(o=>o.available),...(aim?[]:spells)],shut=aim&&!open?why:!ways.length&&strike.length?strike[0].reason:'';
      pop.hover(token,()=>targetLines(unit,ways,shut,name),{delay:80,side:'over'});
      nodes.push(token);tokens.set(unit.id,token);
    }
    grid.replaceChildren(...nodes);drawLegend();
    if(!still())for(const [id,token] of tokens){
      const from=was.get(id);if(!from)continue;
      const dx=from[0]-token.offsetLeft,dy=from[1]-token.offsetTop;
      if(dx||dy)token.animate?.([{transform:`translate(${dx}px,${dy}px)`},{transform:'translate(0,0)'}],{duration:STEP.move-20,easing:'cubic-bezier(.3,.6,.3,1)'});
    }
    showArea();
  }
  function showArea(){
    const a=hover,combat=view?.combat;
    footprint.hidden=!a||!combat;
    for(const [id,token] of tokens)if(a?.targets.includes(id))token.setAttribute('data-hit','true');else token.removeAttribute('data-hit');
    if(footprint.hidden)return;
    // A cube or a cone lists its cells; the rest spread around their centre.
    const [x0,y0,x1,y1]=a.cells?[Math.min(...a.cells.map(c=>c[0])),Math.min(...a.cells.map(c=>c[1])),Math.max(...a.cells.map(c=>c[0])),Math.max(...a.cells.map(c=>c[1]))]
      :[Math.max(0,a.x-a.radius),Math.max(0,a.y-a.radius),Math.min(combat.width-1,a.x+a.radius),Math.min(combat.height-1,a.y+a.radius)];
    footprint.style.left=x0*cell+'px';footprint.style.top=y0*cell+'px';
    footprint.style.width=(x1-x0+1)*cell+'px';footprint.style.height=(y1-y0+1)*cell+'px';
    footprint.classList.toggle('is-cells',!!a.cells);
    // Positions go through the style object: the page's CSP refuses inline style attributes.
    footprint.replaceChildren(...(a.cells||[]).map(([x,y])=>{const i=h('i');Object.assign(i.style,{left:(x-x0)*cell+'px',top:(y-y0)*cell+'px',width:cell+'px',height:cell+'px'});return i;}));
  }
  // The pane changed size on purpose (the big map opened or closed): frame it afresh.
  function reframe(){
    if(view?.combat){fitted='';drawGrid();}
    else if(!image.hidden)frameExplore();
  }
  // The tokens on the place's map; a fight draws every unit on its grid instead.
  async function readParty(){
    const map=currentSceneMap(library);
    if(!map){party=null;drawParty();return;}
    let board;try{board=await read('map-board',{mapId:map.id});}catch{return;}
    if(currentSceneMap(library)?.id!==map.id)return;
    const before=JSON.stringify(party);
    party={mapId:map.id,tokens:board.tokens.filter(t=>t.onMap)};
    if(JSON.stringify(party)===before)return;
    drawParty();
  }
  function drawParty(){
    const map=!view&&!image.hidden?currentSceneMap(library):null;
    const list=map&&party?.mapId===map.id&&shown===map.id+':'+map.contentHash?party.tokens:[];
    const key=JSON.stringify([list,image.naturalWidth,image.naturalHeight]);
    if(key===partyKey)return;
    partyKey=key;
    partyLayer.replaceChildren(...list.map(t=>{
      const person=t.actorId?null:people().find(n=>n.name===t.name&&n.portrait);
      const face=faces.face(t.actorId?{id:t.actorId,team:'party',name:t.name}:{team:'enemy',name:t.name,portrait:person?.portrait},members());
      const node=h('div.pl-token',{'data-actor':t.actorId||null,'data-unit':t.actorId||null,'data-self':String(!!t.canControl),'data-dead':String((t.conditions||[]).includes('Dead')),title:t.name,'aria-label':t.name},
        h('i',{'data-face':face?.kind||null},face?.node||(t.name||'?').slice(0,1)));
      node.style.left=t.x*image.naturalWidth+'px';node.style.top=t.y*image.naturalHeight+'px';
      return node;
    }));
  }
  function setLibrary(value){library=value;void load();drawPins();void readParty();}
  function setTravel(options,map){travel=options;known=map||null;drawPins();}
  // A fight is played back, not jumped to: each new record of the battle log (a step, an attack, a turn)
  // is shown in order from the units' state it recorded, with the token sliding, the blow landing and
  // the damage rising over its target; the newest view is drawn when the playback ends.
  // explored: this page has shown the map outside a fight, so a fight that now begins began in front of
  // the player and is played from its initiative (foes who act first included); a page opened mid-fight
  // shows where it stands.
  let played={combat:'',through:0},playing=false,latest=null,explored=false;
  // Nor for a page nobody sees: its timers crawl, and whoever comes back to it wants to know how things stand.
  const still=()=>document.hidden||globalThis.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
  const pause=ms=>new Promise(resolve=>setTimeout(resolve,ms));
  // Whether this fight has records the map has yet to play: a fight that has ended is left once it has been seen to end.
  function unseen(c){return !!c&&c.id===played.combat&&!still()&&(playing||(c.log||[]).some(e=>e.sequence>played.through&&e.presentation?.units?.length));}
  function setCombat(next,state={}){
    latest=[next,state];
    if(playing)return;
    // A fight that has just ended (state.ended) still plays its last records before the map leaves it.
    const c=next?.combat||state.ended||null;
    if(!c){played={combat:'',through:0};explored=true;return show(next,state);}
    const through=Math.max(0,...(c.log||[]).map(e=>e.sequence));
    if(played.combat!==c.id){
      if(!next)return show(next,state);
      const fresh=played.combat==='',start=(c.log||[]).find(e=>e.kind==='initiative');
      if(!fresh||c.round===1&&through<=12)announce('战斗开始');
      if(!explored||!start||still()){played={combat:c.id,through};return show(next,state);}
      played={combat:c.id,through:start.sequence-1};
      // Drawn first as it stood at initiative, so the foes' first turns are seen from the start.
      const at=new Map((c.log||[]).filter(e=>e.kind==='initiative').flatMap(e=>e.presentation?.units||[]).map(m=>[m.id,m]));
      show({...next,combat:{...c,activeActorId:'',units:(c.units||[]).map(u=>at.has(u.id)?{...u,x:at.get(u.id).x,y:at.get(u.id).y,hitPoints:at.get(u.id).hitPoints}:u)},
        moves:new Map(),attacks:new Map(),mine:false},{busy:true});
    }
    const steps=(c.log||[]).filter(e=>e.sequence>played.through&&e.presentation?.units?.length);
    played.through=Math.max(played.through,through);
    if(!steps.length||still()||!view?.combat)return show(next,state);
    void play(steps,next?'':c.status);
  }
  const ENDS={victory:'胜利',defeated:'落败',retreated:'撤退',truce:'停手'};
  async function play(steps,end=''){
    playing=true;
    const units=new Map((view.combat.units||[]).map(u=>[u.id,{...u,standard:{...(u.standard||{})}}]));
    let active=view.combat.activeActorId,round=view.combat.round||0;
    // A turn passing back to someone earlier in the order starts the next round.
    const order=view.combat.turnOrder||[];
    // onPlaying(on, whose turn shows, the last record shown, the units as shown, the round shown): the
    // events, the party and the turn order follow the board, not the server's newest state.
    onPlaying(true,active,steps[0].sequence-1,[...units.values()],round);
    while(hold())await pause(100);
    const told=new Map();
    try{
      for(const entry of steps){
        if(document.hidden){end='';break;}
        const before=new Map([...units].map(([id,u])=>[id,u.hitPoints]));
        for(const m of entry.presentation.units){
          const u=units.get(m.id);if(!u)continue;
          Object.assign(u,{x:m.x,y:m.y,hitPoints:m.hitPoints,withdrawn:m.withdrawn});
          u.standard={...u.standard,dead:m.dead,zeroHitPointUnconscious:m.hitPoints<=0&&!m.dead};
        }
        const next=entry.presentation.activeActorId;
        if(next&&next!==active){if(order.indexOf(next)<=order.indexOf(active))round++;active=next;}
        onPlaying(true,active,entry.sequence,[...units.values()],round);
        const base=latest[0]||view;
        show({...base,combat:{...base.combat,round,units:[...units.values()],activeActorId:active},moves:new Map(),attacks:new Map(),mine:false},{busy:true});
        const attack=entry.attack,target=attack?entry.presentation.units.find(u=>u.id!==entry.actorId)?.id:null;
        if(attack&&target)lunge(entry.actorId,target);
        // The blow's own damage rises as it lands; the records that then lower the hit points repeat it.
        // A critical hit flashes and shakes the table; a miss is dodged; a natural 1 makes the attacker stumble.
        if(attack&&target&&(attack.hit||attack.graze)&&attack.damage>0){
          float(target,(attack.critical?'重击 ':'')+'-'+attack.damage,attack.critical?'crit':'hurt');shake(target);flash(target);told.set(target,(told.get(target)||0)+attack.damage);
          if(attack.critical)critical(target);
        }else if(attack&&target&&attack.selected===1){float(entry.actorId,'大失败','fumble');stumble(entry.actorId);}
        else if(attack&&target){float(target,'未命中','miss');dodge(target,entry.actorId);}
        if(attack&&(attack.selected===20||attack.selected===1))onNatural(attack.selected,entry.actorId);
        for(const [id,u] of units){
          const delta=u.hitPoints-(before.get(id)??u.hitPoints);
          if(delta<0){const owed=told.get(id)||0;if(owed>0){told.set(id,Math.max(0,owed+delta));continue;}float(id,String(delta),'hurt');shake(id);flash(id);}
          else if(delta>0)float(id,'+'+delta,'heal');
        }
        // One who drops this step falls: standing, then tipped over and greyed as the record leaves them.
        for(const [id,u] of units)if(before.get(id)>0&&u.hitPoints<=0)fall(id);
        if(entry.kind==='turn'&&active===view.self)announce('你的回合');
        // Initiative records only set where everyone stands when the fight begins.
        if(entry.kind!=='initiative')await pause(entry.kind==='combat.move'?STEP.move:attack?STEP.attack:entry.kind==='turn'?STEP.turn:STEP.other);
      }
      if(ENDS[end]){announce(ENDS[end]);await pause(1500);}
    }finally{
      // What was recorded meanwhile is played on without a gap: the playback is over when nothing is left to show.
      playing=false;
      const [next,state]=latest;setCombat(next,state);
      if(!playing)onPlaying(false);
    }
  }
  function lunge(from,to){
    const a=tokens.get(from),b=tokens.get(to);if(!a||!b||!a.animate)return;
    const dx=(b.offsetLeft-a.offsetLeft)*.3,dy=(b.offsetTop-a.offsetTop)*.3;
    a.animate([{transform:'translate(0,0)'},{transform:`translate(${dx}px,${dy}px)`,offset:.4},{transform:'translate(0,0)'}],{duration:360,easing:'ease-out'});
  }
  // The target steps aside, away from the attacker, and back.
  function dodge(id,from){
    const a=tokens.get(id),b=tokens.get(from);if(!a?.animate)return;
    const dx=b?a.offsetLeft-b.offsetLeft:1,dy=b?a.offsetTop-b.offsetTop:0,len=Math.hypot(dx,dy)||1;
    // Sideways to the line of the blow.
    const sx=-dy/len*cell*.35,sy=dx/len*cell*.35;
    a.animate([{transform:'translate(0,0)'},{transform:`translate(${sx}px,${sy}px)`,offset:.35},{transform:`translate(${sx}px,${sy}px)`,offset:.6},{transform:'translate(0,0)'}],{duration:520,delay:140,easing:'ease-out'});
  }
  function stumble(id){
    tokens.get(id)?.animate?.([{transform:'rotate(0)'},{transform:'rotate(-14deg) translateY(6%)'},{transform:'rotate(10deg)'},{transform:'rotate(-4deg)'},{transform:'rotate(0)'}],{duration:620,easing:'ease-out'});
  }
  // A ring of light from the struck token and a short shake of the whole table.
  function critical(id){
    const t=tokens.get(id);if(!t)return;
    const ring=h('div.pl-crit-ring',{'aria-hidden':'true'});
    Object.assign(ring.style,{left:(grid.offsetLeft+t.offsetLeft+cell/2)+'px',top:(grid.offsetTop+t.offsetTop+cell/2)+'px',width:cell*3+'px',height:cell*3+'px'});
    layer.append(ring);setTimeout(()=>ring.remove(),900);
    slot.animate?.([{transform:'translate(0,0)'},{transform:'translate(-6px,3px)'},{transform:'translate(5px,-4px)'},{transform:'translate(-3px,2px)'},{transform:'translate(0,0)'}],{duration:360,delay:120});
  }
  // The struck token flashes red.
  function flash(id){
    tokens.get(id)?.querySelector('i')?.animate?.([{filter:'none'},{filter:'brightness(1.7) sepia(1) saturate(6) hue-rotate(-30deg)'},{filter:'none'}],{duration:360,delay:140});
  }
  function fall(id){
    tokens.get(id)?.animate?.([{opacity:1,filter:'none',transform:'none'},{opacity:1,filter:'none',transform:'none',offset:.4},
      {opacity:.4,filter:'grayscale(1)',transform:'translateY(10%) rotate(-16deg)'}],{duration:900,easing:'ease-in'});
  }
  function shake(id){
    tokens.get(id)?.animate?.([{transform:'translateX(0)'},{transform:'translateX(-6%)'},{transform:'translateX(5%)'},{transform:'translateX(-3%)'},{transform:'translateX(0)'}],{duration:320,delay:160});
  }
  // A number (or a word) rising from a token and fading, drawn on the map layer so a redraw keeps it.
  function float(id,text,kind){
    const t=tokens.get(id);if(!t)return;
    const node=h('div.pl-float',{'data-kind':kind,'aria-hidden':'true'},text);
    Object.assign(node.style,{left:(grid.offsetLeft+t.offsetLeft+cell/2)+'px',top:(grid.offsetTop+t.offsetTop)+'px',fontSize:Math.round(cell*(kind==='crit'?.5:.38))+'px'});
    layer.append(node);setTimeout(()=>node.remove(),1400);
  }
  function announce(text){
    if(still())return;
    banner.textContent=text;banner.hidden=false;banner.classList.remove('is-on');void banner.offsetWidth;banner.classList.add('is-on');
    clearTimeout(announce.timer);announce.timer=setTimeout(()=>{banner.hidden=true;banner.classList.remove('is-on');},1700);
  }
  function show(next,state={}){
    view=next;targeting=state.targeting||null;picking=state.picking||null;busy=!!state.busy;
    if(!picking&&hover){hover=null;onArea([]);}
    slot.classList.toggle('is-fight',!!view);slot.classList.toggle('is-aiming',targeting||!!picking);slot.classList.toggle('is-picking',!!picking);
    hint.hidden=!view||!targeting&&!picking;
    hint.textContent=picking?'在地图上选择「'+picking.label.replace(/（[^（]*）$/,'')+'」的位置 · Esc 取消':targeting?.hint||'';
    // In a fight the turn order hangs over the window's top: the hint sits just under it.
    hint.style.top=!hint.hidden&&view?.combat?room().top-8+'px':'';
    if(!view&&fitted){fitted='';if(!image.hidden)frameExplore();}
    if(library&&(wanted()?.key||'')!==shown)void load();
    drawGrid();drawPins();
  }

  // Pan only after the pointer has travelled, so a press on a cell or token stays a click.
  // Only a press or a wheel over the map itself moves it; on the table around it nothing happens.
  function overMap(event){
    const r=(image.hidden?grid:image).getBoundingClientRect();
    return event.clientX>=r.left&&event.clientX<=r.right&&event.clientY>=r.top&&event.clientY<=r.bottom;
  }
  slot.addEventListener('pointerdown',event=>{
    if(event.button!==0||image.hidden&&grid.hidden||!overMap(event))return;
    press={id:event.pointerId,startX:event.clientX,startY:event.clientY,fromX:x,fromY:y,dragging:false};moved=false;
    // Held still, the press points: everyone sees the place flash (Roll20 and Foundry do the same).
    clearTimeout(pointing);if(onPing)pointing=setTimeout(()=>{if(press&&!press.dragging){moved=true;point(press.startX,press.startY,'look');}},450);
  });
  slot.addEventListener('pointermove',event=>{
    if(press?.id!==event.pointerId)return;
    const dx=event.clientX-press.startX,dy=event.clientY-press.startY;
    if(!press.dragging&&Math.hypot(dx,dy)<DRAG)return;
    if(!press.dragging){press.dragging=true;moved=true;framing=null;slot.setPointerCapture(event.pointerId);slot.classList.add('is-dragging');}
    x=press.fromX+dx;y=press.fromY+dy;place();
  });
  const release=event=>{clearTimeout(pointing);if(press?.id===event.pointerId){press=null;slot.classList.remove('is-dragging');}};
  slot.addEventListener('pointerup',release);slot.addEventListener('pointercancel',release);
  slot.addEventListener('click',event=>{if(moved){moved=false;event.stopPropagation();event.preventDefault();}},true);
  slot.addEventListener('contextmenu',event=>{
    if(!onPing||image.hidden&&grid.hidden||!overMap(event))return;
    event.preventDefault();const px=event.clientX,py=event.clientY,spot=h('i.pl-sign-spot');
    const box=layer.getBoundingClientRect();spot.style.left=(px-box.left)/scale+'px';spot.style.top=(py-box.top)/scale+'px';
    signLayer.querySelector('.pl-sign-spot')?.remove();signLayer.append(spot);
    pop.menuAt(spot,[['look','看这里'],['danger','小心']].map(([word,label])=>h('button.btn.btn-sm',{type:'button',onclick:()=>{spot.remove();point(px,py,word);}},label)));
  });
  // A place on the drawn map as shares of it: the same place on every screen, whatever its zoom.
  const plate=()=>view?view.layout?.mapId||view.combat?.id||'':currentSceneMap(library)?.id||'';
  function point(px,py,word){
    const box=layer.getBoundingClientRect();
    if(box.width&&box.height&&plate())onPing({mapId:plate(),x:Math.min(1,Math.max(0,(px-box.left)/box.width)),y:Math.min(1,Math.max(0,(py-box.top)/box.height)),word});
  }
  function sign(node,left,top){
    node.style.left=left+'px';node.style.top=top+'px';signLayer.append(node);setTimeout(()=>node.remove(),5000);
  }
  function ping({mapId,x:sx,y:sy,word},name){
    if(mapId!==plate())return;
    sign(h('div.pl-ping',{'data-word':word||'look'},h('i'),h('i'),h('span',{},[name,word==='danger'?'小心':''].filter(Boolean).join('：'))),sx*(parseFloat(layer.style.width)||0),sy*(parseFloat(layer.style.height)||0));
  }
  // A word over whoever says it, where their token stands.
  function said(id,text){
    const token=tokens.get(id)||partyLayer.querySelector(`[data-actor="${CSS.escape(id)}"]`);if(!text||!token?.isConnected)return;
    const box=layer.getBoundingClientRect(),at=token.getBoundingClientRect();
    sign(h('div.pl-said',{},text),(at.left+at.width/2-box.left)/scale,(at.top-box.top)/scale);
  }
  // A wheel or a pinch moves one step once it has turned far enough.
  let wheeled=0;
  slot.addEventListener('wheel',event=>{
    if(image.hidden&&grid.hidden||!overMap(event))return;
    event.preventDefault();
    wheeled+=event.deltaY;if(Math.abs(wheeled)<80)return;
    const box=slot.getBoundingClientRect();
    zoomBy(wheeled<0?1:-1,event.clientX-box.left,event.clientY-box.top);wheeled=0;
  },{passive:false});
  // One zoom step in (1) or out (-1) about a point of the plate (its middle by default).
  function zoomBy(direction,px=slot.clientWidth/2,py=slot.clientHeight/2){
    if(image.hidden&&grid.hidden)return;
    const at=Math.max(0,Math.min(STEPS[mode].length-1,step+direction));if(at===step)return;
    step=at;const next=stepScale();
    x=px-(px-x)*next/scale;y=py-(py-y)*next/scale;scale=next;framing=null;place();
  }
  new ResizeObserver(()=>{if(framing){fit(...framing);if(view?.combat)bring(view.combat.activeActorId);}else place();}).observe(slot);
  // Moves the view just far enough for one combatant to stand clear of the free part's edges.
  function bring(id){
    const u=view?.combat?.units?.find(u=>u.id===id);if(!u)return;
    const f=gridFrame(view.layout,onImage()),r=room(inset()),margin=f.cell*scale*1.5,from=[x,y];
    const into=(at,least,size)=>{const m=Math.min(margin,size/2);return Math.max(least+m,Math.min(least+size-m,at))-at;};
    x+=Math.round(into(x+(f.left+(u.x+.5)*f.cell)*scale,r.left,r.width));y+=Math.round(into(y+(f.top+(u.y+.5)*f.cell)*scale,r.top,r.height));place();
    if(!still()&&(x!==from[0]||y!==from[1]))layer.animate?.([{transform:`translate(${from[0]}px,${from[1]}px) scale(${scale})`},{transform:layer.style.transform}],{duration:320,easing:'ease-out'});
  }
  // A unit picked in the turn order or the party window: its token comes to the middle of the free part of the map and beats once.
  function centreOn(id){
    const token=tokens.get(id)||partyLayer.querySelector(`[data-actor="${CSS.escape(id)}"]`);if(!token?.isConnected)return;
    const box=layer.getBoundingClientRect(),at=token.getBoundingClientRect(),r=view?.combat?room(inset()):room(),from=[x,y];
    x=Math.round(r.left+r.width/2-(at.left+at.width/2-box.left));y=Math.round(r.top+r.height/2-(at.top+at.height/2-box.top));place();
    if(x!==from[0]||y!==from[1])framing=null;
    if(still())return;
    if(x!==from[0]||y!==from[1])layer.animate?.([{transform:`translate(${from[0]}px,${from[1]}px) scale(${scale})`},{transform:layer.style.transform}],{duration:240,easing:'ease-out'});
    token.querySelector('i')?.animate?.([{transform:'scale(1)'},{transform:'scale(1.18)'},{transform:'scale(1)'}],{duration:420,delay:200,easing:'ease-out'});
  }
  // The picture a combatant shows on its token, for the turn order above the map.
  function face(id){const u=view?.combat?.units?.find(x=>x.id===id);return u?faces.face(u,members())?.node||null:null;}
  // A party member's drawn portrait (not the class emblem), in or out of a fight.
  function portrait(id){const f=faces.face({id,team:'party'},members());return f?.kind==='portrait'?f.node:null;}
  // The hour and the weather (SceneView: minute, weather).
  function sky(scene){
    const light=skyLight(scene?.minute,scene?.weather);
    skyLayer.style.background=light?.color||'';
    // A place without a map shows its picture instead (backdrop.js): the same light lies on it.
    (slot.closest?.('.pl-map')||slot).style.setProperty?.('--sky',light?.color||'transparent');
    weatherLayer.dataset.weather=scene?.weather==='rain'||scene?.weather==='fog'?scene.weather:'';
  }
  return {update:setLibrary,sky,combat:setCombat,unseen,travel:setTravel,reframe,redraw,face,portrait,ping,said,centreOn,dispose:()=>{clear('');faces.dispose();}};
}
