// The journal's board, what is kept outside the packs, and the comparison a page makes before it draws again.
import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom,tick} from './dom-shim.mjs';

installDom();
const {same}=await import('../src/same.js');
const {createHands}=await import('../src/play/hands.js');
const {boardNotes,tableBoard}=await import('../src/table-notes.js');
const {prepare}=await import('../src/api.js');
const {news}=await import('../src/play/alerts.js');

test('two readings of the room are the same when they say the same',()=>{
  const a={v:1,list:[{x:1},{y:null}],o:{k:'a'}};
  assert.equal(same(a,JSON.parse(JSON.stringify(a))),true);
  for(const other of [{...a,v:2},{...a,list:[{x:1}]},{...a,extra:undefined},{...a,o:['a']},null])assert.equal(same(a,other),false);
});

const wagon={id:'w',name:'货车',kind:'wagon',withParty:true,here:true,place:'',moves:true,items:[{id:'stock:w:shovel',itemId:'shovel',name:'铲子',quantity:3,unit:'把',look:''}]};
const room=(extra={})=>({party:{selfActorId:'a',members:[]},character:{conditions:[]},stores:[wagon],...extra});
test('things go into the wagon and out of it, and it is left or taken along; not in a fight, and not from afar',()=>{
  const sent=[];let s=room();const hands=createHands({snapshot:()=>s,send:p=>sent.push(p),portrait:()=>null}),label=nodes=>nodes.map(n=>n.textContent);
  const rope={id:'rope',name:'绳子',quantity:1};
  assert.deepEqual(label(hands.forItem(rope)),['放进货车']);hands.forItem(rope)[0].dispatchEvent('click');
  hands.forStored(wagon,wagon.items[0]).at(-1).dispatchEvent('click');hands.carry(wagon).dispatchEvent('click');
  assert.deepEqual(sent,[{operation:'stow',itemId:'rope',quantity:1,to:'w'},{operation:'fetch',itemId:'stock:w:shovel',quantity:1,from:'w'},{operation:'carry',to:'w',on:false}]);
  s=room({combat:{status:'active',activeActorId:'a'}});assert.deepEqual([hands.forItem(rope).length,hands.carry(wagon)],[0,null]);
  s=room({stores:[{...wagon,here:false,withParty:false,place:'路口'}]});assert.deepEqual([hands.forItem(rope).length,hands.forStored(s.stores[0],wagon.items[0]).length],[0,0]);
});

test('the board shows what this seat may read and offers what may be done with it',async()=>{
  const notes=[{id:'1',kind:'note',title:'攻门',text:'先熄灯',author:'铁锋',mine:false,revision:1,pinned:true},
    {id:'2',kind:'handout',title:'刚铎的信',text:'别走大路。',author:'',revision:1,pinned:false,private:['阿瓜']}];
  assert.deepEqual(boardNotes({notes},'大路').map(n=>n.id),['2']);
  const board=tableBoard({snapshot:{notes,party:{selfActorId:'b',members:[]}},note:async()=>{}},{dialogs:{open(){}}}).element;
  const acts=board.querySelectorAll('.board-note').map(n=>n.querySelectorAll('.board-act').map(b=>b.getAttribute('aria-label')));
  assert.deepEqual(acts,[['改','取下','拿掉'],['给大家看','钉住']]);assert.match(board.textContent,/只有你看过/);assert.doesNotMatch(board.textContent,/发一份/);
  // Taken off by a slip: one press puts it back, and what others took off is behind a button.
  const sent=[],ctx={snapshot:{notes,party:{selfActorId:'b',members:[]}},note:async p=>{sent.push(p.operation+':'+p.noteId);ctx.snapshot=p.operation==='remove'?{...ctx.snapshot,notes:[notes[1]],notesTaken:[{id:'1',kind:'note',title:'攻门',text:'先熄灯',by:'阿瓜'}]}:{...ctx.snapshot,notes,notesTaken:undefined};}};
  const own=tableBoard(ctx,{dialogs:{open(){}}}).element,gone=()=>own.querySelector('.board-taken').hidden;
  assert.equal(gone(),true);own.querySelectorAll('.board-act')[2].dispatchEvent('click');await tick();
  assert.match(own.querySelector('.board-undo').textContent,/拿掉了「攻门」撤销/);assert.equal(gone(),false);
  own.querySelector('.board-undo').querySelector('button').dispatchEvent('click');await tick();
  assert.deepEqual(sent,['remove:1','restore:1']);assert.deepEqual([own.querySelector('.board-undo').hidden,gone(),own.querySelectorAll('.board-note').length],[true,true,2]);
  assert.deepEqual(prepare('party/notes',{requestId:'r',operation:'pin',noteId:'1',on:false}),{requestId:'r',operation:'pin',noteId:'1',revision:0,title:null,text:null,on:false,memoryId:null,mapId:null,to:null});
  const party={selfActorId:'b',members:[]};
  assert.deepEqual(news({party,notes:[]},{party,notes}).map(n=>[n.sign,n.text,n.to]),[['letter','刚铎的信','board']]);
});

test('a draft outlives somebody else changing the note, and the hand stays where it was when the room moves on',async()=>{
  const note={id:'1',kind:'note',title:'攻门',text:'先熄灯',author:'铁锋',mine:true,revision:1,pinned:false},other={...note,id:'2',title:'口令'};
  const sent=[],ctx={snapshot:{notes:[note,other],party:{selfActorId:'b',members:[]}},note:async p=>{sent.push([p.noteId,p.revision,p.text]);
    if(sent.length===1){ctx.snapshot={...ctx.snapshot,notes:[{...note,text:'先点灯',revision:2},other]};throw new Error('409');}
    if(sent.length===3){ctx.snapshot={...ctx.snapshot,notes:[other]};throw new Error('409');}}};
  let body,shut=0;const view=tableBoard(ctx,{dialogs:{open:v=>{body=document.createElement('div');v.render({body,close:()=>{shut++;}});}}}),board=view.element;
  const form=()=>body.querySelector('.board-form'),save=async()=>{form().dispatchEvent({type:'submit',preventDefault(){}});await tick();};
  const open=()=>board.querySelectorAll('.board-act').find(b=>b.getAttribute('aria-label')==='改').dispatchEvent('click');
  open();form().querySelector('textarea').value='先撞门';await save();
  assert.match(body.querySelector('.board-theirs').textContent,/先点灯/);assert.equal(form().querySelector('textarea').value,'先撞门','the draft is kept');
  await save();assert.deepEqual(sent,[['1',1,'先撞门'],['1',2,'先撞门']]);assert.equal(shut,1);
  // Taken off the board while it was being changed: the next press makes it a note of its own.
  open();await save();await save();assert.deepEqual(sent.at(-1).slice(0,2),[undefined,undefined]);assert.equal(shut,2);
  // Drawn again: what has not changed is the same card, and a button that was in hand is again.
  ctx.snapshot={...ctx.snapshot,notes:[note,other]};view.draw();const [first,second]=board.querySelectorAll('.board-note');
  first.querySelectorAll('.board-act')[1].focus();ctx.snapshot={...ctx.snapshot,notes:[{...note,pinned:true},{...other}]};view.draw();
  const now=board.querySelectorAll('.board-note');assert.ok(now[0]!==first&&now[1]===second);
  assert.equal(document.activeElement,now[0].querySelectorAll('.board-act')[1]);
});
