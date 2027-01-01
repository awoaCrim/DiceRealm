// Going on without somebody the table has long waited for: a button beside the bell, there once the server allows it. Each of the
// others may press it, and past half of them the wait is settled the plain way (docs/adventure-sessions.md, party/skip).
import {h} from '../dom.js';

// What becomes of what they owe.
const THEN={turn:'替TA行动：够得着就打，够不着就闪避',react:'替TA放弃反应、照常豁免',roll:'替TA掷骰',initiative:'替TA掷骰',consent:'当TA点了头',choice:'放下TA没选的那件事'};
const NAMED=(text,name)=>text.replaceAll('TA',name);
// onSkip(ids). The button keeps its place while the votes come in: update(skip, self) with the entries of seatsModel.
export function createSkip(onSkip){
  let list=[],key='',open=false;
  const button=h('button.pl-skip',{type:'button',hidden:true,onclick:()=>{const mine=due().filter(x=>!x.voted);if(mine.length){button.disabled=true;onSkip(mine.map(x=>x.id));setTimeout(()=>{button.disabled=due().every(x=>x.voted);},1500);}}});
  const due=()=>list.filter(x=>Date.now()>=x.at);
  function draw(){
    const now=due(),next=JSON.stringify(now);if(next===key&&open===now.length>0)return;key=next;open=now.length>0;
    button.hidden=!open;if(!open)return;
    // Several are waited on together: the one furthest from being agreed on stands for them.
    const least=now.reduce((a,b)=>b.need-b.votes.length>a.need-a.votes.length?b:a),voted=now.every(x=>x.voted),names=now.map(x=>x.name).join('、');
    button.textContent='跳过'+(least.need>1?' '+least.votes.length+'/'+least.need:'');button.disabled=voted;
    button.setAttribute('aria-label','跳过'+names+(least.need>1?'，已有 '+least.votes.length+' 人同意，要 '+least.need+' 人':''));
    button.dataset.hint=NAMED(THEN[least.state]||'',now.length>1?'他们':least.name);
  }
  return {button,tick:draw,update(skip=[],self=''){list=skip.map(x=>({...x,voted:x.votes.includes(self)}));draw();}};
}
// Who would go on without this seat: what they are told, each time another one agrees.
export function pressed(before,after,self,names){
  const mine=list=>list.find(s=>s.actorId===self),was=mine(before),now=mine(after),old=was?.since===now?.since&&was?.state===now?.state?was?.skipVotes||[]:[];
  return (now?.skipVotes||[]).filter(id=>!old.includes(id)).map(id=>({by:id,name:names([id]),votes:now.skipVotes.length,need:now.skipNeed||1}));
}
