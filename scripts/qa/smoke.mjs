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
  async function page(address,[width,height]=[1440,900]){
    const {browserContextId}=await call('Target.createBrowserContext'),{targetId}=await call('Target.createTarget',{url:'about:blank',browserContextId});
    const {sessionId}=await call('Target.attachToTarget',{targetId,flatten:true}),send=(method,params)=>call(method,params,sessionId),wrong=[];
    pages.set(sessionId,m=>{
      if(m.method==='Runtime.exceptionThrown')wrong.push(m.params.exceptionDetails.exception?.description||m.params.exceptionDetails.text);
      if(m.method==='Runtime.consoleAPICalled'&&m.params.type==='error')wrong.push(m.params.args.map(a=>a.value??a.description).join(' '));
      // The page's own files; art that is not installed answers 404 and is allowed to.
      if(m.method==='Network.responseReceived'&&m.params.response.status>=(/\/(art|sfx)\//.test(m.params.response.url)?500:400))wrong.push(m.params.response.status+' '+m.params.response.url);
    });
    for(const domain of ['Runtime','Page','Network'])await send(domain+'.enable');
    await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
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
        if(n.disabled||n.getAttribute('aria-disabled')==='true')continue;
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
  ['背包和货车','story',async page=>{
    await tips(page);await page.press('button','角色');await page.press('button','背包');await page.press('.bag-place','货车');
    const counts=()=>page.run(()=>document.querySelector('dialog[open]').innerText);
    await page.press('.bag-cell,.inv-cell,[data-item]','');await page.press('button','拿走');
    await wait('铲子少了一把',async()=>/(^|\n)2(\n|$)/.test(await counts()));
  }],
  ['看板','story',async page=>{
    await page.press('button','手记');await page.press('button','看板');await page.press('button','写一条');
    await page.type('.board-form input','探路');await page.type('.board-form textarea','先熄灯，再过桥。');await page.press('.board-form button','保存');await page.sees('.board-note','先熄灯');
    await page.press('.board-act','拿掉');await page.gone('.board-note');await page.press('.board-undo button','撤销');await page.sees('.board-note','先熄灯');
    await page.key('Escape','Escape',27);await page.gone('dialog[open]');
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
    // The same button twice does what one does to oneself.
    await page.press('.pl-combat button','闪避');await page.press('.pl-combat button','闪避');
    await wait('闪避用掉了动作',()=>page.run(()=>[...document.querySelectorAll('.pl-combat button')].find(b=>(b.getAttribute('aria-label')||b.textContent).includes('闪避'))?.matches(':disabled,[aria-disabled=true]')));
    await tips(page);await page.press('.pl-combat button','结束');
    await wait('第 2 轮又到自己',()=>page.run(()=>document.querySelector('.pl-turn-round b')?.textContent==='2'&&!!document.querySelector('.pl-turn.is-me.is-current')),90000);
  }]];

let failed=0;const states=[];
try{
  build();
  const [story,fight,chrome]=await Promise.all([room('story','--play-browser','opening'),room('fight','--play-combat-browser'),browser()]);states.push(story,fight);
  const seated=state=>page=>page.run((token,campaign)=>{
    const id='fixture';localStorage['dicerealm.play.account.v1']=JSON.stringify({accessToken:token,user:{id,username:id,isAdmin:false,disabled:false}});
    localStorage['dicerealm.play.room.v1']=JSON.stringify({userId:id,campaignId:campaign});location.reload();
  },state.accessToken,state.campaignId);
  const pages={},broken=new Set();
  const open={story:()=>chrome.page(story.baseUrl+'/play/'),newcomer:()=>chrome.page(story.baseUrl+'/play/',[390,844]),
    fight:async()=>{const page=await chrome.page(fight.baseUrl+'/play/');await page.sees('button','登录');await seated(fight)(page);await wait('输入框',()=>page.run(()=>!!document.querySelector('.pl-input')));return page;}};
  for(const [name,who,act] of table){
    // What comes after a broken step on the same page proves nothing.
    if(broken.has(who)){console.log('跳过 '+name);continue;}
    const from=Date.now();
    try{
      pages[who]??=await open[who]();await act(pages[who],who==='fight'?fight:story);
      if(pages[who].wrong.length)throw new Error('页面报错：\n  '+[...new Set(pages[who].wrong)].join('\n  '));
      console.log('通过 '+name+'  '+((Date.now()-from)/1000).toFixed(1)+' 秒');
    }catch(error){
      failed++;broken.add(who);console.log('失败 '+name+'\n  '+error.message);
      if(pages[who]){
        mkdirSync(shots,{recursive:true});const file=join(shots,name+'.png');
        await pages[who].shot(file).then(()=>console.log('  截图 '+file)).catch(()=>{});
        console.log('  当时的页面：'+(await pages[who].where().catch(()=>'')).replace(/\n+/g,' / ').slice(0,500)+(pages[who].wrong.length?'\n  页面报错：'+pages[who].wrong.join(' | '):''));
        const log=(who==='fight'?fight:story).said().split('\n').filter(l=>/^(warn|fail|crit)|^\s{6}\S/.test(l)).slice(-12).join('\n');if(log)console.log('  服务端：\n'+log);
      }
    }
  }
  chrome.close();
}catch(error){failed++;console.log(error.message);}
finally{
  for(const s of states)s.stop();
  await wait('测试房间关掉',()=>children.slice(0,2).every(c=>c.ended!==undefined),8000).catch(()=>{});
  for(const c of children)c.kill();await sleep(400);rmSync(work,{recursive:true,force:true,maxRetries:5});
}
console.log(failed?'没有通过':'全部通过');process.exit(failed?1:0);