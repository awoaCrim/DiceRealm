import {h} from './dom.js';
import {createPoller,isAway} from './poller.js';

// Read-only, one request at a time. A server out of reach is tried again by itself; a refusal waits for an explicit retry.
// A connection that can wait for changes reads only after one; otherwise it reads every delay.
export function watchDashboard(mount,connection,onSnapshot,{schedule=setTimeout,cancel=clearTimeout,delay=connection.changed?120:2500}={}){
  let resumed=false;
  const message=h('span'),retry=h('button.btn.btn-ghost',{type:'button',hidden:true,onclick:()=>poller.poll()},'重新连接看板');
  const status=h('div.dashboard-sync',{role:'status'},message,retry);mount.append(status);
  const poller=createPoller(mount,async alive=>{
    retry.disabled=true;
    try{
      if(connection.changed&&!await connection.changed())return alive();
      const value=await connection.snapshot();if(!alive())return false;
      if(value)onSnapshot(value,{live:!resumed});resumed=false;
      message.textContent='已同步';status.classList.remove('is-off');retry.hidden=true;return true;
    }catch(error){
      if(!alive())return false;
      resumed=true;status.classList.add('is-off');retry.hidden=isAway(error);
      message.textContent=isAway(error)?'连接中断，正在重试…':'实时同步已暂停：'+error.message;return isAway(error)&&'away';
    }
    finally{if(alive())retry.disabled=false;}
  },{schedule,cancel,delay});
  message.textContent='自动同步中';poller.later();
  return {poll:poller.poll};
}
