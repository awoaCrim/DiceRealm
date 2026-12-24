// The invitation the admin passes on: the room number and its shared password. The server keeps only
// the password's hash, so the browser that set it is the one place it can be shown again.
const KEY='dicerealm.workbench.rooms.v1';

function rooms(storage){try{return JSON.parse(storage.getItem(KEY))||{};}catch{return {};}}
export const hosted=(storage,campaignId)=>rooms(storage)[campaignId]||null;
export function rememberHosted(storage,campaignId,room){
  storage.setItem(KEY,JSON.stringify({...rooms(storage),[campaignId]:{roomNumber:room.roomNumber,password:room.password}}));
}
export function forgetHosted(storage,campaignId){
  const all=rooms(storage);delete all[campaignId];storage.setItem(KEY,JSON.stringify(all));
}
// The player page reads the room number from the query and the password from the fragment, which
// browsers never send to the server.
export const inviteLink=(origin,room)=>origin+'/play/?room='+room.roomNumber+'#'+encodeURIComponent(room.password);
