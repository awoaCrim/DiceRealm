import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom,settle} from './dom-shim.mjs';
import {renderMapReader,gridScaleText} from '../src/map-reader.js';
import {createApi} from '../src/api.js';
import {renderMapsPage} from '../src/content-page.js';
installDom();
const button=(r,name)=>r.querySelectorAll('button').find(b=>(b.getAttribute('aria-label')||b.textContent)===name);
const click=async(r,name)=>{assert.ok(button(r,name),name);button(r,name).dispatchEvent('click');await settle();};
const base={id:'one',title:'局部图',version:3,edition:'player',published:true,status:'ready',imageUrl:'/image',width:1000,height:600,currentScene:true,purpose:'tactical',grid:{type:'square',cellPixels:100,distance:10,offsetX:7,offsetY:9,units:'feet',scaleBasis:{kind:'source',detail:'原图每格10尺'}}};
async function mount(options={}){
 const root=document.createElement('div'),scope=crypto.randomUUID();
 const ctx={scope,snapshot:{version:12,party:{isHost:true}},read:async k=>k==='maps'?{maps:[base],selectedMapId:'other'}:new Blob(['png']),refresh:async()=>{},...options};
 await renderMapReader(root,ctx);await click(root,'局部图');
 return {root,ctx};
}
test('scale text refuses unknown, missing units and missing values',()=>{
 assert.match(gridScaleText({...base.grid,units:''}),/未记录/);
 assert.match(gridScaleText({...base.grid,scaleBasis:{kind:'unknown'}}),/禁止精确测距/);
 assert.match(gridScaleText(base.grid),/100 像素 = 10 英尺/);
});
test('map selection sends both map and game versions; publish only offers an unpublished player edition',async()=>{
 const writes=[];
 const {root}=await mount({submit:async(k,p)=>{writes.push({k,p});}});
 assert.equal(button(root,'发布给玩家'),undefined);
 await click(root,'设为当前地图');assert.equal(writes[0].k,'maps-select');assert.equal(writes[0].p.expectedMapVersion,3);assert.equal(writes[0].p.expectedVersion,12);
 root.dispatchEvent('dispose');
 const hidden=await mount({read:async k=>k==='maps'?{maps:[{...base,published:false}],selectedMapId:'other'}:new Blob(['png']),submit:async(k,p)=>{writes.push({k,p});}});
 await click(hidden.root,'发布给玩家');assert.equal(writes[1].k,'maps-publish');assert.equal(writes[1].p.expectedVersion,3);
 hidden.root.dispatchEvent('dispose');
});
test('real map page forwards disposal to its reader: no late image or selection refresh',async()=>{
 for(const phase of ['image','selection']){
  const root=document.createElement('div');let finish,refreshes=0;
  await renderMapsPage(root,{scope:crypto.randomUUID(),snapshot:{version:12,party:{isHost:true}},
   read:async k=>k==='maps'?{maps:[base]}:phase==='image'?new Promise(r=>finish=r):new Blob(['png']),
   submit:async()=>new Promise(r=>finish=r),refresh:async()=>{refreshes++;}});
  await click(root,'局部图');
  if(phase==='selection')await click(root,'设为当前地图');
  root.dispatchEvent(new Event('dispose'));finish(new Blob(['png']));await settle();
  assert.equal(root.querySelectorAll('img').length,0);assert.equal(refreshes,0);
 }
});
test('select request validates the returned map identity and serializes the two versions',async()=>{
 let request;
 const api=createApi({fetchImpl:async(url,options)=>{request={url,body:JSON.parse(options.body)};return new Response(JSON.stringify({version:13,selectedMapId:'different',replayed:false}),{headers:{'Content-Type':'application/json'}});}});
 await assert.rejects(api.request('maps-select',{campaignId:'campaign',accessToken:'test'},{mapId:'one',requestId:'id',expectedVersion:12,expectedMapVersion:3}),/结果仍未确认/);
 assert.match(request.url,/maps\/one\/select$/);assert.deepEqual(request.body,{requestId:'id',expectedVersion:12,expectedMapVersion:3});
});
