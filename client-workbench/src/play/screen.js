// The main adventure stage (spec/frontend/visual-game.md). The map (or, without one, the scene's picture)
// is the whole background. On it: a toolbar with the book and its entries, the turn order and the turn's
// actions, and tiles that share the page (windows.js): the story (with the input), the events (checks, rolls, the
// fight's records), the party, and what is read in detail (detail.js). Built once and updated in place so typing, focus and scroll survive every poll.
// The DM workbench uses the same table for the host (`host`): no input box, the host's own window and
// toolbar entries, and a party member opens that character.
import {h,touching} from '../dom.js';
import {proseText} from '../rule-labels.js';
import {icon} from '../icons.js';
import {d20} from '../d20.js';
import {glyph,plainSign,deathSaves} from '../glyphs.js';
import {faceArt} from './art.js';
import {installHints} from './hint.js';
import {soundOn,setSound,ambienceOn,setAmbienceOn,soundVolume,setVolume,ambience,music,musicVolume,setMusicVolume,fate} from './sfx.js';
import {pieceFor} from './music.js';
import {skyLight,WEATHER} from './sky.js';
import {createWindows} from './windows.js';
import {createDetail} from './detail.js';
import {createLobby} from './lobby.js';
import {createSkip} from './skip.js';
import {hostVoice} from '../story-dialogue.js';
import {createPop,pressAway} from './pop.js';
import {armBadge} from './faces.js';
import {cursorsOn,setCursors} from './live.js';
import {danger,MEANS} from './model.js';
import {linkUnits} from './units.js';
import {memberLines} from './member-card.js';
import {ruleCard} from './rule-card.js';
import {ruleId} from './rulebook.js';
import {WORDS,dropOn} from './hands.js';

// What a member holds, as its picture (the spell, the action it pays for), else its sign.
const chipFace=s=>glyph(s.level?'gem':s.kind==='focus'?'focus':'spark');
// mark: what a tag stands for beyond its words — death saves as pips, or the sign it wears.
const tagNode=(text,mark)=>mark?.saves?deathSaves(mark.saves)
  :(sign=>h('span.pl-tag'+(sign?'.is-sign':''),sign?{tabindex:'0',role:'img','aria-label':text}:{},sign||text))(plainSign(text,mark?.sign));
// A host turn can take from half a minute to several (provider speed varies). Past ten seconds the
// waiting line says how long it has been, so a slow answer does not look like a stuck page.
const lasted=s=>s<60?s+' 秒':Math.floor(s/60)+' 分 '+String(s%60).padStart(2,'0')+' 秒';
function waitClock(line){
  const clock=h('small.pl-wait');line.append(clock);
  let since=0,timer=0;
  const tick=()=>{
    const s=Math.floor((Date.now()-since)/1000);
    clock.textContent=s<10?'':'已等 '+lasted(s);
  };
  return shown=>{
    if(shown&&!since){since=Date.now();tick();timer=setInterval(tick,1000);}
    else if(!shown&&since){since=0;clearInterval(timer);clock.textContent='';}
  };
}

export function createScreen({feed,events,combat,combatWord=null,onSend=()=>{},onDraft=()=>{},onNotice=()=>{},onGiveUp=()=>{},onCharacter=null,onJournal,onMap,onQuick=()=>{},onDisconnect,onWord=null,onCall=null,onSkip=()=>{},self=()=>'',onHost=null,onHelp=null,onDrop=null,onMapShown=()=>{},onUnit=()=>{},onHands=null,face=()=>null,
  onMember=null,onBegin=()=>{},onReady=()=>{},onDraw=()=>{},onReport=()=>{},portrait=()=>null,rulebook=null,details=[],host=null}){
  // A party member opens their sheet: the host's window with its commands, a player's read-only.
  const openMember=host?.onMember||onMember;
  const title=h('h1.pl-book-title'),sub=h('p.pl-book-sub');
  const party=h('ul.pl-party',{'aria-label':'队伍'});
  // What the party is after, on a plate of its own: the goal at hand in full with its next step, and the others small
  // below. A press on one of those puts it at hand (kept on this browser); a press on the one at hand opens the journal.
  const GOAL_KEY='pl-goal',OTHERS=2,goals=h('div.pl-goals');let goalList=[],goalsKey='',goalNow='',picked='';
  try{picked=localStorage.getItem(GOAL_KEY)||'';}catch{/* The first is at hand. */}
  const openJournal=()=>{pop.hide();onJournal();};
  const pick=g=>{picked=g.title;try{localStorage.setItem(GOAL_KEY,picked);}catch{/* For this visit only. */}pop.hide();drawGoals(goalList);};
  function drawGoals(list){
    goalList=list;const key=JSON.stringify([list,picked]);if(key===goalsKey)return;goalsKey=key;
    const now=list.find(g=>g.title===picked)||list[0],rest=list.filter(g=>g!==now),done=now?.sub==='已完成';
    if(!now)return void goals.replaceChildren();
    const step=done?'已完成':now.objectives.find(o=>!o.done)?.text||now.summary;
    const card=(node,g)=>{pop.hover(node,()=>goalLines(g));return node;};
    const at=card(h('button.pl-goal'+(done?'.is-done':''),{type:'button',onclick:openJournal},glyph('flag'),
      h('span.pl-goal-text',{},h('strong.pl-goal-title'+(now.title.length>8?'.is-long':''),{},now.title),step?h('span.pl-goal-step',{},step):null)),now);
    goals.replaceChildren(at,...(rest.length?[h('div.pl-goal-rest',{},...rest.slice(0,OTHERS).map(g=>card(h('button.pl-goal-other',{type:'button','aria-label':'设为当前目标：'+g.title,onclick:()=>pick(g)},glyph('flag'),h('span',{},g.title)),g)),
      rest.length>OTHERS?h('button.pl-goal-other',{type:'button','aria-label':'还有 '+(rest.length-OTHERS)+' 个目标，打开冒险手记',onclick:openJournal},'+'+(rest.length-OTHERS)):null)]:[]));
    // A new goal or a new step lights the plate up once.
    const word=now.title+'|'+step;if(goalNow&&goalNow!==word)at.classList.add('is-new');goalNow=word;
  }
  // Sound is on until the player turns it off; the choice stays on this browser.
  // A toolbar button is its sign and its name; the key shows on hover.
  const SIGNS={story:'book',journal:'quill',map:'map',party:'people',events:'die',host:'crown',character:'person',more:'more'};
  const entry=(sel,label,id,attrs,...rest)=>h('button.pl-entry'+sel,{type:'button','data-hint':label,...attrs},glyph(SIGNS[id]),h('span.pl-entry-label',{},label),...rest);
  // 更多 opens a small panel: the host's pages, the report, the sound and leaving.
  const switchButton=(label,on,set)=>{const b=h('button.pl-switch',{type:'button',role:'switch','aria-checked':String(on()),onclick:()=>{set(!on());b.setAttribute('aria-checked',String(on()));}},label);return b;};
  const volumeInput=h('input.pl-volume',{type:'range',min:'0',max:'100',step:'5','aria-label':'音量',value:String(Math.round(soundVolume()*100)),
    oninput:()=>setVolume(Number(volumeInput.value)/100)});
  const musicInput=h('input.pl-volume',{type:'range',min:'0',max:'100',step:'5','aria-label':'音乐音量',value:String(Math.round(musicVolume()*100)),
    oninput:()=>setMusicVolume(Number(musicInput.value)/100)});
  const row=(label,act,key='')=>h('button.pl-more-row',{type:'button',role:'menuitem',onclick:()=>{showMore(false);act();}},h('span',{},label),key?h('kbd',{},key):null);
  // Only once a window has been moved or sized is there anything to put back.
  const resetRow=row('窗口复位',()=>windows.reset());
  const morePanel=h('div.pl-more-panel',{hidden:true,role:'menu','aria-label':'更多'},
    ...(host?.entries||[]).map(e=>row(e.label,e.onClick)),
    row('冒险战报',onReport),resetRow,
    h('div.pl-more-sound',{},switchButton('音效',soundOn,setSound),switchButton('环境音',ambienceOn,setAmbienceOn),
      h('label.pl-volume-row',{},h('span',{},'音乐'),musicInput),h('label.pl-volume-row',{},h('span',{},'总音量'),volumeInput),
        switchButton('队友光标',cursorsOn,on=>{setCursors(on);element.classList.toggle('is-cursorless',!on);})),
    row(host?'返回房间列表':'离开房间',onDisconnect));
  let unwatchMore=null;
  function showMore(on){
    unwatchMore?.();unwatchMore=null;
    morePanel.hidden=!on;more.setAttribute('aria-expanded',String(on));resetRow.hidden=!windows.moved();
    if(on){const box=more.getBoundingClientRect(),hud0=hud.getBoundingClientRect();morePanel.style.left=Math.round(box.left-hud0.left)+'px';
      // A press anywhere else puts the panel away.
      unwatchMore=pressAway(node=>morePanel.contains(node)||more.contains(node),()=>showMore(false));}
  }
  const more=entry('','更多','more',{'aria-expanded':'false','aria-haspopup':'menu',onclick:()=>showMore(morePanel.hidden)});
  // A closed window has a button here to bring it back, with a dot once something new arrived in it. An open one has its own ×.
  const windowEntries=new Map([['story','剧情'],['party','队伍'],['events','事件'],...(host?[['host','主持']]:[])].map(([id,name])=>
    [id,entry('.pl-win-entry',name,id,{onclick:()=>windows.toggle(id)},h('i.pl-unread',{'aria-hidden':'true'}))]));
  // A level earned and not yet taken marks the character's button until it is.
  const characterEntry=onCharacter?entry('.pl-win-entry','角色','character',{'data-key':'C','aria-haspopup':'dialog',onclick:()=>onCharacter()},h('i.pl-unread',{'aria-hidden':'true'})):null;
  // Whoever runs the room and plays in it has the host's own controls in a menu here (host.js).
  const hostEntry=onHost?entry('','主持','host',{'aria-haspopup':'menu'}):null;
  // The map is not on the table while exploring: this button (or M) spreads it over the table, and again closes it.
  const mapEntry=entry('.pl-win-entry','地图','map',{'data-key':'M','aria-pressed':'false',onclick:()=>onMap(!element.classList.contains('is-map-open'))});
  const cleanups=[];
  const windows=createWindows({host:!!host,onToggle:(id,open)=>{
    const entry=windowEntries.get(id),state=windows.state(id);if(!entry)return;
    entry.classList.toggle('has-unread',state.unread);
  },onLayout:at=>{
    place0=at;for(const [id,entry] of windowEntries){
      // On a page of one column the tabs above it lead there (the events lie under the party).
      // On the rail of a fight they stay, and the one being looked at is lit; the story is what is there without them.
      entry.hidden=at.rail?id==='story'&&at.shares.includes(id):at.shown.has(id)||at.tabs.includes(id)||at.room<600&&id==='events'&&at.tabs.includes('party');
      if(at.rail)entry.setAttribute('aria-pressed',String(at.at===id));else entry.removeAttribute('aria-pressed');
      entry.classList.toggle('has-unread',windows.state(id).unread||!!at.rail&&at.fresh.has(id));
    }
    element.classList.toggle('is-railed',!!at.rail);mapEntry.hidden=!!at.rail;
    // Who the table waits on is said on the map while that is in sight, and here when it is not.
    if(!!at.map!==mapped){mapped=!!at.map;onMapShown();}
    placeBar();}});
  let mapped=false,place0={map:null,room:0,spread:false,tabs:[]};
  const detail=createDetail();
  // In a fight a decision card (a spell's targets, a roll) opens just above the actions, where the player is looking.
  // The turn order stands in the toolbar's row, over the board; where that row has no room for it, over the top of the board.
  let turnStrip=null;
  const cardDock=h('div.pl-card-dock'),dock=h('div.pl-dock',{},cardDock,combatWord,combat);
  // Many combatants, or a narrow map window, take the small faces: everybody and the round stay in sight.
  let turnRoom=0,framed='';
  function fitTurns(){const many=turnStrip.querySelectorAll('.pl-turn').length;turnStrip.classList.toggle('is-many',many>8||turnRoom>0&&72+many*60>turnRoom);
    // Longer than its room it scrolls, and the round, which stays, needs a ground of its own.
    turnStrip.classList.toggle('is-long',turnStrip.scrollWidth>turnStrip.clientWidth+1);}
  function placeBar(){
    if(!dock.style?.setProperty)return;
    const {map:r,story,room:wide,spread,rail=false}=place0,over=r||story;
    // The turn order and the actions belong to the map: with it out of sight only what must be decided stays.
    element.classList.toggle('is-boardless',!r);
    // Beside an open sheet the bar gives up the room's name before anything that changes.
    hud.classList.toggle('is-tight',wide<1020);hud.classList.toggle('is-slim',wide<720);
    element.style.setProperty('--room',wide+'px');element.style.setProperty('--news-x',over?Math.round(over.x+over.w/2)+'px':'50%');
    dock.style.setProperty('--bar-x',r?Math.round(r.x+r.w/2)+'px':'50%');
    const room=r?Math.max(320,Math.round(r.w-32)):(globalThis.innerWidth||1440)-48;
    if(turnStrip){
      const seated=!!r&&!spread&&!rail,laid=[rail,element.classList.contains('is-thin')].join();
      // On the rail's page the zoom has the board's corner: the order keeps clear of it on both sides.
      turnStrip.style.left=!r?'':Math.round(r.x+r.w/2)+'px';turnStrip.style.top=!r?'':Math.round(r.y+(rail?16:12))+'px';
      // Wide enough, the bar is one thin row: the turn's economy, the actions, the end of the turn.
      element.classList.toggle('is-thin',(seated?r.w:room)>=720);
      // Beside the story the actions are the map window's own foot, under the field; spread out, they float over it.
      dock.classList.toggle('is-seated',seated);if(r)dock.style.setProperty('--bar-bottom',(seated?Math.round(globalThis.innerHeight-r.y-r.h):rail?16:24)+'px');
      dock.style.setProperty('--bar-w',(seated?r.w:room)+'px');combat.dispatchEvent?.(new CustomEvent('fit',{detail:seated?r.w:room}));
      turnRoom=!r?room:rail?r.w-144:seated?r.w-24:room;turnStrip.style.maxWidth=turnRoom+'px';fitTurns();
      if(laid!==framed){framed=laid;mapSlot.dispatchEvent(new CustomEvent('frame'));}
    }
  }
  // The places button ends the toolbar; its list opens below it.
  const placesSlot=h('div.pl-places-dock');
  // The hour in the story: a sun or a moon, the time, the day and the weather. Hidden when the script keeps no clock.
  const clockTime=h('b'),clockDay=h('span'),clockSign=h('i',{'aria-hidden':'true'}),clock=h('div.pl-clock',{hidden:true,role:'img'},clockSign,clockTime,clockDay);let clockKey='';
  function tellTime(c){
    const key=[c.minute,c.day,c.weather].join('|');if(key===clockKey)return;clockKey=key;
    clock.hidden=c.minute==null;if(clock.hidden)return;
    const light=c.minute>=360&&c.minute<1110;clockSign.replaceChildren(light?glyph('sun'):icon('moon'));clock.dataset.light=light?'day':'night';
    clockTime.textContent=String(Math.floor(c.minute/60)).padStart(2,'0')+':'+String(c.minute%60).padStart(2,'0');
    clockDay.replaceChildren(h('span',{},c.day?'第 '+c.day+' 天':''),h('span',{},[c.daypart,c.weather&&c.weather!=='clear'?WEATHER[c.weather]:''].filter(Boolean).join(' · ')));
    clock.setAttribute('aria-label',(c.day?'第 '+c.day+' 天 ':'')+clockTime.textContent+' '+c.daypart);
  }
  // Who the host is answering and who the table waits on (model.js seatsModel, whoModel): beside the toolbar, there even when it is folded.
  const who=h('ul.pl-who',{hidden:true,role:'status','aria-label':'桌面状态'});let whoKey='',waiting=[];
  // A teammate who takes long says so by the minute: how long the table has stood on the same thing.
  // By then a teammate may also be reminded: their page rings.
  const stood=new Map(),stand=()=>{for(const [key,{since,clock,call,past}] of stood){past.tick();const s=Math.floor((Date.now()-since)/1000),slow=s>=20&&!key.startsWith('acting');clock.textContent=slow?lasted(s):'';call.hidden=!slow||!call.ids?.length;}};
  const caller=()=>{const call=h('button.pl-who-call',{type:'button',hidden:true,onclick:()=>{onCall?.(call.ids);call.disabled=true;setTimeout(()=>{call.disabled=false;},20000);}},icon('bell'));return call;};
  const standing=setInterval(stand,1000);cleanups.push(()=>clearInterval(standing));
  // The game table: the background under every window (spec/frontend/visual-game.md).
  const table=h('div.pl-table',{'aria-hidden':'true'});
  // The map, the character, a closed window and 更多 (sound, leaving) always stand on the bar. The rest rests folded
  // to their right, so that they stay put, opens out while the pointer or focus is on the bar, and folds back a moment after it leaves. Pressing the seal pins it open (or folds it again); that choice is remembered.
  const HUD_KEY='dicerealm.play.hud.v2';
  let folded=true;
  try{folded=localStorage.getItem(HUD_KEY)!=='open';}catch{/* Rests folded. */}
  const sealButton=h('button.pl-book-seal',{type:'button',onclick:()=>{fold(!folded);hud.classList.toggle('is-shut',folded);}},d20());
  const hudInner=h('div.pl-hud-inner');
  const hudBody=h('div.pl-hud-body',{},hudInner);
  function fold(on,remember=true){
    folded=on;
    if(remember)try{localStorage.setItem(HUD_KEY,on?'folded':'open');}catch{/* Not remembered. */}
    hud.classList.add('is-folding');hud.classList.toggle('is-folded',on);
    sealButton.setAttribute('aria-expanded',String(!on));sealButton.title=on?'固定展开工具条':'收起工具条';sealButton.setAttribute('aria-label',sealButton.title);
    clearTimeout(fold.timer);fold.timer=setTimeout(()=>hud.classList.remove('is-folding'),360);
  }
  // Folded by hand it stays shut under the resting pointer; once that or the focus has left, coming back opens it.
  const reopen=()=>hud.classList.remove('is-shut');
  const hud=h('header.pl-hud',{onpointerleave:reopen,onfocusout:reopen},sealButton,
    h('nav.pl-menu',{'aria-label':'常用入口'},mapEntry,characterEntry,...windowEntries.values(),more),hudBody,clock,who,morePanel);
  const journalEntry=entry('',host?'世界':'手记','journal',{'data-key':'J','aria-haspopup':'dialog',onclick:()=>onJournal()});
  hudInner.append(h('nav.pl-menu',{'aria-label':'更多入口'},placesSlot,journalEntry,hostEntry),h('div.pl-brand-text',{},title,sub));
  fold(folded,false);
  // Who the table waits for comes and goes on the toolbar: the turn order keeps clear of it.
  if(globalThis.ResizeObserver){const watch=new ResizeObserver(()=>{if(turnStrip&&!turnStrip.hidden)placeBar();});watch.observe(who);cleanups.push(()=>watch.disconnect());}

  const place=h('h2.pl-place');
  // The host at work on this seat's action, step by step: reading it, the check (in a fight, the rules), the telling.
  const STAGES=['understand','check','describe'];
  const stageNodes=STAGES.map(id=>h('span.pl-step',{'data-stage':id}));
  const thinking=h('p.pl-thinking',{hidden:true},h('i'),h('i'),h('i'),h('span.pl-stages',{},...stageNodes));
  // A teammate putting something into words.
  const writingText=h('span'),writing=h('p.pl-writing',{hidden:true,role:'status'},h('span.pl-writing-pen',{'aria-hidden':'true'},icon('feather')),writingText);
  const thinkingClock=waitClock(thinking);
  // Where a decision card opens (card.js): above the input, never over the map.
  const cardSlot=h('div.pl-card-slot');
  // Before the first story arrives: grey lines where it will be, so an empty window does not look stuck.
  const skeleton=h('div.pl-skeleton',{hidden:true,'aria-hidden':'true'},h('i'),h('i'),h('i'),h('i'));
  // A new player's first words, under the story: a click puts one in the input to send or change.
  const tryRow=h('div.pl-try-acts'),tryBox=h('div.pl-try',{hidden:true},tryRow);
  let tryKey='';
  // The host's question, whole, where the story ends; it is answered in the input, or the action given up at its corner.
  const ask=h('div.pl-ask',{hidden:true});let askKey='';
  // What the host asked a teammate: the whole table reads it, and anyone may speak to it.
  const asked=h('div.pl-asked',{hidden:true});let askedKey='';
  const status=h('p.pl-status',{role:'status'});
  const noticeLabel=h('span.pl-notice-label'),noticeDot=h('span.pl-notice-dot',{'aria-hidden':'true'},'·'),noticeText=h('span.pl-notice-text');
  const noticeButton=h('button.pl-notice-btn',{type:'button',onclick:()=>onNotice()});
  const notice=h('div.pl-notice',{hidden:true},h('i.pl-notice-mark',{'aria-hidden':'true'}),noticeLabel,noticeDot,noticeText,noticeButton);
  const input=h('input.pl-input',{type:'text',maxlength:'1000',autocomplete:'off',spellcheck:'false'});
  // Sending is its arrow; anything else (排队, 回答, 开场) says so.
  let sendWord='';
  // A word across the table without the host: everyone sees it over one's portrait for a moment.
  const gesture=onWord?h('button.pl-gesture',{type:'button','data-hint':'向队友示意','aria-label':'向队友示意'},icon('hand')):null;
  const send=h('button.pl-send',{type:'submit'});
  const form=h('form.pl-compose',{onsubmit:event=>{event.preventDefault();onSend(input.value);}},
    h('label.pl-compose-col',{},h('span.sr-only',{},'你的行动'),input),gesture,send);
  // Why the seat cannot act; a character the host returned can be sent back from here.
  const lifecycleText=h('p');
  const loadSave=onHost?.saves?h('button.btn.btn-primary',{type:'button',hidden:true,onclick:onHost.saves},'读档'):null;
  const lifecycle=h('div.pl-lifecycle',{hidden:true},lifecycleText,loadSave);
  // Out of a fight: the recovery the server offers right now (hit dice and Arcane Recovery after a
  // short rest, standing up), each opening the usual review card. Absent otherwise.
  const quick=h('div.pl-quick',{hidden:true});let quickKey='';
  const composer=h('section.pl-composer',{hidden:!!host},notice,quick,form,lifecycle);
  const lobby=createLobby({onBegin,onReady});
  input.addEventListener('input',()=>{onDraft(input.value);send.classList.toggle('is-empty',!input.value.trim());});
  input.addEventListener('focus',()=>composer.classList.add('is-focus'));
  input.addEventListener('blur',()=>composer.classList.remove('is-focus'));
  // The place's name heads the story window; its description and the fight are told by the story and the turn order.
  let fighting=false;
  const feedWrap=h('div.pl-feed-wrap',{},lobby.element,feed,skeleton,thinking,asked,ask,writing,tryBox);
  windows.add('story',{title:place,label:'剧情',body:[feedWrap,cardSlot,status,composer]});
  windows.add('events',{title:'事件',body:[events],fit:!host});
  // The host sees everyone's hit points, a line more per member.
  // Sharing out money and handing things over start from the party's own window.
  const handsButton=onHands?h('button.pl-win-close.pl-win-hands',{type:'button','data-hint':'分钱、递东西','aria-label':'分钱、递东西','aria-haspopup':'menu'},glyph('gift')):null;
  windows.add('goal',{title:'当前目标',body:[goals],fit:true,bare:true,transient:true});
  windows.add('party',{title:'队伍',head:handsButton?[handsButton]:[],body:[party],fit:true});
  // The host's window: what needs the host, the party's state, the scene's secrets and the host's commands.
  if(host)windows.add('host',{title:'主持',body:host.body,fit:true});

  const mapSlot=h('div.pl-plate-in'),zoomSlot=h('div.pl-map-tools');
  // The map is a window like the others; M (or its head button) spreads it over the whole window and back.
  const mapClose=h('button.btn.btn-icon.pl-map-close',{type:'button',hidden:true,'aria-label':'收起地图',title:'收起地图（M）',onclick:()=>onMap(false)},icon('x'));
  const mapGrow=h('button.pl-win-close.pl-win-grow',{type:'button','aria-label':'放大地图',title:'放大（M）',onclick:()=>onMap(true)},icon('maximize'));
  const map=h('section.pl-map',{'aria-label':'地图'},h('div.pl-plate',{},mapSlot),mapClose);
  windows.add('map',{title:'地图',head:[zoomSlot,mapGrow],body:[map],transient:true});
  // In a fight the turn order runs along the top of the table, each combatant with its token's picture.
  const turns=h('ol.pl-turns',{'aria-label':'先攻顺序',hidden:true});
  turnStrip=turns;
  // Arriving somewhere new: the place's name, the hour and the weather over the table for a moment.
  const arriveTitle=h('h2'),arriveSub=h('p');
  const arrival=h('div.pl-arrive',{hidden:true,'aria-live':'polite'},arriveTitle,arriveSub);
  // A natural 20 or 1 belongs to the whole table: it lights up, shakes a little, and says whose it was.
  const fateFace=h('strong'),fateWho=h('span'),fateCard=h('div.pl-fate',{hidden:true,role:'status'},fateFace,fateWho);
  function drama(face,name,foe=false){
    const good=face===20!==foe;fate(good);
    fateFace.textContent='天然 '+face;fateWho.textContent=name;fateCard.dataset.tone=good?'good':'bad';
    fateCard.hidden=false;fateCard.classList.remove('is-on');void fateCard.offsetWidth;fateCard.classList.add('is-on');
    clearTimeout(drama.timer);drama.timer=setTimeout(()=>{fateCard.hidden=true;fateCard.classList.remove('is-on');},2200);
    if(globalThis.matchMedia?.('(prefers-reduced-motion: reduce)').matches)return;
    table.parentElement&&windows.element.animate?.([0,-7,6,-5,3,-1,0].map((x,i)=>({transform:`translate(${x}px,${i%2?-x/2:x/2}px)`})),{duration:460,easing:'ease-out'});
  }
  const element=h('div.pl-stage'+(host?'.is-host':'')+(cursorsOn()?'':'.is-cursorless'),{},table,windows.element,turns,dock,hud,arrival,fateCard);
  detail.attach(element,details);
  // One hover card (visual-v3 §5): beside the entry under the pointer or keyboard focus.
  const pop=createPop(element);
  // Pointing at a combatant anywhere lights the same one everywhere (units.js); a press on it in a list finds it on the map.
  const units=linkUnits(element),find=id=>{if(!touching())pop.hide();units.pick(id);onUnit(id);};
  if(handsButton)pop.menu(handsButton,()=>onHands(handsButton,pop));
  // Who each seat is waited on for, seat by seat, with the words the host is on in full.
  pop.hover(who,()=>waiting.flatMap(w=>w.each||[]).length?[h('dl.pl-hc-rows',{},...waiting.flatMap(w=>w.each||[]).flatMap(x=>[h('dt',{},x.name),h('dd',{},x.label,x.text?h('q',{},x.text):null)]))]:[],{delay:120,side:'under'});
  if(hostEntry)pop.menu(hostEntry,onHost);
  if(gesture)pop.menu(gesture,()=>Object.entries(WORDS).map(([id,word])=>h('button.btn.btn-sm',{type:'button',onclick:()=>onWord(id)},word)));
  function goalLines(g){
    return [h('p.pl-hc-name',{},g.title),g.sub&&!g.objectives.length?h('p.pl-hc-sub',{},g.sub):null,
      g.summary?h('p.pl-hc-text',{},g.summary):null,
      g.reward?h('dl.pl-hc-rows',{},h('dt',{},'报酬'),h('dd',{},g.reward)):null,
      g.objectives.length?h('ul.pl-hc-goals',{},...g.objectives.map(o=>h('li'+(o.done?'.is-done':''),{},h('i',{'aria-hidden':'true'},o.done?'✓':'○'),o.text))):null];
  }

  // A resource or a spell at work: its name, what is left and when it comes back, at once; then the spell's own text.
  function chip(s,node){pop.hover(node,()=>ruleCard(rulebook,s.spell?ruleId.spell(s.spell):'',s.text,s.facts),{delay:0});return node;}
  // A condition's rule, on the word itself.
  function tagged(m,text){const node=tagNode(text,m.marks?.[text]),id=m.conditions?.[text];
    // The sign alone says which; its word and rule come up under the pointer, on focus or at a tap, which is not a press on the entry.
    if(id||MEANS[text]||node.classList.contains('is-sign')){pop.hover(node,()=>ruleCard(rulebook,id?ruleId.condition(id):'',text,MEANS[text]),{delay:0});node.addEventListener('click',event=>event.stopPropagation());}
    return node;}
  let partyKey='';
  function drawParty(list){
    // Oneself first, then the others; the foes of a fight stand in the turn order and on the map.
    const members=list.filter(m=>!m.foe).sort((a,b)=>(b.self?1:0)-(a.self?1:0)||(a.gone?1:0)-(b.gone?1:0));
    // A member's seal is their portrait once it is drawn, else their class's picture, else a letter.
    const pictures=members.map(m=>portrait(m.id));
    const key=JSON.stringify([members,pictures.map(p=>p?.getAttribute?.('src')||'')]);if(key===partyKey)return;partyKey=key;
    party.replaceChildren(...members.map((m,i)=>{
      // How someone stands is seen on their face and bar; only your own has numbers.
      // In a fight the entry finds its token and the face opens the sheet; out of one the whole entry does.
      const fighter=m.foe!=null,sheet=openMember?()=>{pop.hide();openMember(m.id);}:null;
      const entry=h('li.pl-member'+(m.self?'.is-me':'')+(m.current?'.is-current':'')+(m.gone?'.is-gone':'')+(m.away?'.is-away':''),
        {tabindex:'0','data-unit':m.id,'data-wound':m.wound||null,'aria-label':m.name+(m.self?'（你）':'')+(m.current?'，正在行动':'')+' · '+(m.self?lifeText(m):m.health)+
          (m.card.rows.length?'；'+m.card.rows.map(([label,value])=>label+' '+value).join('，'):''),
          onclick:event=>{if(fighter&&!(sheet&&event.target.closest?.('.pl-seal')))find(m.id);else sheet?.();},
          onkeydown:event=>{if(event.key==='Enter'){if(sheet)sheet();else find(m.id);}}},
        h('span.pl-seal'+(pictures[i]?'.is-portrait':''),{'aria-hidden':'true'},pictures[i]||faceArt(m.speciesId,m.classId)||icon('user')),
        h('div.pl-m-body',{},
          h('p.pl-m-line1',{},h('span.pl-m-name',{},m.name),m.self?h('span.pl-m-you',{},'你'):null,
            m.ac!=null?h('span.pl-ac',{'data-hint':'护甲等级',role:'img','aria-label':'护甲等级 '+m.ac},glyph('shield'),String(m.ac)):null),
          h('p.pl-m-line2',{},h('span.pl-hp',{'aria-hidden':'true'},hpFill(m)),m.self||m.exact?h('span.pl-hp-n',{},m.hp+'/'+m.maxHp,m.spare?h('b',{},'+'+m.spare):null):null),
          (m.signs||[]).length+m.tags.length?h('p.pl-tags',{},...[...m.signs||[],...m.tags].map(t=>tagged(m,t))):null,
          m.status?.length?h('p.pl-m-status',{},...m.status.map(s=>chip(s,h('span.pl-chip-s'+(s.maximum>0&&s.current<=0?'.is-spent':''),{'data-kind':s.kind,role:'img','aria-label':[s.text,s.facts].filter(Boolean).join('，')},
            chipFace(s),s.kind==='focus'?null:h('span.pl-chip-tag',{},s.tag),s.maximum>0?h('b',{},s.current+'/'+s.maximum):null)))):null),
        m.draw?h('button.pl-m-draw',{type:'button','data-hint':m.self?'生成我的角色像':'生成'+m.name+'的角色像','aria-label':m.self?'生成我的角色像':'生成'+m.name+'的角色像',onclick:event=>{event.stopPropagation();event.currentTarget.disabled=true;onDraw(m.draw);}},icon('sparkles')):m.drawing?h('span.pl-m-draw.is-drawing',{role:'img','data-hint':'角色像绘制中','aria-label':'角色像绘制中'},icon('sparkles')):null,
        // Standing by a teammate for their next ability check.
        m.helped!=null&&onHelp?h('button.pl-m-help',{type:'button','aria-pressed':String(m.helped),'data-hint':m.helped?'不再协助':'协助：下次检定用你熟练的技能时有优势','aria-label':(m.helped?'不再协助':'协助')+m.name,
          onclick:event=>{event.stopPropagation();onHelp(m.id,!m.helped);}},icon('hand')):null);
      if(!m.self&&onDrop)dropOn(entry,id=>onDrop(id,m.id,entry,pop));
      pop.hover(entry,()=>memberLines(m),{slim:true,tap:'also'});
      return entry;
    }));
    // A long turn order keeps whoever is acting in view.
    party.querySelector('.is-current')?.scrollIntoView({block:'nearest'});
  }
  // Centred over the free table, but never under the toolbar: when they would meet it starts just past it.
  // The party's bars are true to size (only one's own has numbers), as on their map tokens; a foe's says no more than its wound does.
  const SHARE={完好:1,轻伤:.75,浴血:.5,重伤:.25,倒地:0,死亡:0};
  // Temporary hit points take a blow first: without them on show a hit would seem to do nothing.
  const lifeText=m=>'生命 '+m.hp+'/'+m.maxHp+(m.spare?'，临时生命 '+m.spare:'');
  const hpShare=m=>!m.foe&&m.maxHp>0?Math.max(0,Math.min(1,m.hp/m.maxHp)):SHARE[m.health];
  let turnsKey='';
  function drawTurns(members,round){
    const pictures=members.map(m=>face(m.id));
    const key=JSON.stringify([members,round,pictures.map(p=>p?.getAttribute?.('src')||'')]);if(key===turnsKey)return;turnsKey=key;
    // The round heads the turn order.
    turns.replaceChildren(...(round?[h('li.pl-turn-round',{'aria-label':'第 '+round+' 轮',},h('b',{},String(round)),h('span',{},'轮'))]:[]),...members.map((m,i)=>{
      const share=hpShare(m);
      const bar=share==null?null:h('i');if(bar){bar.style.width=Math.round(share*100)+'%';if(!m.foe)bar.dataset.level=danger(share);}
      const entry=h('li.pl-turn'+(m.self?'.is-me':'')+(m.foe?'.is-foe':'')+(m.current?'.is-current':'')+(m.gone?'.is-gone':''),
        {tabindex:'0','data-unit':m.id,'data-wound':m.wound||null,'aria-label':m.name+(m.current?'，正在行动':'')+' · '+(m.self?lifeText(m):m.health),
          onclick:()=>find(m.id),onkeydown:event=>{if(event.key==='Enter')find(m.id);}},
        h('span.pl-turn-face',{'aria-hidden':'true'},pictures[i]||faceArt(m.speciesId,m.classId)||icon('user')),
        m.portrait?armBadge({team:'enemy',weapon:m.weapon}):null,
        bar?h('span.pl-turn-hp',{'aria-hidden':'true'},bar):null,h('span.pl-turn-name',{'aria-hidden':'true'},m.name));
      pop.hover(entry,()=>memberLines(m),{side:'under',tap:'also'});
      return entry;
    }));
    fitTurns();
    // A big fight outgrows the map: the strip scrolls and keeps whoever is acting in the middle.
    const now=turns.querySelector('.is-current');
    if(now)turns.scrollLeft=now.offsetLeft-(turns.clientWidth-now.offsetWidth)/2;
  }
  function hpFill(m){
    const fill=h('i'),share=hpShare(m)||0;
    // CSSOM width is allowed by the page CSP; markup style attributes are not.
    fill.style.width=share*100+'%';
    if(!m.foe)fill.dataset.level=danger(share);
    return fill;
  }
  // A set piece (arriving somewhere, a fight breaking out) lets the toolbar, party and events fade back
  // for a moment; everyday narration leaves them as they are.
  let setPieceTimer=0,lastScene='',lastFight=false,heldArrival=null;
  function setPiece(ms){
    clearTimeout(setPieceTimer);element.classList.add('is-setpiece');
    setPieceTimer=setTimeout(()=>element.classList.remove('is-setpiece'),ms);
  }
  function arrive(c){
    arriveTitle.textContent=c.place;arriveSub.textContent=[c.daypart,WEATHER[c.weather]].filter(Boolean).join(' · ');arriveSub.hidden=!arriveSub.textContent;
    arrival.hidden=false;arrival.classList.remove('is-on');void arrival.offsetWidth;arrival.classList.add('is-on');
    clearTimeout(arrive.timer);arrive.timer=setTimeout(()=>{arrival.hidden=true;arrival.classList.remove('is-on');},2800);
    setPiece(2800);
  }
  // A new place is announced once the host has told how the party got there, not before.
  function setting(c){
    if(lastScene&&c.sceneId&&c.sceneId!==lastScene&&!c.fight)heldArrival=c;
    if(heldArrival&&(c.fight||c.sceneId!==heldArrival.sceneId))heldArrival=null;
    if(heldArrival&&!c.telling){arrive(c);heldArrival=null;}
    else if(lastScene&&c.fight&&!lastFight)setPiece(1700);
    lastScene=c.sceneId||lastScene;lastFight=c.fight;
    // The table darkens with the hour; the sound is the fight, the inn, or the rain.
    element.style.setProperty?.('--dark',String(skyLight(c.minute,c.weather)?.dark||0));
    ambience(c.fight?'':c.ambience==='inn'?(c.weather==='rain'?'tavern-rain':'tavern'):c.weather==='rain'?'rain':'');
    // The campfire's tune stays a while after a rest, until the party moves on.
    if(c.rest&&lastRest!==null&&c.rest!==lastRest){restingAt=c.sceneId;clearTimeout(restTimer);restTimer=setTimeout(()=>{restingAt='';play();},90000);}
    lastRest=c.rest||'';if(c.fight||c.sceneId!==restingAt)restingAt='';
    heard=c;play();
  }
  let lastRest=null,restingAt='',restTimer=0,heard=null;
  const play=()=>{if(heard)music(pieceFor({music:heard.music,mood:heard.mood,resting:!!restingAt}));};
  function update(m){
    setting(m.chapter);tellTime(m.chapter);
    title.textContent=m.book.title;title.title=m.book.title;
    sub.textContent=m.book.sub;sub.hidden=!m.book.sub;
    place.textContent=m.chapter.place;
    if(characterEntry){characterEntry.classList.toggle('has-unread',m.book.levelUp);characterEntry.setAttribute('aria-label',m.book.levelUp?'角色，可以升级':'角色');}
    // In a fight the turn order also runs along the top of the map.
    const fight=!!m.chapter.fight;turns.hidden=!fight;
    if(fight!==fighting){fighting=fight;element.classList.toggle('is-fighting',fight);windows.fight(fight);windows.toggle('map',fight||element.classList.contains('is-map-open'));}
    if(fight){drawTurns(m.party,m.chapter.round);placeBar();}
    drawParty(m.party);
    // In a fight the window is the turn order; the quests wait until it ends.
    drawGoals(m.goals);const after=!!m.goals.length&&!fight;if(after!==windows.state('goal').open)windows.toggle('goal',after);
    thinking.hidden=!m.thinking;thinkingClock(!!m.thinking);
    const at=Math.max(0,STAGES.indexOf(m.stage||'understand')),words=m.lobby?['正在写开场','','']:['理解行动',m.chapter.fight?'结算':'检定','描写'];
    stageNodes.forEach((node,i)=>{node.textContent=words[i];node.dataset.state=i<at?'done':i===at?'now':'';});
    if((m.ask||'')!==askKey){askKey=m.ask||'';ask.hidden=!askKey;ask.replaceChildren(...askKey?[hostVoice(askKey),h('button.pl-ask-stop',{type:'button','data-hint':'放弃这次行动','aria-label':'放弃这次行动',onclick:()=>onGiveUp()},icon('x'))]:[]);}
    writing.hidden=!m.writing;writingText.textContent=m.writing||'';
    const questions=m.asked||[];
    if(JSON.stringify(questions)!==askedKey){askedKey=JSON.stringify(questions);asked.hidden=!questions.length;
      asked.replaceChildren(...questions.map(q=>hostVoice(q.question,q.name)));}
    const waits=m.who||[];waiting=waits;
    if(JSON.stringify(waits)!==whoKey){whoKey=JSON.stringify(waits);who.hidden=!waits.length;
      const keyOf=w=>w.state+':'+w.name,keys=new Set(waits.map(keyOf));for(const key of [...stood.keys()])if(!keys.has(key))stood.delete(key);
      for(const w of waits){if(!stood.has(keyOf(w)))stood.set(keyOf(w),{since:Date.now(),clock:h('small'),call:caller(),past:createSkip(onSkip)});
        const at=stood.get(keyOf(w)),hint='提醒'+w.name;if(w.since)at.since=Date.parse(w.since);at.call.ids=onCall?w.ids:[];if(at.call.dataset.hint!==hint){at.call.dataset.hint=hint;at.call.setAttribute('aria-label',hint);}at.past.update(w.skip,self());}
      who.replaceChildren(...waits.map(w=>h('li.pl-who-item',{'data-state':w.state},h('b',{},w.name),h('span',{},w.label),stood.get(keyOf(w)).clock,stood.get(keyOf(w)).call,stood.get(keyOf(w)).past.button,w.text&&waits.length===1?h('q',{},w.text):null)));stand();}
    skeleton.hidden=!(m.thinking||m.loading)||!!feed.querySelector('.msg');
    const examples=m.examples||[];tryBox.hidden=!examples.length;
    if(JSON.stringify(examples)!==tryKey){tryKey=JSON.stringify(examples);tryRow.replaceChildren(...examples.map(text=>h('button.pl-try-act',{type:'button',
      onclick:()=>{input.value=text;onDraft(text);send.classList.remove('is-empty');input.focus();}},text)));}
    status.textContent=proseText(m.status);
    const n=m.notice;notice.hidden=!n;
    if(n){
      notice.dataset.tone=n.tone;noticeLabel.textContent=n.label;noticeText.textContent=proseText(n.text);noticeText.title=n.text;
      noticeDot.hidden=!n.text;noticeButton.textContent=n.action;noticeButton.hidden=!n.action;noticeButton.disabled=!!m.busy;
      // A way out (giving up the action) is offered quietly, never as the bar's main act.
      noticeButton.classList.toggle('is-quiet',!!n.quiet);
    }
    // While the table gathers there is nothing to say to the host; once the opening is being written the first words can be.
    // While the opening is written, how far it is stands where the button was: with the lobby up nothing else on the page moves.
    lobby.update(m.lobby||null,{busy:m.busy,writing:m.thinking?thinking:null,open:m.begins});
    if(!m.lobby&&thinking.parentNode!==feedWrap)skeleton.after(thinking);
    if(!host)composer.hidden=!!m.lobby&&!m.composer.closed&&!m.thinking;
    const c=m.composer,offers=c.closed?[]:c.quick||[],key=JSON.stringify([offers,!!m.busy]);
    if(key!==quickKey){
      quickKey=key;quick.hidden=!offers.length;
      quick.replaceChildren(...offers.map(o=>h('button.pl-quick-act',{type:'button',
        'aria-disabled':m.busy||!o.available?'true':null,title:o.available?'':o.reason,onclick:()=>{if(!m.busy&&o.available)onQuick(o);}},o.label)));
    }
    form.hidden=!!c.closed;lifecycle.hidden=!c.closed;lifecycleText.textContent=c.closed||'';if(loadSave)loadSave.hidden=!c.over;
    input.disabled=!c.editable;input.placeholder=c.placeholder;
    send.disabled=!c.canSend;
    if(c.word!==sendWord){sendWord=c.word;const plain=c.word==='发送';send.replaceChildren(plain?icon('send'):c.word);
      send.setAttribute('aria-label',c.word);if(plain)send.setAttribute('data-hint',c.word);else send.removeAttribute('data-hint');}
    send.classList.toggle('is-empty',c.needsText&&!input.value.trim());
  }
  function openMap(open){
    element.classList.toggle('is-map-open',open);mapClose.hidden=!open;mapEntry.setAttribute('aria-pressed',String(open));
    windows.spread(open);windows.toggle('map',open||fighting);
  }
  // No map image and no fight: text only, so there is no map to open either.
  // A place without a map shows its picture in the map window; with neither (and no fight) there is no map window.
  let noMap=false,picture=false;
  function sync(){
    const none=noMap&&!picture;element.classList.toggle('is-pictured',noMap&&picture);
    if(none===element.classList.contains('is-mapless'))return;
    element.classList.toggle('is-mapless',none);mapEntry.hidden=none;if(none)openMap(false);
  }
  const mapless=none=>{noMap=none;sync();};
  const pictured=shown=>{picture=shown;sync();};
  installHints();
  windows.layout();
  windows.toggle('map',false);
  element.addEventListener('dispose',()=>{detail.dispose();windows.dispose();for(const off of cleanups)off();},{once:true});
  // The local pictures were listed after the table was first drawn: the next update draws every face again.
  const redraw=()=>{partyKey='';turnsKey='';};
  // Somebody's portrait in the party's list, or else in the turn order: where a bubble of theirs comes from.
  const shownFace=(list,id,face)=>{const node=list.querySelector('[data-unit="'+CSS.escape(id)+'"] '+face),at=node?.getBoundingClientRect(),box=list.getBoundingClientRect();
    return at?.width&&at.top+at.height/2>=box.top&&at.top+at.height/2<=box.bottom?node:null;};
  const faceOf=id=>{const listed=shownFace(party,id,'.pl-seal'),turning=!listed&&shownFace(turns,id,'.pl-turn-face');return listed?{node:listed,side:'beside',list:party}:turning?{node:turning,side:'under'}:null;};
  return {element,units,drama,map,mapSlot,faceOf,get railed(){return element.classList.contains('is-railed');},barRow:()=>parseFloat(globalThis.getComputedStyle?.(element).getPropertyValue('--bar-h'))||0,zoomSlot,cardSlot,cardDock,placesSlot,table,input,update,redraw,openMap,mapless,pictured,windows,detail,get isMapless(){return element.classList.contains('is-mapless');},get mapOpen(){return element.classList.contains('is-map-open');}};
}
