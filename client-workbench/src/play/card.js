// The decision card (visual-v3 §3, §5): roll consent, the action or spell choice, and picking one of
// several own actions. Only a decision opens it; a result goes to the events as one roll line. It sits in
// the story window above the input (in a fight, above the action bar), never dimming what is behind it.
// Closing is never cancelling: the notice bar or the action bar reopens it. Every decision goes back to main.js.
import {h,signed} from '../dom.js';
import {d20} from '../d20.js';
import {recordedCheckParts,edgeMark} from '../combat-log.js';
import {cardLines} from './combat.js';
import {actionLabel,abilityName,shownLabel} from '../rule-labels.js';
import {detailLines,rollWhy} from './wording.js';
import {art} from './art.js';

// The picture of what a choice uses: the spell, or the weapon.
const subjectArt=o=>!o.subject?null:art(['combat.cast','combat.react'].includes(o.kind)?'spell':'equipment',o.subject,o.label);

const modes={advantage:'优势',disadvantage:'劣势'};
const phases={working:'进行中',needsAnswer:'需要回答',needsConfirmation:'等待确认',ready:'可继续',stopping:'正在停止',delegated:'已交给战斗',blocked:'受阻'};
// The names of a modifier's terms (RollPreview.parts); the ability's is the ability itself.
const TERMS={proficiency:'熟练',expertise:'专精',feature:'特性',equipment:'装备',exhaustion:'力竭',ordeal:'复生磨难',alert:'警觉',cover:'掩护'};
const termName=(part,ability)=>part.kind==='ability'?abilityName(ability)||'属性':TERMS[part.kind]||part.kind;
// d20 + each named term = the total: before the roll the die is "d20" and the total the modifier;
// after it, the face and the sum. Without named terms (an attack) the modifier is one term.
function formula({face=null,parts,ability,modifier,total,mode}){
  const terms=parts?.length?parts:[{kind:'',value:modifier}];
  const term=(value,label,cls='')=>h('span.pl-term'+cls,{},h('b',{},value),label?h('small',{},label):null);
  return h('div.pl-formula',{},
    term(face??'d20',face==null&&modes[mode]?modes[mode]+' · 取'+(mode==='advantage'?'高':'低'):'','.is-die'),
    ...terms.flatMap(p=>[h('i',{},p.value<0?'−':'+'),term(String(Math.abs(p.value)),p.kind?termName(p,ability):'')]),
    // One unnamed term is already the whole modifier before the roll.
    parts?.length||total?h('i',{},'='):null,total??(parts?.length?term(signed(modifier),'加值','.is-total'):null));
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

export function createCard(host,{onRoll,onCancelRoll,onChoose,onCancelIntent,onAnswer,onSelect,onAction,onShow=()=>{},onHide=()=>{}}){
  // aids: what the player chose to spend on the open roll (Luck Point, Heroic Inspiration, a Bardic die...), by roll.
  let view=null,aids={roll:'',chosen:new Set()};
  const rollWithAids=()=>onRoll([...aids.chosen].filter(id=>view?.roll?.aids?.some(a=>a.id===id)));
  const body=h('div.pl-card-in');
  const card=h('div.pl-card',{role:'dialog','aria-label':'待处理事项'},
    h('button.pl-card-close',{type:'button','aria-label':'关闭','data-hint':'关闭不等于取消，可在底部重开',onclick:()=>hide()}),body);
  card.hidden=true;host.append(card);

  function rollView({roll,ready,note,busy}){
    const preview=roll.preview,parts=preview?recordedCheckParts(preview):null;
    if(aids.roll!==roll.id)aids={roll:roll.id,chosen:offered(roll)};
    const sum=()=>formula({parts:preview.parts,ability:preview.ability,modifier:preview.modifier,mode:lifted(preview.mode,[...aids.chosen])});
    const shown=preview?sum():null;
    const toggles=(roll.aids||[]).map(aid=>h('button.pl-aid',{type:'button','aria-pressed':String(aids.chosen.has(aid.id)),disabled:busy||!!aid.off,
      onclick:event=>{aids.chosen.has(aid.id)?aids.chosen.delete(aid.id):aids.chosen.add(aid.id);event.currentTarget.setAttribute('aria-pressed',String(aids.chosen.has(aid.id)));
        shown?.replaceChildren(...sum().childNodes);}},aid.label));
    // A host-asked check is named by what it tests (威吓检定), not by the generic 行动检定.
    const named=!!parts&&['行动检定','行动豁免'].includes(roll.label);
    const title=named?parts.label:shownLabel(roll.label)||'投掷';
    // What is tested heads the card when the title is the action's name (迎战河匪 · 先攻).
    return [parts&&!title.includes(parts.label)&&preview.testKind!=='attack'?h('p.pl-kicker',{},parts.label):null,h('h3.pl-card-title',{},title),
      // The server's description is written for the host; the rows below say the same for the player,
      // so its target and cost stand in only when there is no preview.
      !parts&&roll.description?h('p.pl-card-why',{},rollWhy(roll.description,title)):null,
      h('div.pl-die.is-idle',{},d20('roll-die'),roll.d20?h('span.pl-die-label',{},'d20'):null),
      parts&&parts.dc!=='—'?h('p.pl-card-dc',{},h('span',{},'难度'),h('b',{},parts.dc),
        preview.hasDc&&!preview.difficultyClasses?.length&&preview.modifier?h('em',{},needed(preview.dc,preview.modifier)):null):null,
      shown,
      preview?.why?h('p.pl-card-edge',{},edgeMark(preview)):null,
      toggles.length?h('div.pl-aids',{},...toggles):null,
      note?h('p.pl-card-note',{},note):null,
      h('div.pl-card-actions',{},
        // A fight the battle host took over has begun, and a death save comes back every turn: neither has a way out.
        roll.held||(roll.battleSessionId||roll.preview?.skill==='Death Saving Throw')&&roll.available?null:h('button.pl-card-link',{type:'button',disabled:busy,onclick:()=>onCancelRoll()},'取消'),
        h('button.pl-roll-btn',{type:'button',disabled:!ready||busy,onclick:()=>{throwing=roll.id;card.classList.add('is-throwing');rollWithAids();}},h('span',{},'投掷')))];
  }
  // The option itself is the button; a lone one shows its 确定 as the card's main button.
  const go=(count,label='确定')=>h('span.pl-option-go',{'aria-hidden':'true'},count>1?'选择':label);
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
  function actionsView({title,why,ask,options,busy}){
    // A confirmation (ask, one option) is the question and one button named for what it does.
    const lines=cardLines(options,why),confirm=!!ask&&options.length===1,solo=!ask&&options.length===1&&String(options[0].label).includes(title);
    return [why?h('p.pl-kicker',{},'需要你回应'):null,h('h3.pl-card-title',{},solo?options[0].label:title),why||ask?h('p.pl-card-why',{},why||ask):null,
      lines.shared.length?h('p.pl-card-shared',{},lines.shared.join(' · ')):null,
      h('div.pl-options'+(options.length===1?'.is-one':''),{},...options.map((option,i)=>h('button.pl-option',{type:'button','aria-disabled':busy||!option.available?'true':null,
        title:option.available?lines.each[i].join('\n'):option.reason,onclick:()=>{if(!busy&&option.available)onAction(option);}},
        subjectArt(option),
        // The first line (target or cost) stays; the full wording is on hover.
        confirm?null:h('span.pl-option-text',{},solo?null:h('b',{},option.label),...lines.each[i].slice(0,solo?undefined:1).map(text=>h('span',{},text))),go(options.length,confirm?option.label:'确定')))),
      why?null:h('div.pl-card-actions',{},h('button.pl-card-link',{type:'button',onclick:()=>hide()},'取消'))];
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
          go(targets.length,t.label?'对'+t.label+'施放':'施放'));
      })),
      h('div.pl-card-actions',{},h('button.pl-card-link',{type:'button',onclick:()=>hide()},'取消'))];
  }
  function sessionsView({sessions}){
    return [h('p.pl-kicker',{},'本人行动'),h('h3.pl-card-title',{},'选择要查看的一条'),
      h('div.pl-options',{},...sessions.map(s=>h('button.pl-option',{type:'button',onclick:()=>onSelect(s.sessionId)},
        h('b',{},s.actionText||(s.opening?'入场开场':'行动')),h('span',{},phases[s.phase]||s.phase))))];
  }
  function draw(){
    // The die keeps tumbling through redraws while its throw is being settled.
    card.dataset.kind=view.kind;
    card.classList.toggle('is-throwing',view.kind==='roll'&&view.roll.id===throwing&&!!view.busy);
    // replaceChildren would print a null as text; h() children skip it, this list must too.
    body.replaceChildren(...({roll:rollView,intent:intentView,ask:askView,actions:actionsView,spell:spellView,sessions:sessionsView})[view.kind](view).filter(Boolean));
  }
  // landing: a thrown die stays on the card showing how it fell for a moment; a show or hide asked
  // meanwhile (the next roll, the wait ending) happens when it is over, the last one asked winning.
  let landing=null,throwing='';
  function show(next){if(landing){landing.next=next;return;}view=next;card.hidden=false;draw();onShow();}
  function hide(){if(landing){landing.next=null;return;}const was=view;view=null;card.hidden=true;if(was)onHide(was);}
  // The roll's result on the die: its face, the total against the DC or AC and whether it passed.
  function land(check){
    const die=body.querySelector('.pl-die');
    if(view?.kind!=='roll'||!die||!check){hide();return;}
    const face=Number.isFinite(check.selected)?check.selected:check.rolls?.[0],made=!check.hasDc||typeof check.success!=='boolean'?null:check.success!==!!check.against;
    const passed=made===null?'':made?'success':'failure';
    // A roll with no DC (initiative) has a total and no verdict.
    throwing='';card.classList.remove('is-throwing');card.dataset.result=passed;
    die.className='pl-die is-landed';die.replaceChildren(d20('roll-die'),h('span.pl-die-face',{},Number.isFinite(face)?String(face):''));
    const against=check.hasDc?(check.testKind==='attack'?' 对 AC ':' 对 DC ')+check.dc:'';
    body.querySelector('.pl-card-actions')?.replaceWith(h('p.pl-card-result',{},
      h('span',{},'合计 '+check.total+against),made===null?null:h('b',{},check.against?(check.success?'豁免成功':'豁免失败'):check.testKind==='attack'?(made?'命中':'未命中'):made?'成功':'失败')));
    landing={next:undefined};
    setTimeout(()=>{const {next}=landing;landing=null;delete card.dataset.result;next?show(next):hide();},1600);
  }
  // Space rolls when consent is open (visual-v3 §5).
  function space(){
    if(!view||landing)return false;
    if(view.kind==='roll'&&view.ready&&!view.busy){rollWithAids();return true;}
    return false;
  }
  // Where the card opens: the story window, or (in a fight) above the action bar.
  function mount(next){if(card.parentNode!==next)next.append(card);}
  return {show,hide,land,space,mount,get view(){return view;},get landing(){return !!landing;}};
}
