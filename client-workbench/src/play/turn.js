// The player's own turn: which action is shown, what may be sent now, and when the client may
// continue on its own. Pure functions over the authoritative snapshot and the player's action board;
// the server decides every outcome. Ported from the Unity client (AdventureProtocol and
// PlayerInputPresentation) so both clients keep the same consent rules.

const UUID=/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
export const isSessionId=id=>typeof id==='string'&&UUID.test(id);
const terminal=new Set(['done','stopped','failed','unconfirmed']);
export const isTerminal=phase=>terminal.has(phase);
export const blocksInput=phase=>!isTerminal(phase)&&phase!=='delegated';
// In a fight, a session whose effects are settled and only being told: the player goes on meanwhile.
export const telling=session=>session?.telling===true&&session.phase==='working';
// What is this seat's own to settle first. While the host works on something, more can always be said: it is taken up after.
const holds=session=>['needsConfirmation','ready','blocked'].includes(session.phase);

// Typed text is sent as one line; the server sees what the player wrote, trimmed.
export const normalizeText=text=>String(text??'').replace(/[\n\r\t]/g,' ').trim();

// Lifecycle is the server's per-viewer projection, never an HP guess. Older servers omit it.
export const lifecycleAllowsActions=s=>s?.lifecycle==null||!!s.lifecycle.canAct&&s.lifecycle.status!=='game_over';

// Why nothing can be started now, or '' when the seat may act.
export const partyLost=s=>s?.lifecycle?.status==='game_over';
export function lifecycleNotice(s,host=false){
  if(!lifecycleAllowsActions(s))return partyLost(s)?host?'全队阵亡':'全队阵亡。等房主读档或重开。'
    :s.lifecycle.message||(s.archived?'这场冒险已经结束。':'现在不能行动。');
  return '';
}

export const openingNeeded=s=>s?.opening?.needed===true;

// A battle may hand the player's input to its own combat action; follow it only when unambiguous.
export function selectBattleInput(selected,active=[]){
  if(selected&&selected.phase!=='delegated'&&!isTerminal(selected.phase))return selected;
  const candidates=active.filter(s=>blocksInput(s.phase));
  if(candidates.length!==1||!candidates[0].battleSessionId)return selected;
  const battle=candidates[0].battleSessionId;
  if(selected)return selected.battleSessionId===battle?candidates[0]:selected;
  return active.every(s=>s.battleSessionId===battle)?candidates[0]:null;
}
export const shouldFollowBattleParent=(selected,parent)=>selected?.role==='combat'&&isTerminal(selected.phase)&&isSessionId(selected.parentSessionId)
  &&parent?.sessionId===selected.parentSessionId&&parent.role==='exploration'
  &&(parent.phase!=='delegated'||parent.battleSessionId!==selected.battleSessionId);
// After a finished battle action, the exploration action it belonged to is the one to show,
// unless another combat action of the same battle still waits for the player.
export const needsBattleParent=(selected,active=[])=>selected?.role==='combat'&&isTerminal(selected.phase)&&isSessionId(selected.parentSessionId)
  &&!active.some(s=>s.role==='combat'&&s.battleSessionId===selected.battleSessionId&&blocksInput(s.phase));

export function matchesConfirmation(session,snapshot,kind,waitId){
  if(session?.phase!=='needsConfirmation'||!session.confirmation||!waitId)return false;
  const wait=session.confirmation;
  if(kind==='roll'&&wait.kind==='ruling'&&snapshot?.pendingRoll?.id===waitId)
    // A DM-requested roll links to this ruling only through an exact public receipt.
    return (snapshot.pendingRulings||[]).some(r=>r?.id===wait.waitId&&r.status==='awaiting_roll')
      &&(snapshot.events||[]).some(e=>e?.resolution?.rulingId===wait.waitId&&e.resolution.rollId===waitId);
  if(wait.kind!==kind||wait.waitId!==waitId)return false;
  return kind==='roll'?snapshot?.pendingRoll?.id===waitId:kind==='intent'&&snapshot?.pendingIntent?.id===waitId;
}
// Whether the open roll request is this player's to consent to.
export function canConfirmRoll(session,snapshot){
  const id=snapshot?.pendingRoll?.id;
  if(!lifecycleAllowsActions(snapshot)||!id)return false;
  if(matchesConfirmation(session,snapshot,'roll',id)||snapshot.pendingRoll.standing)return true;
  // A group wait of the persistent battle is still confirmed only by its own ID. A seat whose own
  // last action has ended (a teammate started the fight) confirms it like a seat with none.
  const battle=snapshot.pendingRoll.battleSessionId;
  if(isSessionId(battle)&&(!session||isTerminal(session.phase)||session.battleSessionId===battle))return true;
  // Otherwise only a roll of a server choice this page proposed itself: a combat action, or the
  // recovery offered after a rest (a hit die), or a death save outside a fight.
  const actor=snapshot.party?.selfActorId??'player';
  return (snapshot.events||[]).some(e=>e?.kind==='roll.request'&&e.actorId===actor&&e.resolution?.rollId===id&&e.resolution.status==='awaiting_roll'
    &&!e.resolution.intentId&&/^(combat|rest|character)\./.test(String(e.origin?.requestedKind||'')));
}
export function canContinue(session,snapshot){
  if(!session||!snapshot||!lifecycleAllowsActions(snapshot))return false;
  if(session.phase==='ready')return true;
  if(session.phase!=='needsConfirmation'||!session.confirmation)return false;
  const wait=session.confirmation;
  // Continuing only checks the original result; it is never consent to a new wait.
  if(wait.kind==='roll')return snapshot.pendingRoll?.id!==wait.waitId;
  if(wait.kind==='intent')return snapshot.pendingIntent?.id!==wait.waitId;
  const ruling=(snapshot.pendingRulings||[]).find(r=>r?.id===wait.waitId);
  return wait.kind==='ruling'&&ruling?.status!=='pending'&&ruling?.status!=='awaiting_roll';
}
function continuationEvidence(session,snapshot){
  const wait=session?.confirmation;if(!wait)return null;
  const found=(snapshot?.events||[]).filter(e=>{
    const result=e?.resolution;if(!result)return false;
    if(wait.kind==='roll')return result.rollId===wait.waitId&&(result.check!=null||result.status==='resolved'||result.status==='cancelled');
    return wait.kind==='intent'&&result.intentId===wait.waitId&&['resolved','cancelled','awaiting_roll','needs_adjudication'].includes(result.status);
  }).sort((a,b)=>a.sequence-b.sequence);
  return found[found.length-1]||null;
}
// A vanished wait is not proof of completion: continue on its own only with an exact saved result.
export function canAutoContinue(session,snapshot){
  if(session?.phase!=='needsConfirmation'||!canContinue(session,snapshot))return false;
  const wait=session.confirmation;
  // The server says the roll is off (stabilised before the save was rolled): nothing is left but to close the action.
  if(wait.over)return true;
  if(wait.kind==='ruling')return (snapshot.pendingRulings||[]).some(r=>r?.id===wait.waitId&&r.status==='resolved');
  return continuationEvidence(session,snapshot)!=null;
}
// One's own roll is in, and teammates at the table still hold theirs for it: the story is told once, when all have fallen.
// The server shows a seat as done only while others owe the same check: a teammate rolling for something of their own is not waited for.
export const teamStillRolls=(session,snapshot,seats=[])=>session?.confirmation?.kind==='roll'
  &&seats.some(x=>x.actorId===snapshot.party?.selfActorId&&x.state==='roll'&&x.done)&&(snapshot.party?.members||[])
  .some(m=>m.id!==snapshot.party.selfActorId&&m.online!==false&&seats.some(x=>x.actorId===m.id&&x.state==='roll'&&!x.done));
// One automatic attempt per exact saved completion, not per snapshot change.
export function autoContinueKey(session,snapshot){
  if(!session)return '';
  const key=session.sessionId+'/'+session.confirmation?.kind+'/'+session.confirmation?.waitId;
  return session.confirmation?.kind==='intent'?key+'/'+(continuationEvidence(session,snapshot)?.sequence??0):key;
}


// turn = {snapshot, mode:'unknown'|'business'|'unset', ready, session, active}
export function canSend({snapshot,mode,ready,session,active=[]}){
  if(mode!=='business'||!ready||!lifecycleAllowsActions(snapshot))return false;
  if(active.some(s=>s.sessionId!==session?.sessionId&&holds(s)))return false;
  if(canConfirmRoll(session,snapshot)||session?.phase==='needsAnswer')return true;
  return (!session||!holds(session))&&!snapshot?.pendingRoll&&!snapshot?.pendingIntent;
}
export function canStartOpening({snapshot,mode,ready,session,active=[]}){
  return openingNeeded(snapshot)&&mode==='business'&&ready&&lifecycleAllowsActions(snapshot)&&snapshot.archived!==true
    &&!snapshot.pendingRoll&&!snapshot.pendingIntent&&(!session||isTerminal(session.phase))
    &&!active.some(s=>blocksInput(s.phase));
}

// The one request the composer would send for this text, or an Error saying why not.
// Returns {endpoint,payload} without requestId/version; the caller freezes those when it captures.
export function composerRequest(turn,text){
  if(openingNeeded(turn.snapshot))return canStartOpening(turn)?{endpoint:'adventure-opening',payload:{}}:new Error('现在还不能开始，稍等再试。');
  if(!canSend(turn))return new Error('先处理眼前的事，再说下一步。');
  const normalized=normalizeText(text);
  if(!normalized)return new Error('先写下你想做的事。');
  const {snapshot,session}=turn;
  if(canConfirmRoll(session,snapshot))return new Error('先投掷或取消这次投掷。');
  return session?.phase==='needsAnswer'
    ?{endpoint:'adventure-continue',payload:{sessionId:session.sessionId,text:normalized}}
    :{endpoint:'adventure-act',payload:{text:normalized}};
}

// The die this seat threw. A roll the table makes together (initiative) answers with the starter's check: this seat's own
// stands in the log under the same skill. Else its own check (a death or concentration save), else the save its spell forced
// (the target's die, the verdict read from the caster's side), else its own first attack.
export function thrownCheck(resolution,me){
  const log=resolution?.combatLog||[],told=resolution?.check;
  const own=log.find(e=>e.check&&e.actorId===me&&(!told||e.check.skill===told.skill))?.check;
  if(own||told)return own||told;
  const hit=log.find(e=>e.attack&&e.actorId===me)?.attack;
  if(hit)return {ability:'',skill:'Attack',testKind:'attack',rolls:hit.rolls,selected:hit.selected,modifier:hit.modifier,total:hit.total,dc:hit.armorClass,
    hasDc:true,success:hit.hit,mode:hit.mode,damage:hit.damage,graze:hit.graze};
  const save=log.find(e=>e.check?.testKind==='save'&&e.actorId!==me)?.check;
  return save&&{...save,against:true};
}
