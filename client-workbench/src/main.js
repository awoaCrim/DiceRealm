import {confirmInitialAdventure} from './initial-adventure.js';
import {createApi,newUuid,versioned,mapMutations,seatMutations,saveMutations,ApiError,isCurrentRequestError,latestSharedStory,privateSourceKey} from './api.js';
import {timelineOf,pendingExpired,canRetryPending,actionBlockReason,abandoningCommand} from './campaign-state.js';
import {normalizeSession} from './session.js';
import {createAccountApi,loadAccount,saveAccount,clearAccount,selectedCampaignKey} from './accounts.js';
import {rememberHosted,forgetHosted} from './room-invite.js';
import {renderLogin,renderUsers,renderAccountPassword} from './account-view.js';
import {createPendingStore} from './pending.js';
import {h,errorBox,pageHead,initial} from './dom.js';
import {icon} from './icons.js';
import {d20} from './d20.js';
import {clearCampaignDrafts} from './drafts.js';
import {renderCampaigns} from './views.js';
import {adminPages,siblingPages,adminSection} from './navigation.js';
import {renderStory} from './story.js';
import {renderRequestLog} from './request-log.js';
import {renderAiPage} from './ai-settings.js';
import {confirmWorldMemoryDraft} from './world-memory.js';
import {confirmAdventureCorrection} from './activity.js';
import {setupReadability} from './readability.js';
import {setupTopbarPanels} from './topbar.js';
import {installHints} from './play/hint.js';
setupReadability();
setupTopbarPanels();
installHints();
document.querySelector('.seal')?.append(d20());

const api=createApi(),storage=sessionStorage,origin=location.origin;
// The sign-in is shared with the player page (/play/) and survives closing the tab.
const accountStorage=localStorage;
const main=document.querySelector('#main'),notice=document.querySelector('#notice'),banner=document.querySelector('#pending-banner');
let account=null,session=null,snapshot=null,pending=null,busy=false,loading=0,renderGeneration=0,campaignEpoch=0,focusTimeline=false,connectionStatus='idle';
const sharedAcknowledgements=new Set();
const accountPage=()=>['#/campaigns','#/users','#/account','#/requests','#/ai'].includes(location.hash);
const accountApi=()=>{if(!account)throw new Error('请先登录。');return createAccountApi({accessToken:account.accessToken});};
// A modal makes the page notice inert behind its backdrop, so the top open dialog gets its own copy.
function clearNotice(){
  notice.replaceChildren();
  document.querySelectorAll('dialog .dialog-error').forEach(box=>box.remove());
}
function report(error){if(!isCurrentRequestError(error,account?.accessToken))return;let message=String(error?.message||error);if(session)message=message.split(session.accessToken).join('[凭证已隐藏]');clearNotice();notice.append(errorBox(message));
  const dialogs=document.querySelectorAll('dialog[open]'),top=dialogs[dialogs.length-1];
  if(top){
    const box=errorBox(message);box.classList.add('dialog-error');
    // The retry banner is behind the backdrop too.
    if(canRetryPending(pending?.read(),snapshot))box.append(h('div.btn-row',{},h('button.btn',{type:'button',onclick:()=>retry().catch(report)},'重试原请求')));
    const head=top.querySelector(':scope>.modal-head');if(head)head.after(box);else top.prepend(box);
  }
  if(error?.status===401&&account){expireAccount();void render();}
  // Local form validation is not a connection failure.
  if(error instanceof ApiError)connectionStatus='error';
  chrome();}
function hasPending(){return !!pending?.read();}
function chrome(){
  // An open room is its game table; the admin pages show the workbench, even while a room stays attached.
  const connected=!!session&&!accountPage(),blocked=hasPending();
  document.getElementById('topbar').hidden=!account;
  document.getElementById('account-controls').hidden=!account;
  if(!account)document.getElementById('account-controls').open=false;
  const accountName=document.getElementById('account-name');
  accountName.textContent=account?.user.username||'';
  accountName.title=accountName.textContent;
  document.getElementById('account-initial').textContent=account?initial(account.user.username,'').toUpperCase():'';
  document.getElementById('btn-logout').disabled=busy;
  document.getElementById('sidenav').hidden=!account;
  // The sidebar lists the admin pages; an open room is the game table, which hides the bar and the sidebar.
  const nav=document.getElementById('primary-navigation');
  if(!nav.childElementCount)nav.replaceChildren(h('div.nav-group',{},h('ul',{},...adminPages.map(item=>h('li',{},
    h('a.nav-i',{href:'#/'+item.id,'data-route':item.id,title:item.label},icon(item.icon),h('span',{},item.label)))))));
  for(const link of nav.querySelectorAll('a')){
    const active=!connected&&adminSection(location.hash.slice(2))===link.dataset.route;link.classList.toggle('on',active);
    if(active)link.setAttribute('aria-current','page');else link.removeAttribute('aria-current');
  }
  const net=document.getElementById('net-indicator');
  net.dataset.state=busy||loading&&!blocked?'busy':blocked?'unconfirmed':connectionStatus;
  net.textContent=busy?'正在提交…':blocked?'结果未确认':loading?'正在读取…':connectionStatus==='error'?'请求失败':'';
  // A working connection says nothing; only work in flight or a failure shows.
  net.hidden=!net.textContent;
  if(loading)main.setAttribute('aria-busy','true');else main.removeAttribute('aria-busy');
  // The page follows the room live; refreshing by hand is the recovery after a failed read.
  document.getElementById('btn-refresh').hidden=!account||connectionStatus!=='error';
  document.getElementById('btn-refresh').disabled=busy;
  main.querySelectorAll('[data-write]').forEach(el=>{el.disabled=busy||blocked||el.dataset.disabledBase==='true';});
  banner.hidden=!blocked;banner.replaceChildren();
  if(blocked){
    const record=pending.read(),expired=pendingExpired(record,snapshot);
    const message=busy?'原请求正在发送，请勿关闭标签页。':expired
      ?'全队进度已读档或重开。此请求属于旧进度，不会按新进度补发。'+(saveMutations.has(record.endpoint)?'可查询原存档操作的回执，或放弃此待处理记录。':'请放弃此过期请求后继续；已发生的效果不会被撤销。')
      :'上一次操作尚未确认。请重试原请求，暂不发送其他变更。';
    banner.append(h('span.pb-text',{},message));
    if(canRetryPending(record,snapshot))banner.append(h('button.btn',{type:'button',disabled:busy,onclick:()=>retry().catch(report)},'重试原请求'));
    if(expired)banner.append(h('button.btn',{type:'button',disabled:busy,onclick:()=>discardExpired().catch(report)},'放弃过期请求'));
  }
}
function draftScope(){
  const scope=pending?.scope,timeline=timelineOf(snapshot);
  return scope&&timeline?scope+':timeline:'+timeline:scope;
}
function obsoleteView(){return new ApiError('全队进度或连接已改变，请从当前页面重新操作。',409,'campaign_view_changed');}
async function read(endpoint,payload={}){
  if(!session)throw new Error('请先连接战役。');
  const original=session,epoch=campaignEpoch;
  try{
    const value=await api.request(endpoint,original,payload,{timelineId:timelineOf(snapshot)});
    if(session!==original||epoch!==campaignEpoch)throw obsoleteView();
    return value;
  }catch(error){
    if(error.code==='campaign_timeline_changed')try{await reconcileSnapshot(original,epoch);}catch{/* Keep the original rejection visible. */}
    throw error;
  }
}
function resetTimeline(){
  const scope=draftScope();
  clearCampaignDrafts(scope);
  sharedAcknowledgements.clear();campaignEpoch++;
  if(!accountPage()){
    focusTimeline=main.contains(document.activeElement)||!!document.querySelector('dialog[open]');
    renderGeneration++;
    for(const old of main.children)old.dispatchEvent(new Event('dispose'));
    main.replaceChildren(h('div.view',{},pageHead('正在读取当前进度'),h('p',{role:'status'},'全队进度已改变，正在重新读取…')));
  }
}
function apply(value){
  const changed=!!snapshot&&snapshot.id===value.id&&timelineOf(snapshot)!==timelineOf(value);
  if(changed)resetTimeline();
  if(!changed&&snapshot?.id===value.id&&snapshot.party?.selfActorId===value.party?.selfActorId&&latestSharedStory(snapshot)>latestSharedStory(value))value.sharedStories=snapshot.sharedStories;
  if(!snapshot||snapshot.id!==value.id||changed||value.version>=snapshot.version)snapshot=value;
  connectionStatus='ok';return changed;
}
async function reconcileSnapshot(original,epoch){
  if(session!==original||epoch!==campaignEpoch)return;
  const value=await api.request('snapshot',original);
  if(session===original&&epoch===campaignEpoch&&apply(value))await render();
}
async function refresh({navigation=false}={}){
  if(!session)return;
  const original=session,hash=location.hash,generation=++renderGeneration,epoch=campaignEpoch;
  const current=()=>session===original&&location.hash===hash&&generation===renderGeneration&&epoch===campaignEpoch;
  const label=snapshot?.name||'房间';
  if(navigation){
    for(const old of main.children)old.dispatchEvent(new Event('dispose'));
    main.replaceChildren(h('div.view',{},pageHead(label),h('p',{role:'status'},'正在读取…')));
    document.title=label+' · DiceRealm';
  }
  loading++;chrome();
  try{
    const value=await api.request('snapshot',original);if(!current())return;
    apply(value);clearNotice();await render();return true;
  }catch(error){
    if(!current())return;
    if(navigation)main.replaceChildren(h('div.view',{},pageHead(label),
      h('p',{},'此页暂时未能载入，请检查连接后重试。'),
      h('button.btn',{type:'button',onclick:()=>refresh({navigation:true}).catch(report)},'重新读取此页')));
    report(error);return false;
  }finally{loading--;chrome();}
}
async function attach(value){
  if(busy||hasPending())throw new Error('先确认原请求，再切换战役。');
  const candidate=normalizeSession(value,origin),owner=account,original=session,epoch=campaignEpoch;
  if(!owner||candidate.accountId!==owner.user.id||candidate.accessToken!==owner.accessToken)throw new Error('账户已变化，请重新选择战役。');
  const verified=await api.request('snapshot',candidate);
  const store=await createPendingStore({storage,session:candidate});store.read(); // Fail closed on corrupt pending state.
  if(account!==owner||session!==original||epoch!==campaignEpoch)return;
  storage.setItem(selectedCampaignKey(owner.user.id),candidate.campaignId);
  campaignEpoch++;sharedAcknowledgements.clear();session=candidate;snapshot=verified;pending=store;connectionStatus='ok';
  if(account!==owner)return;
  clearNotice();
  if(location.hash!=='#/room')history.replaceState(null,'','#/room');
  await render();
}
async function sendOriginal(){
  const originalPending=pending,originalSession=session;
  const record=originalPending.read();if(!record)return;
  if(!canRetryPending(record,snapshot))throw new Error('此请求属于已替换的旧进度，不能补发。请放弃过期请求后继续。');
  const scope=record.draftScope??originalPending.scope,payload=JSON.parse(record.payloadJson),epoch=campaignEpoch;
  const stillCurrent=()=>session===originalSession&&pending===originalPending;
  try{
    const data=await api.request(record.endpoint,originalSession,payload,{timelineId:record.timelineId??''});
    // Settle only the original account's request, even if its session expires during a read.
    if(record.endpoint==='world/correct')confirmWorldMemoryDraft(scope,payload);
    if(record.endpoint==='adventure/correct')confirmAdventureCorrection(scope,payload);
    confirmInitialAdventure(scope,record.endpoint,payload);
    originalPending.complete();
    if(stillCurrent()){
      // 只有旧全文公开的回执算“已公开”；新转述不封锁原私人消息入口。
      if(epoch===campaignEpoch&&record.endpoint==='story-share'&&!data.sharedStory.publication)sharedAcknowledgements.add(privateSourceKey(data.sharedStory.source));
      // Control replays may return a receipt from before a later load. Only a fresh GET
      // can establish the current timeline; confirming that receipt must not roll it back.
      if(data.snapshot&&epoch===campaignEpoch&&!(saveMutations.has(record.endpoint)&&data.replayed)){
        if(apply(data.snapshot)){
          await render();
          if(stillCurrent())notify(record.endpoint==='adventure-restart'?'游戏已重开':record.endpoint==='adventure-save-load'?'已读档':'进度已改变，已重新读取');
        }
      }
    }
    return data;
  }catch(error){
    // Expired authentication cannot establish whether a previously sent request committed.
    // Keep it for the same account after login rather than silently losing its receipt.
    if(error.unconfirmed===false&&error.status!==401){
      if(error.code!=='campaign_timeline_changed')originalPending.complete();
      try{await reconcileSnapshot(originalSession,epoch);}
      catch{/* The original rejection remains definitive; the request is never rebased. */}
    }
    throw error;
  }
}
async function submit(endpoint,payload){
  if(busy||hasPending())throw new Error('请先确认上一请求。');
  // Only explicit seat commands may bypass the host gate; everything else stays host-only.
  if(!seatMutations.has(endpoint)&&!snapshot?.party?.isHost)throw new Error('需要队长席位。');
  const abandoning=abandoningCommand(endpoint,payload);
  const blockedAction=actionBlockReason(snapshot);
  if(seatMutations.has(endpoint)&&!abandoning&&blockedAction)throw new Error(blockedAction);
  if(snapshot.archived&&!abandoning&&!saveMutations.has(endpoint)&&!(endpoint==='room-config'&&payload.enabled===false)&&!['archive','seats/revoke'].includes(endpoint))throw new Error('战役已归档，请先恢复。');
  busy=true;clearNotice();
  try{
    if(saveMutations.has(endpoint)&&(!payload.requestId||endpoint!=='adventure-save-delete'&&payload.expectedVersion!==snapshot.version))throw new Error('全队进度已更新，请重新读取存档后操作。');
    if(['room-config','initial-adventure','content/library/activate'].includes(endpoint)&&(payload.expectedVersion!==snapshot.version||!payload.requestId))throw new Error('房间状态已变化，请重新读取后设置。');
    if(['party/rest','party/travel'].includes(endpoint)&&(payload.expectedVersion!==snapshot.version||!payload.requestId))throw new Error('队伍状态已变化，请重新读取。');
    if(endpoint==='character-command'&&(payload.expectedVersion!==snapshot.version||!payload.requestId||payload.characterId!==snapshot.character.id))throw new Error('本人角色或休息窗口已变化，请重新读取。');
    if(['world/correct','adventure/correct'].includes(endpoint)&&payload.expectedVersion!==snapshot.version)throw new Error('更正依据的战役版本已变化，请重新读取后再更正。');
    if(['character/advancement/apply','characters/advancement/award'].includes(endpoint)&&(payload.expectedVersion!==snapshot.version||!payload.requestId))throw new Error('成长依据已变化，请重新预览或填写奖励。');
    if(endpoint==='characters/adjust'&&(payload.expectedVersion!==snapshot.version||!payload.requestId))throw new Error('角色状态已更新，请重新预览调整。');
    if(endpoint==='rulings/story'&&(payload.expectedVersion!==snapshot.version||!payload.requestId))throw new Error('战役状态已更新，请重新预览剧情后果。');
    // Aggregated and story commands settle an exact previewed payload; never re-mint ids or versions.
    // Harness cancel stays bodyless and identity-free; seat consent and run writes keep their exact id.
    const exact=saveMutations.has(endpoint)||endpoint==='initial-adventure'||endpoint==='room-config'||endpoint==='party/rest'||endpoint==='party/travel'||endpoint==='characters/advancement/award'||endpoint==='characters/adjust'||endpoint==='rulings/story'||seatMutations.has(endpoint)?payload
      :versioned.has(endpoint)?{...payload,requestId:newUuid(),expectedVersion:snapshot.version}
      :mapMutations.has(endpoint)?{...payload,requestId:newUuid()}:payload;
    pending.capture(endpoint,exact,{timelineId:timelineOf(snapshot),draftScope:draftScope()});chrome();return await sendOriginal();
  }finally{busy=false;chrome();}
}
async function retry(){
  if(busy||!hasPending())return;
  busy=true;chrome();clearNotice();
  const endpoint=pending.read().endpoint;
  try{
    await sendOriginal();const synced=await refresh();
    if(saveMutations.has(endpoint))notify(synced?'原存档操作已确认，已读取当前进度。':'原存档操作已确认；当前进度尚未重新读取，请刷新。');
  }finally{busy=false;chrome();}
}
async function discardExpired(){
  if(busy||!pendingExpired(pending?.read(),snapshot))return;
  pending.complete();clearNotice();chrome();await refresh();
}
// A room from the library opens ready to play, with its shared password; a blank one goes on to import.
async function create({name,libraryId,difficulty}){
  if(!libraryId)return createCampaign(name);
  if(busy||hasPending())throw new Error('请先确认当前操作。');
  const owner=account,transport=accountApi();busy=true;chrome();
  let opened;
  try{opened=await transport.openRoom(name,libraryId,difficulty);}
  catch(error){
    if(error.status===401)throw error;
    throw error.unconfirmed!==false?new Error('房间可能已创建，请刷新房间列表后继续，不要重复创建。'):error;
  }finally{busy=false;chrome();}
  if(account!==owner)return;
  rememberHosted(accountStorage,opened.campaignId,opened);
  history.replaceState(null,'','#/room');
  await openCampaign(opened.campaignId);
}
// 大厅只读同步不重建表单，仍冻结连接，命令在途时不与其回执争用快照。
function liveConnection(){
  if(!session)throw new Error('请先连接战役。');
  const original=session,epoch=campaignEpoch;
  const stillCurrent=()=>session===original&&epoch===campaignEpoch;
  let seen=0;
  return {
    // Waits until something in the room changes (or the server's timeout); true when it did.
    changed:async()=>{
      if(!stillCurrent())throw obsoleteView();
      const was=seen;seen=(await api.request('changes',original,{seen})).seen;
      return seen!==was;
    },
    snapshot:async()=>{
    if(!stillCurrent())throw obsoleteView();
    if(busy)return null;
    const value=await api.request('snapshot',original);
    if(!stillCurrent())throw obsoleteView();
    if(busy)return null;
    const changed=apply(value);chrome();
    if(changed)await render();
    return snapshot;
  }};
}
// New campaigns persist their owner with the game; an uncertain create is recovered from the user's list.
async function createCampaign(name){
  if(busy||hasPending())throw new Error('请先确认当前操作。');
  const owner=account,transport=accountApi();busy=true;chrome();
  let accepted=false;
  try{
    const result=await transport.createCampaign(name);accepted=true;
    if(account!==owner)return;
    busy=false;await openCampaign(result.campaignId);
  }catch(error){
    if(error.status===401)throw error;
    if(accepted||error.unconfirmed!==false)throw new Error('战役可能已创建，连接尚未完成。请刷新战役列表后继续，不要重复创建。');
    throw error;
  }finally{busy=false;chrome();}
}
// A deleted room leaves nothing behind in this browser: not the open connection, the last
// selection or the remembered invitation.
async function deleteRoom(campaignId){
  if(busy)throw new Error('请先确认当前操作。');
  const owner=account,transport=accountApi();busy=true;chrome();
  try{await transport.deleteCampaign(campaignId);}
  finally{busy=false;chrome();}
  if(account!==owner)return;
  try{forgetHosted(accountStorage,campaignId);}catch{/* Only the invitation memory is lost. */}
  try{if(storage.getItem(selectedCampaignKey(owner.user.id))===campaignId)storage.removeItem(selectedCampaignKey(owner.user.id));}catch{/* Nothing to forget. */}
  if(session?.campaignId===campaignId){detachCampaign();chrome();}
}
function detachCampaign(){
  clearCampaignDrafts(draftScope()||snapshot?.id);campaignEpoch++;
  session=snapshot=pending=null;connectionStatus='idle';
}
function expireAccount(){
  clearAccount(accountStorage);account=null;detachCampaign();renderGeneration++;
  for(const old of main.children)old.dispatchEvent(new Event('dispose'));
}
const PLAYER_ACCOUNT='这是玩家账号，请到玩家页登录。';
async function login(username,password){
  const value=await createAccountApi().login(username,password);
  // The workbench is the admin's; a player account signs in on the player page instead.
  if(!value.user.isAdmin){createAccountApi({accessToken:value.accessToken}).logout().catch(()=>{});throw new Error(PLAYER_ACCOUNT);}
  // Never store the password. Failed browser persistence does not pretend to be a saved login.
  account=saveAccount(accountStorage,value);clearNotice();
  history.replaceState(null,'','#/campaigns');await render();
}
async function openCampaign(campaignId){
  if(!account)throw new Error('请先登录。');
  await attach({baseUrl:origin,campaignId,accessToken:account.accessToken,accountId:account.user.id});
}
async function logout(){
  if(busy||!account)return;
  const owner=account,transport=accountApi();busy=true;chrome();
  try{await transport.logout();}
  catch(error){if(error.status!==401){report(error);return;}}
  finally{busy=false;chrome();}
  if(account!==owner)return;
  expireAccount();clearNotice();history.replaceState(null,'','#/campaigns');await render();
}
async function passwordChanged(){expireAccount();clearNotice();history.replaceState(null,'','#/campaigns');await render();notify('密码已更新，请重新登录。');}
// A status line that outlives the re-render of the page that caused it.
// What went through is said over the page and gone again: it moves nothing under the reader's hand. Errors stay (report).
function notify(text){const line=h('p',{role:'status'},text);notice.append(line);setTimeout(()=>line.remove(),4000);}
const ctx={origin,report,notify,read,submit,refresh,sharedAcknowledgements,attach,create,login,openCampaign,deleteRoom,accountApi,passwordChanged,get account(){return account;},liveConnection,hasPending,sessionStorage:storage,localStorage:accountStorage,connection:()=>normalizeSession(session,origin),get scope(){return draftScope();},get snapshot(){return snapshot;}};
// A mounted campaign page belongs to one connection and one timeline. A late callback
// cannot pick up today's snapshot and accidentally submit yesterday's form on it.
function campaignContext(){
  const original=session,epoch=campaignEpoch,scope=draftScope();
  const guard=()=>{if(session!==original||epoch!==campaignEpoch)throw obsoleteView();};
  const value=Object.create(ctx);
  Object.defineProperty(value,'scope',{value:scope});
  value.read=(...args)=>{guard();return read(...args);};
  value.submit=(...args)=>{guard();return submit(...args);};
  value.refresh=(...args)=>{guard();return refresh(...args);};
  value.liveConnection=()=>{guard();return liveConnection();};
  return value;
}
async function render({navigation=false}={}){
  const generation=++renderGeneration;const mount=h('div');
  const label=({'#/users':'玩家账号','#/account':'修改密码','#/requests':'请求日志','#/ai':'AI 设置','#/campaigns':'房间'})[location.hash]||snapshot?.name||'房间';
  if(navigation){
    for(const old of main.children)old.dispatchEvent(new Event('dispose'));
    main.replaceChildren(h('div.view',{},pageHead(label),h('p',{role:'status'},'正在读取…')));
    loading++;chrome();
  }
  try{
    if(!account){document.title='登录 · DiceRealm';renderLogin(mount,ctx);}
    else if(location.hash==='#/users'){document.title='玩家账号 · DiceRealm';await renderUsers(mount,ctx);}
    else if(location.hash==='#/account'){document.title='修改密码 · DiceRealm';renderAccountPassword(mount,ctx);}
    else if(location.hash==='#/requests'){document.title='请求日志 · DiceRealm';await renderRequestLog(mount,ctx);}
    else if(location.hash==='#/ai'){document.title='AI 设置 · DiceRealm';renderAiPage(mount,ctx);}
    else if(!session||location.hash==='#/campaigns'){
      if(location.hash!=='#/campaigns')history.replaceState(null,'','#/campaigns');
      document.title='房间 · DiceRealm';renderCampaigns(mount,ctx);
    }
    else{
      // An open room is the game table; its pages are windows over it.
      if(location.hash!=='#/room')history.replaceState(null,'','#/room');
      document.title=snapshot.name+' · DiceRealm';
      await renderStory(mount,campaignContext());
    }
    if(generation!==renderGeneration){mount.dispatchEvent(new Event('dispose'));return;}
    if(account&&accountPage())headingTabs(mount,location.hash.slice(2));
    const focused=document.activeElement,hadFocus=main.contains(focused);
    const focusedHref=hadFocus&&focused.closest('nav')?focused.getAttribute('href'):null;
    for(const old of main.children)old.dispatchEvent(new Event('dispose'));
    main.replaceChildren(mount);
    chrome();
    if(hadFocus||focusTimeline){restoreFocus(focusedHref);focusTimeline=false;}
    mount.dispatchEvent(new Event('mounted'));
  }catch(error){mount.dispatchEvent(new Event('dispose'));if(generation===renderGeneration){connectionStatus='error';report(error);if(generation!==renderGeneration)return;for(const old of main.children)old.dispatchEvent(new Event('dispose'));main.replaceChildren(h('div.view',{},pageHead(label),h('p',{},'此页暂时未能载入。'),h('button.btn',{type:'button',onclick:()=>render({navigation:true})},'重新读取此页')));chrome();}}
  finally{if(navigation){loading--;chrome();}}
}
// Pages that share a sidebar entry show their siblings beside the title, dimmed, as links. A page's own
// tabs (data-local-tab) stand right after its title.
function headingTabs(mount,path){
  const siblings=siblingPages(path);
  const heading=mount.querySelector('.view-heading');
  if(siblings.length<2||!heading)return;
  const local=[...heading.querySelectorAll(':scope>[data-local-tab]')];
  heading.classList.add('view-tabs');
  heading.replaceChildren(...siblings.flatMap(page=>page.id===path
    ?[h('h1.view-title',{},page.label),...local]
    :[h('a.view-sibling',{href:'#/'+page.id},page.label)]));
}
// Replacing the page drops keyboard focus: keep it on the same local tab, else on the page heading.
function restoreFocus(href){
  if(document.activeElement&&document.activeElement!==document.body&&main.contains(document.activeElement))return;
  const link=href&&[...main.querySelectorAll('nav a')].find(a=>a.getAttribute('href')===href);
  if(link){link.focus({preventScroll:true});return;}
  const heading=main.querySelector('h1');
  if(heading){heading.setAttribute('tabindex','-1');heading.focus({preventScroll:true});}
}
document.getElementById('btn-refresh').onclick=()=>(session&&!accountPage()?refresh():render()).catch(report);
document.getElementById('btn-account').onclick=()=>{location.hash='#/account';};
document.getElementById('btn-logout').onclick=()=>logout().catch(report);
window.addEventListener('beforeunload',event=>{if(busy||hasPending()){event.preventDefault();event.returnValue='';}});
window.addEventListener('hashchange',()=>{if(account&&session&&!busy&&!accountPage())refresh({navigation:true}).catch(report);else void render({navigation:true});});
try{
  const saved=loadAccount(accountStorage);
  if(saved){
    const user=await createAccountApi({accessToken:saved.accessToken}).me();
    if(!user.isAdmin){clearAccount(accountStorage);throw new Error(PLAYER_ACCOUNT);}
    account=saveAccount(accountStorage,{...saved,user});
    const campaignId=storage.getItem(selectedCampaignKey(user.id));
    if(campaignId&&!accountPage())await openCampaign(campaignId);else await render();
  }else await render();
}catch(error){
  if(error.status===401||!account)clearAccount(accountStorage);
  await render();report(error);
}
