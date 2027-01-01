// The board of the journal (server: Domain/TableNotes.cs): what the players write for themselves, the records they keep in sight,
// and the letters and maps they were handed. Read by the players and by the host, who hands things out here.
// ctx: snapshot, note(payload), maps(), read, watch(tell) → stop.
import {h,field} from './dom.js';
import {icon} from './icons.js';
import {glyph} from './glyphs.js';

export const LONGEST={title:60,text:4000};
const signOf=note=>note.kind==='clue'?'eye':note.kind==='handout'?(note.mapId?'map':'letter'):'note';
const NAMES={note:'笔记',clue:'线索',handout:'收到的'};
export const boardNotes=(snapshot,query='')=>(snapshot?.notes||[]).filter(n=>!query||(n.title+' '+n.text+' '+n.author).includes(query));
// The maps that can go out with a letter: those the players may see.
const sendable=maps=>(maps||[]).filter(m=>m&&m.published&&m.edition==='player'&&m.status==='ready');

export function tableBoard(ctx,{dialogs,isDisposed=()=>false}){
  const host=!!ctx.snapshot?.party?.isHost,error=h('p.error-box',{role:'alert',hidden:true}),list=h('div.board-notes');
  const add=h('button.btn.btn-sm',{type:'button',onclick:()=>edit()},icon('plus'),h('span',{},'写一条'));
  const give=host?h('button.btn.btn-sm',{type:'button',onclick:()=>handOut()},glyph('letter'),h('span',{},'发一份')):null;
  // What was just taken off is one press away; everything lately taken off, by anybody, is behind the button.
  const undo=h('div.board-undo',{role:'status',hidden:true}),taken=h('button.btn.btn-sm.board-taken',{type:'button',hidden:true,onclick:()=>takenList()},h('span',{},'拿掉的'));
  const root=h('div.board',{},h('div.board-top',{},add,give,undo,taken),error,list);
  let pictures=new Map();
  const closed=()=>isDisposed();
  // quiet: whoever asked shows a refusal in a place of its own.
  async function send(payload,quiet=false){
    error.hidden=true;
    try{await ctx.note(payload);if(!closed())draw();return true;}
    catch(reason){if(!closed()){if(!quiet){error.textContent=reason.message;error.hidden=false;}draw();}return reason;}
  }
  // A map's picture, read once.
  function picture(mapId){
    const map=(ctx.maps?.()||[]).find(m=>m?.id===mapId);
    if(!pictures.has(mapId)&&map)pictures.set(mapId,Promise.resolve(ctx.read('map-image',{mapId,contentHash:map.contentHash})).then(blob=>URL.createObjectURL(blob)));
    const node=h('img.board-map',{alt:map?.title||'地图',hidden:true});
    pictures.get(mapId)?.then(url=>{node.src=url;node.hidden=false;}).catch(()=>{});
    return node;
  }
  // ready: whether it can go out as it is filled in now.
  function form(title,rows,send,word,ready=()=>true){
    dialogs.open({title,wide:false,render:({body,close})=>{
      const wrong=h('p.error-box',{role:'alert',hidden:true}),go=h('button.btn.btn-primary',{type:'submit'},word);
      const node=h('form.board-form',{onsubmit:async event=>{
        event.preventDefault();go.disabled=true;wrong.hidden=true;
        const done=await send();if(done===true)return close();
        go.disabled=false;wrong.textContent=done.message;wrong.hidden=false;
      }},...rows,wrong,h('div.btn-row',{},go));
      const check=()=>{go.disabled=!ready();};node.addEventListener('change',check);check();
      body.append(node);
    }});
  }
  // Changed by somebody else meanwhile, what they wrote stands over one's own draft: the next press keeps the draft, or theirs is taken.
  // Taken off the board meanwhile, the draft becomes a note of its own.
  function edit(note=null){
    const title=h('input',{type:'text',maxLength:LONGEST.title,value:note?.title||''}),text=h('textarea',{rows:8,maxLength:LONGEST.text});text.value=note?.text||'';
    const theirs=h('div.board-theirs',{hidden:true});
    async function save(){
      const done=await send({operation:'write',title:title.value,text:text.value,...(note?{noteId:note.id,revision:note.revision}:{})},true);
      if(done===true||!note)return done;
      const now=(ctx.snapshot?.notes||[]).find(n=>n.id===note.id);
      if(!now){note=null;theirs.hidden=true;return new Error('这条已经被拿掉了。再按一次「保存」，会另存成新的一条。');}
      if(now.revision===note.revision)return done;
      note=now;theirs.hidden=false;text.rows=5;
      theirs.replaceChildren(h('b',{},now.title||'现在写着'),h('p',{},now.text),h('button.btn.btn-sm',{type:'button',onclick:()=>{title.value=now.title;text.value=now.text;theirs.hidden=true;text.focus();}},'换成这份'));
      return new Error('刚被别人改过，上面是新的。再按一次「保存」，用你写的盖过去。');
    }
    form(note?'改笔记':'写一条',[theirs,field('标题',title),field('内容',text)],save,'保存');
  }
  function handOut(){
    const maps=sendable(ctx.maps?.()),members=(ctx.snapshot.party?.members||[]).filter(m=>m?.role==='player'&&!m.revoked&&m.character);
    const title=h('input',{type:'text',required:true,maxLength:LONGEST.title}),text=h('textarea',{rows:8,maxLength:LONGEST.text});
    const map=h('select',{},h('option',{value:''},'不附地图'),...maps.map(m=>h('option',{value:m.id},m.title)));
    // Everybody ticked is the whole table and goes without names; with nobody ticked there is nobody to send it to.
    const whom=members.map(m=>[m.id,h('input',{type:'checkbox',checked:true})]),picked=()=>whom.filter(([,box])=>box.checked).map(([id])=>id);
    form('发一份',[field('名称',title),field('原文',text),maps.length?field('地图',map):null,
      members.length>1?h('div.f',{role:'group','aria-label':'交给'},h('span',{},'交给'),h('div.board-whom',{},...members.map((m,i)=>h('label.check',{},whom[i][1],h('span',{},m.character.name))))):null].filter(Boolean),
      ()=>send({operation:'give',title:title.value,text:text.value,mapId:map.value||null,...(picked().length<whom.length?{to:picked()}:{})},true),'发出',()=>!whom.length||picked().length>0);
  }
  function read(note){
    dialogs.open({title:note.title||NAMES[note.kind],wide:!!note.mapId,render:({body})=>body.append(h('div.board-read',{'data-kind':note.kind},note.mapId?picture(note.mapId):null,note.text?h('p',{},note.text):null))});
  }
  const nameOf=note=>note.title||note.text.split('\n')[0].slice(0,20);
  async function restore(id){
    const done=await send({operation:'restore',noteId:id});
    if(done===true){undo.hidden=true;undo.replaceChildren();}
    return done;
  }
  async function takeOff(note){
    if(await send({operation:'remove',noteId:note.id})!==true||closed())return;
    const back=h('button.btn.btn-sm',{type:'button',onclick:()=>restore(note.id)},'撤销');
    undo.replaceChildren(h('span',{},'拿掉了「'+nameOf(note)+'」'),back);undo.hidden=false;back.focus();
  }
  function takenList(){
    dialogs.open({title:'拿掉的',wide:false,render:({body,close})=>{
      const show=()=>{
        const notes=ctx.snapshot?.notesTaken||[];if(!notes.length)return close();
        body.replaceChildren(h('ul.board-gone',{},...notes.map(note=>h('li',{},glyph(signOf(note),NAMES[note.kind]),
          h('div',{},h('b',{},nameOf(note)),h('small',{},note.by+'拿掉的')),
          h('button.btn.btn-sm',{type:'button','aria-label':'放回「'+nameOf(note)+'」',onclick:async event=>{event.currentTarget.disabled=true;await restore(note.id);show();}},'放回去')))));
      };
      show();
    }});
  }
  // Its name stands beside the sign where there is no pointer to rest on it.
  const act=(label,sign,run,does=label)=>h('button.board-act',{type:'button','data-does':does,'aria-label':label,'data-hint':label,onclick:run},sign,h('span.board-act-name',{},label));
  function card(note){
    const only=note.private?(note.private.length===1&&!host?'只有你看过':'只有'+note.private.join('、')+'看过'):'';
    return h('article.board-note',{'data-id':note.id,'data-kind':note.kind,'data-pinned':String(note.pinned)},
      h('button.board-open',{type:'button',onclick:()=>read(note)},
        h('span.board-head',{},glyph(signOf(note),NAMES[note.kind]),h('b',{},note.title||note.text.split('\n')[0])),
        note.text&&note.title?h('span.board-text',{},note.text):null),
      h('footer.board-foot',{},h('span',{},only||note.author),
        h('span.board-acts',{},
          note.private?act('给大家看',glyph('people'),()=>send({operation:'show',noteId:note.id})):null,
          note.kind==='note'?act('改',icon('edit'),()=>edit(note)):null,
          note.kind==='clue'?null:act(note.pinned?'取下':'钉住',glyph('pin'),()=>send({operation:'pin',noteId:note.id,on:!note.pinned}),'pin'),
          note.kind!=='handout'||host?act('拿掉',icon('x'),()=>takeOff(note)):null)));
  }
  // Drawn again with every change in the room: a card whose note is as it was stays the card it is, and whoever was on a button of
  // another is on that button again.
  let query='',cards=new Map();
  function draw(text=query){
    taken.hidden=!(ctx.snapshot?.notesTaken||[]).length;
    query=text;const notes=boardNotes(ctx.snapshot,query),on=document.activeElement,at=list.contains?.(on)?on:null;
    const [id,does]=at?[at.closest('.board-note')?.dataset.id,at.dataset.does]:[];
    const next=new Map(notes.map(note=>{const key=JSON.stringify(note),had=cards.get(note.id);return [note.id,had?.key===key?had:{key,node:card(note)}];}));
    const nodes=notes.length?[...next.values()].map(c=>c.node):[h('p.empty',{},query?'没有符合条件的':'还没有笔记')];
    cards=next;
    if(nodes.length!==list.children.length||nodes.some((node,i)=>node!==list.children[i]))list.replaceChildren(...nodes);
    if(at&&!list.contains(at)){const again=next.get(id)?.node;[...again?.querySelectorAll('button')||[]].find(b=>b.dataset.does===does)?.focus({preventScroll:true});}
  }
  const stop=ctx.watch?.(()=>{if(!closed())draw();});
  root.addEventListener('dispose',()=>{stop?.();for(const p of pictures.values())p.then(URL.revokeObjectURL).catch(()=>{});pictures=new Map();},{once:true});
  draw();
  return {element:root,draw,dispose:()=>root.dispatchEvent(new Event('dispose'))};
}
// Whether this record is kept in sight, and the button that puts it there or takes it down.
export function clueButton(ctx,record){
  const on=(ctx.snapshot?.notes||[]).some(n=>n.memoryId===record.id);
  return h('button.board-act',{type:'button','aria-pressed':String(on),'aria-label':on?'从看板取下':'钉到看板','data-hint':on?'从看板取下':'钉到看板',
    onclick:async event=>{const node=event.currentTarget;node.disabled=true;try{await ctx.note({operation:'clue',memoryId:record.id,on:!on});node.replaceWith(clueButton(ctx,record));}catch(error){node.disabled=false;ctx.report?.(error);}}},glyph('pin'),h('span.board-act-name',{},on?'取下':'钉住'));
}
