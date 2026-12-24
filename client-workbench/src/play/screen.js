// The main adventure stage (spec/frontend/visual-game.md). The map (or, without one, the scene's picture)
// is the whole background. On it: a toolbar with the book and its entries, the turn order and the turn's
// actions, and tiles that share the page (windows.js): the story (with the input), the events (checks, rolls, the
// fight's records), the party, and what is read in detail (detail.js). Built once and updated in place so typing, focus and scroll survive every poll.
// The DM workbench uses the same table for the host (`host`): no input box, the host's own window and
// toolbar entries, and a party member opens that character.
import {h} from '../dom.js';
import {proseText} from '../rule-labels.js';
import {icon} from '../icons.js';
import {d20} from '../d20.js';
import {glyph,wordGlyph,pips} from '../glyphs.js';
import {art,hasArt,resourceArt} from './art.js';
import {installHints} from './hint.js';
import {soundOn,setSound,ambienceOn,setAmbienceOn,soundVolume,setVolume,ambience,music,musicVolume,setMusicVolume,fate} from './sfx.js';
import {pieceFor} from './music.js';
import {skyLight,WEATHER} from './sky.js';
import {createWindows} from './windows.js';
import {createDetail} from './detail.js';
import {createPop} from './pop.js';
import {danger,MEANS} from './model.js';
import {linkUnits} from './units.js';
import {memberLines} from './member-card.js';
import {ruleCard} from './rule-card.js';
import {ruleId} from './rulebook.js';
import {WORDS,dropOn} from './hands.js';

// What a member holds, as its picture (the spell, the action it pays for), else its sign.
const chipFace=s=>s.spell&&hasArt('spell',s.spell)?art('spell',s.spell):s.resource&&resourceArt(s.resource)||glyph(s.level?'gem':s.kind==='focus'?'focus':'spark');
// Death saves so far: three hearts, three skulls.
const saves=text=>{const m=/^死亡豁免 成功(\d) · 失败(\d)$/.exec(text);
  return m&&h('span.pl-saves',{'data-hint':text,role:'img','aria-label':text},glyph('heart'),pips(Number(m[1]),3),glyph('skull'),pips(Number(m[2]),3));};
const tagNode=text=>saves(text)||h('span.pl-tag',{},wordGlyph(text),text);
// A host turn can take from half a minute to several (provider speed varies). Past ten seconds the
// waiting line says how long it has been, so a slow answer does not look like a stuck page.
function waitClock(line){
  const clock=h('small.pl-wait');line.append(clock);
  let since=0,timer=0;
  const tick=()=>{
    const s=Math.floor((Date.now()-since)/1000);
    clock.textContent=s<10?'':'已等 '+(s<60?s+' 秒':Math.floor(s/60)+' 分 '+String(s%60).padStart(2,'0')+' 秒');
  };
  return shown=>{
    if(shown&&!since){since=Date.now();tick();timer=setInterval(tick,1000);}
    else if(!shown&&since){since=0;clearInterval(timer);clock.textContent='';}
  };
}

export function createScreen({feed,events,combat,onSend=()=>{},onDraft=()=>{},onNotice=()=>{},onCharacter=null,onJournal,onMap,onQuick=()=>{},onTab,onDisconnect,onWord=null,onHost=null,onHelp=null,onDrop=null,onUnit=()=>{},onHands=null,face=()=>null,
  onMember=null,onDraw=()=>{},onReport=()=>{},portrait=()=>null,rulebook=null,details=[],host=null}){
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
      h('span.pl-goal-text',{},h('span.pl-goal-label',{},'当前目标'),h('strong.pl-goal-title'+(now.title.length>8?'.is-long':''),{},now.title),step?h('span.pl-goal-step',{},step):null)),now);
    goals.replaceChildren(at,...(rest.length?[h('div.pl-goal-rest',{},...rest.slice(0,OTHERS).map(g=>card(h('button.pl-goal-other',{type:'button','aria-label':'设为当前目标：'+g.title,onclick:()=>pick(g)},glyph('flag'),h('span',{},g.title)),g)),
      rest.length>OTHERS?h('button.pl-goal-other',{type:'button','aria-label':'还有 '+(rest.length-OTHERS)+' 个目标，打开冒险手记',onclick:openJournal},'+'+(rest.length-OTHERS)):null)]:[]));
    // A new goal or a new step lights the plate up once.
    const word=now.title+'|'+step;if(goalNow&&goalNow!==word)at.classList.add('is-new');goalNow=word;
  }
  // Sound is on until the player turns it off; the choice stays on this browser.
  // A toolbar button is its picture and its name; the key shows on hover. The pictures are the local art's
  // gilded ones, or a sign where there is none; they are listed after the page starts, so `faces` draws them again.
  const PICTURES={story:['spells','book'],map:['map','sign'],party:['character','people'],events:['dice','die'],host:['host','star'],character:['character','helm'],more:['menu','']};
  const entryFaces=[],faces=()=>{for(const [node,id] of entryFaces){
    const [picture,sign]=PICTURES[id],face=()=>picture&&hasArt('interface',picture)?art('interface',picture):sign?glyph(sign):icon('more');
    // The party is the character's helmet twice over.
    node.replaceChildren(...(id==='party'&&hasArt('interface',picture)?[face(),face()]:[face()]));}};
  const entry=(sel,label,id,attrs,...rest)=>{const face=h('span.pl-entry-face',{'data-face':id,'aria-hidden':'true'});entryFaces.push([face,id]);
    return h('button.pl-entry'+sel,{type:'button','data-hint':label,...attrs},face,h('span.pl-entry-label',{},label),...rest);};
  // 更多 opens a small panel: the journal, the host's pages, the report, the sound and leaving.
  const switchButton=(label,on,set)=>{const b=h('button.pl-switch',{type:'button',role:'switch','aria-checked':String(on()),onclick:()=>{set(!on());b.setAttribute('aria-checked',String(on()));}},label);return b;};
  const volumeInput=h('input.pl-volume',{type:'range',min:'0',max:'100',step:'5','aria-label':'音量',value:String(Math.round(soundVolume()*100)),
    oninput:()=>setVolume(Number(volumeInput.value)/100)});
  const musicInput=h('input.pl-volume',{type:'range',min:'0',max:'100',step:'5','aria-label':'音乐音量',value:String(Math.round(musicVolume()*100)),
    oninput:()=>setMusicVolume(Number(musicInput.value)/100)});
  const row=(label,glyph,act,key='')=>h('button.pl-more-row',{type:'button',role:'menuitem',onclick:()=>{showMore(false);act();}},icon(glyph),h('span',{},label),key?h('kbd',{},key):null);
  // Only once a window has been moved or sized is there anything to put back.
  const resetRow=row('窗口复位','refresh',()=>windows.reset());
  const morePanel=h('div.pl-more-panel',{hidden:true,role:'menu','aria-label':'更多'},
    row(host?'世界记录':'冒险手记','book-open',onJournal,'J'),
    ...(host?.entries||[]).map(e=>row(e.label,e.icon,e.onClick)),
    row('冒险战报','flag',onReport),resetRow,
    h('div.pl-more-sound',{},switchButton('音效',soundOn,setSound),switchButton('环境音',ambienceOn,setAmbienceOn),
      h('label.pl-volume-row',{},h('span',{},'音乐'),musicInput),h('label.pl-volume-row',{},h('span',{},'总音量'),volumeInput)),
    row(host?'返回房间列表':'离开房间','logout',onDisconnect));
  // A press anywhere else puts the panel away.
  const outside=event=>{if(!morePanel.contains(event.target)&&!more.contains(event.target))showMore(false);};
  function showMore(on){
    morePanel.hidden=!on;more.setAttribute('aria-expanded',String(on));resetRow.hidden=!windows.moved();
    if(on){const box=more.getBoundingClientRect(),hud0=hud.getBoundingClientRect();morePanel.style.left=Math.round(box.left-hud0.left)+'px';
      more.ownerDocument.addEventListener('pointerdown',outside,{capture:true});}
    else more.ownerDocument.removeEventListener('pointerdown',outside,{capture:true});
  }
  const more=entry('','更多','more',{'aria-expanded':'false','aria-haspopup':'menu',onclick:()=>showMore(morePanel.hidden)});
  // A window's button is pressed while it is open; a dot says something new arrived while it was closed.
  const windowEntries=new Map([['story','剧情'],['party','队伍'],['events','事件'],...(host?[['host','主持']]:[])].map(([id,name])=>
    [id,entry('.pl-win-entry',name,id,{onclick:()=>{
      // What is read in detail has the side's room: a press on what it covers brings that back.
      if(detail.at&&id!=='story'&&windows.element.querySelector?.('[data-win='+id+']')?.hidden){detail.close();windows.toggle(id,true);}else windows.toggle(id);}},h('i.pl-unread',{'aria-hidden':'true'}))]));
  // A level earned and not yet taken marks the character's button until it is.
  const characterEntry=onCharacter?entry('.pl-win-entry','角色','character',{'data-key':'C','aria-pressed':'false',onclick:()=>onCharacter()},h('i.pl-unread',{'aria-hidden':'true'})):null;
  // Whoever runs the room and plays in it has the host's own controls in a menu here (host.js).
  const hostEntry=onHost?entry('','主持','host',{'aria-haspopup':'menu'}):null;
  // The map is not on the table while exploring: this button (or M) spreads it over the table, and again closes it.
  const mapEntry=entry('.pl-win-entry','地图','map',{'data-key':'M','aria-pressed':'false',onclick:()=>onMap(!element.classList.contains('is-map-open'))});
  const windows=createWindows({host:!!host,onToggle:(id,open)=>{
    const entry=windowEntries.get(id),state=windows.state(id);if(!entry)return;
    entry.classList.toggle('has-unread',state.unread);
  },onLayout:at=>{
    place0=at;for(const [id,entry] of windowEntries)entry.setAttribute('aria-pressed',String(at.shown.has(id)));placeBar();}});
  let place0={map:null,room:0,spread:false};
  const detail=createDetail({onChange:id=>characterEntry?.setAttribute('aria-pressed',String(id==='character'))});
  // The fight's action bar sits along the bottom of the map window, no wider than it (its slots wrap),
  // so it never covers the story beside it; with the map closed it centres on the table. In a fight a
  // decision card (a spell's targets, a roll) opens just above the bar, where the player is looking.
  // The turn order hangs from the top of the map window the same way, under its title bar.
  let turnStrip=null;
  const cardDock=h('div.pl-card-dock'),dock=h('div.pl-dock',{},cardDock,combat);
  function placeBar(){
    if(!dock.style?.setProperty)return;
    // Spread out, the map is the whole page: the turn order hangs right under the toolbar.
    const {map:r,room:wide,spread}=place0;
    // Beside an open sheet the bar gives up the room's name before anything that changes.
    hud.classList.toggle('is-tight',wide<1020);
    element.style.setProperty('--room',wide+'px');element.style.setProperty('--map-x',r?Math.round(r.x+r.w/2)+'px':'50%');
    dock.style.setProperty('--bar-x',r?Math.round(r.x+r.w/2)+'px':'50%');
    const room=r?Math.max(320,Math.round(r.w-32)):(globalThis.innerWidth||1440)-48;
    dock.style.setProperty('--bar-w',room+'px');
    combat.dispatchEvent?.(new CustomEvent('fit',{detail:room}));
    if(turnStrip){
      const head=spread?hud.offsetTop+hud.offsetHeight:52;
      turnStrip.style.left=r?Math.round(r.x+r.w/2)+'px':'';turnStrip.style.top=r?Math.round(r.y+head+12)+'px':'';turnStrip.style.maxWidth=room+'px';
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
  // The game table: the background under every window (spec/frontend/visual-game.md).
  const table=h('div.pl-table',{'aria-hidden':'true'});
  // The toolbar rests folded into its seal and opens out while the pointer or focus is on it, folding back
  // a moment after it leaves. Pressing the seal pins it open (or folds it again); that choice is remembered.
  const HUD_KEY='dicerealm.play.hud.v2';
  let folded=true;
  try{folded=localStorage.getItem(HUD_KEY)!=='open';}catch{/* Rests folded. */}
  const sealButton=h('button.pl-book-seal',{type:'button',onclick:()=>fold(!folded)},d20());
  const hudInner=h('div.pl-hud-inner');
  const hudBody=h('div.pl-hud-body',{},hudInner);
  function fold(on,remember=true){
    folded=on;
    if(remember)try{localStorage.setItem(HUD_KEY,on?'folded':'open');}catch{/* Not remembered. */}
    hud.classList.add('is-folding');hud.classList.toggle('is-folded',on);
    sealButton.setAttribute('aria-expanded',String(!on));sealButton.title=on?'固定展开工具条':'收起工具条';sealButton.setAttribute('aria-label',sealButton.title);
    clearTimeout(fold.timer);fold.timer=setTimeout(()=>hud.classList.remove('is-folding'),360);
  }
  const hud=h('header.pl-hud',{},sealButton,hudBody,clock,who,morePanel);
  const [storyEntry,...restEntries]=windowEntries.values();
  hudInner.append(h('div.pl-brand-text',{},title,sub),
    h('nav.pl-menu',{'aria-label':'入口'},storyEntry,mapEntry,...restEntries,
      characterEntry,hostEntry,more),placesSlot);
  fold(folded,false);

  const place=h('h2.pl-place');
  // The story and the fights are read apart: one tab each, and a fight picked when there are several.
  let fightList=[],fightKey='';
  const storyTab=h('button.pl-tab',{type:'button',role:'tab',onclick:()=>onTab(null)},'剧情');
  const fightTab=h('button.pl-tab',{type:'button',role:'tab',onclick:()=>onTab(fightList[0]?.id||null)},'战斗');
  const fightPick=h('select.pl-fight-pick',{'aria-label':'战斗',onchange:()=>onTab(fightPick.value)});
  const tabs=h('div.pl-tabs',{role:'tablist',hidden:true},storyTab,fightTab,fightPick);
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
  const tryRow=h('div.pl-try-acts'),tryBox=h('div.pl-try',{hidden:true},tryRow,h('p.pl-try-note',{},'做不到的事，主持会告诉你原因和别的办法。'));
  let tryKey='';
  // The host's question, whole, where the story ends: the notice bar only says to answer below.
  const askText=h('span'),ask=h('p.pl-ask',{hidden:true},h('span.pl-ask-tag',{},'主持提问'),askText);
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
  input.addEventListener('input',()=>{onDraft(input.value);send.classList.toggle('is-empty',!input.value.trim());});
  input.addEventListener('focus',()=>composer.classList.add('is-focus'));
  input.addEventListener('blur',()=>composer.classList.remove('is-focus'));
  // The place's name heads the story window; its description and the fight are told by the story and the turn order.
  let fighting=false;
  windows.add('story',{title:place,label:'剧情',head:[tabs],body:[h('div.pl-feed-wrap',{},feed,skeleton,thinking,asked,ask,writing,tryBox),cardSlot,status,composer]});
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
  detail.attach(windows,details);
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
  const element=h('div.pl-stage'+(host?'.is-host':''),{},table,windows.element,turns,dock,hud,arrival,fateCard);
  // One hover card (visual-v3 §5): beside the entry under the pointer or keyboard focus.
  const pop=createPop(element);
  // Pointing at a combatant anywhere lights the same one everywhere (units.js); a press on it in a list finds it on the map.
  const units=linkUnits(element),find=id=>{pop.hide();units.pick(id);onUnit(id);};
  if(handsButton)pop.menu(handsButton,()=>onHands(handsButton,pop));
  // Who each seat is waited on for, seat by seat, with the words the host is on in full.
  pop.hover(who,()=>waiting.flatMap(w=>w.each||[]).length?[h('dl.pl-hc-rows',{},...waiting.flatMap(w=>w.each||[]).flatMap(x=>[h('dt',{},x.name),h('dd',{},x.label,x.text?h('q',{},x.text):null)]))]:[],{delay:120,side:'under'});
  if(hostEntry)pop.menu(hostEntry,onHost);
  if(gesture)pop.menu(gesture,()=>Object.entries(WORDS).map(([id,word])=>h('button.btn.btn-sm',{type:'button',onclick:()=>onWord(id)},word)));
  function goalLines(g){
    return [h('p.pl-hc-name',{},g.title),g.sub?h('p.pl-hc-sub',{},g.sub):null,
      g.summary?h('p.pl-hc-text',{},g.summary):null,
      g.objectives.length?h('ul.pl-hc-goals',{},...g.objectives.map(o=>h('li'+(o.done?'.is-done':''),{},h('i',{'aria-hidden':'true'},o.done?'✓':'○'),o.text))):null];
  }

  // A resource or a spell at work: its name, what is left and when it comes back, at once; then the spell's own text.
  function chip(s,node){pop.hover(node,()=>ruleCard(rulebook,s.spell?ruleId.spell(s.spell):'',s.text,s.facts),{delay:0});return node;}
  // A condition's rule, on the word itself.
  function tagged(m,text){const node=tagNode(text),id=m.conditions?.[text];if(id||MEANS[text])pop.hover(node,()=>ruleCard(rulebook,id?ruleId.condition(id):'',text,MEANS[text]),{delay:0});return node;}
  let partyKey='';
  function drawParty(list){
    // The turn order runs along the top; here one's own side comes first, then its foes, and those out of the fight last on theirs.
    const members=[...list].sort((a,b)=>(a.foe?1:0)-(b.foe?1:0)||(a.gone?1:0)-(b.gone?1:0));
    // A member's seal is their portrait once it is drawn, else their class's picture, else a letter; a
    // foe's, its painted portrait once ready.
    const pictures=members.map(m=>m.foe?(f=>f?.classList?.contains('is-weapon')?null:f)(face(m.id)):portrait(m.id));
    const key=JSON.stringify([members,pictures.map(p=>p?.getAttribute?.('src')||'')]);if(key===partyKey)return;partyKey=key;
    party.replaceChildren(...members.map((m,i)=>{
      // How someone stands is a sign beside their name; everyone has a bar, but only your own has numbers.
      const wound=['完好','轻伤'].includes(m.health)?null:h('span.pl-wound',{'data-level':m.health==='重伤'?'grave':m.health==='浴血'?'hurt':'out'},m.health);
      // In a fight the entry finds its token and the face opens the sheet; out of one the whole entry does.
      const fighter=m.foe!=null,sheet=openMember&&!m.foe?()=>{pop.hide();openMember(m.id);}:null;
      const entry=h('li.pl-member'+(m.self?'.is-me':'')+(m.foe?'.is-foe':'')+(m.current?'.is-current':'')+(m.gone?'.is-gone':''),
        {tabindex:'0','data-unit':m.id,'aria-label':m.name+(m.self?'（你）':'')+(m.current?'，正在行动':'')+' · '+(m.self?'生命 '+m.hp+'/'+m.maxHp:m.health)+
          (m.card.rows.length?'；'+m.card.rows.map(([label,value])=>label+' '+value).join('，'):''),
          onclick:event=>{if(fighter&&!(sheet&&event.target.closest?.('.pl-seal')))find(m.id);else sheet?.();},
          onkeydown:event=>{if(event.key==='Enter'){if(sheet)sheet();else find(m.id);}}},
        h('span.pl-seal'+(pictures[i]?'.is-portrait':''),{'aria-hidden':'true'},pictures[i]||(hasArt('class',m.classId)?art('class',m.classId):h('i',{},m.name.slice(0,1)||'?'))),
        h('div.pl-m-body',{},
          h('p.pl-m-line1',{},h('span.pl-m-name',{},m.name),m.self?h('span.pl-m-you',{},'你'):null,wound,
            m.ac!=null?h('span.pl-ac',{'data-hint':'护甲等级',role:'img','aria-label':'护甲等级 '+m.ac},glyph('shield'),String(m.ac)):null),
          h('p.pl-m-line2',{},h('span.pl-hp'+(m.foe?'.is-foe':''),{'aria-hidden':'true'},hpFill(m)),m.self||m.exact?h('span.pl-hp-n',{},m.hp+'/'+m.maxHp):null),
          m.tags.length?h('p.pl-tags',{},...m.tags.map(t=>tagged(m,t))):null,
          m.status?.length?h('p.pl-m-status',{},...m.status.map(s=>chip(s,h('span.pl-chip-s'+(s.maximum>0&&s.current<=0?'.is-spent':''),{'data-kind':s.kind,role:'img','aria-label':[s.text,s.facts].filter(Boolean).join('，')},
            chipFace(s),h('span.pl-chip-tag',{},s.tag),s.maximum>0?h('b',{},s.current+'/'+s.maximum):null)))):null),
        m.draw?h('button.pl-m-draw',{type:'button','data-hint':'生成我的角色像','aria-label':'生成我的角色像',onclick:event=>{event.stopPropagation();event.currentTarget.disabled=true;onDraw(m.draw);}},icon('sparkles')):null,
        // Standing by a teammate for their next ability check.
        m.helped!=null&&onHelp?h('button.pl-m-help',{type:'button','aria-pressed':String(m.helped),'data-hint':m.helped?'不再协助':'协助：下次检定用你熟练的技能时有优势','aria-label':(m.helped?'不再协助':'协助')+m.name,
          onclick:event=>{event.stopPropagation();onHelp(m.id,!m.helped);}},icon('hand')):null,
        m.said?h('span.pl-m-said',{role:'status'},m.said):null);
      if(!m.self&&!m.foe&&onDrop)dropOn(entry,id=>onDrop(id,m.id,entry,pop));
      pop.hover(entry,()=>memberLines(m));
      return entry;
    }));
    // A long turn order keeps whoever is acting in view.
    party.querySelector('.is-current')?.scrollIntoView({block:'nearest'});
  }
  // Centred over the free table, but never under the toolbar: when they would meet it starts just past it.
  // The party's bars are true to size (only one's own has numbers), as on their map tokens; a foe's says no more than its wound does.
  const SHARE={完好:1,轻伤:.75,浴血:.5,重伤:.25,倒地:0,死亡:0};
  const hpShare=m=>!m.foe&&m.maxHp>0?Math.max(0,Math.min(1,m.hp/m.maxHp)):SHARE[m.health];
  let turnsKey='';
  function drawTurns(members,round){
    const pictures=members.map(m=>face(m.id));
    const key=JSON.stringify([members,round,pictures.map(p=>p?.getAttribute?.('src')||'')]);if(key===turnsKey)return;turnsKey=key;
    // The round heads the turn order.
    turns.replaceChildren(...(round?[h('li.pl-turn-round',{'aria-label':'第 '+round+' 轮',},h('b',{},String(round)),h('span',{},'轮'))]:[]),...members.map((m,i)=>{
      const share=hpShare(m),mark=m.mark;
      const bar=share==null?null:h('i');if(bar){bar.style.width=Math.round(share*100)+'%';if(!m.foe)bar.dataset.level=danger(share);}
      const entry=h('li.pl-turn'+(m.self?'.is-me':'')+(m.foe?'.is-foe':'')+(m.current?'.is-current':'')+(['倒地','死亡','投降'].includes(m.health)?'.is-down':''),
        {tabindex:'0','data-unit':m.id,'aria-label':m.name+(m.current?'，正在行动':'')+' · '+(m.self?'生命 '+m.hp+'/'+m.maxHp:m.health),
          onclick:()=>find(m.id),onkeydown:event=>{if(event.key==='Enter')find(m.id);}},
        h('span.pl-turn-face',{'aria-hidden':'true'},pictures[i]||(hasArt('class',m.classId)?art('class',m.classId):h('b',{},m.name.slice(0,1)||'?'))),
        mark?h('b.pl-turn-mark',{'aria-hidden':'true'},mark):null,bar?h('span.pl-turn-hp',{'aria-hidden':'true'},bar):null);
      pop.hover(entry,()=>memberLines(m),{side:'under'});
      return entry;
    }));
    turns.classList.toggle('is-many',members.length>8);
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
    // The card names the place; a state in brackets (伏击者已除) stays in the window's title.
    arriveTitle.textContent=c.place.replace(/（[^（）]*）$/,'')||c.place;arriveSub.textContent=[c.daypart,WEATHER[c.weather]].filter(Boolean).join(' · ');arriveSub.hidden=!arriveSub.textContent;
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
    // A place's state in brackets (（伏击者已除）) is the host's note, not its name. With several fights to pick from, the
    // picker says which one is being read.
    place.textContent=m.chapter.place.replace(/（[^（）]*）$/,'')||m.chapter.place;place.hidden=!!m.fights.current&&m.fights.list.length>1;
    if(characterEntry){characterEntry.classList.toggle('has-unread',m.book.levelUp);characterEntry.setAttribute('aria-label',m.book.levelUp?'角色，可以升级':'角色');}
    fightList=m.fights.list;tabs.hidden=!fightList.length;
    storyTab.setAttribute('aria-selected',String(!m.fights.current));fightTab.setAttribute('aria-selected',String(!!m.fights.current));
    const fights=JSON.stringify(fightList);
    if(fights!==fightKey){fightKey=fights;fightPick.replaceChildren(...fightList.map(f=>h('option',{value:f.id},f.label)));}
    fightPick.hidden=!m.fights.current||fightList.length<2;if(m.fights.current)fightPick.value=m.fights.current;
    // In a fight the turn order also runs along the top of the map.
    const fight=!!m.chapter.fight;turns.hidden=!fight;
    if(fight!==fighting){fighting=fight;element.classList.toggle('is-fighting',fight);windows.fight(fight);windows.toggle('map',fight||element.classList.contains('is-map-open'));}
    if(fight){drawTurns(m.party,m.chapter.round);placeBar();}
    drawParty(m.party);
    // In a fight the window is the turn order; the quests wait until it ends.
    drawGoals(m.goals);const after=!!m.goals.length&&!fight;if(after!==windows.state('goal').open)windows.toggle('goal',after);
    thinking.hidden=!m.thinking;thinkingClock(!!m.thinking);
    const at=Math.max(0,STAGES.indexOf(m.stage||'understand')),words=['理解行动',m.chapter.fight?'结算':'检定','描写'];
    stageNodes.forEach((node,i)=>{node.textContent=words[i];node.dataset.state=i<at?'done':i===at?'now':'';});
    ask.hidden=!m.ask;askText.textContent=m.ask||'';
    writing.hidden=!m.writing;writingText.textContent=m.writing||'';
    const questions=m.asked||[];
    if(JSON.stringify(questions)!==askedKey){askedKey=JSON.stringify(questions);asked.hidden=!questions.length;
      asked.replaceChildren(...questions.map(q=>h('p.pl-ask',{},h('span.pl-ask-tag',{},'主持问 '+q.name),h('span',{},q.question))));}
    const waits=m.who||[];waiting=waits;
    if(JSON.stringify(waits)!==whoKey){whoKey=JSON.stringify(waits);who.hidden=!waits.length;
      who.replaceChildren(...waits.map(w=>h('li.pl-who-item',{'data-state':w.state},h('b',{},w.name),h('span',{},w.label),w.text&&waits.length===1?h('q',{},w.text):null)));}
    skeleton.hidden=!(m.thinking||m.loading)||!!feed.querySelector('.msg');
    const examples=m.examples||[];tryBox.hidden=!examples.length;
    if(JSON.stringify(examples)!==tryKey){tryKey=JSON.stringify(examples);tryRow.replaceChildren(h('span.pl-try-label',{},'试试'),...examples.map(text=>h('button.pl-try-act',{type:'button',
      onclick:()=>{input.value=text;onDraft(text);send.classList.remove('is-empty');input.focus();}},text)));}
    status.textContent=proseText(m.status);
    const n=m.notice;notice.hidden=!n;
    if(n){
      notice.dataset.tone=n.tone;noticeLabel.textContent=n.label;noticeText.textContent=proseText(n.text);noticeText.title=n.text;
      noticeDot.hidden=!n.text;noticeButton.textContent=n.action;noticeButton.hidden=!n.action;noticeButton.disabled=!!m.busy;
      // A way out (giving up the action) is offered quietly, never as the bar's main act.
      noticeButton.classList.toggle('is-quiet',!!n.quiet);
    }
    const c=m.composer,offers=c.closed?[]:c.quick||[],key=JSON.stringify([offers,!!m.busy]);
    if(key!==quickKey){
      quickKey=key;quick.hidden=!offers.length;
      quick.replaceChildren(h('span.pl-quick-label',{},'现在可以'),...offers.map(o=>h('button.pl-quick-act',{type:'button',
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
  faces();installHints();
  windows.layout();
  windows.toggle('map',false);
  element.addEventListener('dispose',()=>{detail.dispose();windows.dispose();},{once:true});
  // The local pictures were listed after the table was first drawn: the next update draws every face again.
  const redraw=()=>{partyKey='';turnsKey='';faces();};
  return {element,units,drama,map,mapSlot,zoomSlot,cardSlot,cardDock,placesSlot,table,input,update,redraw,openMap,mapless,pictured,windows,detail,get isMapless(){return element.classList.contains('is-mapless');},get mapOpen(){return element.classList.contains('is-map-open');}};
}
