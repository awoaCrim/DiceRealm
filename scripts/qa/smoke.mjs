// The floor under the player page: signs in, begins, rolls, uses the bag and the board, and starts a fight, on the test project's
// own rooms (isolated data, real Pi, fake model, nothing paid). It says whether these ways still work, not whether they look right:
// that is for a person in a real browser (README.md). No package is needed: Chrome speaks its protocol over Node's own WebSocket.
//   node scripts/qa/smoke.mjs [--no-build]      CHROME=/path/to/chrome to use another one
import {spawn,spawnSync} from 'node:child_process';
import {existsSync,mkdirSync,mkdtempSync,readFileSync,rmSync,writeFileSync} from 'node:fs';
import {join,dirname} from 'node:path';
import {fileURLToPath} from 'node:url';
import {tmpdir} from 'node:os';

const root=join(dirname(fileURLToPath(import.meta.url)),'../..'),work=mkdtempSync(join(tmpdir(),'dicerealm-smoke-')),shots=join(root,'artifacts/smoke');
const CHROME=[process.env.CHROME,'/Applications/Google Chrome.app/Contents/MacOS/Google Chrome','/usr/bin/google-chrome','/usr/bin/chromium','/usr/bin/chromium-browser'].find(p=>p&&existsSync(p));
if(!CHROME)throw new Error('没有找到 Chrome：用 CHROME=/path/to/chrome 指定。');
const sleep=ms=>new Promise(r=>setTimeout(r,ms)),children=[];
async function wait(what,test,ms=30000){
  const end=Date.now()+ms;let last;
  while(Date.now()<end){try{last=await test();if(last)return last;}catch(error){last=error;}await sleep(100);}
  throw new Error('等不到：'+what+(last instanceof Error?'（'+last.message+'）':''));
}

// ── the rooms ──
const DLL=join(work,'tests/DiceRealm.Tests.dll');
function build(){
  const out=process.argv.includes('--no-build')?null:spawnSync('dotnet',['build','tests/DiceRealm.Tests','-o',join(work,'tests'),'-v','q','--nologo'],{cwd:root,encoding:'utf8'});
  if(out?.status)throw new Error('构建失败\n'+out.stdout.split('\n').filter(l=>l.includes('error')).slice(0,8).join('\n'));
}
async function room(name,...args){
  const file=join(work,name+'.json'),run=existsSync(DLL)?[DLL]:['run','--no-build','--project','tests/DiceRealm.Tests','--'];
  let said='';const child=spawn('dotnet',[...run,args[0],file,...args.slice(1)],{cwd:root});children.push(child);
  for(const s of [child.stdout,child.stderr])s.on('data',d=>said=(said+d).slice(-6000));
  child.on('exit',code=>{child.ended=code;});
  await wait('测试房间 '+name,()=>{if(child.ended!==undefined)throw new Error(said);return existsSync(file)&&said.includes('ready');},90000).catch(e=>{throw new Error(e.message+'\n'+said);});
  return {...JSON.parse(readFileSync(file,'utf8')),stop:()=>writeFileSync(file+'.stop',''),said:()=>said};
}

// ── the browser ──
async function browser(){
  // Chrome's own sandbox does not start inside another one, as CI and coding agents run it; it opens nothing but the test rooms.
  const child=spawn(CHROME,['--headless=new','--no-sandbox','--disable-gpu','--remote-debugging-port=0','--user-data-dir='+join(work,'chrome'),'--no-first-run','--mute-audio','about:blank'],{stdio:['ignore','ignore','pipe']});children.push(child);
  let said='';child.stderr.on('data',d=>said+=d);
  const url=await wait('Chrome',()=>/ws:\/\/\S+/.exec(said)?.[0]);
  const ws=new WebSocket(url),waiting=new Map(),pages=new Map();let id=0,over=false;
  ws.onclose=()=>{over=true;for(const w of waiting.values())w.no(new Error('Chrome 自己退出了'));waiting.clear();};
  await new Promise((yes,no)=>{ws.onopen=yes;ws.onerror=()=>no(new Error('连不上 Chrome'));});
  ws.onmessage=({data})=>{
    const m=JSON.parse(data),w=waiting.get(m.id);
    if(w){waiting.delete(m.id);m.error?w.no(new Error(m.error.message)):w.yes(m.result);}
    else pages.get(m.sessionId)?.(m);
  };
  // An answer a page took with it when it left never comes.
  const call=(method,params={},sessionId)=>new Promise((yes,no)=>{
    if(over)return no(new Error('Chrome 自己退出了'));
    const n=++id,late=setTimeout(()=>{waiting.delete(n);no(new Error('Chrome 没有回答 '+method));},15000);
    waiting.set(n,{yes:v=>{clearTimeout(late);yes(v);},no:e=>{clearTimeout(late);no(e);}});ws.send(JSON.stringify({id:n,method,params,...(sessionId?{sessionId}:{})}));
  });
  // Each page has a storage of its own, as each player has a browser.
  async function page(address,[width,height]=[1440,900],finger=false){
    const {browserContextId}=await call('Target.createBrowserContext'),{targetId}=await call('Target.createTarget',{url:'about:blank',browserContextId});
    const {sessionId}=await call('Target.attachToTarget',{targetId,flatten:true}),send=(method,params)=>call(method,params,sessionId),wrong=[];
    pages.set(sessionId,m=>{
      if(m.method==='Runtime.exceptionThrown')wrong.push(m.params.exceptionDetails.exception?.description||m.params.exceptionDetails.text);
      if(m.method==='Runtime.consoleAPICalled'&&m.params.type==='error')wrong.push(m.params.args.map(a=>a.value??a.description).join(' '));
      // The page's own files; art that is not installed answers 404 and is allowed to.
      if(m.method==='Network.responseReceived'&&m.params.response.status>=(/\/(art|sfx)\//.test(m.params.response.url)?500:400)&&!self.refused?.test(m.params.response.status+' '+m.params.response.url))wrong.push(m.params.response.status+' '+m.params.response.url);
    });
    for(const domain of ['Runtime','Page','Network'])await send(domain+'.enable');
    await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:finger});
    if(finger)await send('Emulation.setTouchEmulationEnabled',{enabled:true,maxTouchPoints:5});
    const run=async(fn,...args)=>{
      const r=await send('Runtime.evaluate',{expression:'('+fn+')(...'+JSON.stringify(args)+')',awaitPromise:true,returnByValue:true});
      if(r.exceptionDetails)throw new Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);
      return r.result.value;
    };
    // What a person could press: on the page, in sight, not disabled, and nothing lying over it.
    const find=(selector,text)=>run((selector,text)=>{
      // Named exactly so, before those that only have the words in their name.
      const named=(n,whole)=>[n.getAttribute('aria-label')||'',n.textContent.trim()].some(word=>whole?word===text:word.includes(text)),all=[...document.querySelectorAll(selector)];
      for(const n of new Set([...all.filter(n=>named(n,true)),...all.filter(n=>named(n,false))])){
        if(n.disabled||n.getAttribute('aria-disabled')==='true'||n.closest('[aria-busy=true]'))continue;
        n.scrollIntoView({block:'nearest',inline:'nearest'});const b=n.getBoundingClientRect(),x=b.x+b.width/2,y=b.y+b.height/2,top=document.elementFromPoint(x,y);
        if(b.width&&b.height&&top&&(n.contains(top)||top.closest('label')?.contains(n)))return {x,y};
      }
      return null;
    },selector,text||'');
    const mouse=(type,at)=>send('Input.dispatchMouseEvent',{type,...at,button:'left',buttons:type==='mousePressed'?1:0,clickCount:1});
    const self={wrong,run,
      sees:(what,text,ms)=>wait('页面上的「'+text+'」'+(what==='body'?'':'（'+what+'）'),()=>run((what,text)=>[...document.querySelectorAll(what)].some(n=>n.getClientRects().length&&(n.innerText??n.textContent).includes(text)),what,text),ms),
      gone:(what,ms)=>wait(what+' 消失',()=>run(what=>![...document.querySelectorAll(what)].some(n=>n.getClientRects().length),what),ms),
      async press(selector,text,ms){
        const at=await wait('能按的「'+(text||selector)+'」',()=>find(selector,text),ms);
        await mouse('mouseMoved',at);await mouse('mousePressed',at);await mouse('mouseReleased',at);
      },
      async type(selector,text,nth=0){
        await wait('输入框 '+selector,()=>run((s,n)=>{const e=document.querySelectorAll(s)[n];if(!e||e.disabled)return false;e.focus();e.select?.();return document.activeElement===e;},selector,nth));
        await send('Input.insertText',{text});
      },
      // Fingers as they lie on the glass now, [x,y] each: more than before is one put down, fewer one lifted (the last), none all.
      touch:async(...at)=>{
        const down=self.down||0;self.down=at.length;
        await send('Input.dispatchTouchEvent',{type:!at.length?'touchEnd':at.length>down?'touchStart':'touchMove',touchPoints:at.map(([x,y],id)=>({x,y,id}))});await sleep(40);
      },
      key:async(key,code=key,keyCode=0)=>{for(const type of ['keyDown','keyUp'])await send('Input.dispatchKeyEvent',{type,key,code,windowsVirtualKeyCode:keyCode,...(type==='keyDown'&&key==='Enter'?{text:'\r'}:{})});},
      shot:async file=>writeFileSync(file,Buffer.from((await send('Page.captureScreenshot',{format:'png'})).data,'base64')),
      where:()=>run(()=>document.body.innerText.slice(0,1200))};
    await send('Page.navigate',{url:address});
    return self;
  }
  return {page,close:()=>ws.close()};
}
// First-time tips stand over what they speak of; a player reads them away.
const tips=async page=>{for(let i=0;i<4&&await page.run(()=>{const b=[...document.querySelectorAll('button')].find(b=>b.textContent.trim()==='知道了'&&b.getClientRects().length);b?.click();return !!b;});i++)await sleep(250);};

// ── what has to work ──
async function signIn(page,state,name){
  await page.type('input[autocomplete=username]',name);await page.type('input[type=password]',state.playerPassword);await page.press('button','登录');
}
const table=[
  ['进房','story',async(page,state)=>{
    await signIn(page,state,'milo');await page.press('.en-seat','米洛');await page.sees('.pl-lobby','米洛');
  }],
  ['开团','story',async page=>{
    // Somebody is not there: the button names them, and the next press begins.
    await page.press('.pl-lobby-act','开始跑团');await page.press('.pl-lobby-act','不等');
    await page.sees('body','码头上的灯一盏盏亮起',60000);await page.gone('.pl-lobby');
  }],
  ['行动和掷骰','story',async page=>{
    await tips(page);await page.type('.pl-input','我踏上湿滑的石阶');await page.press('.pl-send');
    await page.press('.pl-throw','',60000);await page.sees('body','踏稳湿滑的石阶',60000);await page.sees('body','卡着半截锈蚀的钥匙');
  }],
  ['正文里拿走的东西补记上','story',async page=>{
    // Told and not booked: the clerk reads the passage afterwards, and the pack has it without anybody asking.
    const pack=()=>page.run(async()=>{const {accessToken}=JSON.parse(localStorage['dicerealm.play.account.v1']),{campaignId}=JSON.parse(localStorage['dicerealm.play.room.v1']);
      return (await (await fetch('/api/v1/campaigns/'+campaignId,{headers:{Authorization:'Bearer '+accessToken}})).json()).character.inventory;});
    const rope=()=>wait('湿缆绳进了背包',async()=>(await pack()).find(i=>i.name==='湿缆绳'),30000);
    if((await rope()).quantity!==1)throw new Error('记了不止一次');
    await sleep(1500);if((await rope()).quantity!==1)throw new Error('又记了一次');
  }],
  ['背包和货车','story',async page=>{
    await tips(page);await page.press('button','角色');await page.press('button','背包');await page.press('.bag-place','货车');
    const counts=()=>page.run(()=>document.querySelector('dialog[open]').innerText);
    await page.press('.bag-cell,.inv-cell,[data-item]','');await page.press('button','拿走');
    await wait('铲子少了一把',async()=>/(^|\n)2(\n|$)/.test(await counts()));
    // And back again: it goes where it came from, counted as before.
    await page.press('.bag-place','背包');await page.press('[data-sheet-entry="item:shovel"]');await page.press('button','放进货车');
    await page.press('.bag-place','货车');await wait('铲子又是三把',async()=>/(^|\n)3(\n|$)/.test(await counts()));
  }],
  ['看板','story',async page=>{
    await page.press('button','手记');await page.press('button','看板');await page.press('button','写一条');
    await page.type('.board-form input','探路');await page.type('.board-form textarea','先熄灯，再过桥。');await page.press('.board-form button','保存');await page.sees('.board-note','先熄灯');
    await page.press('.board-act','拿掉');await page.gone('.board-note');await page.press('.board-undo button','撤销');await page.sees('.board-note','先熄灯');
    await page.key('Escape','Escape',27);await page.gone('dialog[open]');
  }],
  ['私信只到勾了的人手里','host',async(page,state,on)=>{
    const nora=await on('nora'),milo=await on('story');
    for(const p of [page,nora,milo]){await tips(p);await p.press('button','更多');await p.press('button','手记');await p.press('button','看板');}
    await page.press('button','发一份');await page.type('.board-form input','刚铎的密信');await page.type('.board-form textarea','别走大路。');
    const ready=()=>page.run(()=>![...document.querySelectorAll('.board-form button')].find(b=>b.textContent==='发出').disabled);
    await page.press('.board-form .check','米洛');await page.press('.board-form .check','诺拉');
    if(await ready())throw new Error('一个人都没勾，还能发出');
    await page.press('.board-form .check','诺拉');await page.press('.board-form button','发出');
    await nora.sees('.board-note','刚铎的密信');await sleep(800);
    const seen=await milo.run(async()=>{
      const {accessToken}=JSON.parse(localStorage['dicerealm.play.account.v1']),{campaignId}=JSON.parse(localStorage['dicerealm.play.room.v1']);
      return document.body.innerText+await (await fetch('/api/v1/campaigns/'+campaignId,{headers:{Authorization:'Bearer '+accessToken}})).text();
    });
    if(!seen.includes('先熄灯'))throw new Error('没读到米洛的看板');
    if(seen.includes('刚铎的密信')||seen.includes('别走大路'))throw new Error('没勾的人也收到了');
  }],
  ['两人同时改一条','nora',async(page,state,on)=>{
    const milo=await on('story');milo.refused=/^409 .*\/party\/notes$/;
    for(const p of [milo,page]){await p.press('.board-act','改');await p.sees('.board-form button','保存');}
    await page.type('.board-form textarea','先熄灯，再绕桥。');await page.press('.board-form button','保存');await page.sees('.board-note','再绕桥');
    await milo.type('.board-form textarea','先点灯。');await milo.press('.board-form button','保存');await milo.sees('.board-form .error-box','刚被别人改过');
    await milo.key('Escape','Escape',27);await milo.sees('.board-note','再绕桥');
    for(const p of [milo,page]){await p.key('Escape','Escape',27);await p.gone('dialog[open]');}
  }],
  ['队友有动静时升级的选择还在','host',async(page,state,on)=>{
    const milo=await on('story');
    // Whatever happens at the table is a newer state of the room, and must not cost a player what is half chosen.
    const award=(name,kind,value)=>page.run(async(name,kind,value)=>{
      const {accessToken}=JSON.parse(localStorage['dicerealm.play.account.v1']),{campaignId}=JSON.parse(localStorage['dicerealm.play.room.v1']),at='/api/v1/campaigns/'+campaignId,headers={Authorization:'Bearer '+accessToken,'Content-Type':'application/json'};
      const room=await (await fetch(at,{headers})).json(),actorId=room.party.members.find(m=>m.character.name===name).id;
      const r=await fetch(at+'/characters/advancement/award',{method:'POST',headers,body:JSON.stringify({requestId:crypto.randomUUID(),expectedVersion:room.version,actorId,kind,value,rationale:'冒烟'})});
      if(!r.ok)throw new Error(await r.text());
    },name,kind,value);
    await award('米洛','milestone',2);
    await milo.press('button','角色');await milo.press('dialog[open] button','成长');await milo.sees('dialog[open]','1 → 2 级');
    const picked=()=>milo.run(()=>[...document.querySelectorAll('.pco-option[aria-pressed=true]:not(:disabled)')].map(n=>n.textContent).join());
    for(const choice of ['野蛮人','战斧','匕首']){
      await milo.press('.pco-option[aria-pressed=false]',choice);await wait('选上'+choice,async()=>(await picked()).includes(choice));
      await award('诺拉','experience',1);await sleep(600);if(!(await picked()).includes(choice))throw new Error('选好的没了：'+choice+' → '+await picked());
    }
    await milo.press('.pco-commit button','确认升到 2 级',15000);await page.sees('body','升到 2 级（野蛮人）');await milo.sees('.sheet-head','野蛮人 1 级');await milo.sees('.sheet-entry .sheet-pill','新');await milo.shot(join(shots,'升级后.png'));
    await milo.key('Escape','Escape',27);await milo.gone('dialog[open]');
  }],
  ['新玩家凭房号进到建卡','newcomer',async(page,state)=>{
    await signIn(page,state,'newcomer');await page.press('button','加入房间');
    await page.type('.en input.input',state.roomNumber);await page.type('.en input.input',state.password,1);await page.press('button','下一步');
    await page.sees('.bd-card','战士');
  }],
  ['开战','fight',async page=>{
    await tips(page);await page.type('.pl-input','我向堤道守卫挑战');await page.press('.pl-send');await page.press('.pl-throw','',60000);
    await page.sees('.pl-turns','1',60000);
  }],
  ['战斗里的行动','fight',async page=>{
    await wait('轮到自己',()=>page.run(()=>!!document.querySelector('.pl-turn.is-me.is-current')),60000);await sleep(1500);await tips(page);
    // The same button twice does what one does to oneself. The piece stays the piece it was, and wears the new sign.
    await page.run(()=>{window.piece=document.querySelector('.pl-token[data-self=true]');});
    await page.press('.pl-combat button','闪避');await page.press('.pl-combat button','闪避');
    await wait('棋子原样留着，多了闪避的标记',()=>page.run(()=>window.piece.isConnected&&window.piece===document.querySelector('.pl-token[data-self=true]')&&!!window.piece.querySelector('.pl-token-signs .glyph')));
    await wait('闪避用掉了动作',()=>page.run(()=>[...document.querySelectorAll('.pl-combat button')].find(b=>(b.getAttribute('aria-label')||b.textContent).includes('闪避'))?.matches(':disabled,[aria-disabled=true]')));
    await tips(page);await page.press('.pl-combat button','结束');
    await wait('第 2 轮又到自己',()=>page.run(()=>document.querySelector('.pl-turn-round b')?.textContent==='2'&&!!document.querySelector('.pl-turn.is-me.is-current')),90000);
  }],
  ['重画不打断动画','fight',async page=>{
    const wrong=await page.run(async()=>{
      const url=performance.getEntriesByType('resource').map(r=>r.name).find(n=>n.includes('/play/keep.js'));if(!url)return '没找到 keep.js';
      const {createKeeper}=await import(url),layer=document.createElement('div');document.body.append(layer);const keeper=createKeeper(layer);
      const draw=(left,bar,signs)=>{
        const node=document.createElement('button'),face=document.createElement('i'),hp=document.createElement('b');hp.className='hp';node.className='piece';node.style.left=left;hp.style.width=bar;
        node.append(face,...signs?[Object.assign(document.createElement('b'),{className:'signs',textContent:signs})]:[],hp);return node;};
      const put=(...args)=>{const node=keeper.add('a',draw(...args));keeper.lay();return node;};
      try{
        const node=put('10px','100%',''),[face,hp]=node.children,run=face.animate([{opacity:1},{opacity:0}],5000);node.style.outline='1px solid';
        for(const [bar,signs] of [['50%','x'],['25%','xy'],['25%','']]){
          if(put('20px',bar,signs)!==node)return '棋子换了一个';
          if(node.firstChild!==face||face.getAnimations()[0]!==run||run.playState!=='running')return '脸上的动画断了';
          if(node.lastChild!==hp||hp.style.width!==bar||(node.querySelector('.signs')?.textContent||'')!==signs)return '血条或标记没跟上';
        }
        return node.style.left!=='20px'?'位置没跟上':!node.style.outline?'页面自己加的样式没了':'';
      }finally{layer.remove();}
    });
    if(wrong)throw new Error(wrong);
  }],
  ['两指缩放','finger',async page=>{
    await tips(page);await wait('地图',()=>page.run(()=>!!document.querySelector('.pl-token[data-self=true]')));await sleep(1200);
    const map=()=>page.run(()=>{const [x,y,scale]=/translate\((.+)px, ?(.+)px\) scale\((.+)\)/.exec(document.querySelector('.pl-map-layer').style.transform).slice(1).map(Number);return {x,y,scale};});
    // A spot of the map with nothing over it.
    const [x,y]=await page.run(()=>{const r=document.querySelector('.pl-map').getBoundingClientRect();return [Math.round(r.x+r.width/2),Math.round(r.y+r.height/2)];});
    const at=await map();
    await page.touch([x,y]);await page.touch([x,y],[x,y]);
    for(const far of [20,60,120])await page.touch([x-far,y],[x+far,y]);
    const near=await map();if(!(near.scale>at.scale)||!Number.isFinite(near.x+near.y))throw new Error('张开两指没有放大：'+JSON.stringify([at,near]));
    // The one that stays goes on dragging; a third changes nothing by itself.
    await page.touch([x-120,y]);await page.touch([x-80,y+30]);const held=await map();
    if(Math.abs(held.x-near.x)<20&&Math.abs(held.y-near.y)<20)throw new Error('松开一指后，剩下的一指拖不动');
    await page.touch([x-80,y+30],[x+80,y]);const two=await map();await page.touch([x-80,y+30],[x+80,y],[x,y+90]);const three=await map();
    if(Math.hypot(three.x-two.x,three.y-two.y)>2||three.scale!==two.scale)throw new Error('第三指一放地图就跳');
    await page.touch([x-80,y+30],[x+80,y]);await page.touch([x-80,y+30]);await page.touch();
    if(await page.run(()=>!!document.querySelector('.is-dragging')))throw new Error('手指都松开了，还在拖');
  }],
  ['长按地图再取消','finger',async page=>{
    const [x,y]=await page.run(()=>{const r=document.querySelector('.pl-map').getBoundingClientRect();
      for(let dx=0;dx<r.width/2;dx+=20){const at=[Math.round(r.x+r.width/2+dx-60),Math.round(r.y+r.height/2)];if(!document.elementFromPoint(...at)?.closest('.pl-token,.pop-card,.pl-bar,.pl-turns'))return at;}});
    await page.touch([x,y]);await page.sees('.pop-menu','看这里');await page.touch();
    if(!await page.run(()=>!!document.querySelector('.pl-sign-spot')))throw new Error('没有标出按的是哪里');
    await page.touch([x,y-120]);await page.touch();await page.gone('.pop-menu');
    if(await page.run(()=>!!document.querySelector('.pl-sign-spot')))throw new Error('取消以后红点还在');
  }],
  ['没被发现的敌人不漏底','bram',async(page,state,on)=>{
    // Both throw at once: whoever comes second is told so, and their page throws again by itself.
    const arden=await on('arden');for(const p of [page,arden]){p.refused=/^409 .*\/rolls\/respond$/;await tips(p);}
    await arden.type('.pl-input','我继续往前走');await arden.press('.pl-send');
    for(const p of [arden,page])await p.press('.pl-throw','',60000);
    await page.sees('.pl-turns','1',60000);
    const api=p=>p.run(async()=>{const {accessToken}=JSON.parse(localStorage['dicerealm.play.account.v1']),{campaignId}=JSON.parse(localStorage['dicerealm.play.room.v1']);
      return (await fetch('/api/v1/campaigns/'+campaignId,{headers:{Authorization:'Bearer '+accessToken}})).json();});
    const mine=()=>page.run(()=>!!document.querySelector('.pl-turn.is-me.is-current'));
    await wait('有人的回合',async()=>await mine()||arden.run(()=>!!document.querySelector('.pl-turn.is-me.is-current')),60000);await sleep(1500);
    if(!await mine()){await tips(arden);for(const word of ['闪避','闪避'])await arden.press('.pl-combat button',word);await sleep(1500);await tips(arden);await arden.press('.pl-combat button','结束');await wait('轮到 Bram',mine,60000);await sleep(1500);}
    const foe=(await api(arden)).combat.units.find(u=>u.team==='enemy'),own=await api(page);
    if(own.combat.units.some(u=>u.team==='enemy')||JSON.stringify(own.combat).includes(foe.name))throw new Error('Bram 的数据里有还没发现的敌人');
    if(await page.run(name=>!!document.querySelector('.pl-token[data-team=enemy],.pl-turn.is-foe')||document.body.innerText.includes(name),foe.name))throw new Error('Bram 的页面上有还没发现的敌人');
    // Its square is ground like any other: a gap in the tint would be a mine on the board.
    const square=foe.x+','+foe.y,there=await page.run(square=>[...document.querySelectorAll('.pl-cell.is-move')].filter(n=>n.getAttribute('aria-label').includes(square)).map(n=>n.getAttribute('aria-disabled')),square);
    if(there.length!==1||there[0])throw new Error('敌人藏身的那一格和别的空地不一样：'+square+' '+JSON.stringify(there));
    await page.press('.pl-cell.is-move',square);await page.sees('.pl-token[data-team=enemy] .pl-token-name','',20000).catch(()=>wait('敌人现身',()=>page.run(()=>!!document.querySelector('.pl-token[data-team=enemy]'))));
  }]];

let failed=0;const states=[];
// Stopped halfway, it leaves no room running behind it.
for(const signal of ['SIGINT','SIGTERM'])process.on(signal,()=>{for(const c of children)c.kill('SIGKILL');rmSync(work,{recursive:true,force:true,maxRetries:5});process.exit(1);});
try{
  build();
  const [story,fight,ambush,chrome]=await Promise.all([room('story','--play-browser','opening'),room('fight','--play-combat-browser'),room('ambush','--play-combat-browser','ambush'),browser()]);states.push(story,fight,ambush);
  const seated=(state,token)=>page=>page.run((token,campaign)=>{
    const id='fixture';localStorage['dicerealm.play.account.v1']=JSON.stringify({accessToken:token,user:{id,username:id,isAdmin:false,disabled:false}});
    localStorage['dicerealm.play.room.v1']=JSON.stringify({userId:id,campaignId:campaign});location.reload();
  },token,state.campaignId);
  const pages={},broken=new Set();
  // A seat that is already taken, by its key.
  const seat=(state,token,...how)=>async()=>{const page=await chrome.page(state.baseUrl+'/play/',...how);await page.sees('button','登录');await seated(state,token)(page);await wait('输入框',()=>page.run(()=>!!document.querySelector('.pl-input')));return page;};
  const open={story:()=>chrome.page(story.baseUrl+'/play/'),newcomer:()=>chrome.page(story.baseUrl+'/play/',[390,844]),host:seat(story,story.hostToken),nora:seat(story,story.secondToken),
    fight:seat(fight,fight.accessToken),finger:seat(fight,fight.accessToken,[1180,820],true),arden:seat(ambush,ambush.accessToken),bram:seat(ambush,ambush.guestToken)};
  const rooms={fight,finger:fight,arden:ambush,bram:ambush},on=async who=>pages[who]??=await open[who]();
  for(const [name,who,act] of table){
    // What comes after a broken step on the same page proves nothing.
    if(broken.has(who)){console.log('跳过 '+name);continue;}
    const from=Date.now();
    try{
      await act(await on(who),rooms[who]||story,on);
      const wrong=Object.values(pages).flatMap(p=>p.wrong.splice(0));if(wrong.length)throw new Error('页面报错：\n  '+[...new Set(wrong)].join('\n  '));
      console.log('通过 '+name+'  '+((Date.now()-from)/1000).toFixed(1)+' 秒');
    }catch(error){
      failed++;broken.add(who);console.log('失败 '+name+'\n  '+error.message);
      if(pages[who]){
        mkdirSync(shots,{recursive:true});const file=join(shots,name+'.png');
        await pages[who].shot(file).then(()=>console.log('  截图 '+file)).catch(()=>{});
        console.log('  当时的页面：'+(await pages[who].where().catch(()=>'')).replace(/\n+/g,' / ').slice(0,500)+(pages[who].wrong.length?'\n  页面报错：'+pages[who].wrong.join(' | '):''));
        const log=(rooms[who]||story).said().split('\n').filter(l=>/^(warn|fail|crit)|^\s{6}\S/.test(l)).slice(-12).join('\n');if(log)console.log('  服务端：\n'+log);
      }
    }
  }
  chrome.close();
}catch(error){failed++;console.log(error.message);}
finally{
  for(const s of states)s.stop();
  await wait('测试房间关掉',()=>children.slice(0,3).every(c=>c.ended!==undefined),8000).catch(()=>{});
  for(const c of children)c.kill();await sleep(400);rmSync(work,{recursive:true,force:true,maxRetries:5});
}
console.log(failed?'没有通过':'全部通过');process.exit(failed?1:0);