import test from 'node:test';
import assert from 'node:assert/strict';
import {groupRulings,actorLabel,sceneLabel,goals,outcomeLabels} from '../src/tasking.js';

const base=()=>({id:'c1',version:9,chapter:2,archived:false,facts:['gate.open'],
  scene:{id:'s1',title:'祭坛',summary:'潮湿的祭坛'},map:{nodes:[{id:'s2',title:'石门'}]},
  party:{isHost:true,members:[{id:'host',character:{name:'主持'}},{id:'p1',character:{name:'游侠'}}]},
  world:{quests:[{id:'q1',title:'寻找祭坛',status:'active',summary:'线索',objectives:[{text:'进入祭坛',complete:true},{text:'读懂铭文',complete:false}]}],
    branches:[{id:'b1',label:'选择阵营',choice:'帮守门人'}]},
  availableActions:[{kind:'observe',label:'观察祭坛',details:{cost:'无',range:'近距'}},{kind:'travel',label:'进入石门',details:{unavailableReason:'需要钥匙'}}],
  content:{status:'ready_to_activate',message:'需要重新检查',adventure:{name:'我的剧本',version:'2'},prompts:null}});

test('rulings split into unresolved, awaiting consequence and responded groups',()=>{
  const pending={id:'r1',status:'pending',text:'推门',outcome:''};
  const awaiting={id:'r2',status:'resolved',text:'搜索',outcome:'check',story:null};
  const settled={id:'r3',status:'resolved',text:'越过石门',outcome:'check',story:{resultText:'石门开启'}};
  const rejected={id:'r4',status:'resolved',text:'偷门',outcome:'reject',story:null};
  const {pending:p,awaitingStory:a,settled:s}=groupRulings([pending,awaiting,settled,rejected,null]);
  assert.deepEqual(p.map(r=>r.id),['r1']);
  assert.deepEqual(a.map(r=>r.id),['r2'],'a resolved check without story still needs a consequence');
  assert.deepEqual(s.map(r=>r.id),['r3','r4'],'settled story and explicit rejection are already responded');
  assert.equal(outcomeLabels.board_move,'已结算移动');assert.equal(outcomeLabels.effects,'已落实角色效果');
});

test('ordinary responses and settled board movement do not manufacture a second DM task',()=>{
  const narrative={id:'n',status:'resolved',outcome:'narrative',resolvedAt:'2026-10-15'};
  const move={id:'m',status:'resolved',outcome:'board_move',resolvedAt:'2026-10-15'};
  const applied={id:'e',status:'resolved',outcome:'check',effectsRequestId:'confirmed-effect'};
  const groups=groupRulings([narrative,move,applied]);
  assert.deepEqual(groups.awaitingStory,[]);
  assert.deepEqual(groups.settled,[narrative,move,applied]);
});

test('labels never invent names',()=>{
  const snapshot=base();
  assert.equal(actorLabel(snapshot,'p1'),'游侠');
  assert.equal(actorLabel(snapshot,'missing'),'missing');
  assert.equal(sceneLabel(snapshot,'s1'),'祭坛');
  assert.equal(sceneLabel(snapshot,'s2'),'石门');
  assert.equal(sceneLabel(snapshot,'unknown-scene'),'unknown-scene');
});

test('goals come only from declared snapshot data',()=>{
  const snapshot=base();
  assert.equal(goals(snapshot)[0].objectives[0].complete,true);
  assert.deepEqual(goals(snapshot)[0].objectives[1],{text:'读懂铭文',complete:false});
  assert.deepEqual(goals({world:null}),[]);
});

test('a requested roll is neither a completed check nor a pending host form',()=>{
  const record={id:'roll',status:'awaiting_roll',outcome:'check',check:null};
  const groups=groupRulings([record]);
  assert.deepEqual(groups.awaitingRoll,[record]);
  assert.deepEqual(groups.pending,[]);assert.deepEqual(groups.awaitingStory,[]);assert.deepEqual(groups.settled,[]);
});

