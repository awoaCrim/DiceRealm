// The decision card (visual-v3 §3, §5): roll consent, the action or spell choice, and picking one of
// several own actions. Only a decision opens it; a result goes to the events as one roll line. It sits in
// the story window above the input (in a fight, above the action bar), never dimming what is behind it.
// A choice of one's own (what to do, which spell, end the turn after all) is a light card at the button that asked for it:
// no frame, no way out drawn on it — Esc, the same button or a press elsewhere puts it away.
// Putting it away is never cancelling: it folds into a small plate where it stood, and a press opens it again. Every decision goes back to main.js.
import {h} from '../dom.js';
import {d20} from '../d20.js';
import {recordedCheckParts,edgeMark} from '../combat-log.js';
import {cardLines} from './combat.js';
import {actionLabel,abilityName,shownLabel} from '../rule-labels.js';
import {detailLines,playerText,rollWhy} from './wording.js';
import {art} from './art.js';
import {icon} from '../icons.js';
import {deathSaves} from '../glyphs.js';
import {pressAway} from './pop.js';

// The picture of what a choice uses: the spell, or the weapon.
const subjectArt=o=>!o.subject?null:art(['combat.cast','combat.react'].includes(o.kind)?'spell':'equipment',o.subject,o.label);

const modes={advantage:'优势',disadvantage:'劣势'};
const phases={working:'进行中',needsAnswer:'需要回答',needsConfirmation:'等待确认',ready:'可继续',stopping:'正在停止',delegated:'已交给战斗',blocked:'受阻'};
// The names of a modifier's terms (RollPreview.parts); the ability's is the ability itself.
const TERMS={proficiency:'熟练',expertise:'专精',feature:'特性',equipment:'装备',exhaustion:'力竭',ordeal:'复生磨难',alert:'警觉',cover:'掩护'};
const termName=(part,ability)=>part.kind==='ability'?abilityName(ability)||'属性':TERMS[part.kind]||part.kind;
// d20 + each named term before the roll; after it, the face, the terms and their sum. Without named terms (an attack) the
// modifier is one term.
function formula({face=null,parts,ability,modifier,total=null,mode}){
  // Nothing to add (a death save): the die stands alone.
  const terms=parts?.length?parts:modifier?[{kind:'',value:modifier}]:[];
  const term=(value,label,cls='')=>h('span.pl-term'+cls,{},h('b',{},value),label?h('small',{},label):null);
  return h('div.pl-formula',{},
    term(face??'d20',face==null&&modes[mode]?modes[mode]+' · 取'+(mode==='advantage'?'高':'低'):'','.is-die'),
    ...terms.flatMap(p=>[h('i',{},p.value<0?'−':'+'),term(String(Math.abs(p.value)),p.kind?termName(p,ability):'')]),
    ...terms.length&&total?[h('i',{},'='),total]:[]);
}
// What the die has to show: the difficulty less the modifier.
function needed(dc,modifier){
  const need=dc-modifier;
  return need<=1?'任何点数都成功':need>20?'骰到 20 也不够':'骰出 ≥ '+need+' 成功';
}

// What the roller spends that gives Advantage, on top of how the roll stands: with Disadvantage the two cancel out.
const lifted=(mode,use)=>!use.some(id=>id==='luck'||id.startsWith('help:'))?mode:mode==='disadvantage'?'normal':'advantage';
// A teammate standing by costs the roller nothing: their help is on unless it would change nothing or the player keeps it.
const offered=roll=>new Set((roll.aids||[]).filter(a=>!a.off&&a.id.startsWith('help:')&&roll.preview?.mode!=='advantage').map(a=>a.id));

// How long a thrown die is left lying, and when another decision waits behind it.
// FALLING: the die itself; the fight behind the card goes on once it lies still.
// LONGEST: however often the pointer moves over it; GLANCE: what is left of it once something else waits, however long it has lain.
const LANDED=6000,LANDED_NEXT=2400,FALLING=1600,LONGEST=15000,GLANCE=1200;
export function createCard(host,{onRoll,onCancelRoll,onChoose,onCancelIntent,onAnswer,onSelect,onAction,onShow=()=>{},onHide=()=>{},anchor=()=>null}){
  // aids: what the player chose to spend on the open roll (Luck Point, Heroic Inspiration, a Bardic die...), by roll.
  let view=null,aids={roll:'',chosen:new Set()};
  const rollWithAids=()=>onRoll([...aids.chosen].filter(id=>view?.roll?.aids?.some(a=>a.id===id)));
  const body=h('div.pl-card-in');
  const card=h('div.pl-card',{role:'dialog','aria-label':'待处理事项'},
    h('button.pl-card-close',{type:'button','aria-label':'收起','data-hint':'收起',onclick:()=>fold()},icon('chevron-down')),body);
  card.hidden=true;host.append(card);

  // A die to throw: the die is the button, its word under it; beside it what it is for and what it has to show.
  const thrown=(title,off,go,...rows)=>[h('button.pl-throw',{type:'button',disabled:off,'aria-label':'投掷：'+title,onclick:go},...rows.shift(),h('span.pl-throw-word',{},'投掷')),
    h('div.pl-roll-text',{},...rows)];
  const die=named=>[h('span.pl-die.is-idle',{},d20('roll-die'),named?h('span.pl-die-label',{},'d20'):null)];
  function rollView({roll,ready,note,busy,saves}){
    const preview=roll.preview,parts=preview?recordedCheckParts(preview):null;
    if(aids.roll!==roll.id)aids={roll:roll.id,chosen:offered(roll)};
    const sum=()=>formula({parts:preview.parts,ability:preview.ability,modifier:preview.modifier,mode:lifted(preview.mode,[...aids.chosen])});
    const shown=preview&&(preview.parts?.length||preview.modifier||modes[preview.mode]||roll.aids?.length)?sum():null;
    const toggles=(roll.aids||[]).map(aid=>h('button.pl-aid',{type:'button','aria-pressed':String(aids.chosen.has(aid.id)),disabled:busy||!!aid.off,
      onclick:event=>{aids.chosen.has(aid.id)?aids.chosen.delete(aid.id):aids.chosen.add(aid.id);event.currentTarget.setAttribute('aria-pressed',String(aids.chosen.has(aid.id)));
        shown?.replaceChildren(...sum().childNodes);}},aid.label));
    // A host-asked check is named by what it tests (威吓检定), not by the generic 行动检定.
    const named=!!parts&&(roll.asked===true||!!saves);
    const title=named?parts.label:shownLabel(roll.label)||'投掷';
    // What is tested heads the card when the title is the action's name (迎战河匪 · 先攻).
    return thrown(title,!ready||busy,()=>{throwing=roll.id;card.classList.add('is-throwing');rollWithAids();},die(roll.d20),
      parts&&!title.includes(parts.label)&&preview.testKind!=='attack'?h('p.pl-kicker',{},parts.label):null,h('h3.pl-card-title',{},title),
      // The server's description is written for the host; the rows below say the same for the player,
      // so its target and cost stand in only when there is no preview.
      !parts&&(roll.target||roll.description)?h('p.pl-card-why',{},rollWhy(roll,title)):null,
      parts&&parts.dc!=='—'?h('p.pl-card-dc',{},h('span',{},'难度'),h('b',{},parts.dc),
        preview.hasDc&&!preview.difficultyClasses?.length&&preview.modifier?h('em',{},needed(preview.dc,preview.modifier)):null):null,
      saves?deathSaves(saves):null,
      shown,
      preview?.why?h('p.pl-card-edge',{},edgeMark(preview)):null,
      toggles.length?h('div.pl-aids',{},...toggles):null,
      note?h('p.pl-card-note',{},note):null,
      // A fight the battle host took over has begun, and a death save comes back every turn: neither has a way out, nor has any save.
      roll.held||(roll.battleSessionId||saves||roll.preview?.testKind==='save')&&roll.available?null:h('button.pl-card-link',{type:'button',disabled:busy,onclick:()=>onCancelRoll()},'取消'));
  }
  // The option itself is the button; a lone one shows its 确定 as the card's main button.
  // The plate of a lone answer is its only words; beside several it repeats what each already says.
  const go=(count,label='确定')=>h('span.pl-option-go',{'aria-hidden':count>1?'true':null},count>1?'选择':label);
  // `consent`: a party move or rest of this seat's, waiting for the others to say yes.
  const answers={yes:'同意',no:'不同意','':'还没表态'};
  const consentLine=(consent,who,away=()=>false)=>h('p.pl-card-shared',{},consent.map(v=>who(v.actorId)+' '+(v.answer===''&&away(v.actorId)?'不在桌前':answers[v.answer])).join(' · '));
  function intentView({intent,canChoose,note,busy,who,away=()=>false}){
    // With everyone still to answer gone from the table, the party need not wait: they come along.
    const alone=intent.consent?.every(v=>v.answer==='yes'||v.answer===''&&away(v.actorId));
    if(intent.consent)return [h('p.pl-kicker',{},'等队友同意'),h('h3.pl-card-title',{},shownLabel(intent.options?.[0]?.label||'')),
      consentLine(intent.consent,who,away),note?h('p.pl-card-note',{},note):null,
      alone?h('div.pl-options.is-one',{},h('button.pl-option',{type:'button',disabled:busy,onclick:()=>onAnswer(true)},go(1,'不等了'))):null,
      h('div.pl-card-actions',{},h('button.pl-card-link',{type:'button',disabled:busy,onclick:()=>onCancelIntent()},'放弃'))];
    // What the player answered the host last says more than what they first set out to do.
    const said=intent.clarifications?.at(-1)?.answer||intent.text;
    return [h('p.pl-kicker',{},'确认行动'),h('h3.pl-card-title',{},intent.question||'要这样做吗？'),
      said?h('p.pl-card-why',{},'你的行动：'+said):null,
      h('div.pl-options'+(intent.options?.length===1?'.is-one':''),{},...(intent.options||[]).map(option=>{
        const reason=option.details?.unavailableReason||'',label=shownLabel(option.label);
        return h('button.pl-option',{type:'button',disabled:!canChoose||busy||!!reason,title:reason,onclick:()=>onChoose(option.id)},
          h('span.pl-option-text',{},h('b',{},label),...[...detailLines(label,option.details,option.category),...(reason?[reason]:[])].map(text=>h('span',{},text))),
          go(intent.options.length));
      })),
      note?h('p.pl-card-note',{},note):null,
      h('div.pl-card-actions',{},h('button.pl-card-link',{type:'button',disabled:busy,onclick:()=>onCancelIntent()},'放弃'))];
  }
  // A teammate's proposal to move or rest the party: this seat says yes or no.
  function askView({ask,who,busy}){
    const others=ask.consent.filter(v=>v.answer!==''||v.actorId!==ask.self);
    return [h('p.pl-kicker',{},who(ask.proposerId)+'提议'),h('h3.pl-card-title',{},shownLabel(ask.label)),
      others.length?consentLine(others,who):null,
      h('div.pl-options.is-one',{},h('button.pl-option',{type:'button',disabled:busy,onclick:()=>onAnswer(true)},go(1,'同意'))),
      h('div.pl-card-actions',{},h('button.pl-card-link',{type:'button',disabled:busy,onclick:()=>onAnswer(false)},'不同意'))];
  }
  // A combat choice with a price: the server's target, cost, reach and note; choosing one sends it.
  // A lone option that names the action in full ("前往雨桥" under "前往") becomes the title itself.
  // `ask`: a question before a step the player may not mean (ending the turn with an action left).
  function actionsView({title,why,ask,options,busy,throws,saves}){
    if(throws&&options.length===1){
      const [option]=options,lines=cardLines(options,''),rule=[...lines.each[0],...lines.shared].at(-1);
      return thrown(title,busy||!option.available,()=>onAction(option),die(true),h('h3.pl-card-title',{},title),
        saves?deathSaves(saves):null,rule?h('p.pl-card-why',{},rule):null,option.available?null:h('p.pl-card-note',{},option.reason));
    }
    if(!why)return lightView({title,ask,options,busy});
    const lines=cardLines(options,why),solo=options.length===1&&String(options[0].label).includes(title);
    return [h('p.pl-kicker',{},'需要你回应'),h('h3.pl-card-title',{},solo?options[0].label:title),h('p.pl-card-why',{},why),
      lines.shared.length?h('p.pl-card-shared',{},lines.shared.join(' · ')):null,
      h('div.pl-options'+(options.length===1?'.is-one':''),{},...options.map((option,i)=>h('button.pl-option',{type:'button','aria-disabled':busy||!option.available?'true':null,
        title:option.available?lines.each[i].join('\n'):option.reason,onclick:()=>{if(!busy&&option.available)onAction(option);}},
        subjectArt(option),
        // The first line (target or cost) stays; the full wording is on hover.
        h('span.pl-option-text',{},solo?null:h('b',{},option.label),...lines.each[i].slice(0,solo?undefined:1).map(text=>h('span',{},text))),go(options.length))))];
  }
  const oddsOf=option=>option?.available&&option.hitChance!=null?h('b.pl-option-odds',{},option.hitChance+'%'):null;
  // One's own choice. One option: what it does, and a button named for it (after a question, the question alone).
  // Several: a list, a line each; the full wording is on hover.
  function lightView({title,ask,options,busy}){
    const lines=cardLines(options,''),one=options.length===1;
    const press=option=>({type:'button','aria-disabled':busy||!option.available?'true':null,onclick:()=>{if(!busy&&option.available)onAction(option);}});
    // "换装 / 近战主手 → 匕首" under "换装" says only the rest; what one does to oneself names nobody.
    const parts=option=>{const all=String(option.label).split(' / ');return all.length>1&&all[0]===title?all.slice(1):all;};
    const said=(option,i)=>lines.each[i].filter(text=>!option.self||text!==option.details?.targetLabel);
    if(one){
      const [option]=options,rest=parts(option).join(' · ');
      return [h('h3.pl-card-title',{},ask||title),!ask&&rest!==title?h('p.pl-card-what',{},rest):null,
        ...ask?[]:said(option,0).map(text=>h('p.pl-card-shared',{},text)),
        h('div.pl-options.is-one',{},h('button.pl-option',{...press(option),title:option.available?'':option.reason},go(1,ask?option.label:title)))];
    }
    return [h('h3.pl-card-title',{},title),lines.shared.length?h('p.pl-card-shared',{},lines.shared.join(' · ')):null,
      h('div.pl-options',{},...options.map((option,i)=>h('button.pl-option',{...press(option),title:option.available?lines.each[i].join('\n'):option.reason},
        subjectArt(option),h('span.pl-option-text',{},h('b',{},parts(option).join(' · ')),...(option.damage?[playerText(option.damage)]:said(option,i).slice(0,1)).map(text=>h('span',{},text))),oddsOf(option))))];
  }
  // One spell (combat.js spellCard): what it does on one line, what pays for it picked once, then where it lands.
  function spellView(v){
    const {title,summary,levels,level,targets,busy}=v;
    return [h('h3.pl-card-title',{},shownLabel(title)),summary?h('p.pl-card-shared',{},summary):null,
      levels.length>1?h('div.pl-levels',{role:'radiogroup','aria-label':'消耗'},...levels.map(l=>h('button.pl-level',{type:'button',role:'radio','aria-checked':String(l===level),
        onclick:()=>{view={...v,level:l};draw();}},l))):h('p.pl-card-pay',{},levels[0]||''),
      h('div.pl-options'+(targets.length===1?'.is-one':''),{},...targets.map(t=>{
        const option=t.by.get(level),open=!!option?.available,one=targets.length===1;
        return h('button.pl-option',{type:'button','aria-disabled':busy||!open?'true':null,title:open?'':option?.reason||'这一级不能施放',
          onclick:()=>{if(!busy&&open)onAction(option);}},
          // The spell's picture is the card's; a lone target is named on the button itself.
          one&&open?null:h('span.pl-option-text',{},h('b',{},t.label||'施放'),open?null:h('span',{},option?.reason||'这一级不能施放')),
          one?go(1,t.label?'对'+t.label+'施放':'施放'):null);
      }))];
  }
  function sessionsView({sessions}){
    return [h('p.pl-kicker',{},'本人行动'),h('h3.pl-card-title',{},'选择要查看的一条'),
      h('div.pl-options',{},...sessions.map(s=>h('button.pl-option',{type:'button',onclick:()=>onSelect(s.sessionId)},
        h('b',{},s.actionText||(s.opening?'入场开场':'行动')),h('span',{},phases[s.phase]||s.phase))))];
  }
  // Put away by the player, by what it asks: a refresh leaves it folded, the next question opens by itself.
  let folded='';
  const asks=v=>[v.kind,v.roll?.id||v.intent?.id||v.ask?.intentId||v.key||''].join(':');
  function fold(){
    if(landing)return landing.over();
    if(!view)return;
    if(light(view)){hide();return;}
    folded=asks(view);draw();settle();
  }
  function draw(){
    // The die keeps tumbling through redraws while its throw is being settled.
    card.dataset.kind=view.kind;card.classList.toggle('is-light',light(view));card.classList.toggle('is-roll',view.kind==='roll'||!!view.throws);
    card.classList.toggle('is-throwing',view.kind==='roll'&&view.roll.id===throwing&&!!view.busy);
    // replaceChildren would print a null as text; h() children skip it, this list must too.
    body.replaceChildren(...({roll:rollView,intent:intentView,ask:askView,actions:actionsView,spell:spellView,sessions:sessionsView})[view.kind](view).filter(Boolean));
    card.classList.toggle('is-folded',!!folded);
    if(folded){
      const title=body.querySelector('.pl-card-title')?.textContent||'';
      body.replaceChildren(h('button.pl-fold',{type:'button','aria-label':'展开：'+title,onclick:()=>{folded='';draw();settle();}},...(card.classList.contains('is-roll')?[d20('roll-die')]:[]),h('span',{},title),icon('chevron-up')));
    }
  }
  const light=v=>v?.kind==='spell'||v?.kind==='actions'&&!v.why&&!v.throws;
  // Above the button that asked for it, inside the bar's own width.
  function settle(){
    if(!card.style)return;card.style.marginLeft='';
    const at=light(view)&&view.anchor&&card.closest?.('.pl-card-dock')?anchor(view.anchor)?.getBoundingClientRect():null;
    card.classList.toggle('is-placed',!!at);if(!at)return;
    const dock=card.parentNode.getBoundingClientRect();
    card.style.marginLeft=Math.round(Math.max(0,Math.min(at.left+at.width/2-dock.left-card.offsetWidth/2,dock.width-card.offsetWidth)))+'px';
  }
  let unwatch=null;
  // landing: a thrown die stays on the card showing how it fell until it has been read: a press anywhere, Space or Esc puts it away,
  // or a few seconds. A pointer moving over it is somebody reading and has it stay as long again; one that merely lies where the
  // die was pressed is not, and nobody reads for longer than LONGEST. A show or hide asked meanwhile (the next roll, the wait ending) happens then, the last
  // one asked winning; something else to decide does not wait as long.
  let landing=null,throwing='';
  function show(next){if(landing){landing.next=next;landing.soon();return;}view=next;if(folded!==asks(next))folded='';card.hidden=false;draw();unwatch?.();unwatch=light(view)?pressAway(node=>card.contains(node)||!!node.closest?.('.pl-combat'),hide):null;onShow();settle();}
  function hide(){if(landing){landing.next=null;return;}const was=view;view=null;folded='';card.hidden=true;unwatch?.();unwatch=null;if(was)onHide(was);}
  // The roll's result on the die: its face, the sum in place of the terms, whether it passed under it. `saves`: the death saves after it.
  function land(check,saves=null){
    const die=body.querySelector('.pl-die'),text=body.querySelector('.pl-roll-text');
    if(view?.kind!=='roll'||!die||!check){hide();return;}
    const face=Number.isFinite(check.selected)?check.selected:check.rolls?.[0],made=!check.hasDc||typeof check.success!=='boolean'?null:check.success!==!!check.against;
    const passed=made===null?'':made?'success':'failure';
    // A roll with no DC (initiative) has a total and no verdict.
    throwing='';card.classList.remove('is-throwing');card.dataset.result=passed;
    die.className='pl-die is-landed';die.replaceChildren(d20('roll-die'),h('span.pl-die-face',{},Number.isFinite(face)?String(face):''));
    const button=body.querySelector('.pl-throw');button.disabled=true;
    button.querySelector('.pl-throw-word').replaceWith(h('b.pl-throw-verdict',{},made===null?''
      :check.against?(check.success?'豁免成功':'豁免失败'):check.testKind==='attack'?(made?'命中':'未命中'):made?'成功':'失败'));
    text.querySelector('.pl-card-link')?.remove();
    if(saves)text.querySelector('.pl-saves')?.replaceWith(deathSaves(saves));
    // The terms the card named give the total; with dice added on top (Bless) only the total is said.
    const {parts,ability,modifier}=view.roll.preview||{},terms=parts?.length?parts:modifier?[{value:modifier}]:[];
    const sum=terms.length&&face+terms.reduce((all,p)=>all+p.value,0)===check.total?formula({face:String(face),parts,ability,modifier,total:h('span.pl-term.is-total',{},h('b',{},String(check.total)))})
      :check.total===face?null:h('p.pl-card-result',{},'合计 '+check.total);
    const against=check.hasDc&&check.dc>0&&!text.querySelector('.pl-card-dc')?h('p.pl-card-dc',{},h('span',{},check.testKind==='attack'?'对 AC':'难度'),h('b',{},String(check.dc))):null;
    text.querySelector('.pl-formula')?.remove();text.append(...[against,sum].filter(Boolean));
    const at=Date.now();let timer=0,due=at+LANDED;
    const stay=()=>{if(!landing?.hurried)due=Math.min(Date.now()+LANDED,at+LONGEST);},away=event=>{if(Date.now()-at>=FALLING&&!card.contains(event.target))over();};
    const over=()=>{clearTimeout(timer);card.removeEventListener('click',over);card.removeEventListener('pointermove',stay);document.removeEventListener('pointerdown',away,true);const {next}=landing;landing=null;delete card.dataset.result;next?show(next):hide();};
    const wait=()=>{timer=setTimeout(()=>Date.now()<due?wait():over(),Math.max(0,due-Date.now()));};
    landing={next:undefined,at,over,soon:()=>{landing.hurried=true;clearTimeout(timer);due=Math.min(due,Math.max(at+LANDED_NEXT,Date.now()+GLANCE));wait();}};
    card.addEventListener('click',over);card.addEventListener('pointermove',stay);document.addEventListener('pointerdown',away,true);wait();
  }
  // Space rolls when consent is open (visual-v3 §5).
  function space(){
    if(landing){landing.over();return true;}
    if(!view||folded)return false;
    if(view.kind==='roll'&&view.ready&&!view.busy){rollWithAids();return true;}
    return false;
  }
  // Where the card opens: the story window, or (in a fight) above the action bar.
  function mount(next){if(card.parentNode!==next)next.append(card);if(view)settle();}
  return {show,hide,fold,land,space,mount,get view(){return view;},get folded(){return !!folded;},get landing(){return !!landing;},get falling(){return !!landing&&Date.now()-landing.at<FALLING;},hurry:()=>landing?.soon()};
}
