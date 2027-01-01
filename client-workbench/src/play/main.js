// Player page (/play/): one seat's adventure in the browser. The server owns every rule and result;
// this page reads the seat's snapshot and actions, shows them, and sends one durable request at a
// time. An unconfirmed request is only ever retried as-is (docs/adventure-sessions.md).
import {h} from '../dom.js';
import {createApi,newUuid,latestSharedStory} from '../api.js';
import {createPendingStore} from '../pending.js';
import {createFightColumn,createStoryFeed,isEventMessage} from '../story.js';
import {createDialogHost} from '../workspace-dialog.js';
import {renderWorld} from '../world.js';
import {same} from '../same.js';
import {createCharacterWindow} from './character.js';
import {openReport,fightBest} from './report.js';
import {createScreen} from './screen.js';
import {createCard} from './card.js';
import {memberLines} from './member-card.js';
import {actorLabel} from '../tasking.js';
import {createMapPane} from './map.js';
import {nameUnits} from './units.js';
import {createLive} from './live.js';
import {createBackdrop} from './backdrop.js';
import {combatView,respondModel,reviewEntries,offeredChoices,createCombatBar,unusedTurn,spellCard,groupPick,selfPick,onlySelf,aimedCard} from './combat.js';
import * as turn from './turn.js';
import {showEntrance} from './entrance.js';
import {loadArt,faceArt} from './art.js';
import {insist,unreached} from '../insist.js';
import {createRulebook} from './rulebook.js';
import {roomSession,lastRoom,rememberRoom,leaveRoom} from './join.js';
import {account as signedIn,logout,invitation} from './account.js';
import {installSounds,storySound,beckon,shimmer,play as sound} from './sfx.js';
import {createTips} from './tips.js';
import {lobbyModel} from './lobby.js';
import {bookModel,chapterModel,partyModel,goalsModel,noticeModel,examplesModel,seatsModel} from './model.js';
import {createAlerts,attention,news} from './alerts.js';
import {createBubbles} from './bubbles.js';
import {pressed} from './skip.js';
import {saidAloud} from '../story-dialogue.js';
import {createHands,WORDS} from './hands.js';
import {createHostControls} from './host.js';

// The version of the pages this one came with, in its own address (~…/); none when served from the source folder.
const PAGE=/\/~([0-9a-f]+)\//.exec(import.meta.url)?.[1]??'',RELOADED='dicerealm:page-version';
const outdated=page=>!!page&&!!PAGE&&page!==PAGE&&sessionStorage.getItem(RELOADED)!==page;
const TEAM_ROLL_WAIT=30000,RETRY_MS=2500,WRITING_MS=3000,QUEUED='入场写好后自动发出。',VOTED='队友表态后自动发出。';
const DRAWING='角色像正在画，好了会自动换上。';
// Offered outside a fight beside the composer; the button says what it does, so a click does it.
const QUICK=new Set(['rest.recover','character.death_save','character.recover_stable']);
// What the character window says after the server settled one of its commands.
const CHARACTER_DONE={equip:'装备已更新。',loadout:'装备已更新。',wear:'装备已更新。',unpack:'套装内容已放入背包。',
  attunement:'同调已更新。',prepare:'准备清单已更新。','rest-choice':'休息选择已记录。'};
const root=document.getElementById('play'),origin=location.origin,storage=localStorage,api=createApi();
const sleep=ms=>new Promise(resolve=>setTimeout(resolve,ms));
const readJson=key=>{try{return JSON.parse(storage.getItem(key)||'null');}catch{return null;}};

const showConnect=(message='')=>showEntrance(root,{api,storage,origin,start},message);

async function start(connection){
  let pending,snapshot;
  try{
    pending=await createPendingStore({storage,session:connection});
    snapshot=await insist(()=>api.request('snapshot',connection),{lost:unreached});
    rememberRoom(storage,connection.accountId,connection.campaignId);
  }catch(error){
    if(error.status===401){logout(storage);showConnect('登录已过期，请重新登录。');return;}
    // A room gone, left or no longer readable is forgotten; one not reached right now is tried again on refresh.
    if(error.status===404||error.status===403||error.code==='unsupported_save')leaveRoom(storage);
    showConnect(error.status===404?'这个房间已经不在了。可以加入别的房间。':error.status===403?'你已不在这个房间的队伍里。可以向房主要新的邀请。':error.code==='unsupported_save'?error.message:'暂时连不上这个房间。稍后刷新页面再试。');
    return;
  }
  play(connection,pending,snapshot);
}

function play(connection,pending,first){
  let movedOn='';
  let snapshot=first,alive=true,mode='unknown',ready=false,session=null,active=[],adventureNotice='正在读取本人行动…',othersActing=[],othersAsked=[],seats=[],hostTelling=false;
  // words: everything said at the table that is not on record yet; writing: teammates putting something into words now.
  // saying: this seat's own words on their way to the server.
  let words=[],writing=[],saying=null;
  const me=()=>snapshot.party?.selfActorId||'';
  // unheard: the last request never got through; it goes again by itself once the room answers.
  let unheard=false,readGeneration=0,sending=false,status='',offline=false,refreshing=null,library=null;
  // targeting: 'attack' or 'missile' (Magic Missile allocation, one missile per click on the map).
  // queued: words written while the entrance is generated, or while the others think over this seat's proposal; sent once that is done.
  let heldFor='',heldUntil=0,busyUntil=0,openingError='',autoAttempt='',sentText=null,targeting=null,picking=null,returnedFailure='',queued=false,writingAt=0;
  const seenRolls=new Set(),seenIntents=new Set(),seenWaits=new Set();let seenAsk='';
  const who=id=>actorLabel(snapshot,id);
  // A teammate's party move or rest this seat has not answered yet.
  const openAsk=()=>{const ask=snapshot?.partyAsk,me=snapshot?.party?.selfActorId;return ask?.consent?.some(v=>v.actorId===me&&v.answer==='')?{...ask,self:me}:null;};
  // The DM may ask again under the same intent with new choices (the shield after the armour): a new question.
  const intentKey=intent=>intent.id+'|'+(intent.options||[]).map(o=>o.label).join('|');
  let answeredIntent='';
  const draftKey='dicerealm.play.draft.'+pending.scope,stateKey='dicerealm.play.adventure.'+pending.scope,returnedKey='dicerealm.play.returned.'+pending.scope;
  const timeline=()=>snapshot.timelineId??'';
  const ctx={get snapshot(){return snapshot;},read:(endpoint,payload)=>api.request(endpoint,connection,payload,{timelineId:timeline()}),
    hasPending:()=>!!pendingRecord(),sharedAcknowledgements:new Set()};

  // New lines sound; a closed window they arrived in shows a dot on its toolbar button.
  function fresh(nodes){
    storySound(nodes);
    const lucky=nodes.flatMap(n=>n.matches?.('[data-natural]')?[n]:[...n.querySelectorAll?.('[data-natural]')||[]]).at(-1);
    if(lucky)screen.drama(Number(lucky.dataset.natural),lucky.dataset.who);
    alerts.show(nodes.filter(n=>n.classList.contains('msg-loot')).map(n=>({sign:'star',title:'收获',text:n.fullText||n.textContent,tone:'good',to:'items'})));
    if(nodes.some(isEventMessage))screen.windows.mark('events');
    if(nodes.some(node=>!isEventMessage(node))){screen.windows.mark('story');screen.detail.news();}
  }
  // The first page of the story has been read (until then the story window shows its skeleton).
  let feedLoaded=false;
  function newFeed(){return createStoryFeed(ctx,{isDisposed:()=>!alive,onFresh:fresh,apart:true,onTakeBack:takeBack,onTell:tellMate,player:true,onLoaded:()=>{feedLoaded=true;render();}});}
  const fightColumn=createFightColumn(()=>feed);
  // While the map plays a fight's new records back, the turn's choices wait for it to finish.
  // replayUnits: the battle's units as the board shows them during playback (the party window follows).
  let replaying=false,replayActive=null,replayUnits=null,replayRound=0;
  let feed=newFeed();
  // What the player set aside for their own next roll (snapshot.rollAids), sent with the action.
  const armed=new Set();
  const bar=createCombatBar({onGroup:pickGroup,onAid:id=>{armed.has(id)?armed.delete(id):armed.add(id);render();},onSkip:()=>map.skip()});
  const hostControls=createHostControls({api,connection,snapshot:()=>snapshot,seats:()=>seats,timeline,dialogs:{open:view=>dialogs.open(view),close:()=>dialogs.close()},
    refresh:async()=>{await refreshing;if(alive)await refresh().catch(()=>{});},report:error=>alerts.show([{sign:'star',title:error.message,tone:'bad'}])});
  const rulebook=createRulebook({auth:()=>({campaignId:connection.campaignId,accessToken:connection.accessToken,timelineId:timeline()})});
  const screen=createScreen({rulebook,feed:feed.element,events:feed.events,combat:bar.element,combatWord:bar.word,onSend:submit,onDraft:saveDraft,onNotice:noticeAction,onGiveUp:giveUp,onBegin:()=>submit(''),onReady:on=>void readyUp(on),
    onCharacter:()=>character.show(),onMember:id=>openMember(id),onJournal:()=>openJournal(),onMap:openMap,
    onQuick:act,onHost:hostControls,onWord:word=>signal({kind:'word',word}),onCall:to=>signal({kind:'call',to}),onSkip:skipPast,self:me,onHelp:(to,on)=>void hand({operation:'help',to,on}),onDrop:dropOnMate,onMapShown:()=>requestAnimationFrame(()=>{if(alive)render();}),onUnit:id=>map.centreOn(id),onHands:(button,pop)=>hands.menu(mate=>pop.menuAt(button,hands.forMate(mate))),onTab:id=>showFight(id),onDisconnect:disconnect,face:id=>map.face(id),portrait:id=>map.portrait(id),onDraw:drawPortrait,onReport:()=>report(),
    details:[{id:'character',title:'角色',key:'c',open:()=>character.show()},{id:'journal',title:'手记',key:'j',open:()=>openJournal()}]});
  const report=(fight='')=>openReport(read('report'),ctx.read,snapshot,{fight,face:id=>map.portrait(id)});
  // A fight that has ended is worth a card: a plate names its best hand, and the report opens on it.
  let watched='';
  async function tellFight(){
    const fights=snapshot.fights||[],on=fights.find(f=>f.status==='active');
    if(on)watched=on.id;
    const over=fights.find(f=>f.id===watched&&f.through&&f.status!=='active');
    if(!over||replaying)return;
    watched='';
    // Only one the party won: a lost one has no hand to praise.
    const best=over.status==='victory'&&await fightBest(ctx.read,snapshot,over).catch(()=>null);
    if(best&&alive)alerts.show([{sign:'star',title:'战斗高光',text:'MVP '+best.name+' · '+best.damage+' 点伤害',tone:'good',to:'report:'+over.id}]);
  }
  // What is read in detail has one window over the table (detail.js).
  function read(id){return {open:view=>screen.detail.open({...view,id})};}
  const backdrop=createBackdrop(ctx.read,{onChange:screen.pictured});screen.map.prepend(backdrop.element);
  const dialogs=createDialogHost(screen.element);
  let catalog=null;
  api.request('build-catalog',null).then(value=>{catalog=value;render();}).catch(()=>{});
  // A character command's result is the window's to show; once it closes, the story has it.
  let windowStatus='';
  const hands=createHands({snapshot:()=>snapshot,send:payload=>void hand(payload),portrait:id=>map.portrait(id)});
  const character=createCharacterWindow({hands,onClose:()=>{if(windowStatus&&status===windowStatus){status='';render();}windowStatus='';},dialogs:read('character'),rulebook,catalog:()=>catalog,read:ctx.read,snapshot:()=>snapshot,busy:()=>sending||!!pendingRecord(),status:()=>status,portrait:()=>map.portrait(snapshot.party?.selfActorId),
    send:(endpoint,payload)=>{if(snapshot.character)void command(endpoint,endpoint==='character-command'?{...payload,characterId:snapshot.character.id}:payload);}});
  const card=createCard(screen.cardSlot,{anchor:name=>[...bar.element.querySelectorAll('.pl-slot,.pl-act')].find(node=>node.getAttribute('aria-label')===name)||bar.element.querySelector('.pl-others:not([hidden])'),
    onRoll:use=>respondRoll('roll',use),onCancelRoll:()=>respondRoll('cancel'),
    onChoose:optionId=>respondIntent('choose',optionId),onCancelIntent:()=>respondIntent('cancel'),onAnswer:answerAsk,
    onSelect:selectSession,onAction:choose,
    onShow:()=>{if(!fighting())screen.windows.toggle('story',true);render();},onHide:()=>render()});
  const fighting=()=>snapshot?.combat?.status==='active';
  const unplayed=()=>fighting()&&map.unseen(snapshot.combat);
  // The map lies in its own window; opened big (M) that window has the whole screen.
  // A battle is framed above the action bar whether or not it is one's turn: hidden, its last height holds.
  const map=createMapPane(screen.mapSlot,{onCancel:()=>callOff(),read:ctx.read,placesSlot:screen.placesSlot,zoomSlot:screen.zoomSlot,table:screen.table,onSay:text=>submit(text),members:()=>snapshot?.party?.members||[],people:()=>[...snapshot?.world?.npcs||[],...snapshot?.world?.faces||[]],onArea:screen.units.area,onFaces:()=>render(),onNatural:(face,id)=>{const u=snapshot.combat?.units?.find(x=>x.id===id);screen.drama(face,nameUnits(snapshot.combat?.units).get(id)?.name||who(id),u?.team==='enemy');},onCue:shimmer,onPing:at=>signal({kind:'ping',...at}),onHand:hand=>live.tell(hand),names:id=>names([id]),
    // Everybody sees the same colour on the same hand: by where they sit at the table.
    seat:id=>Math.max(0,(snapshot.party?.members||[]).filter(m=>m.character&&!m.revoked).findIndex(m=>m.id===id)),onPlaying:(on,active,through,units,round)=>{replaying=on;bar.playing(on);replayActive=active||null;replayRound=on?round||0:0;ctx.replayThrough=on?through:null;replayUnits=on?units:null;if(!on)syncCard();render();feed.refreshShared();},hold:()=>card.falling,onMapless:screen.mapless,// The bar's room stays kept for it while others act: the field does not jump from turn to turn.
    inset:()=>screen.mapOpen||screen.railed?(bar.element.hidden?screen.mapOpen?0:screen.barRow():bar.element.offsetHeight+24):bar.element.hidden?screen.barRow():0,onMove:option=>act(option),onTarget:(id,options)=>targeting==='missile'?allocate(options[0]):!targeting&&!picking?takeUp():aim(options,picking?.aim?picking.label:'选择攻击方式'),onPick:pickCentre});
  const live=createLive({campaignId:connection.campaignId,accessToken:connection.accessToken,onHand:(id,hand)=>map.mate(id,hand)});
  // A first game's guide: what to type, the map, and a fight's attack and end of turn.
  const tips=createTips(storage,{onDone:()=>render()});screen.element.append(tips.element);
  const bubbles=createBubbles({onCall:to=>signal({kind:'call',to}),onSkip:skipPast,self:me,portrait:id=>{const at=map.tokenOf(id)||screen.faceOf(id);return at&&{...at,name:names([id])};},crowd:map.tokensShown,room:map.free,face:id=>map.portrait(id)?.cloneNode(true),onFind:id=>map.centreOn(id)});
  const alerts=createAlerts({say:bubbles.say,onOpen:to=>to.startsWith('report:')?report(to.slice(7)):to==='journal'?openJournal():to==='board'?openJournal('board'):to==='items'?character.show('items'):to==='character'?character.show('overview'):screen.windows.toggle('events',true),onBack:payload=>void hand(payload)});
  screen.element.append(alerts.element,bubbles.element);
  root.replaceChildren(screen.element);
  screen.input.value=storage.getItem(draftKey)||'';
  feed.mounted();void feed.loadLatest(snapshot.version,{live:false});
  document.addEventListener('keydown',onKey);

  // What teammates do among themselves goes past the host and past whatever else is under way (hands.js). One request is
  // asked again as it was when no answer came.
  async function hand(payload){
    const request={...payload,requestId:newUuid()};
    for(let again=true;;again=false){
      try{await api.request('party/hand',connection,request,{timelineId:timeline()});break;}
      catch(error){if(error.unconfirmed&&again)continue;if(alive)alerts.show([{sign:'gift',title:error.message,tone:'bad'}]);break;}
    }
    await refreshing;if(alive)await refresh().catch(()=>{});
  }
  // The table's own board (table-notes.js). A refusal is the board's to show.
  const watching=new Set();
  async function note(payload){
    try{await api.request('party/notes',connection,{requestId:newUuid(),...payload},{timelineId:timeline()});}
    finally{await refreshing;if(alive)await refresh().catch(()=>{});}
  }
  async function tellMate(source,to){
    try{await api.request('story-tell',connection,{requestId:newUuid(),source,to},{timelineId:timeline()});}
    catch(error){if(alive)alerts.show([{sign:'person',title:error.message,tone:'bad'}]);}
    await refreshing;if(alive)await refresh().catch(()=>{});
  }
  function dropOnMate(itemId,to,entry,pop){
    const item=snapshot.character?.inventory?.find(i=>i.id===itemId),mate=hands.mates().find(m=>m.id===to);if(!item||!mate)return;
    if(item.quantity>1)pop.menuAt(entry,hands.forDrop(item,mate));else hands.give(item,to);
  }
  // Signs across the table: each is shown once, for a few seconds, and nothing keeps it.
  const signs=new Set();
  const signal=payload=>void api.request('party/signal',connection,payload,{timelineId:timeline()}).catch(error=>{if(alive)alerts.show([{sign:'person',title:error.message,tone:'bad'}]);});
  // Going on without somebody: whoever runs the room says so and it is done, a player adds their voice.
  async function skipPast(ids){
    for(const actorId of ids)try{await api.request('party/skip',hostControls?{...connection,accessToken:connection.hostToken}:connection,{requestId:newUuid(),actorId},{timelineId:timeline()});}
    catch(error){if(alive&&error.code!=='nothing_to_skip')alerts.show([{sign:'person',title:error.message,tone:'bad'}]);}
    if(alive)await refresh();
  }
  // In a fight what a teammate calls out is heard from where they stand, once; what they do stays in the story.
  let heardWords=null;
  function hearWords(said){
    const known=heardWords;heardWords=new Set([...known||[],...said.map(w=>w.id)]);
    if(known&&snapshot.combat?.status==='active')for(const w of said)if(!known.has(w.id)&&w.actorId!==me())bubbles.say(w.actorId,saidAloud(w.text));
  }
  function showSigns(list){
    for(const s of list){
      if(signs.has(s.id))continue;signs.add(s.id);
      if(s.kind==='call'){if(s.to?.includes(me()))alerts.called(s.actorId,names([s.actorId]));continue;}
      if(s.kind==='ping')map.ping(s,names([s.actorId]));
      else bubbles.say(s.actorId,WORDS[s.word]||'');
      beckon();
    }
  }

  function pendingRecord(){
    try{return pending.read();}
    catch(error){status=error.message;return {endpoint:'',payloadJson:'{}',corrupt:true};}
  }
  // Words put in the input for the player to send or change (a place button, an example).
  function say(text){screen.input.value=text;saveDraft(text);screen.input.dispatchEvent(new Event('input'));screen.input.focus();}
  function saveDraft(text){
    try{storage.setItem(draftKey,text);}catch{/* The text stays in the input. */}
    tellWriting(!!text.trim());
    // A message about the last attempt is stale once the player writes again.
    if(status&&!sending&&status!==QUEUED&&status!==VOTED){status='';render();}
  }
  const turnState=()=>({snapshot,mode,ready,session,active});
  const recovery=()=>turn.canContinue(session,snapshot)&&(!turn.canAutoContinue(session,snapshot)||autoAttempt===turn.autoContinueKey(session,snapshot)&&!sending&&!pendingRecord());

  // Teammates whose action the host is on now, and those answering its question (from the adventure board), by name.
  const names=ids=>ids.map(id=>snapshot.party?.members?.find(m=>m.id===id)?.character?.name).filter(Boolean).join('、');
  const joined=()=>othersActing.length>0&&words.some(w=>w.actorId===me()&&w.state==='heard');
  // Said once when the table comes to wait on this seat; what changed is told once the map has played it.
  let told=first;
  function tellNews(){
    if(replaying)return;
    alerts.show(news(told,snapshot));told=snapshot;void tellFight();
  }
  // The table sees who is putting something into words; it is said again while the writing goes on, and taken back when it stops.
  function tellWriting(on){
    if(mode!=='business'||!ready||on===!!writingAt&&(!on||Date.now()-writingAt<WRITING_MS))return;
    writingAt=on?Date.now():0;
    void api.request('adventure-writing',connection,{writing:on},{timelineId:timeline()}).catch(()=>{});
  }
  function drawWords(){
    const mine=saying&&!words.some(w=>w.id===saying.id)?[saying]:[];
    feed.setWords([...words,...mine].map(w=>({...w,own:w.actorId===me()})),snapshot.version);
  }
  // Words the host has not got to yet can be taken back; they return to the box.
  function takeBack(word){
    if(sending||pendingRecord())return;
    feed.takenBack(word.id);
    if(!screen.input.value.trim()){screen.input.value=word.text;saveDraft(word.text);screen.input.dispatchEvent(new Event('input'));}
    void command('adventure-stop',{sessionId:word.id});
  }
  // This seat's own proposal is with the others.
  const voting=()=>!!snapshot.pendingIntent?.consent?.length;
  const beginning=()=>turn.openingNeeded(snapshot)&&(sending||othersActing.length>0||session?.opening===true&&turn.blocksInput(session.phase));
  async function readyUp(on){
    try{await api.request('adventure-ready',connection,{ready:on},{timelineId:timeline()});status='';await refresh();}
    catch(error){if(alive){status=error.message;render();}}
  }
  // Whom the table waits on. In a fight those whose token is in sight think over their own heads; the strip has the rest.
  function tableWaits(){
    const list=seatsModel(seats,{self:me(),names:id=>names([id]),words,telling:hostTelling,away:id=>(snapshot.party?.members||[]).find(m=>m.id===id)?.online===false});
    // Whoever is away gets no bubble: the corner says so, for all this is waited for from.
    const shown=w=>snapshot.combat?.status==='active'&&!replaying&&!w.gone&&w.ids?.length&&w.ids.every(id=>map.tokenOf(id));
    bubbles.wait(list.filter(shown).flatMap(w=>w.ids.map(id=>({id,name:names([id]),owes:w.owes,since:w.since,skip:w.skip.filter(x=>x.id===id)}))));
    return list.filter(w=>!shown(w));
  }
  function render(){
    void backdrop.show(snapshot.sceneArt);
    if(!alive)return;
    // A fight that has just ended is still on at the table until the map has played its last blows.
    const ending=snapshot.combat?.status!=='active'&&map.unseen(snapshot.combat);
    const shown=ending||replayUnits&&snapshot.combat?{...snapshot,combat:{...snapshot.combat,...(ending?{status:'active'}:{}),units:replayUnits||snapshot.combat.units}}:snapshot;
    if(status===DRAWING)status={ready:'',failed:'角色像这次没画出来，点头像旁的按钮可以再试。',unknown:'角色像这次没画出来，点头像旁的按钮可以再试。'}[snapshot.character?.portrait?.status]??status;
    fightColumn.follow(shown.combat?.status==='active'&&(shown.fights||[]).some(f=>f.id===shown.combat.id)?shown.combat.id:null,{now:sending});
    const t=turnState(),record=pendingRecord(),closed=mode==='unset'?'主持还没有选剧本。':ending?'':turn.lifecycleNotice(snapshot,!!hostControls);
    // While the opening is being written, whoever began it, the first action can be written and queued behind it.
    const opening=turn.openingNeeded(snapshot),entering=beginning();
    const sendable=entering||voting()?!queued:!opening&&turn.canSend(t);
    // Unconscious, or held helpless in a fight, the character says and does nothing; its roll cards still work.
    const suffers=snapshot.character?.conditions||[],out=suffers.includes('Unconscious')?'昏迷中':snapshot.combat?.status==='active'&&['Paralyzed','Stunned','Petrified','Incapacitated'].some(x=>suffers.includes(x))?'动弹不得':'';
    const sessionNote=session?.sessionId!==movedOn&&['failed','unconfirmed'].includes(session?.phase)
      ?session.notice||session.outcome||(session.phase==='failed'?'主持没能处理这次行动，原话已放回输入框，可以再发一次。':''):'';
    drawWords();
    feed.setTelling({actionId:session?.actionId&&turn.blocksInput(session.phase)?session.actionId:'',actors:othersActing});
    screen.update({
      lobby:lobbyModel(snapshot),begins:turn.canStartOpening(t),book:bookModel(snapshot),chapter:{...chapterModel(shown),...(opening?{place:snapshot.opening.adventure||snapshot.name||''}:{}),telling:!!(session?.actionId&&turn.blocksInput(session.phase))||othersActing.length>0,...(replayRound&&shown.combat?.status==='active'?{round:replayRound}:{})},party:partyModel(shown).map(m=>replaying&&shown.combat?.status==='active'?{...m,current:m.id===replayActive}:m),goals:opening?[]:goalsModel(snapshot),
      thinking:sending||entering||['working','stopping'].includes(session?.phase)||joined(),who:tableWaits(),writing:writing.length?(names(writing)||'队友')+'正在输入':'',loading:!feedLoaded,stage:sending?'understand':session?.stage||'',
      // Until the seat's first own action: three things it could say, when it could say them now.
      examples:!tips.seen('acted')&&!opening&&!out&&turn.canSend(t)&&!sending&&!record&&session?.phase!=='needsAnswer'?examplesModel(snapshot):[],
      ask:session?.phase==='needsAnswer'?session.question||'':'',asked:othersAsked.map(q=>({name:q.table?'大家':names([q.actorId])||'队友',question:q.question})),
      status:status||adventureNotice||sessionNote||'',
      notice:shownNotice(noticeModel(t,{pending:!!record,sending,recovery:recovery(),ask:openAsk()})),busy:sending,
      composer:{closed,over:!ending&&turn.partyLost(snapshot),quick:shown.combat?.status==='active'||snapshot.pendingRoll?[]:offeredChoices(snapshot,a=>a.kind.startsWith('rest.')||QUICK.has(a.kind)),editable:(entering||!opening)&&!out,canSend:(entering||!sending&&!record)&&sendable&&!out,needsText:true,
        word:session?.phase==='needsAnswer'?'回答':'发送',
        placeholder:out&&!unplayed()?out:turn.canConfirmRoll(session,snapshot)&&snapshot.pendingRoll.available!==false?'':session?.phase==='needsAnswer'?'回答主持'
          :'写下你想做的事'}
    });
    // Combat buttons wait while anything else is open: a request, a roll or choice, or words the host has yet to settle.
    const view=combatView(snapshot),held=replaying||sending||!!record||!!snapshot.pendingRoll||!!snapshot.pendingIntent
      ||!turn.lifecycleAllowsActions(snapshot)||active.some(s=>s.phase==='working'&&!turn.telling(s));
    const wait=respondModel(snapshot),missiles=missileTargets(wait);
    // Missile allocation outlives each click's request; once nothing is left to place (or the wait
    // ends) it hands back to the response card, which then offers the cast.
    if(targeting==='missile'){if(!missiles.size&&!held){targeting=null;const next=respondCard();if(next)card.show(next);}}
    else if(!view?.mine||held){targeting=null;picking=null;}
    // Re-read the centres from the current list; a spell that is no longer offered ends the picking.
    else if(picking?.whole)picking=wholePick(view.groups.find(g=>g.kind===picking.kind));
    else if(picking)picking=reviewEntries(view.groups.find(g=>g.kind===picking.kind)?.options||[]).find(e=>e.pick&&e.label===picking.label)||null;
    // A spell aimed at one creature is picked like an attack: its targets are the creatures the server offers.
    const aimed=picking?.aim?new Map():null;
    for(const o of picking?.aim?picking.options:[])for(const id of o.aims)aimed.set(id,[...(aimed.get(id)||[]),o]);
    // What reaches only oneself is confirmed at one's own piece or by the same button again, a spell as much as Dodge.
    const own=onlySelf(picking,me());
    const aiming=own?{hint:'再点一次「'+picking.label+'」',verb:picking.label,name:picking.label,own:true,targets:aimed,foes:false}
      :aimed?{hint:'选择「'+(picking.name||picking.label)+'」的目标',verb:picking.whole?picking.label:'施放',name:picking.name||picking.label,targets:aimed,foes:false}
      :targeting==='attack'?{hint:'选择攻击目标',verb:'攻击',strike:true,targets:view.attacks,foes:true}
      :targeting==='missile'?{hint:(wait?.why||'')+' 点击目标分配一枚',verb:'分配一枚飞弹',targets:missiles,foes:false}:null;
    const aids=snapshot.rollAids||[];
    for(const id of armed)if(!aids.some(a=>a.id===id))armed.delete(id);
    // Down and dying there is one thing to do, and its card has it: the bar would only say it again.
    const dying=view?.groups.length>0&&view.groups.every(g=>g.kind==='combat.death_save')&&(!!card.view||!!snapshot.pendingRoll);
    bar.update(dying?null:view,{busy:held,targeting:targeting==='attack',picking:picking&&{kind:picking.kind,label:picking.name||picking.label,own},aids,armed});
    live.on(!!view&&(snapshot.party?.members||[]).filter(m=>m.character&&!m.revoked).length>1);
    map.combat(view,{busy:held,targeting:aiming,picking:picking?.aim?null:picking,
      ended:snapshot.combat?.status&&snapshot.combat.status!=='active'?snapshot.combat:null});
    // After the map has taken the new records: whoever falls in them is not announced before the blow is seen.
    tellNews();alerts.cut(offline);alerts.wait(!ready||replaying||sending||record?null:attention(t,{ask:openAsk()}));
    // Where the party can go is shown; going there is the host's, from the story.
    map.travel(new Map(offeredChoices(snapshot,a=>a.kind==='travel').map(o=>[o.target,o])),snapshot.map);
    character.update();
    map.sky(snapshot.scene);
    tips.update(card.view||document.querySelector('dialog[open]')?[]:[
      ['map',screen.isMapless||!screen.windows.state('map').open||fighting()||replaying||map.unseen(snapshot.combat)?null:screen.map,'这是地图：拖动平移，滚轮缩放，悬停地点看介绍；右键一处，可以标给队友看。按 M 收起。'],
      ['attack',snapshot.combat?.activeActorId===me()&&snapshot.combat.units.find(u=>u.id===me())?.actionAvailable?bar.element.querySelector('.pl-slot[data-kind="combat.attack"]'):null,'轮到你了：先点一个行动，再点目标；闪避、疾走这类再点一次。够不着时先在地图上点一格走过去。'],
      // Only once the action is spent, when ending the turn is what is left to do.
      ['end',snapshot.combat?.status==='active'&&snapshot.combat.activeActorId===me()&&!unusedTurn(combatView(snapshot)).length?bar.element.querySelector('.pl-act.is-end:not([aria-disabled="true"])'):null,'这一回合做完了，点「结束回合」交给下一位。']]);
  }
  function openMap(open=!screen.mapOpen){if(open&&screen.isMapless)return;screen.openMap(open);map.reframe();if(!tips.element.hidden)tips.place();}
  // Ask for one's own portrait (declined when joining, or failed); the party window shows it when drawn.
  async function drawPortrait({actorId,portraitId,failureId}){
    try{await api.request('character-portrait',connection,{actorId,requestId:newUuid(),expectedPortraitId:portraitId,retryFailureId:failureId},{timelineId:timeline()});status=DRAWING;}
    catch(error){status=error.message;}
    await refresh().catch(()=>{});render();
  }
  // A party member's portrait opens one's own character window; of a teammate, what anyone at the table can see.
  function openMember(id){
    if(id===snapshot.party?.selfActorId)return character.show('overview');
    const seen=partyModel(snapshot).find(m=>m.id===id);if(!seen)return;
    read('member').open({title:seen.name,render:({body})=>body.replaceChildren(h('div.pl-seen',{},h('div.pl-seen-face',{},map.portrait(id,true)||faceArt(seen.speciesId,seen.classId)),
      h('div.pl-seen-text',{},...memberLines(seen).slice(1))))});
  }
  // The seat's quests, people, places and clues: the workbench world record, read-only for a player.
  function openJournal(kind='quest'){
    const world={get snapshot(){return snapshot;},maps:()=>library?.maps||[],note:payload=>note(payload),watch:tell=>{watching.add(tell);return ()=>watching.delete(tell);},face:map.person,read:ctx.read,scope:pending.scope,hasPending:()=>!!pendingRecord(),
      refresh:()=>refresh(),report:error=>{status=error.message;render();}};
    read('journal').open({title:'手记',render:({body})=>renderWorld(body,world,kind)});
  }

  // GET only. A same-version snapshot can still carry newer action progress, so actions are always re-read.
  // The three reads go out together (one round trip online) and are applied in order.
  function refresh(){
    refreshing??=(async()=>{
      try{
        const settle=read=>read.then(value=>({value}),error=>({error}));
        const adventure=settle(api.request('adventure',connection)),maps=settle(api.request('maps',connection));
        const value=await api.request('snapshot',connection);
        if(!alive)return;
        // Heard again with nothing new to show: the notice still has to go.
        const back=offline;offline=false;
        if(!same(value,snapshot))apply(value);else if(back)render();
        await readAdventure(await adventure);
        readMaps(await maps);
        afterRead();
      }finally{refreshing=null;}
    })();
    return refreshing;
  }
  function apply(value){
    const rewound=(value.timelineId??'')!==timeline()||value.version<snapshot.version;
    const fighting=active=>active?.combat?.status==='active';
    if(!rewound&&!fighting(snapshot)&&fighting(value))sound('draw');
    const shared=latestSharedStory(snapshot);snapshot=value;if(rewound)told=value;
    if(rewound){
      // A load or restart replaces history: rebuild the feed rather than appending to the old one.
      const old=feed.element,oldEvents=feed.events;old.dispatchEvent(new Event('dispose'));
      feed=newFeed();old.replaceWith(feed.element);oldEvents.replaceWith(feed.events);feed.mounted();session=null;fightColumn.reset();
      void feed.loadLatest(snapshot.version,{live:false});
    }else{
      // Sharing private news moves no version: the story is drawn anew for it.
      if(latestSharedStory(value)!==shared)feed.refreshShared({live:true});
      feed.pictured();void feed.loadLatest(snapshot.version);
    }
    render();for(const tell of watching)tell();
  }
  async function readAdventure(read){
    const generation=++readGeneration,current=()=>alive&&generation===readGeneration;
    try{
      let board;
      try{if(read.error)throw read.error;board=read.value;}
      catch(error){
        // A room whose host has not enabled an adventure yet; the next update asks again.
        if(error.status===409&&error.code==='harness_campaign_required'){if(current()){mode='unset';ready=true;session=null;active=[];adventureNotice='';}return;}
        throw error;
      }
      if(!current())return;
      const list=board.sessions,saved=readJson(stateKey);
      const id=session?.sessionId??(saved?.timelineId===timeline()?saved.sessionId:'');
      let selected=list.find(s=>s.sessionId===id)||null,note='';
      // An ended action this page remembers is old news once the seat has acted since (from another page or device).
      const passed=!selected&&id&&board.latest&&board.latest!==id;
      if(passed)storage.removeItem(stateKey);
      // Words put back from a failed action go once the seat has acted since, unless the player changed them.
      const returned=readJson(returnedKey);
      if(returned&&board.latest&&board.latest!==returned.sessionId){
        if(screen.input.value===returned.text){screen.input.value='';saveDraft('');}
        storage.removeItem(returnedKey);
      }
      const said=board.words||[],waiting=!selected&&said.some(w=>w.id===id);
      if(!selected&&id&&!passed&&!waiting){
        try{selected=await api.request('adventure-session',connection,{sessionId:id});}
        // Words taken up together with a teammate's have no action of their own.
        catch(error){if(error.status!==404)throw error;storage.removeItem(stateKey);}
        if(!current())return;
      }
      // A run that failed took the player's words with it; they go back into an empty box once.
      if(selected?.phase==='failed'&&selected.actionText&&returnedFailure!==selected.sessionId){
        returnedFailure=selected.sessionId;
        if(!screen.input.value.trim()){
          screen.input.value=selected.actionText;saveDraft(selected.actionText);
          storage.setItem(returnedKey,JSON.stringify({sessionId:selected.sessionId,text:selected.actionText}));
        }
      }
      if(turn.needsBattleParent(selected,list)){
        const parent=list.find(s=>s.sessionId===selected.parentSessionId)||await api.request('adventure-session',connection,{sessionId:selected.parentSessionId});
        if(!current())return;
        if(turn.shouldFollowBattleParent(selected,parent))selected=parent;
      }
      selected=turn.selectBattleInput(selected,list);
      if(!selected&&list.length===1)selected=list[0];
      // What this seat said meanwhile is under way: that is the action to follow now.
      if(selected&&turn.isTerminal(selected.phase)){const next=list.filter(s=>turn.blocksInput(s.phase));if(next.length===1)selected=next[0];}
      if(!selected&&!list.length&&!note&&turn.openingNeeded(snapshot)&&openingError)note='开场没有写成：'+openingError;
      if(selected?.opening&&selected.phase==='unconfirmed'&&turn.openingNeeded(snapshot))
        note='开场写到一半断了，可以再开始一次。';
      if(selected&&saved?.sessionId!==selected.sessionId)storage.setItem(stateKey,JSON.stringify({timelineId:timeline(),sessionId:selected.sessionId}));
      mode='business';ready=true;session=selected;active=list;adventureNotice=note;othersActing=board.othersActing||[];othersAsked=board.othersAsked||[];
      for(const wish of pressed(seats,board.seats||[],me(),names))alerts.hurried(wish);
      seats=board.seats||[];
      hearWords(said);words=said;writing=board.writing||[];hostTelling=board.telling===true;showSigns(board.signals||[]);
    }catch{
      if(!current())return;
      ready=false;othersActing=[];othersAsked=[];seats=[];writing=[];hostTelling=false;adventureNotice='暂时连不上，稍后自动重试。';
    }
  }
  function readMaps(read){
    if(read.error)return;
    library=read.value;
    if(alive)void map.update(library);
  }
  // After every read: continue after an exact saved result once, offer consent.
  function afterRead(){
    if(!alive)return;
    const t=turnState(),record=pendingRecord();
    if(queued&&!sending&&!record&&!turn.openingNeeded(snapshot)&&turn.canSend(t)&&!turn.canConfirmRoll(session,snapshot)&&session?.phase!=='needsAnswer'){
      queued=false;if(status===QUEUED||status===VOTED)status='';
      if(turn.normalizeText(screen.input.value))submit(screen.input.value);else render();
    }else if(!sending&&!record&&mode==='business'&&ready&&turn.lifecycleAllowsActions(snapshot)&&!snapshot.archived&&turn.canAutoContinue(session,snapshot)){
      const key=turn.autoContinueKey(session,snapshot);
      const holding=autoAttempt!==key&&turn.teamStillRolls(session,snapshot,seats);
      if(holding&&heldFor!==key){heldFor=key;heldUntil=Date.now()+TEAM_ROLL_WAIT;setTimeout(()=>{if(alive)afterRead();},TEAM_ROLL_WAIT);}
      if(autoAttempt!==key&&Date.now()>=busyUntil&&(!holding||Date.now()>=heldUntil)){autoAttempt=key;void command('adventure-continue',{sessionId:session.sessionId});}
    }
    syncCard();render();
    // What the map had nothing to play for opens now; the rest once it has been seen (onPlaying).
    if(!replaying&&!card.view)syncCard();
  }
  // The death saves so far as the card shows them; the third success and the third failure end the count on the sheet.
  function deathCount(ch,before=null){
    const now=ch?.dying;
    if(now&&!now.stable)return [now.successes||0,now.failures||0];
    return !before?null:now?[3,before[1]]:(ch?.conditions||[]).includes('Dead')?[before[0],3]:before;
  }
  function rollCard(){
    const roll=snapshot.pendingRoll,stale=!roll.available||roll.version!==snapshot.version;
    return {kind:'roll',roll,ready:!stale&&turn.canConfirmRoll(session,snapshot),busy:sending||!!pendingRecord(),note:stale?roll.reason||'情况变了，这次投掷只能取消。':'',
      saves:roll.preview?.skill==='Death Saving Throw'?deathCount(snapshot.character):null};
  }
  function intentCard(){
    const intent=snapshot.pendingIntent,stale=!intent.available||intent.version!==snapshot.version;
    return {kind:'intent',intent,who,away:id=>snapshot.party?.members?.find(m=>m.id===id)?.online===false,canChoose:!stale&&turn.lifecycleAllowsActions(snapshot)&&turn.matchesConfirmation(session,snapshot,'intent',intent.id),
      busy:sending||!!pendingRecord(),note:stale?intent.reason||'情况变了，可以放弃后重新说。':''};
  }
  // The battle's wait for this seat; a roll or choice in progress comes first.
  function respondCard(){
    const wait=respondModel(snapshot);
    if(!wait?.options.length||snapshot.pendingRoll||snapshot.pendingIntent)return null;
    return {kind:'actions',respond:true,key:wait.key,title:wait.title,why:wait.why,throws:wait.throws,saves:wait.throws?deathCount(snapshot.character):null,options:respondOptions(wait),busy:sending||!!pendingRecord(),version:snapshot.version};
  }
  // Magic Missile's targets as the server offers them: "one/<unit id>" places one missile there.
  function missileTargets(wait){
    const targets=new Map();
    for(const o of wait?.options||[])if(o.kind==='combat.missile_allocate'&&o.target.startsWith('one/'))targets.set(o.target.slice(4),[o]);
    return targets;
  }
  // While missiles are left to place, the response card also offers placing them on the map.
  function respondOptions(wait){
    return missileTargets(wait).size?[{kind:'map.missile',target:'',label:'在地图上点选目标',pick:true,available:true,reason:'',
      details:{targetLabel:'每次点击分配一枚；分配完回到这张卡确认施放'}},...wait.options]:wait.options;
  }
  // Own consent and a battle's wait open once by themselves; afterwards only the notice bar reopens
  // them. A response card stays open through several edits (missile allocation) until the wait ends,
  // and follows the battle into the next wait for this seat (Shield passed, then a concentration save).
  function syncCard(){
    card.mount(fighting()?screen.cardDock:screen.cardSlot);
    const view=card.view,roll=snapshot.pendingRoll,intent=snapshot.pendingIntent,wait=respondModel(snapshot);
    // Something else to decide does not wait until the die has been read at leisure.
    if(card.landing&&(roll&&roll.id!==view?.roll?.id||intent||wait||openAsk()))card.hurry();
    if(view?.kind==='roll')roll?.id===view.roll.id?card.show(rollCard()):card.hide();
    else if(view?.kind==='intent')intent?.id===view.intent.id?card.show(intentCard()):card.hide();
    else if(view?.kind==='ask')openAsk()?.intentId===view.ask.intentId?card.show(askCard()):card.hide();
    else if(view?.kind==='sessions'&&session)card.hide();
    else if(view?.kind==='actions'&&view.respond){
      // While the narration of an edit runs the server lists no choices: keep the card, paused.
      const busy=sending||!!pendingRecord()||!wait?.options.length,same=wait?.key===view.key;
      if(!wait||roll||intent)card.hide();
      else if(!same||view.version!==snapshot.version||view.busy!==busy){
        seenWaits.add(wait.key);
        card.show({...view,key:wait.key,title:wait.title,why:wait.why,throws:wait.throws,options:wait.options.length||!same?respondOptions(wait):view.options,busy,version:snapshot.version});
      }
    }else if(['actions','spell'].includes(view?.kind)&&view.version!==snapshot.version)card.hide();
    // A fight's roll or answer is asked for once the map has shown the blow that calls for it.
    if(card.view||unplayed())return;
    // The table waits for this answer: what is being read gives way to it.
    const ask=next=>{screen.detail.close();card.show(next);};
    if(roll&&turn.canConfirmRoll(session,snapshot)&&!seenRolls.has(roll.id)){
      // A death save comes as a roll with its wait; cancelling the roll must not pop the wait up again.
      seenRolls.add(roll.id);if(wait)seenWaits.add(wait.key);ask(rollCard());
    }else if(intent&&turn.matchesConfirmation(session,snapshot,'intent',intent.id)&&!seenIntents.has(intentKey(intent))){seenIntents.add(intentKey(intent));ask(intentCard());}
    // One action can ask twice, for different things: each opens by itself.
    else if(openAsk()&&seenAsk!==openAsk().intentId+openAsk().label){seenAsk=openAsk().intentId+openAsk().label;ask(askCard());}
    else if(wait&&!seenWaits.has(wait.key)){const next=respondCard();if(next){seenWaits.add(wait.key);ask(next);}}
  }

  // Freeze identity and version once, keep the request durable, then send it.
  async function command(endpoint,payload,text=null,resent=false){
    if(pendingRecord()){status='上一请求尚未确认，请先点「重试」。';render();return;}
    const frozen=endpoint==='adventure-stop'?payload:{...payload,requestId:newUuid(),expectedVersion:snapshot.version};
    if(endpoint==='adventure-continue'&&frozen.text===undefined)frozen.text='';
    pending.capture(endpoint,frozen,{timelineId:timeline()});
    sentText=text;
    if(text!==null&&frozen.requestId){
      // Said is said: the words stand in the story at once and the box is free for the next.
      saying={id:frozen.requestId,actorId:me(),actionId:frozen.requestId,text,state:'heard'};
      if(turn.normalizeText(screen.input.value)===text){screen.input.value='';saveDraft('');}
      writingAt=0;
    }
    await send(resent);
  }
  async function send(resent=false){
    const record=pendingRecord();
    if(!record||record.corrupt||sending)return;
    const payload=JSON.parse(record.payloadJson);
    let again=false;
    sending=true;status=sentText!==null?'':'正在确认本次行动…';render();
    try{
      unheard=false;
      const data=await insist(()=>api.request(record.endpoint,connection,payload,{timelineId:record.timelineId??''}),{lost:error=>alive&&error.status===0});
      if(!alive)return;
      pending.complete();status='';sentText=null;
      // Acting on by hand, what became of the last words is behind the player.
      if(['actions/propose','character-command'].includes(record.endpoint)&&session&&turn.isTerminal(session.phase))movedOn=session.sessionId;
      const tookBack=record.endpoint==='adventure-stop'&&words.some(w=>w.id===data.sessionId);
      if(record.endpoint.startsWith('adventure-')&&!tookBack){
        // Words that wait for the host stand at the table; the action this seat already has under way stays the one shown.
        if(data.phase!=='queued')session=data;
        else if(session&&turn.isTerminal(session.phase))session=null;
        mode='business';ready=true;adventureNotice='';
        if(record.endpoint==='adventure-opening')openingError='';
        if(!session||session.sessionId===data.sessionId)storage.setItem(stateKey,JSON.stringify({timelineId:timeline(),sessionId:data.sessionId}));
      }
      if(record.endpoint==='rolls/respond'){
        const check=turn.thrownCheck(data.resolution,snapshot.party?.selfActorId);
        // The die lands on the card for a moment, then the result stays as a roll line in the events; its sound says how it went.
        const answered=card.view?.kind==='roll'&&card.view.roll.id===payload.rollId;
        if(answered)payload.decision==='roll'&&!data.replayed?card.land(check,card.view.saves&&deathCount(data.snapshot?.character,card.view.saves)):card.hide();if(payload.decision==='roll'&&check&&!data.replayed)sound(!check.hasDc?'dice':check.success===true?'success':check.success===false?'failure':'dice');
      }
      // A next question the answer led to may already be on the card: only the answered one closes.
      if(record.endpoint==='intents/respond'&&card.view?.kind==='intent'&&card.view.intent.id===payload.intentId&&intentKey(card.view.intent)===answeredIntent)card.hide();
      if(record.endpoint==='character-command'){status=windowStatus=CHARACTER_DONE[payload.operation]||data.resolution?.summary||'已完成。';character.settled(true);}
      if(record.endpoint==='character/advancement/apply'){status='已升到 '+data.snapshot.character.level+' 级。';character.settled(true);}
      if(data.replayed)status='已恢复原请求的结果，没有重复执行。';
      await refresh().catch(()=>{status='行动已送到，正在等最新进度。';});
      saying=null;
    }catch(error){
      if(!alive)return;
      if(error.unconfirmed||error.status===401){
        // The bar over the input says so, with its button.
        status='';unheard=error.status===0;
      }else{
        // An explicit rejection settles the original request; the draft stays for the player to decide.
        // Words that were not taken go back into the box, unless something else is being written there.
        if(sentText!==null&&!screen.input.value.trim()){screen.input.value=sentText;saveDraft(sentText);}
        if(saying)feed.takenBack(saying.id);
        pending.complete();sentText=null;saying=null;
        // The story was written up between the click and the server: the same choice is made again at once, while it stands.
        if(error.code==='stale_version'&&!resent&&['actions/propose','rolls/respond','character-command','character/advancement/apply'].includes(record.endpoint)){
          const level=snapshot.character?.level;await refresh().catch(()=>{});again=stands(record.endpoint,payload,level);return;}
        // An automatic continue the host was too busy for is tried again shortly, without a word to the player.
        if(record.endpoint==='adventure-continue'&&error.code==='harness_busy'){autoAttempt='';busyUntil=Date.now()+3000;setTimeout(()=>{if(alive)afterRead();},3000);status='';await refresh().catch(()=>{});return;}
        if(record.endpoint==='adventure-opening')openingError=error.message;
        if(['character-command','character/advancement/apply'].includes(record.endpoint))character.settled(false);
        status=error.code==='campaign_timeline_changed'?'主持读档或重开了，这句没有执行。':error.message;
        await refresh().catch(()=>{});
      }
    }finally{
      sending=false;
      if(again){const {requestId,expectedVersion,...rest}=payload;void command(record.endpoint,rest,null,true);}
      else afterRead();
    }
  }
  // Whether the same choice is still there to be made in the present state.
  function stands(endpoint,payload,level){
    if(!alive)return false;
    // The server weighs these against the character itself; only a level taken meanwhile would make them another matter.
    if(endpoint.startsWith('character'))return snapshot.character?.level===level;
    if(endpoint==='rolls/respond')return snapshot.pendingRoll?.id===payload.rollId&&snapshot.pendingRoll.available!==false;
    return [...(snapshot.availableActions||[]),...(snapshot.actionOptions||[])].some(o=>o.kind===payload.kind&&(o.target??'')===(payload.target??'')&&o.available!==false);
  }

  function submit(text){
    if(beginning()||voting()){
      if(turn.normalizeText(text)){queued=true;status=beginning()?QUEUED:VOTED;render();}
      return;
    }
    if(sending)return;
    const request=turn.composerRequest(turnState(),text);
    if(request instanceof Error){status=request.message;render();return;}
    if(request.endpoint==='adventure-act')tips.done('acted');
    void command(request.endpoint,request.payload,request.endpoint==='adventure-opening'?null:turn.normalizeText(text));
  }
  function respondRoll(decision,use=[]){
    const roll=snapshot.pendingRoll;if(!roll||sending)return;
    void command('rolls/respond',{rollId:roll.id,decision,...(use.length?{use}:{})});
  }
  function askCard(){return {kind:'ask',ask:openAsk(),who,busy:sending||!!pendingRecord()};}
  // A teammate's proposal, or this seat's own once nobody left to answer is at the table.
  function answerAsk(agree){const own=snapshot?.pendingIntent,id=openAsk()?.intentId||(own?.consent?own.id:'');if(id&&!sending)void command('intents/answer',{intentId:id,agree});}
  function respondIntent(decision,optionId=''){
    const intent=snapshot.pendingIntent;if(!intent||sending)return;
    answeredIntent=intentKey(intent);
    void command('intents/respond',{intentId:intent.id,decision,optionId,text:''});
  }
  // Combat choices are sent as their kind/target only; the server prices, rolls and resolves them.
  function act(option){
    if(!option?.available||sending)return;
    targeting=null;picking=null;
    if(option.kind==='combat.attack')tips.done('attack');if(option.kind==='combat.end_turn')tips.done('end');
    if(['actions','spell'].includes(card.view?.kind))card.view.respond?card.show({...card.view,busy:true}):card.hide();
    const use=[...armed];
    // A Luck Point goes with one roll; the others wait for a roll that fails.
    for(const aid of snapshot.rollAids||[])if(!aid.onFailure&&['combat.attack','combat.cast','combat.react'].includes(option.kind))armed.delete(aid.id);
    void command('actions/propose',{kind:option.kind,target:option.target,...(use.length?{use}:{})});
  }
  function review(title,options,anchor=''){card.show({kind:'actions',title,anchor,options:options.map(o=>({...o,self:o.details?.targetLabel===snapshot.character?.name})),busy:sending||!!pendingRecord(),version:snapshot.version});}
  const wholePick=group=>groupPick(group)||selfPick(group,me());
  // A foe pressed before anything was taken up: the attack is, and the next press on it strikes.
  function takeUp(){tips.done('attack');card.hide();targeting='attack';render();}
  function pickGroup(group){
    const held=picking,again=!!held&&held.kind===group.kind&&(held.whole||held.name===group.name);picking=null;
    if(card.view?.anchor===group.name)return card.hide();
    if(group.kind==='combat.attack'){tips.done('attack');targeting=targeting==='attack'?null:'attack';render();}
    // Ending the turn with an action or bonus action still usable asks once.
    else if(group.kind==='combat.end_turn'&&unusedTurn(combatView(snapshot)).length)
      card.show({kind:'actions',title:group.name,anchor:group.name,ask:'还有'+unusedTurn(combatView(snapshot)).join('和')+'没用',options:[{...group.options[0],label:'结束回合',details:null}],busy:sending||!!pendingRecord(),version:snapshot.version});
    // What one does by oneself is confirmed where the hand already is: the same button (or its key) again, or one's own piece.
    else if(again&&onlySelf(held,me()))aim(held.options,held.label);
    else if(wholePick(group)){targeting=null;card.hide();picking=again?null:wholePick(group);render();return onlySelf(picking,me());}
    else if(group.direct)act(group.options[0]);
    else{
      targeting=null;
      // A spell aimed at a creature or placed on the map goes straight to the map; the card comes after the pick.
      const entries=reviewEntries(group.options);
      if(group.spell&&entries.length===1&&entries[0].pick&&entries[0].available){choose(entries[0]);return;}
      // A spell's own choices read as one spell: what pays for it, then where it lands.
      if(group.spell&&!entries.some(e=>e.pick)){render();showSpell(group.name,entries,group.name);return;}
      render();review(group.name,entries,group.name);
    }
  }
  // A spell listed once for many centres is placed on the map; the chosen centre's card names
  // everyone it reaches (the server's consent card names only the centre).
  function choose(option){
    if(!option.pick)return act(option);
    if(!option.available||sending)return;
    card.hide();
    if(option.kind==='map.missile')targeting='missile';else picking=option;
    render();
  }
  // One missile per click; the card stays away until the allocation is done or Esc brings it back.
  function allocate(option){
    if(option?.available&&!sending)void command('actions/propose',{kind:option.kind,target:option.target});
  }
  // Every choice at the picked place: a spell's card then asks which slot pays.
  function pickCentre(options){
    const title=picking?.name||options[0].name||options[0].label;
    picking=null;render();
    if(options.length>1&&options[0].kind==='combat.cast')showSpell(title,options);else review(title,options);
  }
  function aim(options,title){
    const open=options.filter(o=>o.available);
    if(open.length===1)act(open[0]);
    else{picking=null;render();if(options[0]?.kind==='combat.cast')showSpell(options[0].name,options);else{const one=aimedCard(title,options);review(one.title,one.options);}}
  }
  function showSpell(name,options,anchor=''){card.show({...spellCard(name,options),anchor,busy:sending||!!pendingRecord(),version:snapshot.version});}
  async function selectSession(id){
    try{
      const value=await api.request('adventure-session',connection,{sessionId:id});
      if(!alive)return;
      session=value;storage.setItem(stateKey,JSON.stringify({timelineId:timeline(),sessionId:id}));card.hide();afterRead();
    }catch(error){status=error.message;render();}
  }
  // The bar points at a card; while that card is open it has nothing to add.
  function shownNotice(notice){
    const open=card.view?.kind,act=notice?.act;
    return open?act===open||act==='respond'&&open==='actions'?null:notice:unplayed()&&['roll','respond'].includes(act)?null:notice;
  }
  function giveUp(){if(session&&!sending)void command('adventure-stop',{sessionId:session.sessionId});}
  function noticeAction(){
    const notice=noticeModel(turnState(),{pending:!!pendingRecord(),sending,recovery:recovery(),ask:openAsk()});
    switch(notice?.act){
      case 'retry':void send();break;
      case 'roll':if(snapshot.pendingRoll)card.show(rollCard());break;
      case 'intent':if(snapshot.pendingIntent)card.show(intentCard());break;
      case 'ask':if(openAsk())card.show(askCard());break;
      case 'sessions':card.show({kind:'sessions',sessions:active});break;
      case 'continue':void command('adventure-continue',{sessionId:session.sessionId});break;
      case 'stop':giveUp();break;
      case 'respond':{const next=respondCard();if(next)card.show(next);break;}
      case 'cover':{const cover=(snapshot.availableActions||[]).find(a=>a.kind==='combat.cover'&&a.available!==false);if(cover)act({...cover,available:true});break;}
    }
  }
  // Nothing is aimed at any more; the missiles' card comes back.
  function callOff(){
    const back=targeting==='missile';targeting=null;picking=null;render();
    const next=back?respondCard():null;if(next)card.show(next);
  }
  function onKey(event){
    // An open dialog or the rebuild page owns the keyboard; the native dialog closes itself on Esc.
    if(document.querySelector('dialog[open],.pl-rebuild'))return;
    const typing=event.target instanceof HTMLInputElement||event.target instanceof HTMLTextAreaElement;
    if(event.key===' '&&!typing&&!(event.target instanceof HTMLButtonElement)&&(event.repeat||card.space()||feed.finishReveal()||map.skip()||!card.view&&bar.endTurn()))event.preventDefault();
    else if(event.key==='Escape'&&card.view&&!card.folded)card.fold();
    else if(event.key==='Escape'&&(targeting||picking))callOff();
    else if(event.key==='Escape'&&screen.mapOpen)openMap(false);
    else if(!typing&&!event.ctrlKey&&!event.metaKey&&!event.altKey){
      const key=event.key.toLowerCase();
      if(key==='c'||key==='i'){event.preventDefault();character.show(key==='i'?'inventory':undefined);}
      else if(key==='j'){event.preventDefault();openJournal();}
      else if(key==='m'){event.preventDefault();openMap();}
      else if(/^[1-9]$/.test(key)&&!card.view&&bar.press(Number(key)))event.preventDefault();
    }
  }
  function disconnect(){
    alive=false;document.removeEventListener('keydown',onKey);screen.element.dispatchEvent(new Event('dispose'));tips.element.dispatchEvent(new Event('dispose'));
    feed.element.dispatchEvent(new Event('dispose'));map.dispose();live.dispose();alerts.dispose();bubbles.dispose();
    leaveRoom(storage);showConnect();
  }

  // The server hands out newer pages than this one: it is loaded anew, once, when nobody is in the middle of anything on it.
  // The draft and a request under way are kept across it.
  const idle=()=>!sending&&!replaying&&!targeting&&!(document.activeElement===screen.input&&screen.input.value);
  render();
  void (async()=>{
    // The server answers as soon as anything in the room changes; then everything is read once.
    // A request left unconfirmed by an earlier visit waits for an explicit retry.
    let seen=0;
    while(alive){
      try{
        const {seen:next,page}=await api.request('changes',connection,{seen});
        if(alive&&outdated(page)&&idle()){sessionStorage.setItem(RELOADED,page);location.reload();return;}
        // After a failed read the room is read again even without a new change.
        if(alive&&unheard)void send();
        if(!alive||next===seen&&!offline)continue;
        // Writes come in bursts (state, run, map); one short pause reads them together.
        await sleep(120);
        while(alive&&sending)await sleep(100);
        if(alive)await refresh();
        // Only a change that was read counts as seen; a failed read is tried again.
        seen=next;
      }catch(error){
        if(!alive)continue;
        if(error.status===401){status='登录已过期。已保留原请求与草稿，返回入口重新登录后继续。';offline=false;}
        else if(error.status===403){status='你已不在这个房间里。可以返回入口。';offline=false;}
        else offline=true;
        // Whatever went wrong, the page goes on listening for the room.
        console.error(error);
        try{render();}catch(failed){console.error(failed);}
        await sleep(RETRY_MS);
      }
    }
  })();
}

// Signed in and last playing a room on this browser: straight back into it, unless this visit is an
// invitation to a room, which the entrance opens.
installSounds();
const account=signedIn(storage),room=account&&!invitation(location)?lastRoom(storage,account.user.id):'';
loadArt().then(()=>{if(room)void start(roomSession(origin,account,room));else showConnect();});
