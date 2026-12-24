// 地图图册：只读浏览，发布玩家版，以及当前场景共享地图的显式选择。
// 图片字节走既有鉴权 API，绝不使用带令牌的 URL。
import {h,errorBox} from './dom.js';

const purposeNames={region:'区域',settlement:'城镇',tactical:'局部战术',schematic:'示意'};
const unitNames={feet:'英尺',miles:'英里',meters:'米',kilometers:'千米'};
const finite=value=>typeof value==='number'&&Number.isFinite(value);

/** 只显示已保存的元数据；字段缺失说明未记录，不按用途、分类或图片尺寸补默认值。 */
export function gridScaleText(grid){
  if(!grid)return '比例未记录';
  if(grid.uncalibrated===true||grid.scaleBasis?.kind==='unknown')return '比例未校准 · 禁止精确测距';
  if(!finite(grid.cellPixels)||grid.cellPixels<=0||!finite(grid.distance)||grid.distance<=0||!Object.hasOwn(unitNames,grid.units))return '比例未记录';
  return `每 ${grid.cellPixels} 像素 = ${grid.distance} ${unitNames[grid.units]||grid.units||''}`.trim();
}

export async function renderMapReader(mount,ctx){
  if(!ctx.snapshot.party?.isHost)return;
  let disposed=false,generation=0,editorGeneration=0,imageUrl='',loadedHash='',library=null,shown=null,applying=false;
  const status=h('p.small',{'role':'status'}),choices=h('nav.atlas-choices',{'aria-label':'地图列表'}),picture=h('div.atlas-picture',{tabindex:'0','aria-label':'地图图片，可滚动查看'}),details=h('p.small.muted'),editor=h('span.atlas-actions'),editorStatus=h('div',{'aria-live':'polite'});
  const blocked=()=>ctx.hasPending?.()===true;
  const archived=()=>ctx.snapshot.archived===true;

  function clearImage(){
    picture.replaceChildren();
    if(imageUrl)URL.revokeObjectURL(imageUrl);
    imageUrl='';loadedHash='';details.textContent='';size.hidden=true;
  }
  mount.addEventListener('dispose',()=>{disposed=true;generation++;clearImage();},{once:true});

  const info=(map)=>{
    const edition=map.edition==='gm'?'主持版 · 不向玩家公开':map.published?'玩家版 · 已公开':'玩家版 · 未公开';
    const provenance=map.provenance?.kind==='generated_schematic'?'扩展示意 · 非原版地理':map.provenance?.kind==='imported_original'||map.importSource?'导入原图':'来源未记录';
    return [edition,`${map.width} × ${map.height}`,provenance,gridScaleText(map.grid),
      map.provenance?.referenceMode==='description'?'文字风格参考（未上传原图）':null,
      map.purpose?`用途：${purposeNames[map.purpose]||map.purpose}`:null,
      map.id===library?.selectedMapId?'当前玩家端地图':null].filter(Boolean).join(' · ');
  };

  // Only the two actions the host takes on a map: put it in play, publish the player edition.
  function renderEditor(map){
    const currentEditor=++editorGeneration;
    const active=()=>!disposed&&currentEditor===editorGeneration;
    const eligible=map.currentScene===true&&map.status==='ready'&&map.published===true&&map.edition==='player';
    const selected=library?.selectedMapId===map.id;
    const publishable=map.edition==='player'&&map.status==='ready'&&!!map.imageUrl&&map.published!==true;
    async function run(command,payload,done,failed){
      if(!active()||applying)return;
      if(blocked()){editorStatus.replaceChildren(errorBox('有未确认操作，请先在上方重试原请求。'));return;}
      applying=true;buttons.forEach(b=>{b.disabled=true;});editorStatus.replaceChildren();
      let accepted=false;
      try{await ctx.submit(command,payload);accepted=true;if(active())await done();}
      catch(error){if(active())editorStatus.replaceChildren(errorBox((accepted?failed+'，但刷新失败：':'')+error.message));}
      finally{applying=false;if(active())buttons.forEach(b=>{b.disabled=archived();});}
    }
    const selectButton=eligible&&!selected?h('button.btn',{type:'button','data-write':'true',disabled:archived(),
      onclick:()=>run('maps-select',{mapId:map.id,expectedVersion:ctx.snapshot.version,expectedMapVersion:map.version},()=>ctx.refresh(),'已切换')},'设为当前地图'):null;
    const publishButton=publishable?h('button.btn',{type:'button','data-write':'true',disabled:archived(),
      onclick:()=>run('maps-publish',{mapId:map.id,expectedVersion:map.version,published:true,confirmPlayerVisibility:true},
        async()=>{await load();if(!disposed)status.textContent='已发布给玩家。';},'已发布')},'发布给玩家'):null;
    const buttons=[selectButton,publishButton].filter(Boolean);
    editorStatus.replaceChildren();
    editor.replaceChildren(...buttons,map.edition==='player'&&map.currentScene!==true?h('span.small.muted',{},'不属于当前场景'):'');
  }

  async function show(map){
    if(disposed)return;
    const request=++generation,previous=shown;
    // 同一张图未变化时保留已读像素与查看缩放，不重复下载；元数据仍重新显示。
    const reuse=!!imageUrl&&previous?.id===map.id&&!!map.contentHash&&map.contentHash===loadedHash;
    if(!reuse)clearImage();
    editor.replaceChildren();shown=map;
    status.textContent=reuse?map.title:'正在读取地图…';
    for(const button of choices.querySelectorAll('button'))button.setAttribute('aria-pressed',String(button.dataset.mapId===map.id));
    details.textContent=info(map);
    renderEditor(map);
    if(map.status!=='ready'){status.textContent=`${map.title} · 尚无可读取图片（${map.status}）`;return;}
    if(reuse)return;
    try{
      const blob=await ctx.read('map-image',{mapId:map.id,contentHash:map.contentHash});
      if(disposed||request!==generation)return;
      imageUrl=URL.createObjectURL(blob);
      picture.append(h('div.atlas-image-stage',{},h('img',{src:imageUrl,alt:map.title})));size.hidden=false;loadedHash=map.contentHash||'';
      status.textContent=map.title;
    }catch(error){if(!disposed&&request===generation){clearImage();status.textContent='地图读取失败：'+error.message+'；可重新点击该地图重试。';}}
  }
  async function load(){
    if(disposed)return;
    const request=++generation;editorGeneration++;clearImage();choices.replaceChildren();editor.replaceChildren();status.textContent='正在读取图册…';refresh.disabled=true;
    try{
      const result=await ctx.read('maps');
      if(disposed||request!==generation)return;
      library=result;
      // Keep each place's player and host editions next to each other.
      const maps=result.maps.toSorted((a,b)=>a.title.localeCompare(b.title,'zh')||(a.edition==='gm')-(b.edition==='gm'));
      status.textContent=maps.length?'':'还没有地图';
      for(const map of maps){
        const button=h('button.btn.sheet-entry',{type:'button','aria-pressed':'false','aria-label':map.title+(map.edition==='gm'?' · 仅主持':'')+(map.id===result.selectedMapId?' · 当前':''),onclick:()=>show(map)},
          h('strong',{},map.title),h('span.small.muted',{},map.edition==='gm'?'主持版':map.published?'玩家版 · 已公开':'玩家版 · 未公开'),
          map.id===result.selectedMapId?h('span.small.map-current',{},'当前'):null);
        button.dataset.mapId=map.id;choices.append(button);
      }
      // Opening the atlas shows the map in play, or the first one.
      const again=(shown&&maps.find(entry=>entry.id===shown.id))||maps.find(entry=>entry.id===result.selectedMapId)||maps[0];
      if(again)void show(again);
      else if(shown){shown=null;editor.replaceChildren();}
    }catch(error){if(!disposed&&request===generation)status.textContent='图册读取失败：'+error.message;}
    finally{if(!disposed)refresh.disabled=false;}
  }
  // Reloading is the recovery after a conflicting save; it waits until the catalog is pointed at.
  const refresh=h('button.linkish.atlas-reload',{type:'button',onclick:load},'重新读取图册');
  const size=h('button.btn',{type:'button','aria-pressed':'false',onclick:()=>{
    const full=picture.classList.toggle('atlas-native');size.setAttribute('aria-pressed',String(full));size.textContent=full?'适应宽度':'原始尺寸';
  }},'原始尺寸');
  mount.append(h('div.atlas-catalog',{},
    h('aside.atlas-index',{'aria-label':'地图目录'},choices,refresh),
    h('section.atlas-detail',{'aria-label':'地图详情'},status,details,h('div.btn-row',{},size,editor),editorStatus,picture)));
  await load();
}
