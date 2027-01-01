// Player page turn rules: what may be sent, when the page may continue on its own, and what the notice bar asks.
import test from 'node:test';
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import * as turn from '../src/play/turn.js';
import {health,numeral,noticeModel,partyModel,goalsModel,examplesModel,whoModel} from '../src/play/model.js';
import {placeRows} from '../src/play/places.js';
import {currentSceneMap} from '../src/play/map.js';
import {prepare,requestPath,createApi} from '../src/api.js';

const S1='11111111-1111-4111-8111-111111111111',S2='22222222-2222-4222-8222-222222222222',B='33333333-3333-4333-8333-333333333333';
const snap=(over={})=>({id:'c',version:5,timelineId:'',party:{selfActorId:'me',members:[{id:'me',character:{name:'米洛'},review:{status:'approved'}}]},events:[],pendingRulings:[],...over});
const view=(over={})=>({sessionId:S1,phase:'done',question:'',confirmation:null,outcome:'',notice:'',actionText:'推门',replayed:false,...over});
const ready=(over={})=>({snapshot:snap(),mode:'business',ready:true,session:null,active:[],...over});
const rollWait=(over={})=>view({phase:'needsConfirmation',confirmation:{kind:'roll',waitId:'r1',prompt:''},...over});

test('a new action is sent only when nothing of the player waits',()=>{
  assert.equal(turn.canSend(ready()),true);
  assert.equal(turn.canSend(ready({mode:'unknown'})),false,'the action board must be read first');
  assert.equal(turn.canSend(ready({snapshot:snap({pendingIntent:{id:'i'}})})),false);
  assert.equal(turn.canSend(ready({session:view({phase:'working'}),active:[view({sessionId:S2,phase:'working'})]})),true,'one may go on talking while the host works');
  assert.equal(turn.canSend(ready({session:rollWait()})),false,'dice owed come first');
  assert.equal(turn.canSend(ready({session:view({phase:'needsAnswer',question:'哪扇门？'})})),true);
  assert.match(turn.lifecycleNotice(snap({lifecycle:{canAct:false,status:'game_over'}})),/全队阵亡/);
});

test('the composer turns text into exactly one request, or says why not',()=>{
  assert.deepEqual(turn.composerRequest(ready(),'  我推开\n门 '),{endpoint:'adventure-act',payload:{text:'我推开 门'}});
  assert.match(turn.composerRequest(ready(),'   ').message,/先写下/);
  const answer=view({phase:'needsAnswer',question:'哪扇门？'});
  assert.deepEqual(turn.composerRequest(ready({session:answer}),'左边'),{endpoint:'adventure-continue',payload:{sessionId:S1,text:'左边'}});
  const lost=view({phase:'unconfirmed',actionText:'推门'});
  for(const words of ['推门','翻窗'])assert.equal(turn.composerRequest(ready({session:lost}),words).endpoint,'adventure-act');
  // A roll is answered on its card, not by words.
  const waiting=ready({snapshot:snap({pendingRoll:{id:'r1',version:5,available:true,label:'察觉'}}),session:rollWait()});
  for(const words of ['投掷','取消','好'])assert.match(turn.composerRequest(waiting,words).message,/投掷/);
  // Entering the scene needs no text and only starts when nothing else is open.
  const opening=snap({opening:{needed:true}});
  assert.deepEqual(turn.composerRequest(ready({snapshot:opening}),''),{endpoint:'adventure-opening',payload:{}});
  assert.ok(turn.composerRequest(ready({snapshot:opening,active:[view({phase:'working'})]}),'') instanceof Error);
});

test('the page continues on its own only after an exact saved result, once per result',()=>{
  const session=rollWait();
  assert.equal(turn.canAutoContinue(session,snap({pendingRoll:{id:'r1'}})),false,'still waiting');
  assert.equal(turn.canContinue(session,snap()),true,'a vanished wait may be resumed by hand');
  assert.equal(turn.canAutoContinue(session,snap()),false,'but a vanished wait is not proof of a result');
  assert.equal(turn.canAutoContinue(view({phase:'needsConfirmation',confirmation:{kind:'roll',waitId:'r1',prompt:'',over:true}}),snap()),true,'unless the server says the roll is off');
  const rolled=snap({events:[{sequence:9,resolution:{rollId:'r1',check:{total:14}}}]});
  assert.equal(turn.canAutoContinue(session,rolled),true);
  // The story waits for the teammates at the table to roll the same check; one who is away is not waited for.
  const table=online=>({...rolled,party:{selfActorId:'me',members:[{id:'me'},{id:'mate',online}]}}),mate=[{actorId:'me',state:'roll',done:true},{actorId:'mate',state:'roll'}];
  assert.equal(turn.teamStillRolls(session,table(true),mate),true);
  assert.equal(turn.teamStillRolls(session,table(true),mate.slice(1)),false,'a check of the mate\'s own is not waited for');
  assert.equal(turn.teamStillRolls(session,table(false),mate),false);
  assert.equal(turn.teamStillRolls(session,table(true),[]),false);
  assert.equal(turn.autoContinueKey(session,rolled),S1+'/roll/r1');
  const intent=view({phase:'needsConfirmation',confirmation:{kind:'intent',waitId:'i1',prompt:''}});
  const first=snap({events:[{sequence:3,resolution:{intentId:'i1',status:'awaiting_roll'}}]});
  const later=snap({events:[{sequence:3,resolution:{intentId:'i1',status:'awaiting_roll'}},{sequence:7,resolution:{intentId:'i1',status:'resolved'}}]});
  assert.notEqual(turn.autoContinueKey(intent,first),turn.autoContinueKey(intent,later),'each saved step of one intent continues once');
  assert.equal(turn.canAutoContinue(rollWait(),snap({lifecycle:{canAct:false}})),false);
});

test('a DM-requested roll is consented only through its exact public receipt',()=>{
  const ruling=view({phase:'needsConfirmation',confirmation:{kind:'ruling',waitId:'u1',prompt:''}});
  const base={pendingRoll:{id:'r9'},pendingRulings:[{id:'u1',status:'awaiting_roll'}]};
  assert.equal(turn.canConfirmRoll(ruling,snap(base)),false);
  assert.equal(turn.canConfirmRoll(ruling,snap({...base,events:[{resolution:{rulingId:'u1',rollId:'r9'}}]})),true);
  assert.equal(turn.canConfirmRoll(null,snap({pendingRoll:{id:'r2',battleSessionId:B}})),true,'a battle group wait is confirmed by its own id');
  // A teammate started the fight: this seat's own last action ended long before and does not block it;
  // an own action still running in another battle does.
  assert.equal(turn.canConfirmRoll(view({phase:'done'}),snap({pendingRoll:{id:'r2',battleSessionId:B}})),true);
  assert.equal(turn.canConfirmRoll(view({phase:'working',battleSessionId:'44444444-4444-4444-8444-444444444444'}),snap({pendingRoll:{id:'r2',battleSessionId:B}})),false);
  // A roll of a server choice the page proposed itself (a hit die after a rest) is this seat's own.
  const own=(kind,actorId='me',intentId='')=>snap({pendingRoll:{id:'r3'},events:[{kind:'roll.request',actorId,origin:{requestedKind:kind},resolution:{rollId:'r3',status:'awaiting_roll',intentId}}]});
  assert.equal(turn.canConfirmRoll(null,own('rest.hit_die')),true);
  assert.equal(turn.canConfirmRoll(null,own('combat.attack')),true);
  assert.equal(turn.canConfirmRoll(null,own('observe')),false,'a session action is confirmed through its session');
  assert.equal(turn.canConfirmRoll(null,own('rest.hit_die','someone-else')),false);
  assert.equal(turn.canConfirmRoll(null,own('rest.hit_die','me','i1')),false,'a roll tied to an intent waits for it');
});

test('a finished battle action hands the view back to its exploration action',()=>{
  const combat=view({sessionId:S2,role:'combat',phase:'done',parentSessionId:S1,battleSessionId:B});
  const parent=view({role:'exploration',phase:'delegated',battleSessionId:'44444444-4444-4444-8444-444444444444'});
  assert.equal(turn.needsBattleParent(combat,[]),true);
  assert.equal(turn.shouldFollowBattleParent(combat,parent),true);
  const next=view({sessionId:'55555555-5555-4555-8555-555555555555',role:'combat',phase:'working',battleSessionId:B});
  assert.equal(turn.needsBattleParent(combat,[next]),false,'another combat action of the battle still waits');
  assert.equal(turn.selectBattleInput(null,[next]),next);
});

test('the notice bar asks for the most urgent thing first',()=>{
  const roll={id:'r1',version:5,available:true,label:'察觉检定'};
  const t=ready({snapshot:snap({pendingRoll:roll}),session:rollWait()});
  assert.equal(noticeModel(t,{pending:true}).act,'retry','an unconfirmed request blocks everything else');
  assert.deepEqual(noticeModel(t),{tone:'roll',label:'等待投掷',text:'察觉检定',action:'投掷',act:'roll'});
  // A spell's roll names its source as the player knows it, not by the rule id.
  const spell=ready({snapshot:snap({pendingRoll:{...roll,label:'Acid Splash / 中心(4,3)（class:wizard）'}}),session:rollWait()});
  assert.equal(noticeModel(spell).text,'酸液飞溅 · 中心(4,3)（法师）');
  // Own consent to a party start is given; the server holds the roll until everyone has.
  const held={...roll,available:false,reason:'你已确认，等待其他队员确认。'};
  assert.deepEqual(noticeModel(ready({snapshot:snap({pendingRoll:held}),session:rollWait()})),
    {tone:'idle',label:'等待投掷',text:'你已确认，等待其他队员确认。',action:'查看',act:'roll'});
  // The question stands whole under the story with its own way out: the bar has nothing to add.
  assert.equal(noticeModel(ready({session:view({phase:'needsAnswer',question:'哪扇门？'})})),null);
  assert.equal(noticeModel(ready(),{recovery:true}).act,'continue');
  assert.equal(noticeModel(ready({active:[view(),view({sessionId:S2})]})).act,'sessions');
  const fight=(c,offered=true)=>ready({snapshot:snap({combat:{status:'active',round:2,activeActorId:c,units:[{id:'g',name:'哥布林'}]},
    availableActions:offered?[{kind:'combat.end_turn',target:''}]:[]})});
  assert.equal(noticeModel(fight('me')),null,'whose turn it is stands on the board and in the turn order');
  // The turn has come but what came before it is still being told: no choices yet, so it does not say go.
  assert.equal(noticeModel(fight('me',false)).label,'马上轮到你');
  assert.equal(noticeModel(fight('g')),null);
  const saving=fight('g');saving.snapshot.combat={...saving.snapshot.combat,units:[...saving.snapshot.combat.units,{id:'mate',name:'岚音'}],standard:{wait:{actorId:'mate',description:'专注豁免'}}};
  assert.equal(noticeModel(saving),null,'whom the fight waits on is said by the status line');
  assert.equal(noticeModel(ready()),null);
});

test('party, goal, chapter numerals and the current map follow the snapshot',()=>{
  assert.deepEqual(['完好','轻伤','浴血','浴血','倒地','伤势未明'],[health(10,10),health(6,10),health(5,10),health(2,10),health(0,10),health(undefined,10)]);
  assert.deepEqual([numeral(3),numeral(10),numeral(12),numeral(40),numeral(47)],['三','十','十二','四十','四十七']);
  const s=snap({party:{selfActorId:'me',members:[{id:'me',character:{name:'米洛',hitPoints:7,maxHitPoints:12,conditions:['Dead']}},{id:'x',revoked:true,character:{name:'走了'}}]}});
  const [me]=partyModel(s);
  assert.equal(partyModel(s).length,1);assert.equal(me.self,true);assert.equal(me.health,'死亡');assert.deepEqual(me.tags,[]);
  const dead={name:'铁锋',hitPoints:0,maxHitPoints:20,conditions:['Dead']},terms=revival=>partyModel(snap({party:{selfActorId:'me',members:[{id:'b',character:dead,revival}]}}))[0].card.rows.filter(([k])=>k==='复活');
  assert.deepEqual(terms('9 天内到幸运神殿，100 金币'),[['复活','9 天内到幸运神殿，100 金币']]);assert.deepEqual(terms(undefined),[]);
  // Down at 0 outside a fight: the death saves so far, then stable.
  const down=dying=>partyModel(snap({party:{selfActorId:'me',members:[{id:'me',character:{name:'米洛',hitPoints:0,maxHitPoints:12,conditions:['Unconscious'],dying}}]}}))[0].tags;
  assert.deepEqual(down({successes:1,failures:2,stable:false}),['昏迷','死亡豁免 成功1 · 失败2']);
  assert.deepEqual(down({successes:0,failures:0,stable:true}),['昏迷','已稳定']);
  assert.deepEqual(goalsModel(snap()),[]);
  const took=(name,updatedSequence,extra={})=>({kind:'quest',name,summary:name+'的事',status:'active',updatedSequence,...extra});
  assert.deepEqual(goalsModel(snap({world:{quests:[{status:'active',title:'送货',objectives:[]}]},worldMemory:[took('旧约',3),took('取头',9),took('暗事',12,{visibility:'host'}),took('了结',10,{status:'resolved'})]})),
    [{title:'取头',sub:'',summary:'取头的事',objectives:[]},{title:'旧约',sub:'',summary:'旧约的事',objectives:[]},{title:'送货',sub:'',summary:'',objectives:[]}]);
  assert.deepEqual(goalsModel(snap({world:{quests:[{status:'active',title:'找到灯塔守',summary:' 守灯人失踪三天。 ',objectives:[{text:'找到守灯人',complete:true},{text:'带他回港',complete:false}]}]}})),
    [{title:'找到灯塔守',sub:'目标 1/2',summary:'守灯人失踪三天。',objectives:[{text:'找到守灯人',done:true},{text:'带他回港',done:false}]}]);
  // A finished quest stays in view until another starts.
  const done=(t,status='completed')=>({status,title:t,objectives:[{text:t,complete:true}]});
  assert.deepEqual(goalsModel(snap({world:{quests:[done('寻人'),done('送信'),done('未接','available')]}})),[{title:'送信',sub:'已完成',summary:'',objectives:[{text:'送信',done:true}]}]);
  assert.equal(goalsModel(snap({world:{quests:[done('寻人'),{status:'active',title:'下一程',objectives:[]}]}})).map(g=>g.title).join(),'下一程');
  const m=(id,over={})=>({id,published:true,edition:'player',status:'ready',currentScene:true,...over});
  assert.equal(currentSceneMap({maps:[m('gm',{edition:'gm'}),m('old',{currentScene:false}),m('a'),m('b')]}).id,'a');
  assert.equal(currentSceneMap({selectedMapId:'b',maps:[m('a'),m('b')]}).id,'b');
  assert.equal(currentSceneMap({selectedMapId:'old',maps:[m('old',{currentScene:false})]}),null,'a selected map of another place is not shown');
});

test('entering the scene is a seat command with only its identity and frozen version',async()=>{
  assert.deepEqual(prepare('adventure-opening',{requestId:S1,expectedVersion:4,text:'ignored'}),{requestId:S1,expectedVersion:4});
  assert.equal(requestPath('adventure-opening',{campaignId:'c'}),'/api/v1/campaigns/c/adventure/opening');
  let body;
  const api=createApi({fetchImpl:async(path,options)=>{body=JSON.parse(options.body);return {ok:true,text:async()=>JSON.stringify(view({sessionId:S2,opening:true,phase:'working'}))};}});
  await assert.rejects(api.request('adventure-opening',{campaignId:'c',accessToken:'t'},{requestId:S1,expectedVersion:4}),/编号不匹配/,'the receipt must be this request');
  assert.deepEqual(body,{requestId:S1,expectedVersion:4});
});

test('the player page module graph links',async()=>{
  const entry=new URL('../src/play/main.js',import.meta.url);
  const source=await readFile(entry,'utf8');
  for(const specifier of new Set([...source.matchAll(/\bfrom\s+'(\.[^']+)'/g)].map(m=>m[1])))
    await assert.doesNotReject(()=>import(new URL(specifier,entry).href),'模块链接失败：'+specifier);
  const html=await readFile(new URL('../play.html',import.meta.url),'utf8');
  assert.match(html,/src="\.\/src\/play\/main\.js"/);
});

test('a new player is offered three first words from what is here',()=>{
  const s=snap({opening:{fresh:true},scene:{id:'ferry'},world:{npcs:[{name:'陶叔',sceneId:'ferry',met:true},{name:'林澄',sceneId:'ferry',met:false}]},
    availableActions:[{kind:'travel',target:'bridge',details:{targetLabel:'雨桥',unavailableReason:''}}]});
  assert.deepEqual(examplesModel(s),['环顾四周，看看有什么值得注意的','向陶叔打听这里的情况','去雨桥看看']);
  // An unmet NPC's name is not told; without a place to go, two lines.
  assert.deepEqual(examplesModel(snap({opening:{fresh:true},scene:{id:'x'},world:{npcs:[{name:'林澄',sceneId:'x',met:false}]}})),['环顾四周，看看有什么值得注意的','问问同伴接下来怎么办']);
  // Once anybody has acted, no stock lines: the scene may be a standoff.
  assert.deepEqual(examplesModel({...s,opening:{}}),[]);
});

test('the host sees who the table waits on, idle seats left out',()=>{
  const m=(id,name,more={})=>({id,role:'player',character:{name},...more});
  const s=snap({party:{members:[m('a','甲'),m('b','乙',{waiting:'roll'}),m('c','丙',{online:false}),m('d','丁'),m('e','戊'),m('f','己',{online:false})]}});
  const runs=[{actorId:'a',status:'running',steps:[]},{actorId:'d',status:'waiting',steps:[{waitKind:'player'}]}];
  assert.deepEqual(whoModel(s,runs).map(w=>w.name+w.label),['甲主持在回应','乙等投掷','丙、己离线','丁等回答']);
});

test('a place out of reach names the first stop on the way there',()=>{
  const map={nodes:[{id:'ford',title:'浅滩',state:'current'},{id:'ferry',title:'旧渡口',state:'visited'},{id:'hut',title:'候船屋',state:'discovered'}],
    edges:[{from:'ford',to:'ferry'},{from:'ferry',to:'hut'}]};
  const rows=placeRows(map,new Map([['ferry',{target:'ferry',available:true}]]));
  assert.equal(rows.find(r=>r.id==='hut').via.title,'旧渡口');
  assert.equal(rows.find(r=>r.id==='ferry').via,null,'a place it can go to now needs no stop');
  // A player's list has no routes: what is near comes first, a place no road is known to comes last.
  const near=placeRows({nodes:[{id:'isle',title:'孤岛',state:'discovered'},map.nodes[2],map.nodes[1],map.nodes[0]],edges:map.edges},new Map());
  assert.deepEqual(near.map(r=>r.id),['ford','ferry','hut','isle']);
});

test('party chips: concentration, effects and resources other than hit dice', async () => {
  const {statusChips}=await import('../src/play/model.js');
  const chips=statusChips({concentration:{spellId:'bless'},effects:[{id:'e1',label:'Bless'}],
    resources:[{name:'Spell Slots (1st)',current:0,maximum:2},{name:'Hit Dice (d8)',current:1,maximum:1},{name:'Second Wind',current:1,maximum:2}]});
  assert.deepEqual(chips.map(c=>c.kind),['focus','buff','res','res']);
  assert.deepEqual(chips.map(c=>c.tag+(c.maximum?' '+c.current+'/'+c.maximum:'')).slice(2),['1环 0/2','回气 1/2']);
  assert.ok(chips.every(c=>c.facts),'each says what it is');
  assert.deepEqual([chips[0].spell,chips[2].level,chips[2].current,chips[3].resource],['bless','1',0,'Second Wind'],'what each chip is drawn as');
  assert.ok(!chips.some(c=>/Hit Dice|生命骰/.test(c.text)));
  assert.deepEqual(statusChips(null),[]);
});

test('report: dice highlights and per-character totals come from the recorded results', async () => {
  const {reportModel,reportHtml}=await import('../src/play/report.js');
  const s={name:'雨桥',elapsedSeconds:5400,visitedScenes:['a','b'],fights:[{id:'f',status:'victory'}],
    world:{quests:[{title:'找到失踪的人',status:'completed'},{title:'回到村子',status:'active'}]},
    party:{members:[{id:'p1',character:{name:'沈川',className:'Fighter',level:1}}]}};
  const attack=(sequence,a)=>({sequence,actorId:'p1',initialResult:{combatLog:[{sequence,kind:'attack',actorId:'p1',presentation:{combatId:'f',units:[]},attack:a},
    ...(a.damage?[{sequence:sequence+.5,kind:'damage',actorId:'foe',presentation:{combatId:'f',units:[{id:'foe',change:-a.damage}]}}]:[])]}});
  const entries=[attack(2,{rolls:[20],selected:20,hit:true,critical:true,damage:14}),attack(3,{rolls:[1],selected:1,hit:false,damage:0}),
    {sequence:4,actorId:'p1',initialResult:{check:{skill:'Perception',rolls:[12],selected:12,modifier:3,total:15,hasDc:true,dc:15,success:true}}}];
  const m=reportModel(s,entries);
  assert.deepEqual(m.stats.map(x=>x[1]),['1 小时 30 分钟','2','1 胜 / 1 场','1 / 2']);
  const p=m.people[0];
  assert.deepEqual([p.attacks,p.hits,p.crits,p.fumbles,p.damage,p.best,p.checks,p.passed],[2,1,1,1,14,14,1,1]);
  assert.deepEqual(m.moments.map(x=>x.title),['重击','天然 1','刚好过关','最重的一击']);
  assert.match(reportHtml({...m,title:'<b>'}),/&lt;b&gt; · 战报/);
});

test('sky: night is dark blue, day is clear, dusk is amber, rain greys and no clock means no light', async () => {
  const {skyLight}=await import('../src/play/sky.js');
  assert.equal(skyLight(12*60,'clear'),null);
  assert.equal(skyLight(null,''),null);
  const night=skyLight(23*60,''),dusk=skyLight(1050,''),rain=skyLight(12*60,'rain');
  assert.equal(night.dark,1);
  assert.match(dusk.color,/^rgb\(255,/);
  assert.ok(rain&&rain.dark>0&&rain.dark<.5);
});

test('chapter: the hour, daypart, weather and ambience come from the scene view', async () => {
  const {chapterModel}=await import('../src/play/model.js');
  assert.deepEqual(chapterModel({scene:{id:'waystation',title:'雨桥驿站',minute:1050,daypart:'黄昏',weather:'rain',ambience:'inn'}}),
    {place:'雨桥驿站',fight:false,round:0,sceneId:'waystation',minute:1050,day:null,daypart:'黄昏',weather:'rain',ambience:'inn',music:'',mood:'',rest:''});
  assert.equal(chapterModel({scene:{id:'a',title:'甲'}}).minute,null);
});

test('a roll made together shows each seat its own die',()=>{
  const check=(skill,total)=>({skill,total,testKind:'ability'});
  const started={check:check('Initiative',15),combatLog:[{actorId:'b',check:check('Stealth',19)},{actorId:'a',check:check('Initiative',15)},{actorId:'b',check:check('Initiative',5)},
    {actorId:'foe',attack:{total:18,hit:true}}]};
  assert.equal(turn.thrownCheck(started,'a').total,15);assert.equal(turn.thrownCheck(started,'b').total,5);
  assert.equal(turn.thrownCheck({check:check('Perception',12)},'b').total,12);
  assert.equal(turn.thrownCheck({combatLog:[{actorId:'foe',check:{testKind:'save',total:9}}]},'b').against,true);
  assert.equal(turn.thrownCheck({combatLog:[{actorId:'b',attack:{total:17,hit:true,armorClass:15}}]},'b').dc,15);
});
