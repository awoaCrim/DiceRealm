// Joining a room with a full build (docs/room-onboarding.md), signed in with the player's account. The
// join is written down before it is sent; until the server answers it definitively only that exact
// request is retried, so a lost answer never leaves the player with a second seat.
import {newUuid} from '../api.js';

const JOIN_KEY='dicerealm.play.join.v2',DRAFT_KEY='dicerealm.play.build.v1',ROOM_KEY='dicerealm.play.room.v1';
const parse=(storage,key)=>{const raw=storage.getItem(key);return raw?JSON.parse(raw):null;};

export const validRoomNumber=value=>/^\d{8}$/.test(value);

// ── the room being played ──
// A room session: the player's account token stands for their seat in that room.
export const roomSession=(origin,account,campaignId)=>({baseUrl:origin,campaignId,accessToken:account.accessToken,accountId:account.user.id,...(account.hostToken?{hostToken:account.hostToken}:{})});
// The room this browser was last playing in, for the signed-in player; reopened on the next visit.
export function lastRoom(storage,userId){
  try{const value=parse(storage,ROOM_KEY);return value?.userId===userId&&typeof value.campaignId==='string'?value.campaignId:'';}catch{return '';}
}
export const rememberRoom=(storage,userId,campaignId)=>storage.setItem(ROOM_KEY,JSON.stringify({userId,campaignId}));
export const leaveRoom=storage=>storage.removeItem(ROOM_KEY);

// ── the build draft ──
export function savedDraft(storage,catalog){
  try{
    const value=parse(storage,DRAFT_KEY);
    // Rule data changed under the draft: its ids may no longer exist, so the builder starts over.
    return value?.build?.revision===catalog.revision&&Number.isInteger(value.step)?value:null;
  }catch{return null;}
}
export const saveDraft=(storage,value)=>storage.setItem(DRAFT_KEY,JSON.stringify(value));

// ── the pending join ──
// Only the signed-in player's own unconfirmed join; another account's stays untouched for them.
export function pendingJoin(storage,userId){
  let value;
  try{value=parse(storage,JOIN_KEY);}catch{throw new Error('未确认加入的本机记录损坏，已阻止新的加入。');}
  if(!value||value.userId!==userId)return null;
  if(!validRoomNumber(value.roomNumber)||typeof value.password!=='string'||typeof value.requestId!=='string'||!value.build?.identity)
    throw new Error('未确认加入的记录不完整，已阻止新的加入。');
  return value;
}
export function beginJoin(storage,userId,roomNumber,password,build,portrait=true){
  if(pendingJoin(storage,userId))throw new Error('上一次加入还没有确认，请先重试原请求。');
  const request={userId,roomNumber,password,requestId:newUuid(),build,portrait};
  storage.setItem(JOIN_KEY,JSON.stringify(request));
  return request;
}
// Sends the saved join. A definitive refusal (wrong room or password, a full party, a build the
// server rejects) clears it so the player can change and try again; a timeout, a lost answer, rate
// limiting, an expired sign-in or a server failure keeps it for an exact retry.
export async function sendJoin(api,storage,origin,account){
  const request=pendingJoin(storage,account.user.id);
  if(!request)throw new Error('没有待确认的加入请求。');
  const {userId,...payload}=request;
  try{
    const result=await api.request('room-join',{accessToken:account.accessToken},payload);
    storage.removeItem(JOIN_KEY);
    storage.removeItem(DRAFT_KEY);
    return {session:roomSession(origin,account,result.snapshot.id),snapshot:result.snapshot};
  }catch(error){
    if(error.status&&!error.unconfirmed&&error.status!==429&&error.code!=='account_unauthorized'){storage.removeItem(JOIN_KEY);error.cleared=true;}
    throw error;
  }
}
