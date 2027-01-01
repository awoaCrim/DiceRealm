// The adventure's report (spec/frontend/visual-game.md): read from the whole story, what the party did —
// time, places, fights, quests — each character's dice (hits, natural 20s and 1s, damage dealt, checks
// passed), and the moments worth retelling. Opens in a window and saves as one self-contained page to
// share. Display only; every number comes from the server's records.
import {h} from '../dom.js';
import {faceArt} from './art.js';
import {activityResultItems,recordedCheckParts} from '../combat-log.js';
import {classLine} from '../rule-labels.js';
import {highlights,highlightElement} from './highlights.js';

// Every entry of the story, page by page (the activity endpoint, as the feed reads it).
export async function readStory(read,through,after=0){
  const entries=[];let page;
  do{
    page=await read('activity',{after,through});
    if(page.hasMore&&page.nextAfter<=after)throw new Error('剧情记录读取不完整，请稍后再看战报。');
    entries.push(...page.entries);after=page.nextAfter;
  }while(page.hasMore);
  return entries;
}

const names=s=>new Map((s.party?.members||[]).filter(m=>m.character).map(m=>[m.id,m.character.name||'']));
// Whoever did the most in one fight (snapshot.fights).
export async function fightBest(read,snapshot,fight){
  return highlights(await readStory(read,fight.through??snapshot.version,Math.max(0,fight.from-1)),names(snapshot),{fight:fight.id}).mvp;
}

// The report, with 保存战报 to download it as a page. A fight just won opens its own card; the report is of the whole adventure.
export function openReport(dialogs,read,snapshot,{fight='',face=()=>null}={}){
  dialogs.open({title:fight?'战斗高光':'战报',render:async({body,isDisposed})=>{
    body.replaceChildren(h('p.rp-wait',{},'正在整理…'));
    const entries=await readStory(read,snapshot.version),model=reportModel(snapshot,entries);if(isDisposed())return;
    const members=names(snapshot),slug=v=>String(v||'').trim().toLowerCase().replace(/\s+/g,'-');
    const pictured=id=>{const own=face(id),ch=snapshot.party?.members?.find(m=>m.id===id)?.character;return own?own.cloneNode(true):ch?faceArt(slug(ch.species),slug(ch.className)):null;};
    const fought=(snapshot.fights||[]).find(f=>f.id===fight);
    // One fight is its own four things; the whole adventure is those and the totals.
    const page=h('div.rp',{},highlightElement(highlights(entries,members,fought?{fight}:{}),{face:pictured})||h('p.rp-wait',{},'这场没有值得一提的。'),...(fought?[]:reportSections(model)));
    const save=h('button.btn.btn-primary.rp-save',{type:'button',onclick:()=>{
      const url=URL.createObjectURL(new Blob([reportHtml(model)],{type:'text/html'}));
      const a=h('a',{href:url,download:model.title+' 战报.html'});document.body.append(a);a.click();a.remove();setTimeout(()=>URL.revokeObjectURL(url),1000);
    }},'保存战报');
    body.replaceChildren(page,...(fought?[]:[h('div.rp-foot',{},save)]));
  }});
}

const time=seconds=>{const m=Math.floor((seconds||0)/60),d=Math.floor(m/1440),hr=Math.floor(m%1440/60);
  return [d?d+' 天':'',hr?hr+' 小时':'',m%60||!(d||hr)?m%60+' 分钟':''].filter(Boolean).join(' ');};

export function reportModel(s,entries){
  const members=new Map((s.party?.members||[]).filter(m=>m.character).map(m=>[m.id,m.character]));
  const people=new Map([...members].map(([id,c])=>[id,{name:c.name||'',detail:classLine(c),
    attacks:0,hits:0,crits:0,fumbles:0,damage:0,best:0,checks:0,passed:0}]));
  const moments=[];
  for(const entry of [...entries].sort((a,b)=>a.sequence-b.sequence))for(const item of activityResultItems(entry)){
    if(item.type==='check'){
      const p=people.get(entry.actorId),c=item.check,face=Number.isFinite(c.selected)?c.selected:c.rolls?.[0];if(!p||c.automatic)continue;
      const parts=recordedCheckParts(c);
      p.checks++;if(c.success)p.passed++;
      if(face===20)moments.push({who:p.name,kind:'crit',title:'天然 20',text:parts.label+' '+c.total+(c.hasDc?' 对 DC '+c.dc:''),order:entry.sequence});
      else if(face===1)moments.push({who:p.name,kind:'fumble',title:'天然 1',text:parts.label+' '+c.total+(c.hasDc?' 对 DC '+c.dc:''),order:entry.sequence});
      else if(c.success&&c.hasDc&&c.total===c.dc)moments.push({who:p.name,kind:'close',title:'刚好过关',text:parts.label+' '+c.total+' 对 DC '+c.dc,order:entry.sequence});
      continue;
    }
    const log=item.entry,a=log.attack,p=people.get(log.actorId);if(!a||!p||!Array.isArray(a.rolls)||!a.rolls.length)continue;
    p.attacks++;if(a.hit||a.critical)p.hits++;
    const damage=Number.isFinite(a.damage)?a.damage:0;
    if(a.critical){p.crits++;moments.push({who:p.name,kind:'crit',title:'重击',text:'造成 '+damage+' 点伤害',order:entry.sequence});}
    else if(a.selected===1){moments.push({who:p.name,kind:'fumble',title:'天然 1',text:'攻击落空',order:entry.sequence});}
  }
  // Spells and what the ground did count too: hit points a foe lost go to whoever was acting.
  // Natural 1s are those of every d20, checks and death saves too, as the card above the table counts them.
  for(const dealt of highlights(entries,new Map([...people].map(([id,p])=>[id,p.name]))).people)Object.assign(people.get(dealt.id),{damage:dealt.damage,best:dealt.best,fumbles:dealt.ones});
  // The heaviest single blow of the adventure is a moment of its own.
  const top=[...people.values()].reduce((a,b)=>b.best>(a?.best||0)?b:a,null);
  if(top?.best>0)moments.push({who:top.name,kind:'blow',title:'最重的一击',text:top.best+' 点伤害',order:Infinity});
  const fights=s.fights||[],quests=[...(s.world?.quests||[]).filter(q=>q?.title),
    // What the party took on along the way, as the quest card shows it (questCards).
    ...(s.worldMemory||[]).filter(m=>m?.kind==='quest'&&m.name&&!m.hidden&&m.visibility!=='host'&&(m.status==='active'||m.status==='resolved')).map(m=>({title:m.name,status:m.status==='resolved'?'completed':'active'}))];
  return {title:s.name||'冒险',
    stats:[['冒险时间',time(s.elapsedSeconds)],['走过的地点',String((s.visitedScenes||[]).length)],
      ['战斗',fights.length?fights.filter(f=>f.status==='victory').length+' 胜 / '+fights.length+' 场':'0'],
      ...(quests.length?[['完成的任务',quests.filter(q=>q.status==='completed').length+' / '+quests.length]]:[])],
    people:[...people.values()],moments:moments.sort((a,b)=>a.order-b.order).slice(-12),
    quests:quests.map(q=>({title:q.title,done:q.status==='completed'}))};
}

const rows=p=>[['攻击',p.attacks?p.hits+' / '+p.attacks+' 命中':'—'],['重击',String(p.crits)],['天然 1',String(p.fumbles)],
  ['总伤害',String(p.damage)],['最重一击',p.best?String(p.best):'—'],['检定',p.checks?p.passed+' / '+p.checks+' 成功':'—']];

// The totals, the moments, and the party side by side: a row a number, a column a character.
function reportSections(model){
  const lines=model.people.map(rows);
  return [h('dl.rp-stats',{},...model.stats.map(([k,v])=>h('div',{},h('dt',{},k),h('dd',{},v)))),
    model.people.length?h('section.sheet-block',{},h('h4',{},'队伍'),h('div.rp-scroll',{},h('table.rp-table',{},
      h('thead',{},h('tr',{},h('td'),...model.people.map(p=>h('th',{scope:'col'},p.name)))),
      h('tbody',{},...lines[0].map(([label],i)=>h('tr',{},h('th',{scope:'row'},label),...lines.map(l=>h('td',{},l[i][1])))))))):null,
    model.moments.length?h('section.sheet-block',{},h('h4',{},'高光时刻'),h('ul.rp-moments',{},...model.moments.map(m=>h('li',{'data-kind':m.kind},
      h('b',{},m.title),h('span',{},m.who),h('span',{},m.text))))):null].filter(Boolean);
}

const esc=s=>String(s).replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
// The same report as one page with its own styles, to save and send.
export function reportHtml(model){
  const list=(items,f)=>items.map(f).join('');
  return `<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>${esc(model.title)} · 战报</title>
<style>:root{color-scheme:dark}body{margin:0;background:#141210;color:#EFEAE0;font:15px/1.7 system-ui,"PingFang SC",sans-serif}main{max-width:760px;margin:0 auto;padding:48px 16px}
h1{margin:0 0 24px;color:#E9D6AE;font:700 28px/1.3 serif;letter-spacing:.04em}h2{margin:40px 0 12px;font:700 16px/1.6 serif;color:#C8A05E}
.stats{display:grid;grid-template-columns:repeat(auto-fit,minmax(140px,1fr));gap:12px}.stats div,li,.person{border:1px solid #6A5130;border-radius:8px;corner-shape:bevel;background:#14100C}.stats div{padding:16px;text-align:center}.stats dt{color:#8E8574;font-size:13px}.stats dd{margin:4px 0 0;color:#E9D6AE;font:700 24px/1.4 serif}
ul{list-style:none;margin:0;padding:0;display:grid;gap:8px}li{padding:12px 16px}li b{margin-right:12px;color:#E8B04A}li[data-kind=fumble] b{color:#E5735C}
.people{display:grid;grid-template-columns:repeat(auto-fill,minmax(240px,1fr));gap:12px}.person{padding:16px}.person p{margin:0 0 8px;font-weight:600}.person small{margin-left:8px;color:#8E8574;font-weight:400}
.person dl{display:grid;grid-template-columns:auto 1fr;gap:4px 12px;margin:0}.person dt{color:#8E8574}.person dd{margin:0;text-align:right;font-variant-numeric:tabular-nums}</style></head>
<body><main><h1>${esc(model.title)} · 战报</h1>
<dl class="stats">${list(model.stats,([k,v])=>`<div><dt>${esc(k)}</dt><dd>${esc(v)}</dd></div>`)}</dl>
${model.moments.length?`<h2>高光时刻</h2><ul>${list(model.moments,m=>`<li data-kind="${m.kind}"><b>${esc(m.title)}</b>${esc(m.who)} · ${esc(m.text)}</li>`)}</ul>`:''}
<h2>队伍</h2><div class="people">${list(model.people,p=>`<div class="person"><p>${esc(p.name)}<small>${esc(p.detail)}</small></p><dl>${list(rows(p),([k,v])=>`<dt>${esc(k)}</dt><dd>${esc(v)}</dd>`)}</dl></div>`)}</div>
${model.quests.length?`<h2>任务</h2><ul>${list(model.quests,q=>`<li>${q.done?'✓':'○'} ${esc(q.title)}</li>`)}</ul>`:''}
</main></body></html>`;
}
