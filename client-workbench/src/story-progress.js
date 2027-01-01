import {h} from './dom.js';
import {createPoller,isAway} from './poller.js';
import {createDialogHost} from './workspace-dialog.js';
import {renderTraceReader} from './story-trace-reader.js';
import {createPresentationMotion} from './presentation-motion.js';

const statuses={running:'执行中',delegated:'战斗主持正在继续',waiting:'等待回应或确认',interrupted:'执行已中断',unknown:'结果未确认',failed:'执行失败',cancelling:'正在停止',cancelled:'已停止',completed:'未取得最终输出'};
const tools={combat_delegate:'交接战斗主持',context_read:'读取当前情境',actions_list:'查找可用行动',actions_propose:'提出行动',checks_result:'读取检定结果',
  world_record:'保存叙事与世界记录',ask_player:'请求玩家回答',combat_return:'交还场面',combat_yield:'判定投降或逃跑',combat_condition:'裁定状态',combat_truce:'双方停手',encounter_settle:'了结遭遇',
  party_rest:'全队休整',party_award:'发放奖励',party_pay:'付钱',party_condition:'记录状态',party_gear:'收放兵器',party_taken:'押送队伍',spell_record:'记录施法',item_enhance:'附魔物品',skills_list:'查看工作方法',skills_read:'读取工作方法',
  tools_open:'取用工具',rules_search:'查找规则',rules_read:'读取规则',memory_search:'查找历史',memory_read:'读取历史',
  dm_reference:'查阅主持参考',encounter_plan:'规划遭遇',treasure_generate:'生成战利品方案',
  memory_semantic_search:'检索相关经历',memory_digest:'读取历史摘要',world_search:'查找世界信息',world_routes:'读取路线',world_route_set:'改动路线',story_advance:'判定剧情进展',adventure_read:'翻阅剧本',map_request:'请求地图',
  map_select:'切换地图',map_look:'查看地图',token_spawn:'放置棋子',token_move:'移动棋子',token_update:'更新棋子',token_remove:'移除棋子',
  encounter_read:'读取遭遇',encounter_prepare:'准备遭遇',encounter_engage:'开始战斗',combat_history_read:'读取战斗记录',
  check_request:'请求检定',ctx_search:'查找历史原文',ctx_expand:'展开历史原文',story_shared_read:'读取玩家公开的私密内容',opening_commit:'保存开场'};
export function progressLabel(step){
  if(step.kind==='model')return '模型调用';
  if(step.kind==='final')return '保存最终输出';
  // The internal tool id only shows when there is no Chinese name for it.
  return step.tool?tools[step.tool]||'执行工具 · '+step.tool:'工具执行';
}

// One line in the story: what this round's host run is doing. Its steps, their arguments and
// results, and the HTTP requests open in the step window (story-trace-reader.js), never inline.
export function createStoryProgress(run,{ctx,isDisposed=()=>false,live=false}={}){
  const label=h('span.progress-label');
  const title=h('button.linkish.progress-open',{type:'button',onclick:()=>open()},label);
  const recovery=h('p.small',{role:'status',hidden:true});
  const element=h('div.msg-progress.progress-run',{'data-run':run.id,'aria-label':'本轮步骤'},title,recovery);
  const dialogs=createDialogHost(element);
  const motion=createPresentationMotion(element);
  const scope=()=>JSON.stringify([ctx?.snapshot?.id,ctx?.snapshot?.timelineId,ctx?.snapshot?.party?.selfActorId,ctx?.snapshot?.party?.isHost]);
  const ownScope=scope();let disposed=false;
  const valid=()=>!disposed&&!isDisposed()&&scope()===ownScope;
  element.addEventListener('dispose',()=>{disposed=true;},{once:true});
  let signature='',current=run;
  // Opens on the newest step: where the run is now, or where it stopped.
  function open(selected=current.steps.at(-1)?.number??1){
    if(!ctx||!valid())return;
    dialogs.open({title:'本轮步骤 · '+current.actorName,returnFocus:()=>title,
      render:state=>renderTraceReader(state.body,{ctx,run:current,selected,label:progressLabel,isDisposed:()=>isDisposed()||state.isDisposed()})});
  }
  function update(value,{live=false}={}){
    current=value;
    const succeeded=value.succeeded,active=value.status==='running'||value.status==='cancelling';
    // A run stopped by its character's death or the end of the game is over, not broken.
    const ended={game_over:'游戏结束',character_dead:'角色已死亡'}[value.error];
    const text='本轮步骤 · '+value.steps.length+' 步 · '+(value.recovery==='blocked'?'原委派权限已失效':value.recovery?'等待恢复交接':succeeded?'已完成':ended||statuses[value.status]);
    element.dataset.active=String(active);
    // Work in flight or a run that went wrong stays in view even while the process is hidden.
    element.dataset.attention=String(active||!ended&&['failed','interrupted','unknown'].includes(value.status)||value.recovery==='blocked');
    recovery.hidden=!value.notice;recovery.textContent=value.notice||'';
    const next=JSON.stringify([value.status,value.recovery,value.steps]);
    if(next===signature&&label.textContent)return;
    signature=next;motion.stop();label.textContent=text;
    if(live&&active){const indicator=h('span.progress-indicator',{'aria-hidden':'true'});label.append(indicator);motion(indicator,'working');}
    else if(live)motion(title,'change');
  }
  update(run,{live});
  return {element,update,open,close:dialogs.close,dispose:()=>element.dispatchEvent(new Event('dispose'))};
}
export function storyProgressMessage(run,options={}){return createStoryProgress(run,options).element;}

// A separate host-only read: model/tool steps can change without advancing the game version.
// The feed owns placement; this watcher only owns polling and its read-error recovery.
export function watchStoryProgress(mount,ctx,onUpdate,{schedule=setTimeout,cancel=clearTimeout,delay=1500}={}){
  const message=h('p.small',{role:'status'});
  const retry=h('button.btn.btn-ghost',{type:'button',hidden:true,onclick:()=>poller.poll()},'重试读取进度');
  const notice=h('div.progress-sync',{hidden:true},message,retry);mount.append(notice);
  let signature='',resumed=false;
  const host=()=>!!ctx.snapshot?.party?.isHost;
  function clear(){signature='';onUpdate([]);notice.hidden=true;}
  const poller=createPoller(mount,async alive=>{
    if(!host()){clear();return false;}
    retry.disabled=true;
    try{
      const value=await ctx.read('adventure-progress');if(!alive())return false;
      if(!host()){clear();return false;}
      const visible=value.runs,next=JSON.stringify(visible);
      if(next!==signature){const live=!!signature&&!resumed;signature=next;onUpdate(visible,{live});}resumed=false;
      notice.hidden=true;message.textContent='';retry.hidden=true;return true;
    }catch(error){
      if(!alive())return false;
      if(error.code==='harness_campaign_required'){clear();return false;}
      resumed=true;
      // Out of reach: the desk's own sync says so (dashboard-sync.js); this read just goes on trying.
      if(isAway(error))return 'away';
      notice.hidden=false;message.textContent='进度同步已暂停：'+error.message;retry.hidden=false;return false;
    }finally{if(alive())retry.disabled=false;}
  },{schedule,cancel,delay});
  if(host())void poller.poll();
  return {poll:poller.poll};
}
