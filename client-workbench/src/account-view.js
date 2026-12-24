import {h,pageHead,errorBox,field} from './dom.js';
import {createDialogHost} from './workspace-dialog.js';
import {d20} from './d20.js';

const passwordInput=label=>h('input',{type:'password',autocomplete:'new-password',required:true,minLength:8,maxLength:128,'aria-label':label});

export function renderLogin(mount,ctx){
  let disposed=false,busy=false;
  const username=h('input',{type:'text',autocomplete:'username',required:true,maxLength:64,'aria-label':'用户名'});
  const password=h('input',{type:'password',autocomplete:'current-password',required:true,maxLength:128,'aria-label':'密码'});
  const submit=h('button.btn.btn-primary',{type:'submit'},'登录');
  const message=h('div',{'aria-live':'polite'});
  const form=h('form',{'aria-label':'账户登录'},field('用户名',username),field('密码',password),h('div.btn-row',{},submit),message);
  mount.append(h('div.account-login',{},
    h('div.login-brand',{},h('span.seal',{'aria-hidden':'true'},d20()),h('div',{},h('h1',{},'DiceRealm'),h('p',{},'主持工作台'))),
    h('section.login-card',{},h('h2',{},'账户登录'),form),
    h('p.login-note',{},'玩家请在 ',h('a',{href:'/play/'},'玩家页'),' 登录。')));
  mount.addEventListener('dispose',()=>{disposed=true;password.value='';},{once:true});
  form.onsubmit=async event=>{
    event.preventDefault();if(busy||disposed)return;
    busy=true;submit.disabled=true;message.replaceChildren();
    try{await ctx.login(username.value.trim(),password.value);}
    catch(error){if(!disposed){message.append(errorBox(error.message));password.value='';password.focus();}}
    finally{busy=false;if(!disposed)submit.disabled=false;}
  };
}

export async function renderUsers(mount,ctx){
  let disposed=false,loading=false;
  mount.addEventListener('dispose',()=>{disposed=true;},{once:true});
    const api=ctx.accountApi(),dialogs=createDialogHost(mount),list=h('div'),message=h('div',{'aria-live':'polite'});
  const add=h('button.btn.btn-primary',{type:'button',onclick:()=>openUserForm(null)},'新建账号');
  mount.append(h('div.view',{},pageHead('玩家账号',add),message,list));
  async function load(){
    if(loading||disposed)return;
    loading=true;message.replaceChildren();
    try{
      const {users}=await api.users();if(disposed)return;
      // The admin is not a player; only a disabled account says so. Actions show on the row in use.
      const players=users.filter(user=>!user.isAdmin);
      list.replaceChildren(...(players.length?players.map(user=>{
        const toggle=h('button.btn.btn-sm',{type:'button',onclick:()=>setDisabled(user,toggle)},user.disabled?'恢复':'停用');
        return h('div.account-row',{'data-disabled':user.disabled?'true':null},h('b',{},user.username),h('span',{},user.disabled?'已停用':''),
          h('div.account-row-actions',{},h('button.btn.btn-sm',{type:'button',onclick:()=>openUserForm(user)},'重置密码'),toggle));
      }):[h('p.empty',{},'还没有玩家账号')]));
    }catch(error){if(!disposed){message.append(errorBox(error.message));if(error.status===401)ctx.report(error);}}
    finally{loading=false;}
  }
  async function setDisabled(user,button){
    if(disposed||button.disabled)return;
    button.disabled=true;message.replaceChildren();
    try{await api.setDisabled(user.id,!user.disabled);if(!disposed)await load();}
    catch(error){if(!disposed){message.append(errorBox(error.message));if(error.status===401)ctx.report(error);}}
    finally{if(!disposed)button.disabled=false;}
  }
  function openUserForm(user){
    dialogs.open({title:user?'重置 '+user.username+' 的密码':'新建玩家账号',wide:false,render:({body,isDisposed,close})=>{
      let busy=false;
      const username=h('input',{type:'text',required:true,maxLength:64,autocomplete:'off','aria-label':'新用户名'});
      const password=passwordInput(user?'新密码':'密码'),status=h('div',{'aria-live':'polite'});
      const submit=h('button.btn.btn-primary',{type:'submit'},user?'保存':'创建');
      const form=h('form',{'aria-label':user?'重置密码':'新建玩家账号'},...(!user?[field('用户名',username)]:[]),
        field(user?'新密码':'密码',password),h('div.btn-row',{},submit),status);
      body.append(form);body.addEventListener('dispose',()=>{password.value='';},{once:true});
      form.onsubmit=async event=>{
        event.preventDefault();if(busy||isDisposed())return;busy=true;submit.disabled=true;status.replaceChildren();
        try{
          if(user)await api.resetPassword(user.id,password.value);else await api.createUser(username.value.trim(),password.value);
          password.value='';if(isDisposed())return;
          close();if(!disposed)await load();
        }catch(error){if(!isDisposed()){status.append(errorBox(error.message));if(error.status===401)ctx.report(error);}}
        finally{busy=false;if(!isDisposed())submit.disabled=false;}
      };
    }});
  }
  await load();
}

export function renderAccountPassword(mount,ctx){
  let disposed=false,busy=false;
  const api=ctx.accountApi(),current=passwordInput('当前密码'),next=passwordInput('新密码');
  current.setAttribute('autocomplete','current-password');
  const message=h('div',{'aria-live':'polite'}),submit=h('button.btn.btn-primary',{type:'submit'},'保存');
  const form=h('form',{'aria-label':'修改本人密码'},field('当前密码',current),field('新密码',next),h('div.btn-row',{},submit),message);
  mount.append(h('div.view.narrow-view',{},pageHead('修改密码'),form));
  mount.addEventListener('dispose',()=>{disposed=true;current.value=next.value='';},{once:true});
  form.onsubmit=async event=>{
    event.preventDefault();if(busy||disposed)return;busy=true;submit.disabled=true;message.replaceChildren();
    try{await api.changePassword(current.value,next.value);if(!disposed)await ctx.passwordChanged();}
    catch(error){if(!disposed)message.append(errorBox(error.message));}
    finally{current.value=next.value='';busy=false;if(!disposed)submit.disabled=false;}
  };
}
