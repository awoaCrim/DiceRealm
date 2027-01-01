// The table's own signs, for what reads at a glance (a shield, a skull, a drop of blood) or stands beside a word
// (a damage type). What a player chooses by, or would have to guess at, stays a word. They are drawn as the
// operations of icons.js are, one 1.5 line on a 24 grid with round ends, so every sign on the page is of one hand;
// where that set has the thing, its drawing is used. A sign standing alone says its name on hover (data-hint,
// play/hint.js) and to a screen reader.
import {drawings} from './icons.js';
const SVG='http://www.w3.org/2000/svg';
const DROP='M12 3c3.500 4.700 6 8 6 11.500a6 6 0 0 1-12 0C6 11 8.500 7.700 12 3z';
// From the shared set.
const SHARED={shield:'shield',bolt:'bolt',heart:'heart',people:'users',fire:'fire',eye:'eye',focus:'target',aim:'target',
  flag:'flag',book:'book-open',hand:'hand',chain:'link',quill:'feather',back:'arrow-left',map:'map',crown:'crown',more:'more',bell:'bell'};
// Its own, as lines.
const LINES={
  person:'M16 7.500a4 4 0 1 1-8 0 4 4 0 0 1 8 0zM4.500 20.500c0-4 3.400-6 7.500-6s7.500 2 7.500 6',
  spark:'M12 3.500l2.100 6.400 6.400 2.100-6.400 2.100L12 20.500l-2.100-6.400L3.500 12l6.400-2.100z',
  hourglass:'M6 3.500h12M6 20.500h12M7.500 3.500c0 5 4.500 5.500 4.500 8.500s-4.500 3.500-4.500 8.500M16.500 3.500c0 5-4.500 5.500-4.500 8.500s4.500 3.500 4.500 8.500',
  bag:'M9 6.500V5a2 2 0 0 1 2-2h2a2 2 0 0 1 2 2v1.500M5 12.500a6 6 0 0 1 6-6h2a6 6 0 0 1 6 6V19a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2zM8.500 21v-6h7v6M9.500 10.500h5',
  star:'M12 3l2.700 5.800 6.300.7-4.700 4.300 1.300 6.200L12 16.900 6.400 20l1.300-6.200L3 9.500l6.300-.7z',
  barrel:'M7.500 3h9l2.500 5v8l-2.500 5h-9L5 16V8zM5 9h14M5 15h14',
  pit:'M2.500 8H8v4.500h4V17h4v4h5.500M18 3v9M14.500 8.500L18 12l3.500-3.500',
  gift:'M3 8h18v4.500H3zM5 12.500V21h14v-8.500M12 8v13M12 8C9 8 6.500 7 6.500 5S10.500 2 12 8zM12 8c3 0 5.500-1 5.500-3S13.500 2 12 8z',
  blood:DROP,
  skull:'M12 3a8 8 0 0 0-8 8c0 2.700 1.200 4.700 3 6v2.500A1.500 1.500 0 0 0 8.500 21h7a1.500 1.500 0 0 0 1.500-1.500V17c1.800-1.300 3-3.300 3-6a8 8 0 0 0-8-8zM10.300 11.500a1.400 1.400 0 1 1-2.800 0 1.400 1.400 0 0 1 2.800 0zM16.500 11.500a1.400 1.400 0 1 1-2.800 0 1.400 1.400 0 0 1 2.800 0zM12 17.500V21',
  sleep:'M4 11h7l-7 9h7M14.500 4H20l-5.500 7H20',
  die:'M12 2.500l8.500 5v9L12 21.500l-8.500-5v-9zM12 7.500l5 8.500H7zM12 2.500v5M3.500 16.500L7 16M20.500 16.500L17 16',
  sword:'M20.500 3.500l-1.300 4.800-9 9-3.500-3.500 9-9zM5 12l7 7M8.200 15.800L3.500 20.500',
  slash:'M4 20.500C6.500 13 11 6.500 20 3.500 17.500 11.500 12 18 4 20.500zM4 20.500L13.500 11',
  pierce:'M20.500 3.500L6 18M20.500 3.500v6M20.500 3.500h-6M3.500 16.500L6 18l1.500 2.500',
  hammer:'M4 4h11v7H4zM15 5.500h5v4h-5M9.500 11v10',
  cold:'M12 2.500v19M3.800 7.200l16.400 9.600M20.200 7.200L3.800 16.800M9.500 4L12 6.500 14.500 4M9.500 20l2.500-2.500 2.500 2.500',
  acid:'M8 3.500c2.500 3.300 4 5.400 4 7.700a4 4 0 0 1-8 0c0-2.300 1.500-4.400 4-7.700zM17 12c1.700 2.300 3 4 3 5.500a3 3 0 0 1-6 0c0-1.500 1.300-3.200 3-5.500z',
  flask:'M9 3h6M10 3v6.500L4.800 18.500A1.700 1.700 0 0 0 6.300 21h11.400a1.700 1.700 0 0 0 1.500-2.500L14 9.500V3M7.300 14.500h9.400',
  sun:'M16 12a4 4 0 1 1-8 0 4 4 0 0 1 8 0zM12 2.500v2.500M12 19v2.500M2.500 12H5M19 12h2.500M5.300 5.300L7 7M17 17l1.700 1.700M18.700 5.300L17 7M7 17l-1.700 1.700',
  thunder:'M13.500 12a1.500 1.500 0 1 1-3 0 1.500 1.500 0 0 1 3 0zM8 8a5.600 5.600 0 0 0 0 8M16 8a5.600 5.600 0 0 1 0 8M4.800 4.800a10.200 10.200 0 0 0 0 14.400M19.200 4.800a10.200 10.200 0 0 1 0 14.400',
  sign:'M12 3v18M4.500 5H16l3 2.500-3 2.500H4.500zM19.500 13H8l-3 2.500L8 18h11.500z',
  gem:'M6.500 4h11L21 9.500 12 20.500 3 9.500zM3 9.500h18M12 4L8.500 9.500 12 20.500l3.500-11z',
  blind:'M3 12c2.500-4 5.500-6 9-6s6.500 2 9 6c-2.500 4-5.500 6-9 6s-6.500-2-9-6zM4 20L20 4',
  deaf:'M8 19c0-3-3-4.500-3-9a7 7 0 0 1 14 0c0 4-3 4.500-4 7.500-.7 2-1.700 3-3.500 3M9 10a3 3 0 0 1 6 0M3 21L21 3',
  fear:'M12 2.500l2.300 4.300 4.700-1.300-1.300 4.700 4.300 2.300-4.300 2.300 1.300 4.700-4.700-1.300L12 22l-2.300-3.800L5 19.500l1.300-4.700L2 12.500l4.300-2.300L5 5.500l4.700 1.300zM12 9v4M12 15.800v.200',
  daze:'M12 12c0-1.500 2.500-1.500 2.500.5 0 2.500-5 2.500-5-.8 0-4 8-4.200 8 .8 0 5.500-11 5.500-11-.8C6.500 4.500 20.500 4 20.500 12',
  unseen:'M12 3a4.500 4.500 0 0 1 4.500 4.500M12 12a4.500 4.500 0 0 1-4.500-4.500M4 21c0-2 .7-3.700 2-5M10 14.300c2.500-.5 5 0 7 1.700M19.500 18.500c.3.800.5 1.600.5 2.500',
  stone:'M7 4h9l5 7-3 9H6l-3-8zM9.500 8L7 12l2 4.500M13 8.500l2.500 3',
  prone:'M8 11.500a2.500 2.500 0 1 1-5 0 2.500 2.500 0 0 1 5 0zM11 14.500v-4h7a3 3 0 0 1 3 3v1zM2.500 18.500h19',
  run:'M17 4.500a1.800 1.800 0 1 1-3.600 0 1.800 1.800 0 0 1 3.600 0zM13 8l-2.500 5.500 3.500 2.500-1 5M10.500 13.500L8.500 17l-4.500.500M7 11l2-3h4l2.500 3H19',
  alarm:'M12 4v10M12 19v.01',
  slow:'M6 5l6 6 6-6M6 12l6 6 6-6',
  pulse:'M3 12h4l2.500-6 5 12 2.500-6h4',
  offline:'M3.500 3.500l17 17M8.500 16.500a5 5 0 0 1 7 0M5 13a10 10 0 0 1 4-2.500M15 10.500c1.500.5 2.900 1.400 4 2.500M12 20v.01',
  down:'M12 4v16M5.500 13.500L12 20l6.500-6.500',
  up:'M12 20V4M5.500 10.500L12 4l6.500 6.500',
  note:'M5 3.500h14v11L13.500 20.500H5zM13.500 20.500v-6H19M8.500 8h7M8.500 11.500h4.500',
  letter:'M3.500 6h17v12.500h-17zM3.500 6.500L12 13l8.500-6.500',
  pin:'M9 3.500h6M10 3.500v6L7 13.500h10l-3-4v-6M12 13.500v7',
  wagon:'M2.500 6.500h14v8.500h-14zM16.500 11h4.500v4h-4.500M8 18a2 2 0 1 1-4 0 2 2 0 0 1 4 0zM16.500 18a2 2 0 1 1-4 0 2 2 0 0 1 4 0z',
  animal:'M8 4C5.500 6.500 4.500 9 4.500 12a7.500 7.500 0 0 0 4 6.700V20.500h3v-4A4.500 4.500 0 0 1 8 12c0-2 .7-4 2-6zM16 4c2.500 2.500 3.500 5 3.500 8a7.500 7.500 0 0 1-4 6.700V20.500h-3v-4A4.500 4.500 0 0 0 16 12c0-2-.7-4-2-6z',
  camp:'M12 4L3 20h18zM12 11l-4 9M12 11l4 9',
  chest:'M3.500 11V9a4 4 0 0 1 4-4h9a4 4 0 0 1 4 4v2M3.500 11h17v8.500h-17zM10.500 11v3.500h3V11',
  cache:'M12 3v8M8.500 7.500L12 11l3.500-3.500M4 14h16v6.500H4z'
};
export function glyph(name,hint='',className=''){
  const shared=Object.hasOwn(SHARED,name)?drawings[SHARED[name]]:'';
  if(!shared&&!Object.hasOwn(LINES,name))throw new Error('Unknown glyph: '+name);
  const markup=shared||'<path d="'+LINES[name]+'" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"/>';
  const svg=document.importNode(new DOMParser().parseFromString('<svg xmlns="'+SVG+'" viewBox="0 0 24 24" fill="none" aria-hidden="true">'+markup+'</svg>','image/svg+xml').documentElement,true);
  const box=document.createElement('span');box.className=('glyph '+className).trim();box.setAttribute('data-glyph',name);
  if(hint){box.setAttribute('role','img');box.setAttribute('aria-label',hint);box.setAttribute('data-hint',hint);}else box.setAttribute('aria-hidden','true');
  box.append(svg);
  return box;
}

// The sign of a rule's word: conditions, what a fighter is doing, damage types. On a face or in the party list the sign stands
// alone, with the word and the rule on hover, focus or a tap: no two that can stand on one creature share a shape.
const WORDS={
  死亡:'skull',昏迷:'sleep',目盲:'blind',魅惑:'heart',耳聋:'deaf',恐慌:'fear',擒抱:'hand',失能:'daze',隐形:'unseen',麻痹:'bolt',石化:'stone',中毒:'flask',倒地:'prone',束缚:'chain',震慑:'star',力竭:'hourglass',被突袭:'alarm',投降:'flag',
  离线:'offline',已稳定:'pulse',闪避中:'shield',撤离中:'back',狂暴:'fire',鲁莽攻击:'sword',稳定瞄准:'aim',准备攻击:'hourglass',正在逃跑:'run',拴着:'chain',攻势受挫:'down',减速:'slow',露出破绽:'aim',受牵制:'up',
  钝击:'hammer',穿刺:'pierce',挥砍:'slash',火焰:'fire',寒冷:'cold',闪电:'bolt',强酸:'acid',酸蚀:'acid',毒素:'flask',黯蚀:'skull',死灵:'skull',光耀:'sun',心灵:'eye',雷鸣:'thunder',力场:'spark'
};
const signOf=(word,sign)=>sign||(Object.hasOwn(WORDS,word)?WORDS[word]:'');
export const wordGlyph=(word,className='',sign='')=>{const name=signOf(word,sign);return name?glyph(name,word,className):null;};
// The same where a card of its own already gives the word.
export const plainSign=(word,sign='')=>{const name=signOf(word,sign);return name?glyph(name):null;};

// Remaining uses as pips while they fit; a larger pool as a number.
// Death saves so far: three hearts, three skulls.
export function deathSaves([successes,failures]){
  const box=document.createElement('span'),words='死亡豁免 成功'+successes+' · 失败'+failures;
  box.className='pl-saves';box.setAttribute('role','img');box.setAttribute('aria-label',words);box.setAttribute('data-hint',words);
  box.append(glyph('heart'),pips(successes,3),glyph('skull'),pips(failures,3));
  return box;
}
export function pips(current,maximum){
  const box=document.createElement('span');
  if(!(maximum>0&&maximum<=10)){box.className='sheet-count';box.textContent=current+' / '+maximum;return box;}
  box.className='sheet-pips';box.setAttribute('role','img');box.setAttribute('aria-label',current+' / '+maximum);
  for(let i=0;i<maximum;i++){const pip=document.createElement('i');if(i<current)pip.className='is-on';box.append(pip);}
  return box;
}
