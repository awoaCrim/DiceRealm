import {h,svgNode} from './dom.js';

const scope=s=>JSON.stringify([s.id,s.timelineId||'',s.party?.selfActorId,s.party?.isHost]);
const stamp=s=>scope(s)+':'+s.version;

// One reader driven by the table's dashboard updates, with no timer, in the host window: only what the
// players cannot see. The scene's NPCs and host-only records, and the units on its map that are not yet
// shown (named; the DM map opens from them). The place, its public text and its map are in other windows.
export function createDmSidebar(owner,ctx,{dialogs}={}){
  let disposed=false,generation=0,pendingKey='',failedKey='',data=null,error='',signature='',windowState=null;
  let context=scope(ctx.snapshot);
  const media=new Map();
  const host=()=>!disposed&&ctx.snapshot.party?.isHost===true;
  const body=h('div.pane-body.ov-body'),status=h('p.small.muted.ov-status',{role:'status'});
  const retry=h('button.btn.btn-sm.ov-retry',{type:'button',hidden:true,onclick:()=>load(true)},'重试读取主持概览');
  const element=h('section.pane.pane-overview',{id:'dm-sidebar','aria-label':'主持概览'},status,retry,body);
  const mapButton=h('button.dm-hidden',{type:'button','data-dm-map':'true',title:'打开 DM 地图',onclick:openMap});
  function visibility(){element.hidden=!host();}
  function releaseMedia(){for(const item of media.values())if(item.url)URL.revokeObjectURL(item.url);media.clear();}
  function clear(){data=null;signature='';body.replaceChildren();releaseMedia();windowState?.close();windowState=null;}
  owner.addEventListener('dispose',()=>{disposed=true;generation++;clear();},{once:true});
  function image(endpoint,payload,key,alt){
    let item=media.get(key);
    if(!item){
      item={url:'',error:false};media.set(key,item);const ownContext=context;
      Promise.resolve(ctx.read(endpoint,payload)).then(blob=>{
        if(!host()||context!==ownContext||media.get(key)!==item)return;
        item.url=URL.createObjectURL(blob);signature='';draw();drawMapWindow();
      }).catch(()=>{if(host()&&context===ownContext&&media.get(key)===item){item.error=true;signature='';draw();drawMapWindow();}});
    }
    return item.url?h('img',{src:item.url,alt,draggable:false}):h('span.dm-image-fallback',{},item.error?'图片暂不可用':alt);
  }
  function secretsBlock(){
    const scene=data.scene,records=scene.records||[];
    const notes=records.filter(e=>e.kind==='npc'||e.visibility==='host'||e.hidden);
    // Names alone; a hidden record or an NPC not yet met is dimmed instead of labelled.
    const note=(name,summary,dim)=>h('div.dm-note',{'data-dim':String(dim)},h('strong',{},name),summary?h('p',{},summary):null);
    const npcs=scene.npcs||[];
    const hidden=(data.board?.tokens||[]).filter(t=>t.onMap&&t.visibility==='gm');
    if(hidden.length)mapButton.replaceChildren(h('span',{},'未现身'),h('span',{},hidden.map(t=>t.name).join('、')));
    const items=[...npcs.map(n=>note(n.name,n.summary,!n.met)),
      ...notes.filter(e=>!npcs.some(n=>n.name===e.name)).map(e=>note(e.name,e.summary,!!e.hidden)),
      hidden.length?mapButton:null].filter(Boolean);
    return items.length?h('section.ov-sec.secret',{},h('h3.dock-t',{},'秘密'),...items):null;
  }
  function mapPicture(){
    const map=data.board.map,key='map:'+map.id+':'+map.version+':'+map.contentHash;
    return h('div.dm-map-image',{},image('map-image',{mapId:map.id,contentHash:map.contentHash},key,map.title));
  }
  function mapDrawing(){
    const board=data?.board;if(!board)return h('p.small.muted',{},'当前场景没有可用地图。');
    const map=board.map,picture=mapPicture();
    const drawing=svgNode('svg',{viewBox:'0 0 '+map.width+' '+map.height,role:'img','aria-label':map.title+' · DM视角，含隐藏单位'});
    drawing.classList.add('dm-map-overlay');
    for(const [index,t] of board.tokens.filter(t=>t.onMap).entries()){
      const group=svgNode('g',{'class':t.visibility==='gm'?'dm-token dm-token-hidden':'dm-token'});
      group.append(svgNode('title',{},t.name+(t.visibility==='gm'?' · 未公开':'')),svgNode('circle',{cx:t.x*map.width,cy:t.y*map.height,r:map.width*.018}),
        svgNode('text',{x:t.x*map.width,y:t.y*map.height,'font-size':map.width*.02,'text-anchor':'middle','dominant-baseline':'central'},String(index+1)));
      drawing.append(group);
    }
    picture.append(drawing);return picture;
  }
  function mapLegend(){return h('ul.dm-map-legend',{},...(data?.board?.tokens||[]).map(t=>h('li',{},
    h('span',{},t.onMap?String(data.board.tokens.filter(x=>x.onMap).findIndex(x=>x.id===t.id)+1):'—'),
    h('span',{},t.name),h('span.small.muted',{},!t.onMap?'图外':t.visibility==='gm'?'未公开':'公开'))));}
  function drawMapWindow(){if(!windowState||windowState.isDisposed())return;windowState.body.replaceChildren(mapDrawing(),mapLegend());}
  function openMap(){
    if(!data?.board||!host())return;
    dialogs.open({title:data.board.map.title+' · DM地图',wide:true,returnFocus:()=>mapButton,render:state=>{
      windowState=state;state.body.classList.add('dm-map-reader');state.body.addEventListener('dispose',()=>{if(windowState===state)windowState=null;},{once:true});drawMapWindow();
    }});
  }
  function draw(){
    visibility();status.textContent=error||(data?'':'正在同步主持信息…');status.hidden=!status.textContent;retry.hidden=!error;
    if(!data)return;
    const wanted=new Set();
    if(data.board)wanted.add('map:'+data.board.map.id+':'+data.board.map.version+':'+data.board.map.contentHash);
    for(const [key,item] of media)if(!wanted.has(key)){if(item.url)URL.revokeObjectURL(item.url);media.delete(key);}
    const next=JSON.stringify([data.scene,data.board,[...media].map(([key,item])=>[key,item.url,item.error])]);if(next===signature)return;signature=next;
    const top=body.scrollTop,mapFocused=document.activeElement===mapButton;
    body.replaceChildren(...[secretsBlock()].filter(Boolean));
    body.scrollTop=top;
    if(mapFocused&&mapButton.isConnected)mapButton.focus({preventScroll:true});
    drawMapWindow();
  }
  async function load(retryRead=false){
    const snapshot=ctx.snapshot,key=stamp(snapshot);
    if(!host()){generation++;pendingKey='';clear();visibility();return;}
    if(scope(snapshot)!==context){context=scope(snapshot);generation++;pendingKey='';failedKey='';error='';clear();}
    if(pendingKey===key||failedKey===key&&!retryRead)return;
    if(data&&data.version!==snapshot.version){data=null;signature='';body.replaceChildren();windowState?.close();windowState=null;}
    const own=++generation;pendingKey=key;error='';draw();
    const current=()=>host()&&own===generation&&key===stamp(ctx.snapshot);
    try{
      const value=await ctx.read('dm-overview');if(!current())return;
      if(value.campaignId!==snapshot.id)throw Error('主持概览不属于当前战役。');
      if(value.timelineId!==(snapshot.timelineId||'')||value.version>snapshot.version){clear();return;}
      if(value.version!==snapshot.version)throw Error('主持概览早于当前进度，请重新读取。');
      if(data?.board?.map.id!==value.board?.map.id){windowState?.close();windowState=null;}
      data=value;failedKey='';
    }catch(cause){if(current()){clear();error='主持信息读取失败：'+cause.message;failedKey=key;}}
    finally{if(own===generation){pendingKey='';if(current())draw();}}
  }
  visibility();
  return {element,mapButton,load,update:()=>load()};
}
