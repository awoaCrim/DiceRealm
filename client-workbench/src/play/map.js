// The map window: the current scene's published player map lies in it. Dragging it pans, the wheel over it zooms around the
// pointer, and the corner buttons zoom or reset. In a fight the plate lays the tactical grid over the
// battle's frozen map (docs/maps.md); when that exact
// image is not readable the grid stands alone. Cells and targets come only from combat.js's view.
import {h,svgNode,touching} from '../dom.js';
import {skyLight} from './sky.js';
import {icon} from '../icons.js';
import {glyph,plainSign} from '../glyphs.js';
import {createPlaces} from './places.js';
import {createFaces,barShare,armBadge} from './faces.js';
import {hasArt} from './art.js';
import {createPop,pressAway} from './pop.js';
import {createKeeper} from './keep.js';
import {hold as heldDown} from './hold.js';
import {nameUnits} from './units.js';
import {unitHealth,danger,WOUND,stances,spells} from './model.js';
import {playerText} from './wording.js';
import {combatUnitConditions} from '../combat-reader.js';
import {EDGES,edgeText,oddsText,sharedEdge,deedName} from './combat.js';
import {ruleName} from '../rule-labels.js';

const CELL=64; // pixels per cell when the grid stands alone
const DRAG=4;  // pointer travel before a press becomes a pan instead of a click
// How long each record of a fight holds the stage while it is played back, in milliseconds.
const STEP={move:240,attack:1000,turn:650,other:320,cue:1000};
// A drop to 0 HP is played as a fall, and death speaks for itself.
const UNSAID=new Set(['Dead','Unconscious']),GOOD=new Set(['Invisible']);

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
// One word each beside the feet: the square is red, and the question a click asks says it whole.
const RISKS={opportunity:'借机',fire:'火'};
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
    const lead=list.find(m=>m.kind==='scene'&&m.state==='current')||list.find(m=>m.kind==='scene')||list[0];
    return {x:lead.x,y:lead.y,lead,others:list.filter(m=>m!==lead)};
  });
}
// Where the party can leave a fight: over the map's edge while any of it is open ground, and at the squares inside it that lead out.
export function waysToLeave(combat){
  const shut=new Set((combat.cells||[]).filter(c=>!['normal','open','difficult','fire'].includes(c.terrain||'open')).map(c=>c.x+','+c.y)),{width,height}=combat;
  let open=false;
  for(let y=0;y<height&&!open;y++)for(let x=0;x<width;x++)if((!x||!y||x===width-1||y===height-1)&&!shut.has(x+','+y)){open=true;break;}
  return {open,steps:combat.standard?.leave||[]};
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
// Ground a fight can use, marked on every map: the sign and what it does (the server's StandardCombatGround), unless the
// adventure has this place's ground do otherwise (the fight's standard.ground).
const USABLE={fire:['fire','火：踏进或被推进去，受 1d10 火焰伤害'],topple:['barrel','杂物堆：可以推倒砸人，1d10 钝击并倒地'],gap:['pit','边缘：被推下去受 2d6 钝击伤害并倒地']};
// What the marks on a battle map mean, for the legend: only those that are on it now are listed.
const LEGEND=[['move','走得到'],['melee','近战够得着'],['normal','正常射程'],['long','远射程，攻击有劣势'],['worse','攻击它有劣势'],['better','攻击它有优势'],['difficult','困难地形，移动耗费加倍'],['blocked','不可通行'],
  ...Object.entries(USABLE).map(([kind,[,text]])=>[kind,text]),['retreat','走到虚线处可撤退']];
export function createMapPane(slot,{read,onMove,onTarget,onPick,onCancel=()=>{},onTravel=null,onSay=null,onMapless,inset=()=>0,members=()=>[],people=()=>[],onPlaying=()=>{},onFaces=()=>{},onPing=null,onArea=()=>{},onHand=()=>{},names=()=>'',seat=()=>0,onNatural=()=>{},onCue=()=>{},hold=()=>false,placesSlot=slot,zoomSlot=slot,table:tableTop=null}){
  // A token is a piece standing on the map: its face, its side's ring, a shadow and a thin health bar.
  const faces=createFaces(read,()=>{redraw();onFaces();});
  // Called again once the art index arrives (the workbench reads it after building the pane).
  function redraw(){drawn='';partyKey='';table();drawGrid();drawParty();}
  function tokenBody(unit,edge=''){
    const face=faces.face(unit,members()),share=barShare(unit),bar=share==null?null:h('s');
    if(bar){bar.style.width=Math.round(share*100)+'%';if(unit.team!=='enemy')bar.dataset.level=danger(share);}
    // What the rules hold against it stands on it in signs, the words on its card.
    const signs=(unit.standard?.dead?['死亡']:[unit.standard?.yielded?'投降':'',...combatUnitConditions(unit),...stances(unit).map(m=>m.label)]).map(word=>word&&plainSign(word))
      // Its spells stand as one sign for what helps it and one for what hinders it; the card names them.
      .concat(unit.standard?.dead?[]:[true,false].map(boon=>spells(unit).some(m=>m.boon===boon)?glyph('spark','',boon?'is-boon':'is-bane'):null)).filter(Boolean);
    // Three have room beside the piece; of more, two and how many others there are.
    // Pointed at, it shows them all: one that can be struck has no card to read them on (user 2026-12-29).
    if(signs.length>3){for(const sign of signs.slice(2))sign.classList.add('is-more');signs.push(h('b',{},'+'+(signs.length-2)));}
    return [h('i',{'data-face':face?.kind||null},face?face.node:icon('user')),signs.length?h('b.pl-token-signs',{'aria-hidden':'true'},...signs):null,
      // Its name stands over it while it acts, or while it is pointed at elsewhere: in the turn order, the events, the story.
      h('b.pl-token-name',{'aria-hidden':'true'},String(unit.name??'').trim()),face?.kind==='weapon'?null:armBadge(unit),edge?h('b.pl-token-edge',{'data-edge':edge,'aria-hidden':'true'}):null,bar?h('b.pl-token-hp',{},bar):null];
  }
  const image=h('img.pl-map-img',{alt:'',draggable:'false',hidden:true});
  // What the picture leaves free of the window is filled with the picture itself, out of focus: no black bars beside it.
  const behind=h('img.pl-map-behind',{alt:'','aria-hidden':'true',draggable:'false',hidden:true});
  const table=()=>{if(tableTop&&hasArt('interface','table'))tableTop.style.backgroundImage='url("/art/interface/table.png")';};table();
  const wash=h('div.pl-map-wash');
  // The hour's light lies on the map under the tokens; rain and fog fall over the whole window.
  const skyLayer=h('div.pl-map-sky',{'aria-hidden':'true'}),weatherLayer=h('div.pl-weather',{'aria-hidden':'true'});
  const grid=h('div.pl-grid',{hidden:true}),squares=createKeeper(grid);
  const pinLayer=h('div.pl-pins'),partyLayer=h('div.pl-map-party'),company=createKeeper(partyLayer),signLayer=h('div.pl-signs',{'aria-live':'polite'}),handLayer=h('div.pl-hands',{'aria-hidden':'true'});
  const layer=h('div.pl-map-layer',{},image,wash,skyLayer,pinLayer,partyLayer,grid,handLayer,signLayer);
  // Known places panned out of view get a chip on the edge; the pin under the pointer, its card.
  const edges=h('div.pl-edges');
  const empty=h('p.pl-map-empty'),note=h('p.pl-map-note',{hidden:true},'战斗底图暂不可读，只显示格位。');
  const hintLine=h('span'),hint=h('p.pl-map-hint',{hidden:true},hintLine,h('button.pl-map-cancel',{type:'button','aria-keyshortcuts':'Escape',onclick:()=>onCancel()},'取消'));
  // An area spell's reach from the centre under the pointer (or keyboard focus) while picking.
  const footprint=h('div.pl-area',{hidden:true}),tokens=new Map();
  const banner=h('div.pl-banner',{hidden:true,'aria-live':'polite'});
  // The legend is asked for, read and gone: the next press anywhere puts it away, so that it never stays over the board.
  let legendOpen=false,unwatchLegend=null;
  const showLegend=on=>{legendOpen=on;unwatchLegend?.();unwatchLegend=on?pressAway(node=>zoomer.contains(node)||legend.contains(node),()=>showLegend(false)):null;drawLegend();};
  const legend=h('ul.pl-legend',{hidden:true,'aria-label':'图例'}),legendButton=h('button.pl-legend-btn',{type:'button',hidden:true,'aria-label':'图例',title:'图例',onclick:()=>showLegend(!legendOpen)},'?');
  let marks=new Set();
  // Zoom in, out, and back to the framing the view opened with (the wheel and a pinch do the same).
  const zoomer=h('div.pl-zoom',{hidden:true},legendButton,
    h('button',{type:'button','aria-label':'放大',title:'放大',onclick:()=>zoomBy(1)},icon('plus')),
    h('button',{type:'button','aria-label':'缩小',title:'缩小',onclick:()=>zoomBy(-1)},icon('minus')),
    h('button',{type:'button','aria-label':'复位',title:'复位',onclick:()=>{if(view?.combat){fitted='';drawGrid();}else if(!image.hidden)frameExplore();}},icon('target')));
  function drawLegend(){
    const list=view?.combat?LEGEND.filter(([kind])=>marks.has(kind)):[];
    legendButton.hidden=!list.length;legendButton.setAttribute('aria-pressed',String(legendOpen));legend.hidden=!legendOpen||!list.length;
    legend.replaceChildren(...list.map(([kind,text])=>h('li',{},h('i',{'data-mark':kind,'aria-hidden':'true'},USABLE[kind]?glyph(USABLE[kind][0]):null),h('span',{},view.combat.standard?.ground?.[kind]||text))));
  }
  for(const type of ['pointerdown','wheel'])for(const node of [zoomer,legend])node.addEventListener(type,e=>e.stopPropagation(),{passive:true});
  slot.append(behind,layer,weatherLayer,banner,edges,empty,note,hint,legend);zoomSlot.append(zoomer);
  const pop=createPop(slot);
  // Known places as a list: the pane's content without a map image, a corner button over one.
  const places=createPlaces(placesSlot,{onTravel,onSay});
  // targeting: {hint, verb, targets: unit id -> choices, foes}; picking: an area spell's centres.
  let library=null,view=null,targeting=null,picking=null,busy=false,hover=null,cell=CELL,going=null;
  // Exploration: who the engine has set down on this place's map ({mapId, tokens}): the party and whoever the story has shown.
  let pins=[],pinKey='',travel=new Map(),known=null,party=null,partyKey='';
  let shown=null,loading=false,url='',scale=1,x=0,y=0,press=null,moved=false,pointing=null,fitted='',drawn='',framing=null,followed='';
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
    // Where the turn order hangs over the top of the plate, the battle starts below it.
    const b=slot.getBoundingClientRect(),gap=8,turns=slot.closest('.pl-stage')?.querySelector('.pl-turns:not([hidden])');
    const t=Math.max(gap,turns?Math.round(turns.getBoundingClientRect().bottom-b.top+12):0);
    return {left:gap,top:t,width:Math.max(120,b.width-2*gap),height:Math.max(120,b.height-gap-low-t)};
  }
  // In a fight the field fills the plate, a square between 28 and 120 screen pixels, each map by its own grid;
  // exploring, the whole map fits the window, never cropped. The buttons zoom through a few fixed steps of that, a wheel and two
  // fingers freely between the first and the last of them.
  const STEPS={fight:[.75,1,1.5,2],whole:[1,1.5,2,3]},START={fight:1,whole:0};
  const spread=()=>!!slot.closest('.pl-stage')?.classList.contains('is-map-open');
  let mode='whole',zoom=1;
  function base(){
    if(view?.combat){
      // The field covers the window, no bars beside it; what hangs over its edges can be drawn out from under.
      const {cell}=gridFrame(view.layout,onImage()),box=slot.getBoundingClientRect(),framed=onImage();
      const cover=framed?Math.max(box.width/image.naturalWidth,box.height/image.naturalHeight)*cell:Math.max(box.width/view.combat.width,box.height/view.combat.height);
      return Math.max(28,Math.min(120,cover))/cell;
    }
    const box=slot.getBoundingClientRect();
    return image.naturalWidth?Math.min(box.width/image.naturalWidth,box.height/image.naturalHeight):1;
  }
  const zoomed=()=>base()*zoom;
  // What is drawn: the map image, or a bare battle grid.
  const content=()=>{const w=parseFloat(layer.style.width)||0,hgt=parseFloat(layer.style.height)||0;return {w:w*scale,h:hgt*scale};};
  // Smaller than the window it stays wholly inside; larger, it can be dragged but never shows an edge.
  function clamp(edges=!!view?.combat){
    const box=slot.getBoundingClientRect(),c=content(),free=edges?room(inset()):null;
    const keep=(at,size,room,over=0,under=0)=>Math.min(Math.max(over,room-size),Math.max(Math.min(0,room-under-size),at));
    // What the turn order and the action bar cover can be drawn out from under them.
    x=keep(x,c.w,box.width);y=keep(y,c.h,box.height,free?.top||0,free?Math.max(0,box.height-free.top-free.height):0);
  }
  // Put a box of image pixels in the middle of the free part of the window at the starting step: the whole
  // map exploring, the battle grid in a fight. The view follows the window's size until the player pans or zooms.
  function fit(left,top,w,hgt,how){
    framing=[left,top,w,hgt,how];
    mode=how==='fight'?'fight':'whole';zoom=STEPS[mode][START[mode]];glide?.cancel();glide=null;
    const r=how==='whole'?(({width,height})=>({left:0,top:0,width,height}))(slot.getBoundingClientRect()):room(how==='fight'?inset():0);
    scale=zoomed();
    x=Math.round(r.left+r.width/2-(left+w/2)*scale);y=Math.round(r.top+r.height/2-(top+hgt/2)*scale);
    clamp(false);place();
  }
  // Exploration lays the place's map over the whole window.
  function frameExplore(){
    size(image.naturalWidth,image.naturalHeight);
    fit(0,0,image.naturalWidth,image.naturalHeight,'whole');
  }
  function clear(text){
    if(url)URL.revokeObjectURL(url);
    url='';image.hidden=behind.hidden=true;image.removeAttribute('src');behind.removeAttribute('src');empty.textContent=text;empty.hidden=!text;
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
      loading=false;image.hidden=behind.hidden=false;behind.src=url;fitted='';
      if(!view)frameExplore();
      drawGrid();drawPins();
    }catch(error){if(shown===key){shown=null;loading=false;clear(view?'':'地图暂时无法读取：'+error.message);drawGrid();drawPins();}}
  }

  // Exploration only: in a fight the grid and tokens own the map. A pin says whether the party can go there;
  // going is the host's, from the story.
  function drawPins(){
    const map=!view&&!image.hidden?currentSceneMap(library):null;
    const list=map&&shown===map.id+':'+map.contentHash?mapPins(map):[];
    // Marks lie at shares of the picture: they move when the picture that is on takes the place of another.
    const key=JSON.stringify([list,image.naturalWidth,image.naturalHeight,[...travel.values()].map(o=>[o.target,o.available,o.reason])]);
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
  let trail=[],walking=null,led='';
  // The way there, from one square's middle to the next, rounded at its corners, with an arrow for its head.
  function wayDrawn(path,from,className){
    const at=[[from?.x??path[0][0],from?.y??path[0][1]],...path].map(([x,y])=>[(x+.5)*cell,(y+.5)*cell]),mid=(a,b)=>[(a[0]+b[0])/2,(a[1]+b[1])/2],last=at.at(-1),before=at.at(-2),unit=1/scale;
    // It leaves from the piece's edge, not across its face.
    const out=Math.hypot(at[1][0]-at[0][0],at[1][1]-at[0][1])||1;at[0]=at[0].map((v,i)=>v+(at[1][i]-v)*cell*.5/out);
    const line='M'+at[0]+at.slice(1,-1).map((p,i)=>' L'+mid(at[i],p)+' Q'+p+' '+mid(p,at[i+2])).join('')+' L'+last,turn=Math.atan2(last[1]-before[1],last[0]-before[0])*180/Math.PI;
    const drawn=svgNode('svg',{class:className,'aria-hidden':'true',width:view.combat.width*cell,height:view.combat.height*cell});
    drawn.append(svgNode('path',{class:'is-under',d:line,'stroke-width':6*unit}),svgNode('path',{d:line,'stroke-width':3*unit,'stroke-dasharray':8*unit+' '+7*unit}),
      svgNode('polygon',{points:[[10,0],[-6,-8],[-6,8]].map(([a,b])=>a*unit+','+b*unit).join(' '),transform:'translate('+last+') rotate('+turn+')'}));
    return drawn;
  }
  const turnStrip=node=>node.closest?.('.pl-stage')?.querySelector('.pl-turns')?.getBoundingClientRect?.();
  // What a square says stands over it, or under it where the turn order would cover that or somebody stands there.
  function clearOfStrip(node,x,y){
    const held=n=>(view?.combat.units||[]).some(u=>!u.withdrawn&&u.x===x&&u.y===y+n);
    const strip=turnStrip(node),at=node.getBoundingClientRect?.();
    node.classList.toggle('is-low',held(-1)&&!held(1)||!!strip?.height&&!!at&&at.top-32<strip.bottom&&at.bottom>strip.top&&at.right+80>strip.left&&at.left-80<strip.right);
  }
  function hidePath(){for(const n of trail)n.remove();trail=[];led='';if(walking){walking=null;tellHand();}}
  function showPath(option){
    hidePath();
    // A single step carries no path: the square itself is the way.
    const path=option.path?.length?option.path:[option.target.split(',').map(Number)];
    if(!option.available||!cell)return;
    trail=[wayDrawn(path,view.unit,'pl-trail'+(option.risks?.length?' is-risk':''))];grid.append(...trail);
    led=option.target;walking=path;tellHand();
  }
  // This seat's hand, for the others at the table: where the pointer is, and on its own turn what it is weighing up.
  let pointer=null,over='';
  const boxOf=a=>[Math.max(0,a.x-a.radius),Math.max(0,a.y-a.radius),Math.min(view.combat.width-1,a.x+a.radius),Math.min(view.combat.height-1,a.y+a.radius)];
  function planned(){
    if(!view?.mine||busy)return null;
    const name=String(picking?.name||picking?.label||targeting?.name||'').slice(0,40);
    if(hover)return {kind:'cast',name,targets:hover.targets,...(hover.cells?{cells:hover.cells}:{box:boxOf(hover)})};
    if(walking)return {kind:'move',path:walking};
    if(targeting?.own)return {kind:'act',name};
    if(targeting)return {kind:targeting.strike?'strike':'cast',name,targets:targeting.targets.get(over)?.some(o=>o.available)?[over]:[]};
    if(picking)return {kind:'cast',name};
    return view.attacks.get(over)?.some(o=>o.available)?{kind:'strike',targets:[over]}:null;
  }
  function tellHand(){if(view?.combat&&plate())onHand({map:plate(),at:pointer,plan:planned()});}
  function feel(event){
    if(!view?.combat)return;
    const box=layer.getBoundingClientRect(),inside=overMap(event);
    // A finger has no pointer to show between its taps.
    pointer=inside&&event.pointerType==='mouse'&&box.width&&box.height?[(event.clientX-box.left)/box.width,(event.clientY-box.top)/box.height].map(v=>Math.round(Math.min(1,Math.max(0,v))*1e4)/1e4):null;
    over=inside?event.target?.closest?.('.pl-token[data-unit]')?.dataset.unit||'':'';tellHand();
  }
  slot.addEventListener('pointermove',feel);slot.addEventListener('pointerdown',feel);
  slot.addEventListener('pointerleave',()=>{pointer=null;over='';tellHand();});
  // The others' hands: a pointer that fades once it rests, and, for whoever's turn it is, what they are weighing up, drawn
  // faint and in ivory so that nobody takes it for a way of their own or for something that has happened.
  const REST=2000,mates=new Map();
  function mate(id,hand){
    const m=mates.get(id)||{};mates.set(id,m);
    if(!hand||hand.map!==plate()){clearTimeout(m.rest);m.cursor?.remove();m.plan?.remove();mates.delete(id);return;}
    const [x,y]=hand.at||[];
    if(!hand.at){m.cursor?.remove();m.cursor=null;m.at='';}
    else if(m.at!==x+','+y){
      m.at=x+','+y;
      // One that had faded starts where it is now instead of gliding there.
      if(!m.cursor||m.cursor.classList.contains('is-still')){m.cursor?.remove();m.cursor=h('div.pl-mate-cursor',{'data-seat':String(seat(id)%6)},svgNode('svg',{viewBox:'0 0 24 24',width:24,height:24}),h('span',{},names(id)));
        m.cursor.firstChild.append(svgNode('path',{d:'M4 3l6 17 2.600-7.400L20 10z'}));handLayer.append(m.cursor);}
      // Whoever's turn it is has the name over their piece already.
      m.cursor.classList.toggle('is-acting',view?.combat?.activeActorId===id);
      m.cursor.style.left=x*100+'%';m.cursor.style.top=y*100+'%';
      clearTimeout(m.rest);const node=m.cursor;m.rest=setTimeout(()=>node.classList.add('is-still'),REST);
    }
    const key=JSON.stringify(hand.plan);if(key!==m.key||!m.plan?.isConnected){m.key=key;m.weighing=hand.plan;drawPlan(id,m);}
  }
  function drawPlan(id,m){
    m.plan?.remove();m.plan=null;tokens.get(id)?.removeAttribute('data-weighing');
    const plan=m.weighing,combat=view?.combat,me=combat?.units?.find(u=>u.id===id);
    if(!plan||!me||combat.activeActorId!==id||playing)return;
    const f=gridFrame(view.layout,onImage()),aimed=(plan.targets||[]).map(t=>combat.units.find(u=>u.id===t)).filter(Boolean),unit=1/scale,mid=u=>[(u.x+.5)*cell,(u.y+.5)*cell];
    m.plan=h('div.pl-mate-plan');Object.assign(m.plan.style,{left:f.left+'px',top:f.top+'px'});
    const place=(node,x,y,wide,high)=>{Object.assign(node.style,{left:x*cell+'px',top:y*cell+'px',width:wide*cell+'px',height:high*cell+'px'});return node;};
    if(plan.box)m.plan.append(place(h('i.pl-mate-area'),plan.box[0],plan.box[1],plan.box[2]-plan.box[0]+1,plan.box[3]-plan.box[1]+1));
    for(const [x,y] of plan.cells||[])m.plan.append(place(h('i.pl-mate-area'),x,y,1,1));
    if(plan.path?.length)m.plan.append(wayDrawn(plan.path,me,'pl-trail is-mate'));
    if(aimed.length){
      const marks=svgNode('svg',{class:'pl-trail is-mate',width:combat.width*cell,height:combat.height*cell});
      for(const u of aimed){
        const [x,y]=mid(u),[mx,my]=mid(me);
        // One target is pointed out from where they stand; an area shows by itself where it lands.
        if(!plan.box&&!plan.cells){const far=Math.hypot(x-mx,y-my)||1,cut=cell*.5/far;if(far>cell*1.5)marks.append(svgNode('path',{d:'M'+(mx+(x-mx)*cut)+' '+(my+(y-my)*cut)+' L'+(x-(x-mx)*cut)+' '+(y-(y-my)*cut),'stroke-width':2*unit,'stroke-dasharray':8*unit+' '+7*unit}));}
        marks.append(svgNode('circle',{cx:x,cy:y,r:cell*.56,'stroke-width':3*unit,'stroke-dasharray':8*unit+' '+5*unit}));
      }
      m.plan.append(marks);
    }
    if(plan.kind!=='move'){
      // It takes the place of the name plate and says the name too.
      const token=tokens.get(id),under=token?.dataset.name==='under';token?.setAttribute('data-weighing','true');
      const word=h('span.pl-mate-word'+(under?'.is-under':''),{},names(id),plan.kind==='act'?null:glyph(plan.kind==='strike'?'sword':'spark'),plan.name?h('span',{},plan.name):null);
      Object.assign(word.style,{left:(me.x+.5)*cell+'px',top:(me.y+(under?1:0))*cell+'px'});m.plan.append(word);
    }
    handLayer.append(m.plan);
  }
  // A token's card: who it is and how it stands, and why a foe cannot be attacked now. A foe that can be has its chance to
  // hit written beside it instead (user 2026-12-29).
  function targetLines(unit,why,name=unit.name){
    const standing=unit.standard?.dead?['死亡']:[unitHealth(unit),...combatUnitConditions(unit),...(unit.marks||[]).map(m=>ruleName(m.label))].filter(word=>word!=='完好');
    return [h('p.pl-pin-title',{},name),h('p.pl-pin-state',{},[unit.kind,...standing].filter(Boolean).join(' · ')),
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
    note.hidden=!combat||!view.layout||onImage()||loading||!library;
    if(!combat){drawn='';marks=new Set();drawLegend();return;}
    const framed=onImage(),f=gridFrame(view.layout,framed),w=combat.width*f.cell,hgt=combat.height*f.cell;
    if(!framed)size(w,hgt);else size(image.naturalWidth,image.naturalHeight);
    // A new battle (or its map arriving) pushes in once; afterwards the player's pan and zoom stay.
    const fitKey=combat.id+':'+framed;
    if(fitted!==fitKey){
      fitted=fitKey;
      // The whole battle grid lies in the free part of the table; where that has no room for it, those still in the fight do.
      fit(f.left,f.top,w,hgt,'fight');
      const free=room(inset()),here=(combat.units||[]).filter(u=>!u.withdrawn&&!u.standard?.dead);
      const span=(whole,least,at)=>{if(!here.length||whole*scale<=least)return [0,whole];const all=here.map(at),low=Math.min(...all);return [low*f.cell,(Math.max(...all)-low+1)*f.cell];};
      const [left,wide]=span(w,free.width,u=>u.x),[top,high]=span(hgt,free.height,u=>u.y);
      fit(f.left+left,f.top+top,wide,high,'fight');
      followed='';
    }
    // The view goes along with the turn: whoever acts now is in sight.
    if(followed!==combat.activeActorId){followed=combat.activeActorId;bring(followed);}
    // Units and options whole: a list of the fields that matter is out of date with the next thing a piece shows.
    const key=JSON.stringify([f,combat.width,combat.height,combat.cellFeet,combat.cells,combat.standard?.zones,combat.standard?.leave,combat.activeActorId,combat.units,
      [...view.moves],[...view.attacks],(view.groups||[]).flatMap(g=>g.options).filter(o=>o.aim),
      targeting&&[targeting.hint,targeting.verb,targeting.name,targeting.own,targeting.foes,[...targeting.targets]],
      view.self,view.mine,busy,going,picking?.options]);
    if(key===drawn)return;
    drawn=key;
    grid.style.left=f.left+'px';grid.style.top=f.top+'px';grid.style.width=w+'px';grid.style.height=hgt+'px';
    grid.style.setProperty('--cell',f.cell+'px');grid.classList.toggle('is-bare',!framed);
    const at=(node,cx,cy)=>{node.style.left=cx*f.cell+'px';node.style.top=cy*f.cell+'px';node.style.width=node.style.height=f.cell+'px';return node;};
    // Where each token stood before this drawing, so a moved one slides from there (FLIP).
    const was=new Map([...tokens].map(([id,t])=>[id,[t.offsetLeft,t.offsetTop]]));
    const named=nameUnits(combat.units),put=(key,node,does,made)=>squares.add(key,node,does,made);cell=f.cell;tokens.clear();marks=new Set();
    for(const cell of combat.cells||[])
      // A drawn map shows its walls and furniture itself; ground that slows is marked on it only along with the squares in reach.
      if(cell.terrain&&cell.terrain!=='normal'&&cell.terrain!=='open'&&(cell.terrain==='difficult'||USABLE[cell.terrain]||!framed))marks.add(cell.terrain),put('ground:'+cell.x+','+cell.y,at(h('div.pl-cell'+(framed&&cell.terrain==='difficult'?'.is-drawn':''),{'data-terrain':cell.terrain,...USABLE[cell.terrain]?{'data-hint':USABLE[cell.terrain][1]}:{}},USABLE[cell.terrain]?glyph(USABLE[cell.terrain][0]):null),cell.x,cell.y));
    // Entangle's vines: difficult ground while the spell lasts.
    for(const zone of combat.standard?.zones||[])
      for(const [x,y] of zone.cells)if(x>=0&&y>=0&&x<combat.width&&y<combat.height)marks.add('difficult'),put('zone:'+x+','+y,at(h('div.pl-cell',{'data-terrain':'difficult'}),x,y));
    // Every square one can still walk to this turn lies under a thin tint (user 2026-12-29: a dot in each outshone the pieces).
    // No outline, which reads as the border of the fight. What a way costs shows on the square pointed at.
    if(view.mine&&!targeting&&!picking)for(const option of view.moves.values()){
      const [cx,cy]=option.target.split(',').map(Number);
      if(!Number.isInteger(cx)||!Number.isInteger(cy))continue;
      const feet=option.feet?option.feet+' 尺':'移动',risk=option.risks?.length?playerText(option.details?.note):'';
      if(option.available)marks.add('move');
      // aria-disabled, not disabled: a closed cell still shows the server's reason on hover.
      put('move:'+option.target,at(h('button.pl-cell.is-move',{type:'button','aria-disabled':busy||!option.available?'true':null,'data-risk':risk?'true':null,
        'data-hint':option.available?null:option.reason,'aria-label':option.label+(option.available?'':'，'+option.reason)},
        h('span',{},[feet,...(option.risks||[]).map(r=>RISKS[r])].filter(Boolean).join(' · '))),cx,cy),{
        click:event=>{
          if(busy||!option.available)return;
          // A finger cannot point first: its first tap shows the way, what it costs and what it risks, the next one on the same square takes it.
          if(touching()){
            const cell=event.currentTarget,told=cell.dataset.told==='true';
            for(const other of grid.querySelectorAll('[data-told]'))delete other.dataset.told;
            if(!told){cell.focus({preventScroll:true});cell.dataset.told='true';showPath(option);return;}
            going=[cx,cy];onMove(option);return;
          }
          const walk=()=>{going=[cx,cy];onMove(option);};
          // A step that would cost something says so beside the square itself, and is taken from there.
          if(risk)pop.menuAt(event.currentTarget,[h('p.pop-menu-title',{},risk.replace(/。$/,'')),h('button.btn.btn-sm',{type:'button',onclick:walk},'移动')]);else walk();},
        // The way the engine will walk, drawn while pointing at the cell.
        pointerenter:event=>{clearOfStrip(event.currentTarget,cx,cy);showPath(option);},pointerleave:hidePath,focus:event=>{clearOfStrip(event.currentTarget,cx,cy);showPath(option);},blur:event=>{delete event.currentTarget.dataset.told;hidePath();}});
    }
    // From an edge cell the party can leave the fight; where rock or wall closes the edge, from the squares at its ways out
    // (standard.leave). They stand out once one of the party is badly off, when leaving is worth a thought; before that the edge
    // would only look like the limit of the fight.
    const hurt=(combat.units||[]).some(u=>u.team!=='enemy'&&u.hitPoints*2<=u.maxHitPoints);
    if(hurt&&view.moves.size&&view.mine&&!targeting&&!picking){
      const {open,steps}=waysToLeave(combat);
      if(open||steps.length)marks.add('retreat');
      if(open)put('edge',h('div.pl-retreat-edge',{'aria-hidden':'true'},h('span',{},'走到边缘可撤退')));
      for(const [x,y] of steps)put('leave:'+x+','+y,at(h('div.pl-cell.pl-leave',{'aria-hidden':'true'}),x,y));
    }
    // The click shows at once: a faint self stands where it is going until the server's move plays.
    if(!busy)going=null;
    const self=going&&(combat.units||[]).find(u=>u.id===view.self);
    if(self)put('going',at(h('div.pl-token.pl-going',{'data-team':self.team,'data-self':'true','aria-hidden':'true'},...tokenBody(self)),going[0],going[1]));
    // On the seat's turn its weapon's reach stands around it: melee as far as it strikes, a ranged weapon
    // to its normal range and, fainter, its long range. Distances count every square as 5 feet. A spell or a helping hand being
    // aimed has a reach of its own: the weapon's says nothing of it, and whom it can be aimed at is lit.
    const me=(combat.units||[]).find(u=>u.id===view.self),strike=view.mine&&!picking&&(!targeting||targeting.strike)?me?.strike:null;
    if(strike&&me){
      const feet=combat.cellFeet||5;
      for(const [range,kind] of [[strike.long,'long'],[strike.normal,'normal'],[strike.reach,'melee']]){
        if(!(range>0))continue;
        marks.add(kind);
        const r=Math.floor(range/feet),x0=Math.max(0,me.x-r),y0=Math.max(0,me.y-r),x1=Math.min(combat.width-1,me.x+r),y1=Math.min(combat.height-1,me.y+r);
        const box=h('div.pl-reach',{'data-kind':kind,'data-aiming':String(!!targeting),'aria-hidden':'true'});
        Object.assign(box.style,{left:x0*f.cell+'px',top:y0*f.cell+'px',width:(x1-x0+1)*f.cell+'px',height:(y1-y0+1)*f.cell+'px'});
        put('reach:'+kind,box);
      }
    }
    const unitName=id=>{const u=(combat.units||[]).find(u=>u.id===id);return !u?'':named.get(id).name+(u.id===view.self?'（你）':u.team==='enemy'?'':'（同伴）');};
    // One cell per place: a spell castable with several slots offers each at the same place, and the
    // card after the click asks which slot pays.
    const places=new Map();
    for(const option of picking?.options||[])if(option.area){const k=option.area.x+','+option.area.y;places.set(k,[...(places.get(k)||[]),option]);}
    // A few places are dots; many (a long-range area) are one outlined region.
    const many=places.size>12,openPlaces=new Set([...places].filter(([,list])=>list.some(o=>o.available)).map(([k])=>k));
    for(const list of places.values()){
      const first=list.find(o=>o.available)||list[0],a=first.area,open=!!first.available&&!busy;
      const reach=first.available?'波及：'+(a.targets.map(unitName).filter(Boolean).join('、')||'无人'):first.reason;
      const show=()=>{hover=a;showArea();onArea(a.targets);},leave=()=>{if(hover===a){hover=null;showArea();onArea([]);}};
      const cell=at(h('button.pl-cell.is-center',{type:'button','aria-disabled':open?null:'true',title:reach,'aria-label':'位置 '+a.x+','+a.y+'，'+reach}),a.x,a.y);
      if(many){cell.dataset.many='true';
        if(first.available)cell.dataset.edge=[[0,-1,'t'],[1,0,'r'],[0,1,'b'],[-1,0,'l']].filter(([dx,dy])=>!openPlaces.has((a.x+dx)+','+(a.y+dy))).map(e=>e[2]).join('');}
      put('centre:'+a.x+','+a.y,cell,{pointerenter:show,pointerleave:leave,focus:show,blur:leave,click:()=>{if(open)onPick(list);}});
      // The one under the pointer reaches whom it reaches now.
      if(hover&&hover.x===a.x&&hover.y===a.y)hover=a;
    }
    put('area',footprint);
    // Targeting rings the units it offers; an attack also rings every other enemy with its reason.
    // The dead lie under whoever steps over them.
    for(const unit of [...(combat.units||[])].sort((a,b)=>!!b.standard?.dead-!!a.standard?.dead)){
      if(unit.withdrawn)continue;
      const options=targeting?.targets.get(unit.id)||[],open=options.some(o=>o.available);
      const aim=!!targeting&&!unit.standard?.dead&&(options.length>0||targeting.foes&&unit.team==='enemy');
      const why=open?'':options[0]?.reason||'当前不能攻击这个目标';
      // On the seat's own turn an enemy is attacked by clicking it; its hover says why when it cannot be.
      const strike=!targeting&&!picking&&view.mine&&unit.team==='enemy'&&!unit.standard?.dead?view.attacks.get(unit.id)||[]:[];
      const struck=strike.some(o=>o.available)&&!busy;
      const {name}=named.get(unit.id);
      // Whoever lies on a square one can walk to leaves the pointing to the square.
      const underfoot=unit.standard?.dead&&view.mine&&!targeting&&!picking&&view.moves.get(unit.x+','+unit.y)?.available;
      const spells=view.mine&&unit.team==='enemy'&&!unit.standard?.dead?(view.groups||[]).flatMap(g=>g.options).filter(o=>o.aim===unit.id&&o.available&&o.hitWhy):[];
      // Attacking it now would be with Advantage or Disadvantage: an arrow on its token says so before the click.
      const edge=unit.team==='enemy'&&!targeting?.own?sharedEdge(aim?options:struck?strike:spells):'';
      if(edge)marks.add(edge==='advantage'?'better':'worse');
      const own=!!targeting?.own&&aim&&open,odds=own?targeting.name:oddsText(aim?options:strike);
      // While aiming, the line at the top says why one is out of the question, or what gives the attack its edge.
      const word=aim?(open?edgeText(options.find(o=>o.available)):why):'',tell=()=>{if(targeting&&word)hintLine.textContent=word;},untell=()=>{hintLine.textContent=hintText();};
      const drawn=at(h('button.pl-token',{type:'button','data-unit':unit.id,'data-team':unit.team,
        'data-self':String(unit.id===view.self),'data-current':String(unit.id===combat.activeActorId),'data-dead':String(!!unit.standard?.dead),'data-yielded':String(!!unit.standard?.yielded),
        'data-wound':WOUND[unit.standard?.dead?'死亡':unit.standard?.yielded?'投降':unitHealth(unit)]||null,
        'data-down':String(!!unit.standard?.zeroHitPointUnconscious&&!unit.standard?.dead),
        'data-underfoot':underfoot?'true':null,'data-aim':aim?(open?'open':'closed'):null,'data-strike':struck?'open':null,'aria-disabled':aim&&open&&!busy||struck?null:'true',
        'aria-label':name+(own?'，确认'+targeting.verb:aim?(open?'，可'+targeting.verb:'，'+why):struck?'，可攻击':'')+(odds&&!own?'，命中率 '+odds:'')+(edge?'，'+EDGES[edge]:'')},...tokenBody(unit,edge),
        aim&&open||struck?h('b.pl-token-odds'+(odds?'':'.is-bare'),{'aria-hidden':'true'},own?null:h('span',{},name),odds):null),unit.x,unit.y);
      // Its name goes under it where somebody stands right above.
      const over=n=>(combat.units||[]).some(o=>o!==unit&&!o.withdrawn&&o.x===unit.x&&o.y===unit.y+n);
      if(over(-1)&&!over(1))drawn.setAttribute('data-name','under');
      drawn.style.fontSize=Math.round(f.cell*.36)+'px';
      const token=put('unit:'+unit.id,drawn,{click:()=>{if(aim&&open&&!busy)onTarget(unit.id,options);else if(struck)onTarget(unit.id,strike);},
        ...(aim||struck?{pointerenter:tell,focus:tell,pointerleave:untell,blur:untell}:{})},node=>pop.hover(node,asked=>node.card?.(asked)||[],{delay:80,side:'over',tap:'first'}));
      // One that can be struck has its chance beside it instead of a card; a finger held on it still reads what stands on it.
      token.card=asked=>(aim||struck)&&!asked?null:targetLines(unit,aim?why:strike.some(o=>o.available)?'':strike[0]?.reason||'',name);
      tokens.set(unit.id,token);
    }
    const way=led;hidePath();squares.lay();drawLegend();pop.refresh();
    // Still pointed at, and still open: the way there as it runs now.
    const on=way&&view.mine&&!targeting&&!picking&&view.moves.get(way);
    if(on?.available&&grid.querySelector('.is-move:is(:hover,:focus)'))showPath(on);
    if(!still())for(const [id,token] of tokens){
      const from=was.get(id);if(!from)continue;
      const dx=from[0]-token.offsetLeft,dy=from[1]-token.offsetTop;
      // On a property of its own and added on: a blow that lands meanwhile, or the step before, plays out along with it.
      if(dx||dy)token.animate?.([{translate:`${dx}px ${dy}px`},{translate:'0px 0px'}],{duration:STEP.move-20,easing:'cubic-bezier(.3,.6,.3,1)',composite:'add'});
    }
    showArea();for(const [id,m] of mates)drawPlan(id,m);tellHand();
  }
  function showArea(){
    const a=hover,combat=view?.combat;tellHand();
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
    // The dead lie under whoever stands there.
    const fallen=t=>(t.conditions||[]).includes('Dead');
    const list=map&&party?.mapId===map.id&&shown===map.id+':'+map.contentHash?[...party.tokens].sort((a,b)=>fallen(b)-fallen(a)):[];
    const key=JSON.stringify([list,image.naturalWidth,image.naturalHeight]);
    if(key===partyKey)return;
    partyKey=key;
    for(const t of list){
      const person=t.actorId?null:people().find(n=>(t.npcId?n.id===t.npcId:n.name===t.name)&&n.portrait);
      const face=faces.face(t.actorId?{id:t.actorId,team:'party',name:t.name}:{team:'enemy',name:t.name,portrait:person?.portrait},members());
      // A foe's own name says little by itself: what it is stands with it.
      const called=t.actorId||t.npcId||!t.summary?t.name:t.name+'，'+t.summary;
      const node=h('div.pl-token',{'data-actor':t.actorId||null,'data-unit':t.actorId||null,'data-self':String(!!t.canControl),'data-dead':String(fallen(t)),title:called,'aria-label':called},
        h('i',{'data-face':face?.kind||null},face?.node||icon('user')));
      node.style.left=t.x*image.naturalWidth+'px';node.style.top=t.y*image.naturalHeight+'px';
      company.add(t.actorId||t.npcId||t.name,node);
    }
    company.lay();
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
  let wake=null,skipping=false;
  const pause=ms=>new Promise(resolve=>{const over=()=>{clearTimeout(timer);wake=null;resolve();},timer=setTimeout(over,skipping?0:ms);wake=over;});
  // The rest of the playback is not waited for: the board goes straight to how things stand.
  function skip(){if(!playing)return false;skipping=true;wake?.();return true;}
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
      show({...next,combat:{...c,activeActorId:'',units:(c.units||[]).map(u=>at.has(u.id)?{...u,x:at.get(u.id).x,y:at.get(u.id).y,hitPoints:at.get(u.id).hitPoints,wound:at.get(u.id).wound}:u)},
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
    while(hold()&&!skipping)await pause(100);
    const told=new Map();
    named=new Set();pop.hide();
    try{
      for(const entry of steps){
        if(document.hidden){end='';break;}
        if(skipping)break;
        const before=new Map([...units].map(([id,u])=>[id,u.hitPoints])),down=new Set([...units].filter(([,u])=>fallen(u)).map(([id])=>id)),changed=new Map(),stood=new Map([...units].map(([id,u])=>[id,standing(u)]));
        for(const m of entry.presentation.units){
          const u=units.get(m.id);if(!u)continue;
          Object.assign(u,{x:m.x,y:m.y,hitPoints:m.hitPoints,wound:m.wound,withdrawn:m.withdrawn});
          // A foe's record says what it lost, never what it has left.
          if(m.wound)changed.set(m.id,m.change||0);
          if(m.marks)u.marks=m.marks;
          u.standard={...u.standard,temporaryHitPoints:m.temporaryHitPoints||0,conditions:m.conditions||[],dead:m.dead,zeroHitPointUnconscious:fallen(m)&&!m.dead};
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
        const cued=attack?false:cues(units,stood,entry);
        for(const [id,u] of units){
          const delta=changed.get(id)??u.hitPoints-(before.get(id)??u.hitPoints);
          if(delta<0){const owed=told.get(id)||0;if(owed>0){told.set(id,Math.max(0,owed+delta));continue;}float(id,String(delta),'hurt');shake(id);flash(id);}
          else if(delta>0){float(id,'+'+delta,'heal',after(id));if(!cued)aura(id,true);}
        }
        // One who drops this step falls: standing, then tipped over and greyed as the record leaves them.
        for(const [id,u] of units)if(!down.has(id)&&fallen(u))fall(id);
        if(entry.kind==='turn'&&active===view.self)announce('你的回合');
        // Initiative records only set where everyone stands when the fight begins.
        if(entry.kind!=='initiative')await pause(entry.kind==='combat.move'?STEP.move:attack?STEP.attack:entry.kind==='turn'?STEP.turn:cued?STEP.cue:STEP.other);
      }
      // What came to hold without a record of its own (an aura spreading, a spell's quiet part) is shown once the rest has played.
      const now=latest[0]?.combat;
      if(!end&&now&&!document.hidden&&!skipping&&!(now.log||[]).some(e=>e.sequence>played.through)){
        const stood=new Map([...units].map(([id,u])=>[id,standing(u)]));
        if(cues(new Map((now.units||[]).map(u=>[u.id,u])),stood))await pause(STEP.cue);
      }
      if(ENDS[end]){announce(ENDS[end]);await pause(1500);}
    }finally{
      // What was recorded meanwhile is played on without a gap: the playback is over when nothing is left to show.
      playing=skipping=false;
      const [next,state]=latest;setCombat(next,state);
      if(!playing)onPlaying(false);
    }
  }
  // ── what a turn does besides wounds: the deed named over whoever does it, and what each one comes to stand under ──
  const fallen=u=>u.wound?u.wound==='down':u.hitPoints<=0;
  const standing=u=>({marks:new Set((u.marks||[]).map(m=>m.id)),conditions:new Set(u.standard?.conditions||[]),spare:u.standard?.temporaryHitPoints||0});
  // Words over one token follow each other instead of lying on top of one another.
  let waiting=new Map(),named=new Set();
  function after(id){const n=waiting.get(id)||0;waiting.set(id,n+1);return n*420;}
  function cues(units,stood,entry=null){
    waiting=new Map();let any=false,good=true;
    const spell=entry?.presentation?.cue,deed=spell?ruleName(spell.label):entry?deedName(entry.kind):'';
    if(deed&&tokens.has(entry.actorId)){any=true;named.add(entry.actorId+' '+(spell?.id||''));aura(entry.actorId,true);float(entry.actorId,deed,'deed',after(entry.actorId),spell?.id);}
    for(const [id,u] of units){
      const was=stood.get(id),is=standing(u);if(!was||u.standard?.dead||!tokens.has(id))continue;
      // The deed's own name already says what its doer gained by it.
      const gained=[...(u.marks||[]).filter(m=>!was.marks.has(m.id)&&!(deed&&id===entry.actorId)&&!named.has(id+' '+m.id)).map(m=>({word:ruleName(m.label),boon:m.boon,spell:m.id})),
        ...[...is.conditions].filter(x=>!was.conditions.has(x)&&!UNSAID.has(x)).map(x=>({word:ruleName(x),boon:GOOD.has(x)}))];
      for(const g of gained)float(id,g.word,g.boon?'boon':'bane',after(id),g.spell);
      if(is.spare>was.spare)float(id,'临时 +'+(is.spare-was.spare),'boon',after(id));
      if(!gained.length&&is.spare<=was.spare)continue;
      const boon=gained.every(g=>g.boon);any=true;good&&=boon;aura(id,boon);
    }
    if(any)onCue(good);
    return any;
  }
  // A ring of light closing on a token as something comes over it, gold for good and red for ill, and the face lit by it.
  function aura(id,boon){
    const t=tokens.get(id);if(!t)return;
    const ring=h('div.pl-aura',{'data-boon':String(boon),'aria-hidden':'true'});
    Object.assign(ring.style,{left:(grid.offsetLeft+t.offsetLeft+cell/2)+'px',top:(grid.offsetTop+t.offsetTop+cell/2)+'px',width:cell+'px',height:cell+'px'});
    layer.append(ring);setTimeout(()=>ring.remove(),1200);
    if(boon)t.querySelector('i')?.animate?.([{filter:'none'},{filter:'brightness(1.45)'},{filter:'none'}],{duration:800,easing:'ease-out'});
  }
  function lunge(from,to){
    const a=tokens.get(from),b=tokens.get(to);if(!a||!b||!a.animate)return;
    const dx=(b.offsetLeft-a.offsetLeft)*.3,dy=(b.offsetTop-a.offsetTop)*.3;
    a.animate([{transform:'translate(0,0)'},{transform:`translate(${dx}px,${dy}px)`,offset:.4},{transform:'translate(0,0)'}],{duration:360,easing:'ease-out',composite:'add'});
  }
  // The target steps aside, away from the attacker, and back.
  function dodge(id,from){
    const a=tokens.get(id),b=tokens.get(from);if(!a?.animate)return;
    const dx=b?a.offsetLeft-b.offsetLeft:1,dy=b?a.offsetTop-b.offsetTop:0,len=Math.hypot(dx,dy)||1;
    // Sideways to the line of the blow.
    const sx=-dy/len*cell*.35,sy=dx/len*cell*.35;
    a.animate([{transform:'translate(0,0)'},{transform:`translate(${sx}px,${sy}px)`,offset:.35},{transform:`translate(${sx}px,${sy}px)`,offset:.6},{transform:'translate(0,0)'}],{duration:520,delay:140,easing:'ease-out',composite:'add'});
  }
  function stumble(id){
    tokens.get(id)?.animate?.([{transform:'rotate(0)'},{transform:'rotate(-14deg) translateY(6%)'},{transform:'rotate(10deg)'},{transform:'rotate(-4deg)'},{transform:'rotate(0)'}],{duration:620,easing:'ease-out',composite:'add'});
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
    // It is drawn lying already: this holds it upright for a moment, and what it ends in is how it lies (no last frame of its own).
    const face=tokens.get(id)?.querySelector('i');if(!face?.animate)return;
    const time={duration:900,easing:'ease-in'},up={filter:'none',transform:'none'};
    face.animate([up,{...up,offset:.4}],time);for(const part of face.children)part.animate([{filter:'none'},{filter:'none',offset:.4}],time);
  }
  function shake(id){
    tokens.get(id)?.animate?.([{transform:'translateX(0)'},{transform:'translateX(-6%)'},{transform:'translateX(5%)'},{transform:'translateX(-3%)'},{transform:'translateX(0)'}],{duration:320,delay:160,composite:'add'});
  }
  // A number (or a word) rising from a token and fading, drawn on the map layer so a redraw keeps it.
  function float(id,text,kind,wait=0,spell=''){
    if(wait){setTimeout(()=>float(id,text,kind,0,spell),wait);return;}
    const t=tokens.get(id);if(!t)return;
    const node=h('div.pl-float',{'data-kind':kind,'aria-hidden':'true'},spell&&hasArt('spell',spell)?h('img',{src:'/art/spell/'+spell+'.png',alt:'',draggable:'false'}):null,text);
    Object.assign(node.style,{left:(grid.offsetLeft+t.offsetLeft+cell/2)+'px',top:(grid.offsetTop+t.offsetTop)+'px',fontSize:Math.round(kind==='deed'||kind==='boon'||kind==='bane'?Math.max(16/scale,cell*.3):cell*(kind==='crit'?.5:.38))+'px'});
    layer.append(node);setTimeout(()=>node.remove(),1900);
  }
  function announce(text){
    if(still())return;
    banner.textContent=text;banner.hidden=false;banner.classList.remove('is-on');void banner.offsetWidth;banner.classList.add('is-on');
    clearTimeout(announce.timer);announce.timer=setTimeout(()=>{banner.hidden=true;banner.classList.remove('is-on');},1700);
  }
  const hintText=()=>picking?'在地图上选择「'+picking.label.replace(/（[^（]*）$/,'')+'」的位置':targeting?.hint||'';
  function show(next,state={}){
    view=next;targeting=state.targeting||null;picking=state.picking||null;busy=!!state.busy;
    if(!picking&&hover){hover=null;onArea([]);}
    slot.classList.toggle('is-fight',!!view);slot.classList.toggle('is-aiming',targeting||!!picking);slot.classList.toggle('is-picking',!!picking);slot.classList.toggle('is-striking',!!targeting?.strike);slot.classList.toggle('is-confirming',!!targeting?.own);
    hint.hidden=!view||!targeting&&!picking;
    hintLine.textContent=hintText();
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
  // Two fingers on it: their distance zooms, and the point between them is dragged along.
  const touches=new Map();let pinch=null;
  const letGo=()=>{pointing?.();pointing=null;};
  // Two fingers on one spot are a pixel apart: their distance is divided by.
  const onCard=event=>!!event.target?.closest?.('.pop-card,.pop-menu'),span=()=>{const [a,b]=[...touches.values()];return {far:Math.max(1,Math.hypot(a.x-b.x,a.y-b.y)),x:(a.x+b.x)/2,y:(a.y+b.y)/2};};
  // A finger came or went: the first two that are down hold the map from where they are now, and the last one left goes on dragging it.
  function regrip(){
    letGo();catchUp();pinch=touches.size>1?span():null;
    const [last]=touches;press=pinch||!last?null:{id:last[0],startX:last[1].x,startY:last[1].y,fromX:x,fromY:y,dragging:true};
    slot.classList.toggle('is-dragging',!!press);
  }
  slot.addEventListener('pointerdown',event=>{
    if(onCard(event))return;
    if(event.pointerType==='touch'){
      // The first finger down: one whose lifting was never told is not there any more.
      if(event.isPrimary){touches.clear();pinch=null;}
      touches.set(event.pointerId,{x:event.clientX,y:event.clientY});
      if(touches.size>1){moved=true;framing=null;regrip();return;}
    }
    if(event.button!==0||image.hidden&&grid.hidden||!overMap(event))return;
    press={id:event.pointerId,startX:event.clientX,startY:event.clientY,fromX:x,fromY:y,dragging:false};moved=false;
    // Held still, the press points: everyone sees the place flash (Roll20 and Foundry do the same). A finger has no right button,
    // so holding it asks what to say.
    const finger=event.pointerType==='touch';
    // What a held finger rests on may have a card of its own to open (pop.js): then that is what it asks for.
    letGo();if(onPing&&!(finger&&event.popHeld))pointing=heldDown(event,()=>{if(press&&!press.dragging){moved=true;if(finger)offer(press.startX,press.startY);else point(press.startX,press.startY,'look');}},{slack:DRAG});
  });
  slot.addEventListener('pointermove',event=>{
    if(touches.has(event.pointerId))touches.set(event.pointerId,{x:event.clientX,y:event.clientY});
    if(pinch){
      const now=span(),box=slot.getBoundingClientRect();
      x+=now.x-pinch.x;y+=now.y-pinch.y;zoomTo(zoom*now.far/pinch.far,now.x-box.left,now.y-box.top);pinch=now;return;
    }
    if(press?.id!==event.pointerId)return;
    const dx=event.clientX-press.startX,dy=event.clientY-press.startY;
    if(!press.dragging&&Math.hypot(dx,dy)<DRAG)return;
    if(!press.dragging){catchUp();press.fromX=x-dx;press.fromY=y-dy;press.dragging=true;moved=true;framing=null;slot.setPointerCapture(event.pointerId);slot.classList.add('is-dragging');}
    x=press.fromX+dx;y=press.fromY+dy;place();
  });
  const release=event=>{letGo();if(touches.delete(event.pointerId)&&pinch)regrip();else if(press?.id===event.pointerId){press=null;slot.classList.remove('is-dragging');}};
  // Heard by the document: what a finger was put down on may be gone when it is lifted, or it is lifted beside the map.
  for(const type of ['pointerup','pointercancel'])document.addEventListener(type,release,true);
  slot.addEventListener('click',event=>{if(moved){moved=false;event.stopPropagation();event.preventDefault();}},true);
  slot.addEventListener('contextmenu',event=>{
    if(!onPing||onCard(event)||image.hidden&&grid.hidden||!overMap(event))return;
    // Where a held finger also asks for the browser's own menu, the hold has its answer already.
    event.preventDefault();if(!touching())offer(event.clientX,event.clientY);
  });
  function offer(px,py){
    const spot=h('i.pl-sign-spot');
    const box=layer.getBoundingClientRect();spot.style.left=(px-box.left)/scale+'px';spot.style.top=(py-box.top)/scale+'px';
    signLayer.append(spot);
    pop.menuAt(spot,[['look','看这里'],['danger','小心']].map(([word,label])=>h('button.btn.btn-sm',{type:'button',onclick:()=>point(px,py,word)},label)),()=>spot.remove());
  }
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
  // The part of the map nothing lies over, on the page.
  const free=()=>{const box=slot.getBoundingClientRect(),r=view?.combat?room(inset()):{left:0,top:0,width:box.width,height:box.height};return {x:box.left+r.left,y:box.top+r.top,w:r.width,h:r.height};};
  // What a bubble must not lie over: everybody's token and the name on it, the zoom keys, and what is being asked.
  const tokensShown=()=>[...tokens.values(),...partyLayer.children].flatMap(t=>[t,t.querySelector('.pl-token-name')]).concat(zoomer,hint).filter(t=>t?.isConnected&&!t.hidden);
  // Where somebody stands on the map, while it is on show; away: panned out of its open part.
  function tokenOf(id){
    const token=tokens.get(id)||partyLayer.querySelector(`[data-actor="${CSS.escape(id)}"]`),at=token?.isConnected?token.getBoundingClientRect():null;
    if(!at?.width||!slot.clientWidth)return null;
    const r=free(),x=at.left+at.width/2,y=at.top+at.height/2;
    return {node:token,away:x<r.x||x>r.x+r.w||y<r.y||y>r.y+r.h};
  }
  slot.addEventListener('wheel',event=>{
    if(image.hidden&&grid.hidden||!overMap(event))return;
    event.preventDefault();
    catchUp();
    // One notch of a wheel is about a fifth; two fingers on a trackpad arrive as a wheel with Ctrl and turn it in smaller parts.
    const box=slot.getBoundingClientRect(),turn=event.deltaY*(event.deltaMode===1?33:1);
    zoomTo(zoom*Math.exp(-Math.max(-150,Math.min(150,turn))*(event.ctrlKey?.01:.0018)),event.clientX-box.left,event.clientY-box.top);
  },{passive:false});
  // One zoom step in (1) or out (-1) about a point of the plate (its middle by default).
  function zoomBy(direction,px=slot.clientWidth/2,py=slot.clientHeight/2){
    if(image.hidden&&grid.hidden)return;
    const next=direction>0?STEPS[mode].find(s=>s>zoom*1.02):STEPS[mode].findLast(s=>s<zoom*.98);if(!next)return;
    catchUp();zoomTo(next,px,py);
  }
  // As near as asked for, between the first step and the last; the point (px,py) of the plate stays under what it was under.
  function zoomTo(to,px,py){
    zoom=Math.max(STEPS[mode][0],Math.min(STEPS[mode].at(-1),to));const next=zoomed();
    x=px-(px-x)*next/scale;y=py-(py-y)*next/scale;scale=next;framing=null;place();
  }
  // The view moves by itself to whoever acts; taken hold of on the way, it stays where it is seen to be.
  let glide=null;
  const seen=()=>{if(!glide)return [x,y];const at=new DOMMatrix(getComputedStyle(layer).transform);return [at.e,at.f];};
  function catchUp(){if(!glide)return;[x,y]=seen();glide.cancel();glide=null;place();}
  function glideFrom(from,duration){
    glide?.cancel();glide=null;if(still()||x===from[0]&&y===from[1])return;
    const mine=glide=layer.animate?.([{transform:`translate(${from[0]}px,${from[1]}px) scale(${scale})`},{transform:layer.style.transform}],{duration,easing:'ease-out'})||null;
    if(mine)mine.onfinish=()=>{if(glide===mine)glide=null;};
  }
  const laid=()=>{if(framing)fit(...framing);else{if(view?.combat&&mode==='fight'&&zoom===STEPS.fight[START.fight])scale=zoomed();place();}if(view?.combat)bring(view.combat.activeActorId);};
  new ResizeObserver(laid).observe(slot);
  // The page says so when the turn order or the bar took another place over the map.
  slot.addEventListener('frame',laid);
  // Moves the view just far enough for one combatant to stand clear of the free part's edges.
  function bring(id){
    const u=view?.combat?.units?.find(u=>u.id===id);if(!u)return;
    const f=gridFrame(view.layout,onImage()),r=room(inset()),margin=f.cell*scale*1.5,from=seen();
    // The turn order lies over the field: the piece and the name above it stand below that, not under it.
    const strip=turnStrip(slot),below=strip?.height?strip.bottom-slot.getBoundingClientRect().top+36+f.cell*scale/2:0;
    const into=(at,least,size,first=0)=>{const m=Math.min(margin,size/2);return Math.max(least+m,first,Math.min(least+size-m,at))-at;};
    x+=Math.round(into(x+(f.left+(u.x+.5)*f.cell)*scale,r.left,r.width));y+=Math.round(into(y+(f.top+(u.y+.5)*f.cell)*scale,r.top,r.height,below));place();
    glideFrom(from,320);
  }
  // A unit picked in the turn order or the party window: its token comes to the middle of the free part of the map and beats once.
  function centreOn(id){
    const token=tokens.get(id)||partyLayer.querySelector(`[data-actor="${CSS.escape(id)}"]`);if(!token?.isConnected)return;
    const from=seen();catchUp();
    const box=layer.getBoundingClientRect(),at=token.getBoundingClientRect(),r=view?.combat?room(inset()):room();
    x=Math.round(r.left+r.width/2-(at.left+at.width/2-box.left));y=Math.round(r.top+r.height/2-(at.top+at.height/2-box.top));place();
    if(x!==from[0]||y!==from[1])framing=null;
    glideFrom(from,240);if(still())return;
    token.querySelector('i')?.animate?.([{transform:'scale(1)'},{transform:'scale(1.18)'},{transform:'scale(1)'}],{duration:420,delay:200,easing:'ease-out'});
  }
  // The picture a combatant shows on its token, for the turn order above the map.
  function face(id){const u=view?.combat?.units?.find(x=>x.id===id);return u?faces.face(u,members())?.node||null:null;}
  // A party member's drawn portrait (not the class emblem), in or out of a fight.
  function portrait(id,large=false){const f=faces.face({id,team:'party'},members(),large);return f?.kind==='portrait'?f.node:null;}
  // The hour and the weather (SceneView: minute, weather).
  function sky(scene){
    const light=skyLight(scene?.minute,scene?.weather);
    skyLayer.style.background=light?.color||'';
    // A place without a map shows its picture instead (backdrop.js): the same light lies on it.
    (slot.closest?.('.pl-map')||slot).style.setProperty?.('--sky',light?.color||'transparent');
    weatherLayer.dataset.weather=scene?.weather==='rain'||scene?.weather==='fog'?scene.weather:'';
  }
  return {update:setLibrary,sky,combat:setCombat,unseen,skip,travel:setTravel,reframe,redraw,face,portrait,person:faces.person,ping,tokenOf,tokensShown,free,mate,centreOn,dispose:()=>{for(const type of ['pointerup','pointercancel'])document.removeEventListener(type,release,true);clear('');faces.dispose();}};
}
