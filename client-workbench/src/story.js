// The story feed (shared with the player page) and the host's room: the players' game table with the
// host's window, tasks and every room page as a window over it.
// Character readers open from a speaker's name or the party list; nothing covers the story.
import {h,fmtTime,fmtClock,iconButton,spoken} from './dom.js';
import {d20} from './d20.js';
import {icon} from './icons.js';
import {newUuid,validPrivateSource,samePrivateSource,latestSharedStory,privateSourceKey} from './api.js';
import {actionBlockReason} from './campaign-state.js';
import {ruleName,actionLabel,shownLabel} from './rule-labels.js';
import {playerText} from './play/wording.js';
import {activityStatusLabels,correctionNotice} from './activity.js';
import {actorLabel} from './tasking.js';
import {playerSheet} from './play/sheet.js';
import {renderCorrection,renderAward,renderAdjust,renderPartyRest,COINS} from './host-commands.js';
import {createRulebook} from './play/rulebook.js';
import {storyParagraphs} from './story-dialogue.js';
import {createFaces} from './play/faces.js';
import {createHostTasks} from './pending-panel.js';
import {watchDashboard} from './dashboard-sync.js';
import {createDialogHost} from './workspace-dialog.js';
import {openReport} from './play/report.js';
import {createCombatReader} from './combat-reader.js';
import {createDmSidebar} from './dm-sidebar.js';
import {createPresentationMotion} from './presentation-motion.js';
import {createPop} from './play/pop.js';
import {createReveal} from './story-reveal.js';
import {storyTerms,termCard,UNNAMED} from './story-terms.js';
import {matesOf} from './play/hands.js';
import {natural,recordedCheckText,recordedCheckParts,recordedCheckDice,combatEntryCard,combatEntryText,combatRollFacts,battleRollLine,activityResultItems,duplicatesCombatNarrative,edgeMark} from './combat-log.js';
import {watchStoryProgress,storyProgressMessage,createStoryProgress} from './story-progress.js';
import {createMapPane} from './play/map.js';
import {nameUnits} from './play/units.js';
import {combatView} from './play/combat.js';
import {loadArt} from './play/art.js';
import {createScreen} from './play/screen.js';
import {createBackdrop} from './play/backdrop.js';
import {bookModel,chapterModel,partyModel,goalsModel,whoModel} from './play/model.js';
import {renderWorld} from './world.js';
import {renderSaves} from './game-saves.js';
import {renderRoomSettings} from './room-settings.js';
import {renderCampaignPage,renderMapsPage} from './content-page.js';
const money=cp=>[[Math.floor(cp/100),'金币'],[Math.floor(cp/10)%10,'银币'],[cp%10,'铜币']].filter(([n])=>n).map(([n,c])=>n+' '+c).join(' ');

const WINDOW=50;
// Only states that still need someone are worth a line; finished actions speak for themselves.
const waitingStates=new Set(['awaiting_clarification','awaiting_confirmation','awaiting_roll','awaiting_ruling','awaiting_consequence','rejected','cancelled']);
// What another seat's action waits on is that player's to do, so it says who: a teammate reading
// "等待确认行动" under someone else's line took it as their own.
const OTHERS_WAITING={awaiting_clarification:'补充说明',awaiting_confirmation:'确认行动',awaiting_roll:'投掷'};
// The seat's own wait already sits in the bar above its input, and whom the table waits on in the player page's top bar.
function waitingLabel(entry,snapshot){
  const self=snapshot?.party?.selfActorId,other=OTHERS_WAITING[entry.status];
  if(other&&self&&(entry.actorId===self||!snapshot.party.isHost))return '';
  return other&&entry.actorId&&self?'等待'+actorLabel(snapshot,entry.actorId)+other
    :activityStatusLabels[entry.status]||entry.status;
}

export const rollText=recordedCheckText;
const paragraphs=storyParagraphs;
const memberFor=(snapshot,id)=>(snapshot.party?.members||[]).find(m=>m.id===id&&!m.revoked&&m.character);
// The right-hand clock; the feed shows each minute once (see draw).
function clock(iso){
  const text=fmtClock(iso);if(!text)return null;
  return h('time.msg-time',{datetime:iso,title:fmtTime(iso),'data-clock':text,'data-minute':String(Math.floor(new Date(iso).getTime()/60000))});
}
const tag=(text,className='msg-label')=>h('span.'+className,{},text);
// The d20 at the head of a check line.
const dieMark=()=>d20('roll-die');
// One check, read in a single line: who, what, DC, saved dice, and the server's verdict.
function rollCard(check,name,time){
  const parts=recordedCheckParts(check),dice=recordedCheckDice(check);
  const outcome=parts.verdict==='成功'?'success':parts.verdict==='失败'?'failure':'neutral';
  return h('div.msg.msg-roll',{'data-outcome':outcome,...natural(check,name),'aria-label':name+' · '+rollText(check),...(dice?{title:dice}:{})},
    h('p.roll-line.msg-c',{},dieMark(),h('span.roll-name',{},name),h('span.roll-label',{},parts.label),edgeMark(check),
      h('span.roll-dc',{},'DC '+parts.dc),h('span.roll-sep',{'aria-hidden':'true'},'·'),h('span.roll-math',{},parts.math),
      parts.verdict?h('span.roll-result',{},parts.verdict):null),clock(time));
}

// Direct equipment controls stay in activity/audit data, not in the story feed.
// Explicit natural-language input and intent roots remain real conversation.
function equipmentControl(entry){
  return ['character.equip','character.loadout','character.wear','character.unpack','equipment.equip'].includes(entry.kind)
    && !(entry.origin?.input||'').trim() && !entry.initialResult?.intentId;
}

// A record the rules kept (an award, a level, an item) reads in the events as its first sentence, quietly;
// the whole text is on its hover card.
function brief(text,kind=''){
  const words=String(text).trim(),cut=words.search(/[。；]./),head=cut<0?words:words.slice(0,cut);
  const line=h('p.msg-system.msg-brief'+(kind?'.msg-'+kind:''),{tabindex:cut<0?null:'0'},playerText(head));
  if(cut>=0)line.fullText=words;
  return line;
}

// One activity entry -> story lines, in the order they happened. Dialogue is "name：words"
// in body ink, narration one shade lighter, private text a lead tag plus ochre prose.
// `host` picks the host's wording of combat entries; the player page passes false even for a host seat.
let recordWindows=null;
// Feet one plain grid walk covered (0 when the entry is anything else).
function walkFeet(entry){
  return !entry.origin?.input&&entry.initialResult?.kind==='combat.move'
    ?(entry.initialResult.combatLog||[]).filter(e=>e.kind==='combat.move'&&e.actorId===entry.actorId).reduce((sum,e)=>sum+Number(/消耗(\d+)尺/.exec(e.text)?.[1]||0),0):0;
}
export function storyMessages(entry,snapshot,progress=[],openCharacter,progressMessage=storyProgressMessage,sharePrivate,{seen=new Set(),acknowledged=new Set(),sharing=false,host=!!snapshot?.party?.isHost,player=false,shownThrough=null,speakers=[],terms=[],onTerm,tell=null,telling=false,walkedBefore=0}={}){
  if(equipmentControl(entry))return [];
  // A clicked choice given up before its roll never happened; the player page leaves no trace of it.
  if(player&&entry.status==='cancelled'&&!entry.origin?.input)return [];
  const name=entry.origin?.actorName||actorLabel(snapshot,entry.actorId),time=entry.createdAt,messages=[];
  // A walk on the grid reads in feet; its cells show on the map.
  const walked=walkFeet(entry)+walkedBefore;
  // Letting a hit land as rolled is no decision worth a line; adding a smite to it is.
  const plain=!entry.origin?.input&&(entry.origin?.requestedKind==='combat.react'&&entry.origin.target==='pass'||player&&entry.origin?.requestedKind==='combat.end_turn');
  // Confirming a level is the sheet's business, not a line of the story.
  const sheetWork=!entry.origin?.input&&entry.initialResult?.kind==='growth.apply';
  // A check the host asked a party member for is told by its roll; nobody said or chose anything.
  const askedOf=!entry.origin?.input&&['行动检定','行动豁免'].includes(entry.origin?.label);
  const said=entry.continuationOf>0||plain||sheetWork||askedOf||entry.kind==='party.hand'?null:walked?'移动 '+walked+' 尺':entry.origin?.input||shownLabel(entry.origin?.label);
  if(said){
    const available=!!openCharacter&&!!memberFor(snapshot,entry.actorId),portraitKey=String(entry.sequence);
    const lineOf=(actorId,name,available,act,...words)=>{
      const speaker=h('button.msg-speaker',{type:'button','data-actor':actorId,'data-portrait':portraitKey,'aria-label':'查看 '+name+' 的角色资料',
        title:available?'查看角色资料':'该角色资料当前不可用',disabled:!available,onclick:()=>openCharacter?.(actorId,portraitKey)},name);
      // On the player page what a party member says is a chat bubble under their face, one's own on the right;
      // a choice made with a button (an attack, a spell) is a quiet line of what they did.
      const who=speakers.find(s=>s.id===actorId),face=who?.face?.();act=act&&!!who;
      return h('div.msg.msg-player'+(who?.self?'.is-self':'')+(act?'.is-act':''),{},who&&!act?h('span.story-face',{'aria-hidden':'true','data-initial':name.slice(0,1)},face?h('img',{src:face,alt:'',draggable:'false'}):null):null,
        h('p.say.msg-c',{},speaker,h('span.colon',{'aria-hidden':'true'},'：'),...words),clock(time));
    };
    const line=(...words)=>lineOf(entry.actorId,name,available,!entry.origin?.input,...words);
    messages.push(line(h('span',{},entry.origin?.input?spoken(said):said)));
    // What the host asked back and what was answered: the whole table reads both.
    for(const item of entry.origin?.clarifications||[]){
      const question=String(item?.question??'').trim();
      if(question)messages.push(h('div.msg.msg-dm.msg-ask',{},h('p.msg-c',{},tag('主持问'),h('span',{},question)),clock(time)));
      const answer=String(item?.answer??'').trim();
      if(answer)messages.push(line(tag('回答主持'),h('span',{},spoken(answer))));
    }
    // What the rest of the table said, answered in the same telling.
    for(const voice of entry.voices||[])
      messages.push(lineOf(voice.actorId,actorLabel(snapshot,voice.actorId),!!openCharacter&&!!memberFor(snapshot,voice.actorId),false,h('span',{},spoken(voice.text))));
  }
  const steps=(entry.steps||[]).filter(s=>s.result);
  const combatDetails=[],narrated=entry.narrativeSource==='harness'&&!!entry.narrative?.trim();
  const results=activityResultItems(entry);
  // Dice are part of the story: an attack or initiative reads as a roll line and is never folded away;
  // the damage record that repeats a hit and single steps on the map are left out. The host page
  // folds every engine record under the entry, its one place for the audit wording.
  let struck=false;
  // A death save or first aid outside a fight: after its roll, what it did (the count, stable, dead).
  // A teammate's share of a hazard has no DM narration: its outcome is told the same way.
  const told=entry.initialResult,standing=told?.status==='resolved'&&(told.kind==='character.death_save'||told.kind==='check.resolve'&&!told.intentId&&told.changes?.length>0)
    ?String(told.summary||'').trim():'';
  for(const item of results){
    // shownThrough: while the map plays this fight back, a record waits until the board reaches it.
    if(Number.isFinite(shownThrough)&&item.entry&&snapshot?.combat&&item.entry.presentation?.combatId===snapshot.combat.id&&item.entry.sequence>shownThrough)continue;
    if(item.type==='check'){messages.push(rollCard(item.check,name,time));if(standing)messages.push(h('p.msg-system.msg-result',{},playerText(standing)));continue;}
    const nameFor=id=>(snapshot.combat&&item.entry.presentation?.combatId===snapshot.combat.id?nameUnits(snapshot.combat.units).get(id)?.name:'')
      ||memberFor(snapshot,id)?.character.name||item.entry.presentation?.units?.find(u=>u.id===id)?.name||'敌人';
    const card=()=>combatEntryCard(item.entry,{host,includeCheck:item.includeCheck,compact:true,nameFor});
    if(!player)combatDetails.push(card());
    const kind=item.entry.kind,repeats=struck&&kind==='damage';
    // The hit, the fall and the death come before the damage record that repeats them.
    if(kind==='damage'||item.entry.attack)struck=false;
    if(repeats||['combat.move','combat.end_turn','strike_wait'].includes(kind)||kind==='unconscious'&&
      results.some(r=>r.entry?.kind==='death'&&r.entry.actorId===item.entry.actorId))continue;
    const roll=battleRollLine(item.entry,{nameFor,die:dieMark});
    // Whose side rolled: the party in gold, its foes in red.
    if(roll)roll.dataset.side=memberFor(snapshot,item.entry.actorId)?'party':'foe';
    if(roll){messages.push(roll);struck=item.entry.attack?.damage>0;continue;}
    // A record without dice is one line of the fight, not an engine card.
    const told=combatEntryText(item.entry);
    if(told&&!narrated&&(!player||!combatRollFacts(item.entry).length)){messages.push(h('p.msg-system.msg-fight',{'data-combat-sequence':String(item.entry.sequence),'data-unit':item.entry.actorId||null},told));continue;}
    // A player reads the narration that tells a record without dice; the record itself is the host's.
    if(player&&!narrated)messages.push(card());
  }
  // What the DM had the server record (a spell from a scroll, arms taken, hands bound) comes before the telling of it.
  const recorded=[...steps.map(s=>s.result),entry.initialResult].filter(r=>r?.status==='resolved'&&RECORDED.has(r.kind)).map(r=>String(r.summary||'').trim());
  for(const text of new Set(recorded))if(text)messages.push(h('p.msg-system.msg-result',{},playerText(text)));
  if(entry.narrative&&!duplicatesCombatNarrative(entry))messages.push(h('div.msg.msg-dm.msg-narrative',{},h('div.msg-c',{},...paragraphs(entry.narrative,{speakers,terms,onTerm})),clock(time)));
  // A result the server only summarised (a rest, a hit die, an award): its summary, when no check,
  // battle line or narration tells it already.
  // A board change shows on the map; its receipt is the engine's audit wording.
  const summary=entry.initialResult?.status==='resolved'&&!RECORDED.has(entry.initialResult.kind)&&!String(entry.initialResult.kind||'').startsWith('board.')
    ?String(entry.initialResult.summary||'').trim():'';
  // A place's own prose (the arrival after travel, a look around) reads as narration; while the host is
  // still telling the action (`telling`) it waits for the host's narration, which retells it.
  const place=['travel','observe'].includes(entry.initialResult?.kind);
  if(summary&&!results.length&&!entry.narrative?.trim()&&!waitingStates.has(entry.status)&&!(place&&telling))messages.push(place
    ?h('div.msg.msg-dm.msg-narrative',{},h('div.msg-c',{},...paragraphs(summary,{terms,onTerm})),clock(time)):brief(summary,'result'));
  // The engine's own records of a narrated fight open in a window, never folded into the story.
  if(combatDetails.length)messages.push(h('button.linkish.msg-combat-details',{type:'button','data-entry':String(entry.sequence),
    onclick:()=>{recordWindows??=createDialogHost(document.createElement('div'));recordWindows.open({title:'战斗记录',wide:false,render:({body})=>body.append(...combatDetails)});}},'战斗记录'));
  const ruling=entry.ruling;
  if(ruling?.rationale&&['resolved','awaiting_roll'].includes(ruling.status))messages.push(h('div.msg.msg-dm.msg-ruling',{},
    h('div.msg-c',{},...paragraphs(ruling.rationale,{lead:tag('主持回应')}))));
  if(ruling?.story?.resultText)messages.push(h('div.msg.msg-dm.msg-ruling',{},h('div.msg-c',{},...paragraphs(ruling.story.resultText,{lead:tag('剧情变化')}))));
  // Arms given back, and what was paid, used up or handed over, are told by their own record.
  const own=r=>['party.gear','party.pay','party.hand'].includes(r?.kind);
  const changes=steps.length?steps.flatMap(step=>own(step.result)?[]:step.origin?.changes||[]):own(entry.initialResult)?[]:entry.origin?.changes||[];
  // Coins read as one sum per person: paying with gold and getting silver back is one payment.
  const purses=new Map();
  for(const change of changes){
    const before=Number(change.before),after=Number(change.after);
    if(change.operation!=='inventory'||!change.actorId||change.before===''||change.after===''||!Number.isInteger(before)||!Number.isInteger(after)||before<0||after<0)continue;
    const character=memberFor(snapshot,change.actorId)?.character,actor=character?.name||(entry.actorId===change.actorId?name:actorLabel(snapshot,change.actorId));
    const coin=COINS.findIndex(([id])=>id===change.key);
    if(coin>=0){purses.set(actor,(purses.get(actor)||0)+(after-before)*[100,10,1][coin]);continue;}
    if(after<=before)continue;
    const item=character?.inventory?.find(item=>item.id===change.key),prefix=actor+' · ';
    const label=item?.name||(change.label?.startsWith(prefix)?change.label.slice(prefix.length):change.label)||change.key;
    messages.push(brief(actor+'获得「'+ruleName(label)+'」×'+(after-before)+'，已放入背包。','loot'));
  }
  for(const [actor,cp] of purses)if(cp)messages.push(brief(actor+(cp>0?'获得 ':'付出 ')+money(Math.abs(cp))+'。','loot'));
  // Experience earned, whether or not the host's narration follows.
  for(const text of new Set([entry.initialResult,...steps.map(s=>s.result)].flatMap(r=>r?.awards||[])))messages.push(brief(text,'loot'));
  // 新活动把事件与裁定的私人片段统一放在 privateParts；旧单字段仍作阅读兼容。
  const privateParts=[];
  const addPrivateParts=list=>{for(const part of list||[])if(part)privateParts.push(part);};
  if(entry.privateParts?.length)addPrivateParts(entry.privateParts);
  else if(entry.privateText)addPrivateParts([{actorId:entry.actorId,text:entry.privateText}]);
  if(ruling?.privateParts?.length)addPrivateParts(ruling.privateParts);
  else if(ruling?.privatePart)addPrivateParts([ruling.privatePart]);
  else if(!entry.privateParts?.length&&ruling?.privateText)addPrivateParts([{actorId:ruling.actorId,text:ruling.privateText}]);
  const frozenShares=snapshot?.sharedStories||[];
  for(const part of privateParts){
    if(!part?.text)continue;
    const key=privateSourceKey(part.source);if(key&&seen.has(key))continue;if(key)seen.add(key);
    const self=part.actorId===snapshot?.party?.selfActorId;
    // canShare 是服务端按当前实际收件人给出的授权（主持代读他人消息为 false，收件人即使有队长席位仍为 true）；
    // 旧服务缺该字段时回退到行动者本人。
    const recipient=typeof part.canShare==='boolean'?part.canShare:self;
    const available=recipient&&validPrivateSource(part.source)&&!!sharePrivate;
    // 只有旧全文公开算“已公开”；转述只发布所说文字，不封锁本条来源。
    const shared=part.shared===true||(!!key&&acknowledged.has(key))||frozenShares.some(s=>!s.publication&&samePrivateSource(s.source,part.source));
    const share=shared&&recipient?h('div.msg-share-row',{},iconButton('已公开','✓',{disabled:true}))
      :recipient&&tell&&validPrivateSource(part.source)?tell(part)
      :available?h('div.msg-share-row',{},
        iconButton('快速转述','↗',{'data-quick-share-source':key,disabled:!!sharing||snapshot?.archived||!!actionBlockReason(snapshot),title:actionBlockReason(snapshot)||'快速转述：生成后发给队伍',onclick:()=>{if(!sharing&&!snapshot?.archived&&!actionBlockReason(snapshot))sharePrivate(part,true);}}),
        iconButton('手写转述','✎',{'data-share-source':key,disabled:!!sharing||snapshot?.archived||!!actionBlockReason(snapshot),title:actionBlockReason(snapshot)||'手写转述',onclick:()=>{if(!sharing&&!snapshot?.archived&&!actionBlockReason(snapshot))sharePrivate(part);}}))
      :null;
    // Its reader is told it is theirs alone to know; the host's view names whom it went to.
    const label=recipient?'你私下得知':part.source?.partId?'指定玩家可见':'仅 '+actorLabel(snapshot,part.actorId)+' 可见';
    messages.push(h('div.msg.msg-private',{},h('div.msg-c',{},...paragraphs(part.text,{lead:tag(label,'secret-tag'),terms,onTerm}),share),clock(time)));
  }
  const correction=correctionNotice(entry.correction);if(correction)messages.push(correction);
  // This round's host-only steps close the DM message they belong to.
  messages.push(...progress.map(run=>progressMessage(run)));
  const waiting=waitingStates.has(entry.status)?waitingLabel(entry,snapshot):'';
  if(waiting)messages.push(h('p.msg-system',{},waiting));
  return messages;
}

// What the rules did by itself, told in the events even when the host narrates it as well.
const RECORDED=new Set(['character.execute','party.rest.short','party.rest.long','party.rest.wait','spell.record','party.gear','party.condition','party.pay']);
// Accumulates activity windows; older pages prepend, newer versions append.
// `player` (the /play/ page) shows a host seat what any player sees: no run steps, no host wording.
const FIGHT_STATUS={active:'进行中',victory:'胜利',defeated:'落败',retreated:'撤退',truce:'停手'};
// The fight an event belongs to: the events after the input that started it, up to its return.
export const fightOf=(fights,sequence)=>(fights||[]).find(f=>sequence>f.from&&(f.through==null||sequence<=f.through))||null;
export const fightStatus=f=>FIGHT_STATUS[f.status]||'';

// A message that records what the rules did (a check, a roll, a fight's record, an item found) rather
// than telling the story. The player page reads these apart, in the events window.
export const isEventMessage=node=>['msg-roll','msg-system','msg-combat'].some(c=>node.classList.contains(c));

// A fight is read on its own (setFight): the story keeps one line where it happened. The player page
// (player) also reads the events apart: every event, of the story and of every fight, in `events`.
// `events` reads the events apart without the player's presentation (the host's game table).
// `open(page)` opens one of the room's page windows (the host's empty story points to its setup).
const saidText=node=>[...node.querySelectorAll('p')].map(p=>p.textContent).join('\n');
export function createStoryFeed(ctx,{isDisposed,openCharacter,openStory,correct,sharePrivate,onLoaded=()=>{},onFresh=()=>{},onOpenFight=null,onTakeBack=null,onTell=null,player=false,events=player,open=()=>{}}){
  // Who can be heard speaking in the story: the people the table knows by name and
  // the party (self: this seat's own character), each with their portrait once it is read (a redraw follows).
  const faces=createFaces(ctx.read,()=>{if(!isDisposed())draw();});
  function speakers(){
    const s=ctx.snapshot,members=s?.party?.members||[],self=s?.party?.selfActorId;
    return [...(s?.world?.npcs||[]).filter(n=>n?.name).map(n=>({name:n.name,face:()=>faces.npc(n)})),
      // People the story brought in are heard the same way, their initial standing for a face; one of many (守卫, 地精甲) stays prose.
      ...(s?.worldMemory||[]).filter(m=>m?.kind==='npc'&&m.name&&!UNNAMED.test(m.name)&&!(s.world?.npcs||[]).some(n=>n?.name===m.name)&&!members.some(p=>p?.character?.name===m.name)).map(m=>({name:m.name})),
      ...members.filter(m=>m?.character?.name&&!m.revoked).map(m=>({id:m.id,self:player&&m.id===self,name:m.character.name,
        face:()=>faces.face({id:m.id,team:'party'},members)?.node?.getAttribute?.('src')||''}))];
  }
  // News for one player's eyes can be passed on as it stands: to everybody, or to one teammate alone.
  function tellRow(part){
    if(ctx.snapshot.archived||actionBlockReason(ctx.snapshot))return null;
    const mates=matesOf(ctx.snapshot);if(!mates.length)return null;
    const button=h('button.msg-tell',{type:'button'},icon('send'),'告诉队友'),pick=(label,to)=>h('button.btn.btn-sm',{type:'button',onclick:()=>onTell(part.source,to)},label);
    pop.menu(button,()=>[mates.length>1?pick('所有人',null):null,...mates.map(m=>pick(mates.length>1?'只告诉'+m.name:m.name,m.id))].filter(Boolean));
    return h('div.msg-share-row',{},button);
  }
  let fightView=null;
  const dm=()=>!player&&!!ctx.snapshot.party?.isHost;
  const entries=new Map(),progressViews=new Map(),historyRuns=new Map(),historyViews=new Map();let oldestAfter=null,newestThrough=0,busy=false,pendingVersion=0,runs=[],activityError='';
  const list=h('div.story-feed',{role:'log','aria-label':'剧情记录'}),status=h('p.small.muted',{role:'status'});
  const eventList=events?h('div.story-feed.event-feed',{role:'log','aria-label':'事件记录'}):null;
  const pop=eventList&&globalThis.document?.body?createPop(document.body):null;
  const motion=createPresentationMotion(list),seenMessages=new Set(),spoken=new Set();
  let progressLive=false,pendingLive=true,words=[],wordsKey='',telling={actionId:'',actors:[]},tellingKey='';
  let touched=false;
  // An empty feed: the host gets the way to bring players in; the player page stays empty.
  function emptyGuide(){
    if(player)return h('div.story-empty');
    return h('div.story-empty',{},h('p.story-empty-title',{},'还没有剧情记录'),
      dm()?h('button.btn',{type:'button',onclick:()=>open('room')},'邀请玩家'):null);
  }
  // A reader at the newest line stays there when the column itself changes height (a row above the
  // input comes or goes), not only when messages arrive. Only the reader's own scrolling unpins: the
  // browser also scrolls on its own (clamping, scroll anchoring) right after the column shrinks, and
  // judging that by the new geometry once left the newest line half under the input.
  let pinned=true,readerAt=-Infinity;
  for(const event of ['wheel','pointerdown','keydown','touchmove'])list.addEventListener(event,()=>{touched=true;readerAt=performance.now();},{passive:true});
  // The top edge fades only once there is something scrolled away above it; the first line reads in full.
  // The events keep to their newest line while the reader does, also when the window around them changes size.
  let eventsPinned=true;
  if(eventList){
    eventList.addEventListener('scroll',()=>{eventsPinned=eventList.scrollHeight-eventList.scrollTop-eventList.clientHeight<48;},{passive:true});
    if(typeof ResizeObserver==='function')new ResizeObserver(()=>{if(eventsPinned&&!isDisposed())eventList.scrollTop=eventList.scrollHeight;}).observe(eventList);
  }
  for(const feed of [list,eventList].filter(Boolean))feed.addEventListener('scroll',()=>feed.classList.toggle('is-scrolled',feed.scrollTop>4),{passive:true});
  list.addEventListener('scroll',()=>{
    if(list.scrollHeight-list.scrollTop-list.clientHeight<48)pinned=true;
    else if(performance.now()-readerAt<1000)pinned=false;
  },{passive:true});
  if(typeof ResizeObserver==='function')new ResizeObserver(()=>{if(pinned&&!isDisposed())follow();}).observe(list);
  // The player page reveals new narration, public and private, character by character (story-reveal.js); the host's
  // workbench shows it whole. A reader at the newest line follows the line being revealed rather than
  // the bottom of the still-blank rest, and lands at the bottom when it is done.
  let revealFollow=false;
  const reducedMotion=()=>document.documentElement?.dataset.reduceMotion==='true'||!!globalThis.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
  function keepInView(rest){
    const edge=list.getBoundingClientRect?.().bottom,at=rest.getBoundingClientRect?.().top;
    if(edge!=null&&at!=null&&at+72>edge)list.scrollTop+=at+72-edge;
  }
  // The newest line, or while narration is being revealed, the line being revealed.
  function follow(){
    const rest=revealFollow?list.querySelector('.reveal-rest'):null;
    if(rest)keepInView(rest);else list.scrollTop=list.scrollHeight;
  }
  const reveal=player?createReveal({onPaint:rest=>{if(isDisposed())reveal.stop();else if(revealFollow)keepInView(rest);},
    onDone:()=>{if(revealFollow&&!isDisposed())list.scrollTop=list.scrollHeight;revealFollow=false;}}):null;
  // Reading on (a click, a scroll) shows the narration whole.
  if(reveal)for(const event of ['pointerdown','wheel','touchmove'])list.addEventListener(event,()=>reveal.finish(),{passive:true});
  function mounted(){
    if(isDisposed())return;
    list.scrollTop=list.scrollHeight;if(eventList)eventList.scrollTop=eventList.scrollHeight;
    void document.fonts?.ready.then(()=>{if(!isDisposed()&&!touched)list.scrollTop=list.scrollHeight;});
  }
  const older=h('button.linkish',{type:'button',hidden:true,onclick:()=>loadOlder()},'更早的记录');
  async function loadWindow(after,through){
    let page,next=after;const added=[];
    do{
      page=await ctx.read('activity',{after:next,through});if(isDisposed())return;
      if(page.nextAfter<next||page.nextAfter>through||page.hasMore&&page.nextAfter<=next)throw new Error('剧情记录响应不完整。');
      added.push(...page.entries);next=page.nextAfter;
    }while(page.hasMore);
    for(const entry of added)entries.set(entry.sequence,entry);
    return page;
  }
  function progressMessage(run){
    let view=progressViews.get(run.id);
    if(!view){view=createStoryProgress(run,{live:progressLive,ctx,isDisposed:()=>isDisposed()||!dm()});progressViews.set(run.id,view);}
    else view.update(run,{live:progressLive});
    return view.element;
  }
  const actionKey=value=>value.actorId+'/'+value.actionId;
  // An older round's steps are read when asked for, then open in the same step window.
  function historyMessage(entry){
    const key=actionKey(entry);let view=historyViews.get(key);if(view)return view;
    const button=h('button.linkish.progress-open',{type:'button',onclick:()=>void load()},h('span.progress-label',{},'本轮步骤'));
    view=h('div.msg-progress.progress-history',{},button);historyViews.set(key,view);
    let busy=false;
    async function load(){
      if(busy||isDisposed()||!dm())return;busy=true;
      try{
        const value=await ctx.read('adventure-progress',{actorId:entry.actorId,actionId:entry.actionId});
        if(isDisposed()||!dm())return;
        if(value.runs.some(run=>actionKey(run)!==key))throw new Error('本轮步骤不属于这次行动。');
        if(!value.runs.length){view.replaceChildren(h('p.small.muted',{},'没有可读取的本轮步骤。'));return;}
        const run=value.runs[0];historyRuns.set(key,run);
        draw();
        progressViews.get(run.id)?.open();
      }catch(error){if(!isDisposed())view.replaceChildren(button,h('p.error-box',{},error.message));}
      finally{busy=false;}
    }
    return view;
  }
  // `since`: only what came after that point of the story is news (a view opened on it, the rest read before).
  function draw({first=false,prepend=false,live=false,since=null}={}){
    if(oldestAfter===null)live=false; // still reading the page's first window: old story is no news
    // The reader's place as of their last scroll: the column may have just shrunk (a bar appeared above
    // the input in the same tick) before the resize observer moved the view back down.
    const atBottom=pinned||list.scrollHeight-list.scrollTop-list.clientHeight<48;
    const top=list.scrollTop,height=list.scrollHeight,edge=list.getBoundingClientRect?.().top;
    const anchor=[...list.children].find(node=>node.getBoundingClientRect?.().bottom>edge);
    const anchorKey=anchor?.dataset.message,anchorTop=anchor?.getBoundingClientRect().top;
    const focusedCombat=[...list.querySelectorAll('.msg-combat-details')].find(node=>node===document.activeElement)?.dataset.entry;
    const matched=new Set(),rows=[],eventRows=[],privateOptions={seen:new Set(),acknowledged:ctx.sharedAcknowledgements||new Set(),host:dm(),player,speakers:speakers(),terms:storyTerms(ctx.snapshot),onTerm:(node,term)=>pop?.hover(node,()=>termCard(term),{side:'over'}),tell:onTell&&pop?tellRow:null};
    const opening=fightView?null:ctx.snapshot.opening;
    const fights=onOpenFight?ctx.snapshot.fights||[]:[];
    if(!fightView)for(const fight of fights)if(oldestAfter!=null&&(fight.through??Infinity)>oldestAfter&&fight.from<=newestThrough){
      const key='fight:'+fight.id;
      rows.push({order:fight.from+.5,key,node:h('div.msg-group',{'data-message':key},h('button.msg-fight',{type:'button',onclick:()=>onOpenFight(fight.id)},
        h('span.msg-fight-name',{},fight.title),h('span.msg-fight-status',{'data-status':fight.status},fightStatus(fight))))});
    }
    // 公共正文可以为空；有私人补充时仍要交付，且不画空壳或秘密提示。
    if(opening&&(opening.publicText||opening.privateParts?.length)){
      const key='opening:'+opening.publicSequence;
      rows.push({order:opening.publicSequence,key,node:h('div.msg-group',{'data-message':key},...storyMessages({sequence:key,narrative:opening.publicText,privateParts:opening.privateParts||[]},ctx.snapshot,[],openCharacter,progressMessage,sharePrivate,privateOptions))});
    }
    // A player who entered after the shared opening, in their own public line.
    for(const arrival of fightView?[]:opening?.arrivals||[]){
      const key='arrival:'+arrival.sequence;
      rows.push({order:arrival.sequence,key,node:h('div.msg-group',{'data-message':key},...storyMessages({sequence:key,narrative:arrival.text},ctx.snapshot,[],openCharacter,progressMessage,sharePrivate,privateOptions))});
    }
    const visibleRuns=dm()?[...new Map([...historyRuns.values(),...runs].map(run=>[run.id,run])).values()]:[];
    const focused=document.activeElement;
    const restoreFocus=[...list.querySelectorAll('.progress-run')].some(node=>node.contains?.(focused));
    const latestByAction=new Map([...entries.values()].sort((a,b)=>a.sequence-b.sequence).map(entry=>[actionKey(entry),entry.sequence]));
    const latestOfActor=new Map([...entries.values()].filter(e=>e.actionId).sort((a,b)=>a.sequence-b.sequence).map(e=>[e.actorId,e.sequence]));
    // Steps one member takes in a row, with nothing told between, read as one walk.
    const ordered=[...entries.values()].filter(e=>!equipmentControl(e)).sort((a,b)=>a.sequence-b.sequence);
    const stepOnly=e=>walkFeet(e)>0&&!e.narrative?.trim()&&!e.privateParts?.length;
    const walkedBefore=new Map();
    ordered.forEach((entry,i)=>{const next=ordered[i+1];
      if(next&&stepOnly(entry)&&walkFeet(next)>0&&next.actorId===entry.actorId)walkedBefore.set(next.sequence,(walkedBefore.get(entry.sequence)||0)+walkFeet(entry));});
    const walkedOn=new Set([...walkedBefore.keys()]);
    for(const [i,entry] of ordered.entries()){
      const latest=latestByAction.get(actionKey(entry))===entry.sequence;
      const progress=latest?visibleRuns.filter(run=>run.actionId&&run.actionId===entry.actionId&&run.actorId===entry.actorId):[];
      progress.forEach(run=>matched.add(run.id));
      const key=entry.continuationOf>0?'entry:'+entry.sequence:entry.actionId?'action:'+entry.actionId:'entry:'+entry.sequence;
      const inFlight=!!entry.actionId&&(entry.actionId===telling.actionId||telling.actors.includes(entry.actorId)&&latestOfActor.get(entry.actorId)===entry.sequence);
      const messages=storyMessages(entry,ctx.snapshot,progress,openCharacter,progressMessage,sharePrivate,{...privateOptions,shownThrough:ctx.replayThrough,telling:inFlight,walkedBefore:walkedBefore.get(entry.sequence)||0});
      // A step the next one carries on: its feet are told there.
      if(walkedOn.has(ordered[i+1]?.sequence)&&stepOnly(entry))messages.splice(0,messages.length,...messages.filter(isEventMessage));
      if(eventList){
        const told=messages.filter(isEventMessage);
        if(told.length)eventRows.push({order:entry.sequence,key,node:h('div.msg-group',{'data-message':key,'data-sequence':String(entry.sequence)},...told)});
        messages.splice(0,messages.length,...messages.filter(node=>!isEventMessage(node)));
      }
      // An entry of the other view takes its run's steps with it.
      if(fights.length&&(fightOf(fights,entry.sequence)?.id||null)!==fightView)continue;
      if(!messages.length&&walkedOn.has(ordered[i+1]?.sequence))continue;
      rows.push({order:entry.sequence,key,node:h('div.msg-group',{'data-message':key,'data-sequence':String(entry.sequence)},
        ...messages,
        dm()&&openStory&&entry.ruling?.status==='resolved'&&!entry.ruling.story&&(['narrative','board_move','effects'].includes(entry.ruling.outcome)||entry.ruling.outcome==='check'&&entry.ruling.effectsRequestId)
          ?h('button.btn.btn-ghost.btn-sm.msg-extra',{type:'button',onclick:()=>openStory(entry.ruling)},'追加剧情变化'):null,
        dm()&&correct&&!entry.continuationOf&&entry.narrative?.trim()?h('button.btn.btn-ghost.btn-sm.msg-extra',{type:'button',onclick:()=>correct(entry)},'更正'):null,
        dm()&&latest&&!progress.length&&entry.actionId&&(entry.narrativeSource==='harness'||entry.steps?.length)?historyMessage(entry):null)});
    }
    if(eventList)eventRows.push(...unnarratedFight());
    // What has just been said at the table, by anyone, stands last until the record of it arrives.
    const voiced=new Set(ordered.flatMap(e=>(e.voices||[]).map(v=>v.id)));
    const onRecord=w=>voiced.has(w.id)||(w.answer?ordered.some(e=>actionKey(e)===actionKey(w)&&(e.origin?.clarifications||[]).some(c=>String(c?.answer??'').trim()===w.text)):latestByAction.has(actionKey(w)));
    words.filter(w=>!onRecord(w)&&(w.gone==null||w.gone>newestThrough)).forEach((w,i)=>{
      const key='word:'+w.id,[bubble]=storyMessages({sequence:key,actorId:w.actorId,origin:{input:w.text}},ctx.snapshot,[],openCharacter,undefined,undefined,{player,speakers:privateOptions.speakers});
      spoken.add(saidText(bubble));
      const mark=w.state==='turn'?h('span.msg-word-state',{},'留到自己回合'):w.state==='waiting'?h('span.msg-word-state',{title:'等主持','aria-label':'等主持'},icon('hourglass')):null;
      if(mark)bubble.append(mark);
      if(mark&&w.own&&onTakeBack)bubble.append(h('button.msg-word-back',{type:'button','aria-label':'收回',title:'收回',onclick:()=>onTakeBack(w)},icon('x')));
      rows.push({order:Infinity,shareSequence:i,key,node:h('div.msg-group',{'data-message':key},bubble)});
    });
    for(const run of visibleRuns){
      if(matched.has(run.id))continue;
      // The host sees the exact submitted input even before a domain activity is
      // published. It is replaced by the matching actor/action root, never duplicated.
      const key=run.actionId?'action:'+run.actionId:'run:'+run.id;
      const input=run.input?storyMessages({sequence:'run:'+run.id,actorId:run.actorId,origin:{input:run.input,actorName:run.actorName}},ctx.snapshot,[],openCharacter):[];
      // Of runs that stopped at the same point of the story, the one still going is the newer.
      const going=['running','waiting','cancelling'].includes(run.status);
      rows.push({order:(run.version||newestThrough)+(going?0.6:0.5),key,node:h('div.msg-group.run-row',{'data-message':key},...input,progressMessage(run))});
    }
    for(const share of fightView?[]:ctx.snapshot.sharedStories||[]){
      const key='shared:'+share.sequence,retelling=share.publication==='retelling';
      rows.push({order:share.atVersion+.25,shareSequence:share.sequence,key,node:h('div.msg-group',{'data-message':key},h('div.msg.msg-dm.msg-shared',{},
        h('div.msg-c',{},...paragraphs(share.text,{lead:tag(share.actorName+(retelling?' · 转述给队伍':' · 公开私人信息'))}),
          retelling?null:h('p.msg-note',{},'原文中的“你”指 '+share.actorName+'。')),clock(share.createdAt)))});
    }
    // An event with no visible messages must not leave an empty divider in the reading column.
    for(let i=rows.length-1;i>=0;i--)if(!rows[i].node.children.length)rows.splice(i,1);
    rows.sort((a,b)=>(a.order===b.order?0:a.order-b.order)||(a.shareSequence||0)-(b.shareSequence||0)||a.key.localeCompare(b.key));
    motion.stop();
    const fresh=[];
    for(const row of [...rows,...eventRows])for(const node of row.node.children){
      if(node.classList.contains('msg-progress'))continue;
      const content=['msg-player','msg-dm','msg-private','msg-roll'].some(c=>node.classList.contains(c))?saidText(node):node.textContent;
      // A fight record keeps its key when its story entry takes over from the early line: it arrived once.
      const key=(node.dataset.combatSequence&&ctx.snapshot.combat?'fight:'+ctx.snapshot.combat.id+':'+node.dataset.combatSequence:row.key)+':'+node.className+':'+content;
      // Words read live as they were said are no news when their record comes.
      if(!row.key.startsWith('word:')&&node.classList.contains('msg-player')&&spoken.has(content))seenMessages.add(key);
      if(live&&!first&&!prepend&&!seenMessages.has(key)&&(since===null||row.order>since)){motion(node);fresh.push(node);if(reveal&&['msg-narrative','msg-private'].some(c=>node.classList.contains(c))&&!reducedMotion())reveal.add(key);}
      seenMessages.add(key);
      reveal?.attach(key,node);
    }
    list.replaceChildren(...rows.map(row=>row.node));
    if(eventList){
      const end=eventsPinned;
      eventList.replaceChildren(...eventRows.map(row=>row.node));
      for(const line of eventList.querySelectorAll('.msg-brief'))if(line.fullText&&pop)pop.hover(line,()=>h('p',{},playerText(line.fullText)));
      if(end||first)eventList.scrollTop=eventList.scrollHeight;
    }
    if(fresh.length)onFresh(fresh);
    // Same minute, one clock: later lines of that minute leave the time column empty.
    let minute='';
    for(const node of list.querySelectorAll('.msg-time')){node.textContent=node.dataset.minute!==minute?node.dataset.clock:'';minute=node.dataset.minute;}
    if(!rows.length&&!activityError)list.append(emptyGuide());
    for(const node of list.querySelectorAll('.msg-combat-details'))if(node.dataset.entry===focusedCombat)node.focus({preventScroll:true});
    if(restoreFocus&&focused?.isConnected)focused.focus({preventScroll:true});
    status.textContent=activityError;
    older.hidden=oldestAfter===0||oldestAfter===null;
    const revealing=!first&&(atBottom||since!==null)&&!prepend?list.querySelector('.reveal-rest'):null;
    if(revealing){revealFollow=true;list.scrollTop=since===null?top:0;keepInView(revealing);}
    else if(first||since!==null||atBottom&&!prepend)list.scrollTop=list.scrollHeight;
    else{
      const replacement=[...list.children].find(node=>node.dataset.message===anchorKey);
      list.scrollTop=replacement&&anchorTop!=null?top+replacement.getBoundingClientRect().top-anchorTop
        :prepend?top+list.scrollHeight-height:top;
    }
  }
  // The fight's records the engine has settled that no story entry carries yet (the foes' turns while
  // the host is still writing them up): each shows in the events at once, one line per roll or blow,
  // and gives way to its story entry when that arrives.
  function unnarratedFight(){
    const combat=ctx.snapshot.combat;if(combat?.status!=='active')return [];
    const fight=(ctx.snapshot.fights||[]).find(f=>f.id===combat.id),told=new Set();
    for(const entry of entries.values())for(const item of activityResultItems(entry))
      if(item.entry&&(item.entry.presentation?.combatId===combat.id||fight&&fightOf([fight],entry.sequence)))told.add(item.entry.sequence);
    const last=Math.max(0,...told),units=nameUnits(combat.units);
    const nameFor=id=>units.get(id)?.name||memberFor(ctx.snapshot,id)?.character.name||id;
    const rows=[];let struck=false;
    for(const log of combat.log||[]){
      if(!(log.sequence>last)||log.presentation?.combatId&&log.presentation.combatId!==combat.id)continue;
      // While the map plays the fight back, a record shows once the board has reached it.
      if(Number.isFinite(ctx.replayThrough)&&log.sequence>ctx.replayThrough)continue;
      const repeats=struck&&log.kind==='damage';if(log.kind==='damage'||log.attack)struck=false;
      if(repeats||['combat.move','combat.end_turn','strike_wait'].includes(log.kind))continue;
      const roll=battleRollLine(log,{nameFor,die:dieMark});
      if(roll){roll.dataset.side=memberFor(ctx.snapshot,log.actorId)?'party':'foe';struck=log.attack?.damage>0;}
      const text=roll?null:combatEntryText(log);
      if(roll||text)rows.push({order:Infinity,key:'fight-log:'+combat.id+':'+log.sequence,node:h('div.msg-group',{'data-message':'fight-log:'+log.sequence},
        roll||h('p.msg-system.msg-fight',{'data-combat-sequence':String(log.sequence),'data-unit':log.actorId||null},text))});
    }
    return rows;
  }
  function updateProgress(value,{live=false}={}){
    if(isDisposed())return;
    if(!dm())for(const view of progressViews.values())view.close();
    for(const run of value)if(run.actionId&&run.succeeded)historyRuns.set(actionKey(run),run);
    runs=value;progressLive=live;draw({live});progressLive=false;
  }
  async function guarded(task){
    if(busy||isDisposed())return;busy=true;older.disabled=true;
    try{await task();}catch(error){if(!isDisposed()){activityError=error.message;status.textContent=activityError;}}
    finally{
      busy=false;if(!isDisposed()){
        older.disabled=false;
        if(pendingVersion){const version=pendingVersion,live=pendingLive;pendingVersion=0;pendingLive=true;void loadLatest(version,{live});}
      }
    }
  }
  const loadOlder=()=>guarded(async()=>{
    await loadWindow(Math.max(0,oldestAfter-WINDOW),oldestAfter);oldestAfter=Math.max(0,oldestAfter-WINDOW);
    if(isDisposed())return;activityError='';draw({prepend:true});
  });
  const loadLatest=(version,{live=true}={})=>{
    if(busy){pendingVersion=Math.max(pendingVersion,version);pendingLive&&=live;return Promise.resolve();}
    return guarded(async()=>{
    const first=oldestAfter===null;
    // A later event may finish/correct an older root, so refresh the loaded range too.
    // A fight's many records do not count against the first window: the story before it is read as well.
    let after=first?Math.max(0,version-WINDOW):oldestAfter;
    if(first)for(const fight of [...(ctx.snapshot.fights||[])].sort((a,b)=>b.from-a.from))
      if((fight.through??version)>after)after=Math.max(0,after-((fight.through??version)-Math.max(fight.from,after)));
    if(!first&&version<=newestThrough)return;
    await loadWindow(after,version);if(first)oldestAfter=after;newestThrough=version;
    if(isDisposed())return;
    const animate=live&&!activityError;activityError='';draw({first,live:animate});onLoaded(version);
    });
  };
  const element=h('div.story-column',{},h('div.story-older',{},older),list,status);
  element.addEventListener('dispose',()=>{list.dispatchEvent(new Event('dispose'));for(const view of progressViews.values())view.dispose();},{once:true});
  // Everything said that is not on record yet. Words the host is done with stay until the story has been read up to `version`.
  function setWords(value,version){
    const key=JSON.stringify(value);
    if(key===wordsKey||isDisposed())return;
    wordsKey=key;
    const kept=words.filter(w=>(w.gone==null||w.gone>newestThrough)&&!w.back&&!value.some(v=>v.id===w.id)).map(w=>({...w,state:'heard',gone:w.gone??version}));
    words=[...kept,...value];draw({live:true});
  }
  const takenBack=id=>{for(const w of words)if(w.id===id)w.back=true;};
  // The actions the host is still telling: this seat's own (actionId) and the teammates it is on (actors).
  function setTelling(value){
    const key=JSON.stringify(value);
    if(key===tellingKey||isDisposed())return;
    tellingKey=key;telling=value;draw({live:true});
  }
  // Show one fight's events (loading them if they are older than the window), or the story without fights.
  // `since`: what the story has told after that point is read out as news.
  function setFight(id,{since=null}={}){
    if(isDisposed())return;
    reveal?.finish();fightView=id;draw(since===null?{first:true}:{live:true,since});
    const fight=(ctx.snapshot.fights||[]).find(f=>f.id===id);
    if(fight&&oldestAfter!=null&&fight.from<oldestAfter)void guarded(async()=>{
      await loadWindow(fight.from,oldestAfter);oldestAfter=Math.min(oldestAfter,fight.from);
      if(!isDisposed()&&fightView===id)draw({first:true});
    });
  }
  // Whether the story has gone on past a fight that is over.
  function wentOn(id){
    const fights=ctx.snapshot.fights||[],through=fights.find(f=>f.id===id)?.through;
    return through==null?null:[...entries.values()].some(e=>e.sequence>through&&!fightOf(fights,e.sequence)&&(e.narrative?.trim()||e.privateParts?.length))?through:null;
  }
  // Space on the page shows narration being revealed whole; false when there is none.
  const finishReveal=()=>reveal?.finish()||false;
  return {element,events:eventList,loadLatest,updateProgress,mounted,setWords,takenBack,setTelling,refreshShared:draw,loadedVersion:()=>newestThrough,finishReveal,setFight,wentOn,fight:()=>fightView};
}
// The fight on show in the story column. A fight that starts opens its tab. When it is over its last words stay up to be
// read, until the story goes on; then the story returns, with what is new read out.
export function createFightTab(feed){
  let shown=null,followed=null,leaving=null;
  return {
    get shown(){return shown;},
    show(id){leaving=null;shown=id;feed().setFight(id);},
    follow(active){
      if(active!==followed){leaving=active||shown!==followed?null:followed;followed=active;if(active){shown=active;feed().setFight(active);}}
      const since=leaving&&feed().wentOn(leaving);
      if(since){leaving=shown=null;feed().setFight(null,{since});}
    },
    reset(){shown=followed=leaving=null;}
  };
}

export async function renderStory(mount,ctx){
  let disposed=false,openedSheet=null,updateShare=null,tasks=null;const isDisposed=()=>disposed;
  mount.addEventListener('dispose',()=>{disposed=true;},{once:true});
  const snapshot=ctx.snapshot,dialogs=createDialogHost(mount);
  // Battle details follow the snapshot whose story has actually reached the feed.
  // Keep authority in ctx untouched for commands and permission checks.
  let combatSnapshot=snapshot;
  const combatContext={...ctx,get snapshot(){return combatSnapshot;}};
  // The room's pages, each a window over the table (its own title stands in the window's head).
  const pages={room:['邀请',body=>renderRoomSettings(body,ctx)],
    saves:['存档',body=>renderSaves(body,ctx)],campaign:['剧本',body=>renderCampaignPage(body,ctx)],
    maps:['地图图册',body=>renderMapsPage(body,ctx)]};
  function openPage(id){
    const [title,draw]=pages[id];
    dialogs.open({title,wide:id!=='room',render:({body})=>{body.classList.add('page-window');Promise.resolve(draw(body)).catch(error=>{if(!isDisposed())ctx.report(error);});}});
  }
  const combatReader=createCombatReader(mount,combatContext,{dialogs});
  // The host reads a player's character with the player's own sheet: rule text by id and the equipment catalog.
  const rulebook=createRulebook({auth:()=>{const c=ctx.connection();return {campaignId:c.campaignId,accessToken:c.accessToken,timelineId:ctx.snapshot?.timelineId??''};}});
  let catalog=null,catalogRead=false;
  function readCatalog(){
    if(catalogRead)return;catalogRead=true;
    ctx.read('build-catalog').then(value=>{catalog=value;if(openedSheet)openedSheet.signature='';updateSheet();}).catch(()=>{catalogRead=false;});
  }
  function updateSheet(){
    if(isDisposed()||!openedSheet||openedSheet.isDisposed())return;
    readCatalog();
    const member=memberFor(ctx.snapshot,openedSheet.actorId);
    if(!member){openedSheet.close();openedSheet=null;return;}
    const character=member.character;
    const rulesKey=JSON.stringify([member.id,character.id,character.features,character.species,character.className,character.level,
      character.build?.speciesId,character.build?.selections,character.advancement,character.buildMechanics?.feats]);
    if(openedSheet.rulesKey!==rulesKey){
      openedSheet.rulesKey=rulesKey;openedSheet.rules=null;
      openedSheet.rulesRevision++;void readSheetRules(openedSheet,rulesKey);
    }
    const signature=JSON.stringify([character,ctx.snapshot.elapsedSeconds,openedSheet.rulesRevision,!!catalog]);
    if(signature===openedSheet.signature)return;
    const body=openedSheet.body,old=body.querySelector('.sheet-body');
    const section=old?.dataset.section||'overview',selection=old?.dataset.entry||'',sheetTop=old?.scrollTop||0;
    const focus=document.activeElement?.dataset,focusedEntry=focus?.sheetEntry,focusedTab=focus?.sheetTab;
    const readerTop=body.querySelector('.sheet-reader')?.scrollTop||0,listTop=body.querySelector('.sheet-entry-list')?.scrollTop||0,top=body.scrollTop;
    openedSheet.signature=signature;
    const actorId=openedSheet.actorId,name=character.name;
    const award=h('button.btn.btn-ghost.btn-sm',{type:'button',disabled:!character.build||character.level>=20,
      onclick:()=>dialogs.open({title:name+' · 成长',wide:false,render:renderAward(ctx,actorId)})},'成长');
    const adjust=h('button.btn.btn-ghost.btn-sm',{type:'button',
      onclick:()=>dialogs.open({title:name+' · 调整',wide:false,render:renderAdjust(ctx,actorId,catalog)})},'调整');
    const sheet=playerSheet(member.character,{elapsedSeconds:ctx.snapshot.elapsedSeconds,section,selection,rules:openedSheet.rules,catalog,rulebook});
    // The character's name and numbers head the window, where its title would be.
    openedSheet.head.replaceChildren(sheet.querySelector('.sheet-head'));
    // The host's own commands sit at the end of the tab row.
    sheet.querySelector('.sheet-tabs').append(h('span.sheet-host-actions',{},award,adjust));
    body.replaceChildren(sheet);
    body.querySelector('.sheet-reader').scrollTop=readerTop;body.querySelector('.sheet-entry-list').scrollTop=listTop;
    body.querySelector('.sheet-body').scrollTop=sheetTop;body.scrollTop=top;
    const target=[...body.querySelectorAll('button')].find(button=>focusedEntry?button.dataset.sheetEntry===focusedEntry:focusedTab&&button.dataset.sheetTab===focusedTab);
    target?.focus({preventScroll:true});
  }
  async function readSheetRules(state,key){
    const request=++state.rulesRequest;
    const characterId=memberFor(ctx.snapshot,state.actorId)?.character.id;
    const current=()=>!isDisposed()&&!state.isDisposed()&&openedSheet===state&&state.rulesKey===key&&state.rulesRequest===request;
    try{
      const rules=await ctx.read('character-references',{actorId:state.actorId});
      if(!current())return;
      if(!memberFor(ctx.snapshot,state.actorId)){state.close();return;}
      // Rule text follows the character's abilities (part of the key), so a reply for the same character is current.
      if(rules.actorId===state.actorId&&rules.characterId===characterId)state.rules=rules;
    }catch{/* Without rule text the sheet still shows every number. */}
    finally{if(current()){state.rulesRevision++;updateSheet();}}
  }
  function openCharacter(actorId){
    const member=memberFor(ctx.snapshot,actorId);if(!member||isDisposed())return;
    screen.detail.open({id:'member',title:member.character.name,render:state=>{openedSheet={...state,actorId,signature:'',rulesKey:null,rulesRequest:0,rulesRevision:0,rules:null};updateSheet();}});
  }
  const feed=createStoryFeed(ctx,{isDisposed,openCharacter,events:true,open:id=>openPage(id),openStory:ruling=>tasks?.openConsequence(ruling),onOpenFight:id=>showFight(id),
    correct:entry=>dialogs.open({title:'更正叙述',wide:false,render:renderCorrection(ctx,entry.sequence,entry.correction?.text||entry.narrative)}),sharePrivate:openSharePrivate,onLoaded:version=>{
    if(!isDisposed()&&ctx.snapshot.version===version){combatSnapshot=ctx.snapshot;combatReader?.update();}
  }});
  // 转述只在用户提交时写入：编辑中的文字不回传服务端，关窗即零写入。
  let quickSharing=false;
  async function openSharePrivate(part,quick=false){
    if(isDisposed()||quickSharing||ctx.hasPending?.()||ctx.snapshot?.archived||!part||!validPrivateSource(part.source)||actionBlockReason(ctx.snapshot))return;
    const source=part.source;
    if(quick){
      quickSharing=true;
      try{
        await ctx.submit('story-share',{requestId:newUuid(),source,quick:true});
        if(!isDisposed())feed.refreshShared({live:true});
      }catch(error){if(!isDisposed())ctx.report(error);}
      finally{quickSharing=false;}
      return;
    }
    dialogs.open({title:'转述给队友',wide:false,returnFocus:()=>[...feed.element.querySelectorAll('button[data-share-source]')].find(button=>button.dataset.shareSource===privateSourceKey(source)),
      render:({body,isDisposed:closed,close})=>{
        let sending=false;
        const textArea=h('textarea',{rows:5,maxLength:1024,'aria-label':'要转述的内容',placeholder:'用自己的话写下要让队友知道的内容。'});
        const counter=h('p.small.muted',{},'0 / 1024');
        const notice=h('p.small.muted',{},'只公开本次转述，保留原私人消息。');
        const submit=h('button.btn.btn-primary',{type:'submit',disabled:true},'转述给队友');
        function update(){
          counter.textContent=textArea.value.length+' / 1024';
          const blocked=actionBlockReason(ctx.snapshot);
          submit.disabled=sending||ctx.hasPending?.()||ctx.snapshot?.archived||!!blocked||!textArea.value.trim()||textArea.value.length>1024;
          textArea.disabled=sending||!!blocked;
          if(blocked)notice.textContent=blocked;
        }
        updateShare=update;
        body.addEventListener('dispose',()=>{if(updateShare===update)updateShare=null;},{once:true});
        textArea.addEventListener('input',update);
        const form=h('form',{},h('label.f',{},h('span',{},'要转述的内容'),textArea,counter),
          h('div.msg.msg-private',{},h('div.msg-c',{},...paragraphs(part.text,{lead:h('span.secret-tag',{},'原私人消息')}))),
          notice,h('div.btn-row',{},submit));
        form.onsubmit=async event=>{
          event.preventDefault();
          if(sending||closed()||ctx.hasPending?.()||ctx.snapshot?.archived)return;
          if(actionBlockReason(ctx.snapshot)){notice.textContent=actionBlockReason(ctx.snapshot);update();return;}
          const value=textArea.value.trim();
          if(!value){notice.textContent='请先写下要转述的内容。';textArea.focus();return;}
          if(value.length>1024){notice.textContent='最多 1024 字。';textArea.focus();return;}
          sending=true;update();notice.textContent='正在提交…';
          try{
            await ctx.submit('story-share',{requestId:newUuid(),source,text:value});
            if(!closed()){feed.refreshShared({live:true});close();}
          }catch(error){
            if(closed())return;
            sending=false;notice.textContent='';update();
            if(ctx.hasPending?.())submit.disabled=true;
            ctx.report(error);
          }
        };
        body.append(form);update();
        textArea.focus();
      }});
  }
  mount.addEventListener('mounted',feed.mounted,{once:true});
  const sync=h('div.story-sync');
  // The host window holds what only the host sees (the scene's secrets, units not yet shown).
  const side=h('aside.story-side',{'aria-label':'秘密'});
  const dmSidebar=createDmSidebar(mount,ctx,{dialogs});
  // A task opens in a window over the table like every other room page; its row stays marked while open.
  let taskKey='';
  const taskWindows={
    open({key='',title,render,returnFocus,onClose}){
      taskKey=key;
      dialogs.open({title,wide:false,returnFocus,onClose:()=>{if(taskKey===key)taskKey='';onClose?.();},render:({body,isDisposed,close})=>{
        const errorSlot=h('div.pane-alerts',{'aria-live':'polite'}),content=h('div'),foot=h('div.pane-foot');
        body.append(errorSlot,content,foot);
        const settle=()=>{foot.hidden=!foot.children.length;};settle();
        return Promise.resolve(render({body:content,foot,errorSlot,isDisposed,close})).then(settle);
      }});
    },
    currentKey:()=>taskKey
  };
  tasks=createHostTasks(ctx,{isDisposed,pane:taskWindows});
  side.append(dmSidebar.element);
  // The host's table is the players' game table (spec/frontend/visual-game.md): story, map, events and party
  // are floating windows, the host's own window holds what needs the host, and every page of the room
  // (invitation, saves, campaign, atlas, prompts, world record) opens as a window over the table.
  const none=()=>{};
  // The host moves the whole party from the places list; the engine walks the route.
  const travelTo=go=>{if(!ctx.busy?.())void ctx.submit('party/travel',{requestId:newUuid(),expectedVersion:ctx.snapshot.version,target:go.target});};
  const hostBody=h('div.pl-host');
  const screen=createScreen({feed:feed.element,events:feed.events,combat:h('div',{hidden:true}),
    onJournal:openWorld,onMap:open=>openMap(open),onTab:id=>showFight(id),onDisconnect:()=>{location.hash='#/campaigns';},face:id=>mapPane?.face(id)||null,portrait:id=>mapPane?.portrait(id)||null,onUnit:id=>mapPane.centreOn(id),onReport:showReport,
    details:[{id:'world',title:'世界',open:()=>openWorld()},{id:'report',title:'战报',open:showReport}],
    host:{body:[hostBody],onMember:id=>openCharacter(id,null),entries:[
      {label:'休整',title:'全队休整',icon:'moon',onClick:()=>dialogs.open({title:'全队休整',wide:false,render:renderPartyRest(ctx)})},
      {label:'邀请',title:'邀请',icon:'key',onClick:()=>openPage('room')},
      {label:'存档',title:'存档',icon:'hourglass',onClick:()=>openPage('saves')},
      {label:'剧本',title:'剧本',icon:'castle',onClick:()=>openPage('campaign')},
      {label:'图册',title:'地图图册',icon:'compass',onClick:()=>openPage('maps')}]}});
  const mapPane=createMapPane(screen.mapSlot,{read:ctx.read,placesSlot:screen.placesSlot,zoomSlot:screen.zoomSlot,table:screen.table,onMove:none,onTarget:none,onPick:none,onTravel:travelTo,members:()=>ctx.snapshot.party?.members||[],
    onMapless:screen.mapless,onArea:screen.units.area,onFaces:()=>renderTable()});
  function showReport(){openReport({open:view=>screen.detail.open({...view,id:'report'})},ctx.read,ctx.snapshot);}
  function openWorld(){screen.detail.open({id:'world',title:'世界',render:({body})=>renderWorld(body,ctx)});}
  function openMap(open=!screen.mapOpen){if(open&&screen.isMapless)return;screen.openMap(open);mapPane.reframe();}
  function renderTable(){
    if(isDisposed())return;
    const s=ctx.snapshot;void backdrop.show(s.sceneArt);
    screen.update({book:bookModel(s),chapter:chapterModel(s),party:partyModel(s,{exact:true}),goals:goalsModel(s),
      fights:{current:fightTab.shown,list:newestFights().map(f=>({id:f.id,label:f.title+' · '+fightStatus(f)}))},
      thinking:false,ask:'',status:'',notice:null,busy:false,who:whoModel(s,hostRuns),
      composer:{closed:'',quick:[],editable:false,canSend:false,needsText:false,word:'发送',placeholder:''}});
  }
  function onTableKey(event){
    if(document.querySelector('dialog[open]'))return;
    const typing=event.target instanceof HTMLInputElement||event.target instanceof HTMLTextAreaElement||event.target instanceof HTMLSelectElement;
    if(event.key==='Escape'&&screen.detail.at)screen.detail.close();
    else if(event.key==='Escape'&&screen.mapOpen)openMap(false);
    else if(!typing&&!event.ctrlKey&&!event.metaKey&&!event.altKey){
      const key=event.key.toLowerCase();
      if(key==='j'){event.preventDefault();screen.detail.at==='world'?screen.detail.close():openWorld();}else if(key==='m'){event.preventDefault();openMap();}
    }
  }
  // Without a map the scene's picture fills the map window, as on the player's.
  const backdrop=createBackdrop(ctx.read,{onChange:screen.pictured});
  screen.map.prepend?.(backdrop.element);
  document.addEventListener?.('keydown',onTableKey);
  mount.addEventListener('dispose',()=>{document.removeEventListener?.('keydown',onTableKey);screen.element.dispatchEvent(new Event('dispose'));},{once:true});
  let mapsVersion=-1;
  function updateStage(){
    if(isDisposed())return;
    const routes=(ctx.snapshot.map?.nodes||[]).filter(n=>n.canTravel&&n.state!=='current').map(n=>[n.id,{target:n.id,available:true,reason:''}]);
    mapPane.combat(combatView(ctx.snapshot));mapPane.travel(new Map(routes),ctx.snapshot.map);mapPane.sky(ctx.snapshot.scene);
    if(ctx.snapshot.version!==mapsVersion){
      mapsVersion=ctx.snapshot.version;
      Promise.resolve(ctx.read('maps')).then(library=>{if(!isDisposed())void mapPane.update(library);}).catch(()=>{});
    }
  }
  mount.addEventListener('dispose',()=>mapPane.dispose(),{once:true});void loadArt().then(()=>{if(!isDisposed()){mapPane.redraw();screen.redraw();renderTable();}});
  // The host's runs also say whose action is being answered and who must answer (the who line).
  let hostRuns=[];
  watchStoryProgress(feed.element,ctx,(value,options)=>{hostRuns=value;feed.updateProgress(value,options);renderTable();});
  for(const child of [feed.element,sync])mount.addEventListener('dispose',()=>child.dispatchEvent(new Event('dispose')),{once:true});
  const lifecycleBanner=h('section.story-notice',{'aria-label':'游戏状态',role:'status',hidden:true});
  function updateLifecycle(){
    const reason=actionBlockReason(ctx.snapshot),over=ctx.snapshot.lifecycle?.status==='game_over';
    lifecycleBanner.hidden=!reason;updateShare?.();
    lifecycleBanner.replaceChildren(...(reason?[h('div',{},h('strong',{},over?'全队阵亡':'角色无法行动'),over?null:h('p',{},reason))]:[]),
      ...(over?[h('button.btn.btn-primary',{type:'button',onclick:()=>openPage('saves')},'读档 / 重开')]:[]));
  }
  updateLifecycle();
  // The story and the fights are read apart in the story window's tabs.
  const fightTab=createFightTab(()=>feed);
  const newestFights=()=>[...(ctx.snapshot.fights||[])].reverse();
  function showFight(id){fightTab.show(id);renderTable();}
  function followFight(){
    const s=ctx.snapshot,active=s.combat?.status==='active'&&(s.fights||[]).some(f=>f.id===s.combat.id)?s.combat.id:null;
    fightTab.follow(active);
    renderTable();
  }
  followFight();
  hostBody.append(sync,lifecycleBanner,combatReader.element,tasks.element,side,h('p.pl-host-idle',{},'没有待处理的事'));
  mount.append(screen.element);
  // A room without an adventure yet starts at its setup.
  if(snapshot.content?.initialSetup===true)openPage('campaign');
  const connection=ctx.liveConnection?.();
  if(connection){
    const lifecycleKey=value=>JSON.stringify([value.lifecycle,actionBlockReason(value)]);
    let shown=snapshot.version,shownShared=latestSharedStory(snapshot),shownAcks=ctx.sharedAcknowledgements?.size||0,shownLifecycle=lifecycleKey(snapshot);
    watchDashboard(sync,connection,(value,{live=true}={})=>{
      if(value.id!==snapshot.id||isDisposed())return;
      followFight();updateStage();
      void dmSidebar.update();
      if(lifecycleKey(value)!==shownLifecycle){shownLifecycle=lifecycleKey(value);updateLifecycle();feed.refreshShared({live});}
      if(latestSharedStory(value)!==shownShared||(ctx.sharedAcknowledgements?.size||0)!==shownAcks){shownShared=latestSharedStory(value);shownAcks=ctx.sharedAcknowledgements?.size||0;feed.refreshShared({live});}
      if(value.version>feed.loadedVersion())void feed.loadLatest(value.version,{live});
      if(value.version>shown){shown=value.version;updateSheet();void tasks?.refresh();}
      else void tasks?.reloadErrors(); // Model HTTP errors may arrive without changing the game version.
    });
  }
  updateStage();renderTable();
  await Promise.all([feed.loadLatest(snapshot.version),tasks.refresh(),combatReader.load(),dmSidebar.load()]);
}
