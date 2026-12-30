import {h,pageHead,kv,errorBox,copyButton} from './dom.js';
import {ruleName} from './rule-labels.js';
import {newUuid} from './api.js';
import {hosted,rememberHosted,inviteLink} from './room-invite.js';
import {difficultyChoice} from './difficulty.js';


// Players sign in with their accounts and join with the room number and this shared password;
// changing or closing it leaves existing seats alone.
export async function renderRoomSettings(mount,ctx){
  if(!ctx.snapshot.party?.isHost)return;
  const scope=ctx.scope,campaignId=ctx.connection?.()?.campaignId,storage=ctx.localStorage;
  let disposed=false,loading=false,submitting=false,metadata=null;
  const current=()=>!disposed&&ctx.scope===scope;
  const details=h('div.room-key'),status=h('div',{'aria-live':'polite'});
  const password=h('input',{type:'password',autocomplete:'new-password',required:true,minLength:8,maxLength:128,'aria-label':'新密码'});
  const enable=h('button.btn.btn-primary',{type:'submit','data-write':'true'},'开启加入');
  const disable=h('button.btn',{type:'button','data-write':'true',onclick:()=>configure(false)},'关闭加入');
  const fields=h('fieldset.plain-fieldset.room-join',{},h('label.f',{},h('span',{},'新密码'),password),h('div.btn-row',{},enable,disable));
  const number=value=>value?value.slice(0,4)+' '+value.slice(4):'—';
  const form=h('form',{'aria-label':'邀请玩家设置'},fields);
  form.onsubmit=event=>{event.preventDefault();void configure(true);};
  // The invitation is known only in a browser that set the password; the player page keeps the same record.
  const invite=h('div.room-invite');
  // Fights already laid out keep their foes; the next ones follow the new choice.
  const difficulty=h('div.room-difficulty');
  const set=(endpoint,payload)=>void command(endpoint,payload,'已保存').then(()=>{if(current())void ctx.read('room').then(room=>{metadata=room;draw();controls();});});
  function drawDifficulty(){
    difficulty.replaceChildren(difficultyChoice(metadata.difficulty,value=>set('difficulty',{difficulty:value})),
      // Off, a player aims by the look of things: an enemy's Armor Class cannot be worked back from the percentage.
      h('label.check',{},h('input',{type:'checkbox',checked:metadata.odds!==false,onchange:event=>set('odds',{odds:event.currentTarget.checked})}),h('span',{},'瞄准时显示命中率')));
  }
  // Revoking frees the seat; the character's record stays. The first click arms, the second sends.
  const revokeButton=member=>{
    const button=h('button.btn.btn-ghost.btn-sm.room-revoke',{type:'button','data-write':'true',onclick:()=>{
      if(button.dataset.armed!=='true'){button.dataset.armed='true';button.textContent='确认撤销';return;}
      void command('seats/revoke',{actorId:member.id},'已撤销');
    },onblur:()=>{button.dataset.armed='';button.textContent='撤销席位';}},'撤销席位');
    return button;
  };
  const archive=h('button.btn',{type:'button','data-write':'true',onclick:()=>{
    const archived=ctx.snapshot.archived===true;void command('archive',{archived:!archived},archived?'已恢复':'已归档');
  }});
  const roster=h('ul.room-members');
  function drawSeats(){
    const members=(ctx.snapshot.party?.members||[]).filter(member=>!member.revoked&&member.character&&member.id!==ctx.snapshot.party?.selfActorId);
    roster.hidden=!members.length;
    roster.replaceChildren(...members.map(member=>h('li',{},
      h('strong',{},member.character.name),h('span.small.muted',{},ruleName(member.character.className)+' '+member.character.level+' 级'),revokeButton(member))));
    archive.textContent=ctx.snapshot.archived===true?'恢复房间':'归档房间';
  }
  drawSeats();
  // One column: how to get in, who is in, and changing the way in.
  mount.append(h('div.view.room-page',{},pageHead('邀请'),details,invite,roster,form,difficulty,h('div.btn-row.room-archive',{},archive),status));
  mount.addEventListener('dispose',()=>{disposed=true;password.value='';},{once:true});
  function controls(){
    const blocked=loading||submitting||!metadata||!!ctx.hasPending?.();
    fields.disabled=blocked;
    for(const button of mount.querySelectorAll('.room-revoke,.room-archive button'))button.disabled=submitting||!!ctx.hasPending?.();
    password.disabled=ctx.snapshot.archived===true;
    for(const option of difficulty.querySelectorAll('input'))option.disabled=blocked||ctx.snapshot.archived===true;
    enable.disabled=blocked||ctx.snapshot.archived===true;
    disable.disabled=blocked||!metadata?.enabled;
    enable.dataset.disabledBase=String(enable.disabled);
    disable.dataset.disabledBase=String(disable.disabled);
  }
  function draw(){
    const known=metadata.enabled&&campaignId&&storage?hosted(storage,campaignId):null,shown=known?.roomNumber===metadata.roomNumber?known:null;
    details.replaceChildren(kv([['房间号',h('span.room-number',{},metadata.enabled?number(metadata.roomNumber):'已关闭加入')],
      shown?['密码',h('span.mono',{},shown.password)]:null].filter(Boolean)));
    drawDifficulty();
    // Opening is the step that matters; changing the password of an open room is the occasional one.
    enable.textContent=metadata.enabled?'更换密码':'开启加入';enable.classList.toggle('btn-primary',!metadata.enabled);disable.hidden=!metadata.enabled;
    invite.replaceChildren(...(shown?[copyButton('复制邀请链接',inviteLink(ctx.origin,shown),{primary:true})]:[]));
  }
  async function command(endpoint,payload,done){
    if(!current()||submitting||ctx.hasPending?.())return;
    submitting=true;controls();status.replaceChildren();
    try{await ctx.submit(endpoint,{requestId:newUuid(),expectedVersion:ctx.snapshot.version,...payload});if(current()){drawSeats();status.textContent=done;}}
    catch(error){if(current())status.replaceChildren(errorBox(error.message));}
    finally{submitting=false;if(current())controls();}
  }
  async function configure(enabled){
    if(!current()||submitting||loading||!metadata||ctx.hasPending?.())return;
    if(enabled&&ctx.snapshot.archived)return;
    const value=enabled?password.value:'';
    if(enabled&&(value.length<8||value.length>128||!value.trim()||/[\u0000-\u001f\u007f]/.test(value))){
      status.replaceChildren(errorBox('共享密码须为 8–128 个字符，不能全为空白或包含控制字符。'));return;
    }
    if(metadata.version!==ctx.snapshot.version){status.replaceChildren(errorBox('房间状态已变化，请点顶栏「刷新」后再设置。'));return;}
    const payload={requestId:newUuid(),expectedVersion:metadata.version,enabled,password:value};
    submitting=true;controls();status.replaceChildren();
    let accepted=false;
    try{
      await ctx.submit('room-config',payload);accepted=true;
      if(!current())return;
      password.value='';status.textContent=enabled?'已保存':'已关闭加入';
      await ctx.refresh();
      if(enabled&&campaignId&&storage){metadata=await ctx.read('room');if(!current())return;rememberHosted(storage,campaignId,{roomNumber:metadata.roomNumber,password:value});draw();}
    }catch(error){if(current())status.replaceChildren(errorBox((accepted?'设置已保存，但刷新失败：':'')+error.message));}
    finally{submitting=false;if(current())controls();}
  }
  loading=true;controls();status.textContent='正在读取房间…';
  try{metadata=await ctx.read('room');if(!current())return;draw();status.replaceChildren();}
  catch(error){if(current())status.replaceChildren(errorBox('房间读取失败：'+error.message));}
  finally{loading=false;if(current())controls();}
}
