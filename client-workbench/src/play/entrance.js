// The page before a room is open: sign in with the account the admin made, then continue in one of
// your rooms or join another with its number and password. An invitation link (room number in the
// query, password in the fragment) skips the join form. Rooms are opened in the workbench, not here.
import {h} from '../dom.js';
import {icon} from '../icons.js';
import {openBuilder} from './builder.js';
import * as join from './join.js';
import * as accounts from './account.js';
import {createRulebook} from './rulebook.js';
import {art,hasArt} from './art.js';
import {d20} from '../d20.js';
import {insist,unreached} from '../insist.js';
import {buildName} from '../rule-labels.js';

export function showEntrance(root,{api,storage,origin,start},message=''){
  const invited=accounts.invitation(location);
  // The title screen: the column on the left changes with the step; the painted gate behind it (local art
  // interface/gate, else a great d20) and the rising embers stay.
  const embers=h('div.en-embers',{'aria-hidden':'true'},...Array.from({length:14},()=>h('i')));
  const hero=h('div.en-hero',{'aria-hidden':'true'},hasArt('interface','gate')?h('img.en-gate',{src:'/art/interface/gate.png',alt:'',draggable:'false'}):d20(),embers);
  const show=(...children)=>root.replaceChildren(h('div.en',{},h('div.en-col',{},...children),hero));
  const back=to=>h('button.btn.btn-icon.en-back',{type:'button','aria-label':'返回',onclick:to},icon('arrow-left'));
  const head=(title,to)=>h('header.en-head',{},to?back(to):null,h('h1',{},title));
  const brand=()=>h('div.en-brand',{},h('h1',{},'骰境'),h('p',{},'DiceRealm'));
  const busy=text=>show(h('p.en-busy',{role:'status'},text));
  const onEnter=(inputs,action)=>inputs.forEach(input=>input.addEventListener('keydown',event=>{if(event.key==='Enter'&&!event.isComposing)action();}));
  const signedOut=text=>{accounts.logout(storage);signIn(text);};
  const leaveInvitation=()=>{if(invited)history.replaceState(null,'',location.pathname);};

  // ── signing in ──
  function signIn(text=''){
    const error=h('p.error',{role:'alert'},text);
    const username=h('input.input',{type:'text',autocomplete:'username'}),password=h('input.input',{type:'password',autocomplete:'current-password'});
    const button=h('button.btn.btn-primary.btn-block',{type:'button',onclick:go},'登录');
    async function go(){
      if(!username.value.trim()||!password.value){error.textContent='请输入用户名和密码。';return;}
      button.disabled=true;
      try{await accounts.login(storage,username.value.trim(),password.value);}
      catch(e){button.disabled=false;error.textContent=e.message;return;}
      enter();
    }
    onEnter([username,password],go);
    show(brand(),h('label.field',{},h('span',{},'用户名'),username),h('label.field',{},h('span',{},'密码'),password),error,button);
    username.focus();
  }

  // ── joining with a character ──
  async function submit(){
    const account=accounts.account(storage);
    if(!account)return signIn('登录已过期，请重新登录后重试加入。');
    busy('正在加入房间');
    try{
      const {session}=await join.sendJoin(api,storage,origin,account);
      leaveInvitation();
      await start(session);
    }catch(e){
      if(e.code==='account_unauthorized')return signedOut('登录已过期，请重新登录后重试加入。');
      // A refusal says why and what to do; a lost answer is retried as the same join (no second seat).
      home(e.cleared?e.message:'网络中断，还不确定是否已经加入。点「重试」会重发同一次加入，不会多占席位。');
    }
  }
  // The room number and password are checked before building: a seated account goes straight in.
  async function enterRoom(roomNumber,password,leave,refused){
    const account=accounts.account(storage);
    if(!account)return signIn();
    busy('正在核对房间');
    let found;
    try{found=await api.request('room-check',{accessToken:account.accessToken},{roomNumber,password});}
    catch(e){if(e.code==='account_unauthorized')return signedOut('登录已过期，请重新登录。');return refused(e.message);}
    if(found.campaignId){leaveInvitation();return void start(join.roomSession(origin,account,found.campaignId));}
    void build(roomNumber,password,leave);
  }
  // Character creation is the full builder; closing it goes back where the player came from.
  async function build(roomNumber,password,leave){
    busy('正在准备建卡');
    let catalog;
    try{catalog=await api.request('build-catalog',null);}
    catch{home('暂时连不上服务器，建卡页没有打开。稍后再点一次「加入房间」。');return;}
    const evaluate=value=>api.request('build-evaluate',null,{build:value});
    const write=(value,prototype)=>api.request('build-persona',{accessToken:accounts.account(storage)?.accessToken},{build:value,prototype});
    const rulebook=createRulebook({auth:()=>({roomNumber,password})});
    const onSave=value=>{try{join.saveDraft(storage,value);}catch{/* The draft stays open in this page. */}};
    const onAdopt=(value,{portrait=true}={})=>{
      const account=accounts.account(storage);
      if(!account)return signIn('登录已过期，请重新登录。草稿已保留。');
      try{join.beginJoin(storage,account.user.id,roomNumber,password,value,portrait);}catch(e){home(e.message);return;}
      void submit();
    };
    root.replaceChildren();
    // The table sees that somebody is still making a character for as long as this page is open.
    const making=setInterval(()=>{const now=accounts.account(storage);if(builder.element.isConnected&&now)api.request('room-check',{accessToken:now.accessToken},{roomNumber,password}).catch(()=>{});else clearInterval(making);},25000);
    const builder=openBuilder(root,{catalog,saved:join.savedDraft(storage,catalog),evaluate,write,rulebook,onSave,onAdopt,onClose:leave});
  }

  // ── join a room ──
  function joinRoom(text='',number='',secret=''){
    const error=h('p.error',{role:'alert'},text);
    const room=h('input.input',{type:'text',inputmode:'numeric',maxlength:'8',autocomplete:'off',placeholder:'8 位数字',value:number});
    const password=h('input.input',{type:'password',autocomplete:'off',value:secret});
    const go=()=>{
      const number=room.value.trim();
      if(!join.validRoomNumber(number)){error.textContent='房间号是 8 位数字。';return;}
      if(!password.value){error.textContent='请输入密码。';return;}
      void enterRoom(number,password.value,()=>joinRoom('',number),message=>joinRoom(message,number,password.value));
    };
    onEnter([room,password],go);
    show(head('加入房间',()=>home()),
      h('label.field',{},h('span',{},'房间号'),room),h('label.field',{},h('span',{},'密码'),password),error,
      h('button.btn.btn-primary.btn-block',{type:'button',onclick:go},'下一步'));
    (number?password:room).focus();
  }

  // ── home: your rooms ──
  async function home(text=''){
    const account=accounts.account(storage);
    if(!account)return signIn(text);
    const footer=h('footer.en-account',{},h('span',{},account.user.username),
      h('button',{type:'button',onclick:()=>{accounts.logout(storage);signIn();}},'退出'));
    let pending=null,error=text,rooms=[];
    try{pending=join.pendingJoin(storage,account.user.id);}catch(e){error=e.message;}
    busy('正在读取你的房间');
    try{rooms=(await insist(()=>accounts.accountApi(storage).campaigns(),{lost:unreached})).campaigns;}
    catch(e){if(e.status===401)return signedOut('登录已过期，请重新登录。');error=error||'暂时连不上服务器，你的房间列表没有读到。稍后刷新页面再试。';}
    show(brand(),h('p.error',{role:'alert'},error),
      pending?h('div.en-row.en-pending',{},
        h('span.en-row-text',{},h('b',{},pending.build.identity.name),h('small',{},'房间 '+pending.roomNumber+' · 上次加入没有收到结果')),
        h('button.btn.btn-primary.btn-sm',{type:'button',onclick:submit},'重试')):null,
      rooms.length?h('ul.en-seats',{},...rooms.map(room=>h('li.en-row',{},
        h('button.en-seat',{type:'button',onclick:()=>void start(join.roomSession(origin,account,room.id))},
          // Like a saved game: the character's class emblem, its name, then class and level and the room.
          room.characterClass?art('class',room.characterClass,buildName('class',room.characterClass)):h('span.en-avatar',{},icon('user')),
          h('span.en-row-text',{},h('b',{},room.character),
            h('small',{},[room.characterClass?buildName('class',room.characterClass)+(room.characterLevel?' '+room.characterLevel+' 级':''):'',room.name,room.archived?'已结束':''].filter(Boolean).join(' · '))),
          icon('chevron-right'))))):null,
      rooms.length||error?null:h('p.en-empty',{},'还没有加入任何房间。'),
      // Joining is the main thing to do until there is a room to go back to.
      h('button.btn.btn-block.en-join'+(rooms.length?'':'.btn-primary'),{type:'button',disabled:!!pending,onclick:()=>joinRoom()},icon('plus'),'加入房间'),footer);
  }

  // After signing in: an invitation goes straight to building a character, otherwise your rooms.
  function enter(text=''){
    const account=accounts.account(storage);
    if(!account)return signIn(text);
    if(invited&&!text)return void enterRoom(invited.roomNumber,invited.password,()=>{leaveInvitation();home();},message=>{leaveInvitation();joinRoom(message,invited.roomNumber,invited.password);});
    void home(text);
  }
  enter(message);
}
