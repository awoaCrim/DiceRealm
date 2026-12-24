// The player's sign-in on this browser. Accounts are made by the admin in the workbench; a player
// signs in once and then sees the rooms they have a seat in.
import {loadAccount,saveAccount,clearAccount,createAccountApi,PLAYER_ACCOUNT_KEY} from '../accounts.js';

export function account(storage){try{const value=loadAccount(storage,PLAYER_ACCOUNT_KEY);return value?.user.isAdmin?null:value;}catch{return null;}}
// Whoever runs the rooms plays from here too: a seat's sign-in for the game, their own kept for the host's controls.
export async function login(storage,username,password){
  const own=await createAccountApi().login(username,password);
  const seat=own.user.isAdmin?{...await createAccountApi({accessToken:own.accessToken}).playerSession(),hostToken:own.accessToken}:own;
  return saveAccount(storage,seat,PLAYER_ACCOUNT_KEY);
}
export const logout=storage=>clearAccount(storage,PLAYER_ACCOUNT_KEY);
export const accountApi=storage=>createAccountApi({accessToken:account(storage)?.accessToken||''});

// An invitation opened in this browser: the room number from the query and the password from the
// fragment, which browsers never send to the server.
export function invitation(location){
  const roomNumber=new URLSearchParams(location.search).get('room')||'';
  let password='';try{password=decodeURIComponent(location.hash.slice(1));}catch{/* Not an invitation. */}
  return /^\d{8}$/.test(roomNumber)&&password?{roomNumber,password}:null;
}
