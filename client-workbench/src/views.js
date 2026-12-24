import {h,pageHead as heading,confirmDialog,field} from './dom.js';
import {difficultyChoice} from './difficulty.js';

const input=(value='',attrs={})=>h('input',{type:'text',value,...attrs});
async function guarded(ctx,operation){try{await operation();}catch(error){ctx.report(error);}}

// The admin's rooms. Opening one takes a name and an adventure from the library, or a blank room
// whose own adventure is imported next.
export function renderCampaigns(mount,ctx){
  let disposed=false,adventures=[],chosen='',difficulty='standard';
  mount.classList.add('connect-wrap');
  mount.addEventListener('dispose',()=>{disposed=true;},{once:true});
  const name=input('',{required:true,maxLength:80,'aria-label':'房间名'});
  const choices=h('div.room-adventures',{role:'radiogroup','aria-label':'剧本'});
  const level=difficultyChoice(difficulty,value=>{difficulty=value;});
  const submit=h('button.btn.btn-primary',{type:'submit'},'创建');
  const cancel=h('button.btn.btn-ghost',{type:'button',onclick:()=>showCreate(false)},'取消');
  const form=h('form',{'aria-label':'创建房间'},field('房间名',name),h('div.f',{},h('span',{},'剧本'),choices),level,h('div.btn-row',{},submit,cancel));
  // Creating is the occasional task; the list stays the page and the form opens on demand.
  const creation=h('section.card',{hidden:true,'aria-label':'创建房间'},h('h3',{},'创建房间'),form);
  const open=h('button.btn.btn-primary',{type:'button','aria-expanded':'false',onclick:()=>showCreate(true)},'创建房间');
  function paint(){
    const option=(id,title,detail)=>h('label.room-adventure',{},h('input',{type:'radio',name:'adventure',value:id,checked:chosen===id,onchange:()=>{chosen=id;level.hidden=!id;}}),
      h('span',{},h('b',{},title),detail?h('small',{},detail):null));
    choices.replaceChildren(...adventures.map(a=>option(a.id,a.name,[a.levels,a.duration].filter(Boolean).join(' · '))),option('','导入自己的剧本',''));
  }
  async function showCreate(visible){
    if(disposed)return;
    creation.hidden=!visible;open.hidden=visible;open.setAttribute('aria-expanded',String(visible));
    if(!visible)return;
    name.focus?.();
    try{adventures=(await ctx.accountApi().roomSetup()).adventures;}catch(error){adventures=[];ctx.report(error);}
    if(disposed)return;
    chosen=adventures[0]?.id||'';level.hidden=!chosen;paint();
  }
  const list=h('section',{'aria-label':'房间'});
  mount.append(h('div.view',{},heading('房间',open),creation,list));
  campaignList(list,ctx,{isDisposed:()=>disposed,onEmpty:()=>void showCreate(true)});
  form.onsubmit=event=>{
    event.preventDefault();
    if(submit.disabled||disposed)return;
    return guarded(ctx,async()=>{
      const title=name.value.trim();
      if(!title)throw new Error('请输入房间名。');
      submit.disabled=true;
      try{await ctx.create({name:title,libraryId:chosen,...(chosen?{difficulty}:{})});}
      finally{if(!disposed)submit.disabled=false;}
    });
  };
}
// Each room is one row: its name, number and who sits there. The whole row opens it.
function campaignList(mount,ctx,{isDisposed,onEmpty}){
  let busy=false,rows=[];
  const api=ctx.accountApi(),list=h('div.room-list'),status=h('p',{role:'status'});
  const query=input('',{type:'search','aria-label':'搜索房间',placeholder:'房间名'});
  const search=h('div.room-search',{hidden:true},query);
  mount.append(search,status,list);
  query.addEventListener('input',draw);
  const number=value=>value?value.slice(0,4)+' '+value.slice(4):'';
  const open=c=>guarded(ctx,async()=>{if(busy||isDisposed())return;busy=true;draw();try{await ctx.openCampaign(c.id);}finally{busy=false;if(!isDisposed())draw();}});
  const remove=c=>guarded(ctx,async()=>{
    if(busy||isDisposed())return;
    const label=c.unavailable?c.id:c.name;
    if(!await confirmDialog({title:'删除「'+label+'」？',lines:['房间的剧情、角色、地图和存档会一并删除，玩家无法再进入。'],confirmText:'删除房间',danger:true})||isDisposed())return;
    busy=true;draw();
    try{await ctx.deleteRoom(c.id);ctx.notify('已删除「'+label+'」。');}
    finally{busy=false;await load();}
  });
  const row=c=>h('div.room-item',{},c.unavailable
    ?h('div.room-row.room-row-broken',{},h('b',{},c.name),h('span.mono',{},c.id),h('span',{},'损坏或不支持'))
    :h('button.room-row',{type:'button',disabled:busy,'data-archived':c.archived?'true':null,onclick:()=>open(c)},
      h('b',{},c.name),h('span.room-row-number',{},number(c.roomNumber)),h('span',{},(c.players||[]).join('、')),h('span',{},c.archived?'已归档':'')),
    h('button.room-delete',{type:'button',disabled:busy,'aria-label':'删除「'+(c.unavailable?c.id:c.name)+'」',onclick:()=>remove(c)},'删除'));
  function draw(){
    if(isDisposed())return;
    const text=query.value.trim().toLocaleLowerCase();
    const visible=rows.filter(c=>!text||(c.name+' '+(c.roomNumber||'')+' '+(c.unavailable?c.id:'')).toLocaleLowerCase().includes(text));
    search.hidden=rows.length<8;
    list.replaceChildren(...(visible.length?visible.map(row):[h('p.empty',{},rows.length?'没有符合条件的房间。':'还没有房间')]));
  }
  async function load(){
    if(busy||isDisposed())return;busy=true;status.textContent='正在读取房间…';
    try{
      const result=await api.campaigns();if(isDisposed())return;rows=result.campaigns;
      if(!rows.length)onEmpty();
      const unavailable=rows.filter(c=>c.unavailable).length;
      status.textContent=unavailable?unavailable+' 个房间损坏或不支持，其他房间可正常进入。':'';
    }catch(error){if(!isDisposed()){status.textContent='列表读取失败，请点顶栏「刷新」重试。';ctx.report(error);}}
    finally{busy=false;if(!isDisposed())draw();}
  }
  void load();
}
