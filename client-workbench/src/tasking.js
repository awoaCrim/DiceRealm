// tasking.js — 主持任务的纯分组模型。
// 只整理服务端已经保存的事实：不生成剧情、不推断检定难度、不补写玩家行动。
// 所有函数都是纯函数，便于测试，也保证界面不会因为缺少字段而编造内容。

export const outcomeLabels={narrative:'已记录叙事',reject:'请求未获准',check:'已做检定',story:'已落实剧情后果',board_move:'已结算移动',effects:'已落实角色效果'};
export const questStatusLabels={active:'进行中',completed:'已完成',failed:'失败',abandoned:'已放弃'};

/** 把请求分成「待回应 / 等待落实 / 已回应」三组，互不重叠且顺序稳定。 */
export function groupRulings(rulings){
  const pending=[],awaitingRoll=[],awaitingStory=[],settled=[];
  for(const ruling of rulings||[]){
    if(!ruling)continue;
    if(ruling.status==='pending')pending.push(ruling);
    else if(ruling.status==='awaiting_roll')awaitingRoll.push(ruling);
    // 只有尚未落实后果的检定需要跟进；文字回应与棋盘移动提交即完成。
    else if(ruling.status==='resolved'&&ruling.outcome==='check'&&!ruling.story&&!ruling.effectsRequestId)awaitingStory.push(ruling);
    else settled.push(ruling);
  }
  return {pending,awaitingRoll,awaitingStory,settled};
}

/** 用队伍成员资料把席位编号换成角色名；查不到时保留原始编号，不假装知道。 */
export function actorLabel(snapshot,actorId){
  if(!actorId)return '未知席位';
  const member=(snapshot?.party?.members||[]).find(m=>m.id===actorId);
  return member?.character?.name||member?.id||actorId;
}

/** 当前场景直接用快照；其他场景名只从已知地图节点读取，不发明地点。 */
export function sceneLabel(snapshot,sceneId){
  if(!sceneId)return snapshot?.scene?.title||'';
  if(sceneId===snapshot?.scene?.id)return snapshot?.scene?.title||sceneId;
  const node=(snapshot?.map?.nodes||[]).find(n=>n.id===sceneId);
  return node?.title||sceneId;
}

/** 当前目标来自已导入剧本投影；没有内容时返回空数组而不是占位故事。 */
export function goals(snapshot){
  return (snapshot?.world?.quests||[]).filter(Boolean).map(q=>({
    id:q.id||'',title:q.title||'',status:q.status||'',summary:q.summary||'',
    objectives:(q.objectives||[]).map(o=>({text:o?.text||'',complete:!!o?.complete}))}));
}

