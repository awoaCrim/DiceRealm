import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom,settle} from './dom-shim.mjs';
installDom();
const {prepare,createApi}=await import('../src/api.js');
const {renderCampaigns}=await import('../src/views.js');
const host={id:'dm',version:1,character:null,party:{isHost:true,members:[]},scene:{title:'准备开始',summary:'等待玩家'},content:{status:'active'}};

test('snapshot transport accepts explicit host-only null but rejects missing and guest null roles',async()=>{
  for(const value of [host,{...host,character:{id:'old-character'}}]){
    const api=createApi({fetchImpl:async()=>new Response(JSON.stringify(value),{status:200})});
    assert.deepEqual(await api.request('snapshot',{campaignId:'dm',accessToken:'isolated'}),value);
  }
  for(const value of [{...host,character:undefined},{...host,party:{isHost:false}},{...host,party:null}]){
    const api=createApi({fetchImpl:async()=>new Response(JSON.stringify(value),{status:200})});
    await assert.rejects(api.request('snapshot',{campaignId:'dm',accessToken:'isolated'}),/响应不完整/);
  }
});
test('a room is opened with a library adventure, or blank to import its own',async()=>{
  const mount=document.createElement('div'),sent=[];
  const adventures=[{id:'rainbridge',name:'雨桥',summary:'',levels:'1 级',duration:'2 小时'}];
  renderCampaigns(mount,{origin:'http://127.0.0.1:51234',account:{user:{isAdmin:true}},
    accountApi:()=>({campaigns:async()=>({campaigns:[]}),roomSetup:async()=>({adventures,aiConfigured:true})}),report:e=>{throw e;},create:async body=>sent.push(body)});
  await settle();
  const input=mount.querySelectorAll('input').find(e=>e.getAttribute('aria-label')==='房间名');
  const form=mount.querySelectorAll('form').find(f=>f.getAttribute('aria-label')==='创建房间');
  assert.equal(mount.querySelectorAll('input').some(e=>e.getAttribute('aria-label')==='角色名称'),false);
  input.value='周五团';await form.onsubmit({preventDefault(){}});
  const blank=mount.querySelectorAll('input[type="radio"]').find(e=>e.value==='');
  blank.dispatchEvent({type:'change'});input.value='自带剧本';await form.onsubmit({preventDefault(){}});
  assert.deepEqual(sent,[{name:'周五团',libraryId:'rainbridge',difficulty:'standard'},{name:'自带剧本',libraryId:''}]);
  mount.dispatchEvent({type:'dispose'});
});
