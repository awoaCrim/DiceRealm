// The table while it gathers: what the work is about, as the script wrote it, who is here and who is ready, and this seat's one
// button. Nothing here is the host's writing; the captain begins, and only then is the host asked.
import {h} from '../dom.js';
import {icon} from '../icons.js';
import {glyph} from '../glyphs.js';
import {briefRows} from '../brief.js';

// What the lobby shows for this seat; null once play has begun.
export function lobbyModel(s){
  const o=s?.opening;if(o?.needed!==true)return null;
  const self=s.party?.selfActorId,seats=(s.party?.members||[]).filter(m=>m&&!m.revoked&&m.character),ready=new Set(o.ready||[]);
  return {brief:o.brief||[],making:o.making||0,
    seats:seats.map(m=>({id:m.id,name:m.character.name,captain:m.id===o.captain,state:m.online===false?'away':m.id===o.captain||ready.has(m.id)?'ready':'waiting'})),
    // Alone, coming in is beginning; with others the captain says when, whoever is still missing.
    act:!seats.some(m=>m.id===self)?'':o.captain===self?seats.length>1||o.making?'begin':'enter':ready.has(self)?'unready':'ready',
    captain:seats.find(m=>m.id===o.captain&&m.id!==self)?.character.name||''};
}
const STATE={ready:'已准备',waiting:'还没准备',away:'离线'},ACT={begin:'开始跑团',enter:'进入冒险',ready:'准备',unready:'取消准备'};

export function createLobby({onBegin,onReady}){  // sure: who is not ready was read on the button, and the next press begins without them.
  const element=h('section.pl-lobby',{hidden:true});let key='',sure='';
  // open: play can begin now; the page has yet to read what is under way when it has just been opened. writing: the line that says how
  // far the opening is, once it is being written.
  function update(model,{busy=false,writing=null,open=true}={}){
    element.hidden=!model;if(!model)return void(key='');
    const next=JSON.stringify([model,busy,!!writing,open]);if(next===key)return;key=next;
    const act=writing?'':model.act,missing=act==='begin'?model.seats.filter(s=>s.state!=='ready'):[],who=[...missing.map(s=>s.name),...act==='begin'&&model.making?['还在建卡的 '+model.making+' 人']:[]].join('、');
    if(sure!==who)sure='';
    const press=()=>{
      if(act==='begin'&&who&&sure!==who){sure=who;button.textContent='不等'+who+'，开始';return;}
      sure='';act==='begin'||act==='enter'?onBegin():onReady(act==='ready');
    };
    const button=act?h('button.pl-lobby-act'+(act==='unready'?'':'.is-main'),{type:'button',disabled:busy||!open&&(act==='begin'||act==='enter'),onclick:press},sure?'不等'+who+'，开始':ACT[act]):null;
    element.replaceChildren(...[h('div.pl-lobby-read',{tabindex:'0'},model.brief.length?briefRows(model.brief):null),
      h('div.pl-lobby-foot',{},
      // Ready is a tick, away is faint, whoever begins wears the crown; the words are on hover.
      model.seats.length>1||model.making?h('ul.pl-lobby-seats',{'aria-label':'同桌的人'},...model.seats.map(s=>{
        const said=s.captain?'由'+(model.captain?s.name:'你')+'开始':STATE[s.state];
        return h('li',{'data-state':s.state,'data-hint':said,'aria-label':s.name+'，'+said},s.captain?glyph('crown'):s.state==='ready'?icon('check'):null,s.name);}),
        model.making?h('li',{'data-state':'away'},model.making+' 人在建卡'):null):null,
      model.captain&&act==='unready'?h('span',{},'等'+model.captain+'开始'):null,
      writing||button)]);
  }
  return {element,update};
}