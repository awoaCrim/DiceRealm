// The table's own signs: solid 24px silhouettes, only for what reads at a glance (a shield, a skull, a drop
// of blood) or colours a word beside it (a damage type). What a player chooses by, or would have to guess at,
// stays a word. A sign standing alone says its name on hover (data-hint, play/hint.js) and to a screen
// reader. Operations (close, send, zoom) stay with the line icons of icons.js.
const SVG='http://www.w3.org/2000/svg';
const node=(tag,attributes)=>{const n=document.createElementNS(SVG,tag);for(const [k,v] of Object.entries(attributes))n.setAttribute(k,String(v));return n;};
const DROP='M12 2C15.6 7 18.5 10.6 18.5 14.3a6.5 6.5 0 0 1-13 0C5.500 10.600 8.400 7 12 2z';
const SKULL='M12 2a8.500 8.500 0 0 0-8.500 8.500c0 3 1.500 5 3.500 6.300V20a1.500 1.500 0 0 0 1.500 1.500h7A1.500 1.500 0 0 0 17 20v-3.200c2-1.300 3.500-3.300 3.500-6.300A8.500 8.500 0 0 0 12 2zM8.600 13a2.100 2.100 0 1 1 0-4.200 2.100 2.100 0 0 1 0 4.200zM15.400 13a2.100 2.100 0 1 1 0-4.200 2.100 2.100 0 0 1 0 4.200zM12 14l1.300 2.600h-2.600z';
const BOLT='M13.500 2L4.500 13.500h6L9 22l10-12.500h-6.200z';
const SPARK='M12 1c1 7 4 10 11 11-7 1-10 4-11 11-1-7-4-10-11-11 7-1 10-4 11-11z';
const EYE='M1.500 12C4 7.500 7.500 5 12 5s8 2.500 10.500 7C20 16.500 16.500 19 12 19S4 16.500 1.500 12zM12 16a4 4 0 1 0 0-8 4 4 0 0 0 0 8z';
const FLASK='M9 2h6v2h-1v5l5.500 9.500a2.300 2.300 0 0 1-2 3.500h-11a2.300 2.300 0 0 1-2-3.500L10 9V4H9z';
// [filled silhouette, stroked lines]
const DRAWINGS={
  shield:['M12 2l8 3v6c0 5.200-3.300 9-8 11-4.700-2-8-5.800-8-11V5z'],
  bolt:[BOLT],
  star:['M12 2l2.900 6.500 7.100.7-5.300 4.700 1.600 7L12 17.200 5.700 20.900l1.600-7L2 9.200l7.100-.7z'],
  heart:['M12 21C5.500 16 2.500 12.700 2.500 8.700A5 5 0 0 1 12 6.500a5 5 0 0 1 9.500 2.200C21.500 12.700 18.500 16 12 21z'],
  person:['M12 2.500a4.800 4.800 0 1 1 0 9.600 4.800 4.800 0 0 1 0-9.600zM3.500 21.500c0-4.700 3.800-7.700 8.500-7.700s8.500 3 8.500 7.700z'],
  barrel:['M7 2h10l2 5v10l-2 5H7l-2-5V7zM5 8.500h14V10H5zM5 14h14v1.500H5z'],
  pit:['M2 6h7v4h3v4h3v4h7v3H2z','M17 3h2v7h2.500L18 14l-3.500-4H17z'],
  gift:['M3 8h8v4H3zM13 8h8v4h-8zM4.500 13.500H11V21.500H4.500zM13 13.500h6.500V21.500H13zM12 7C9 7 6.500 6 6.500 4.200 6.500 2 10.500 1.500 12 5c1.500-3.500 5.500-3 5.500-.8C17.500 6 15 7 12 7z'],
  blood:[DROP],skull:[SKULL],
  sleep:['M3.500 10h8.500v2l-5.300 6H12v2.200H3.500v-2l5.300-6H3.500zM13 3h7.500v1.900L16 10h4.500v2H13v-1.900L17.500 5H13z'],
  die:['M12 1.500L22 12 12 22.500 2 12zM12 6.500L16.800 13H7.200z'],
  sword:['M21.500 2.500l-1 5L10 18l-4-4L16.500 3.500zM3.800 11.700l8.500 8.500-1.600 1.600-8.500-8.500zM5.800 16.600l1.600 1.600-3.800 3.800L2 20.400z'],
  slash:['M3 20c3-7 6-12 12-18-2 7-5 12-12 18zM10 22c3-6 6-10 11.500-14-2 6-5.500 10-11.500 14z'],
  pierce:['M21.500 2.500l-3 10.500-2.900-2.900L5 20.700 3.300 19 13.900 8.400 11 5.500z'],
  hammer:['M3.500 3.500H16v8H3.500zM17.500 5h3.500v5h-3.500zM8 13h3.600v9H8z'],
  fire:['M12 2c1 4 6.500 6.500 6.500 13a6.500 6.500 0 0 1-13 0c0-3 1.500-4.500 2.500-6.500.7 1.500 1.500 2.200 2.500 2.500C10.500 8 10.500 5 12 2z'],
  cold:['','M12 2v20M3.300 7l17.400 10M20.700 7L3.300 17M9.500 3.500L12 6l2.500-2.500M9.500 20.500L12 18l2.500 2.500'],
  acid:['M8 3c2.500 3.500 4.500 6 4.500 8.500a4.500 4.500 0 0 1-9 0C3.500 9 5.500 6.500 8 3zM17 11c1.800 2.500 3.500 4.500 3.500 6.500a3.500 3.500 0 0 1-7 0c0-2 1.700-4 3.500-6.500z'],
  flask:[FLASK],
  sun:['M12 16.500a4.500 4.500 0 1 0 0-9 4.500 4.500 0 0 0 0 9z','M12 2v3M12 19v3M2 12h3M19 12h3M5 5l2 2M17 17l2 2M19 5l-2 2M7 17l-2 2'],
  thunder:['M12 14.300a2.300 2.300 0 1 0 0-4.600 2.300 2.300 0 0 0 0 4.600z','M8 8a5.600 5.600 0 0 0 0 8M16 8a5.600 5.600 0 0 1 0 8M4.500 4.500a10.600 10.600 0 0 0 0 15M19.500 4.500a10.600 10.600 0 0 1 0 15'],
  spark:[SPARK],eye:[EYE],
  focus:['M12 15.500a3.500 3.500 0 1 0 0-7 3.500 3.500 0 0 0 0 7z','M12 20.500a8.500 8.500 0 1 0 0-17 8.500 8.500 0 0 0 0 17z'],
  flag:['M5 2h2v20H5zM8 3h12l-3 4.500 3 4.500H8z'],
  book:['M12 6C9.500 4 6 3.500 2 4v14.500c4-.5 7.500 0 10 2 2.500-2 6-2.500 10-2V4c-4-.5-7.500 0-10 2zM11 8v9.700C9 16.600 6.500 16.200 4 16.400V5.900C7 5.800 9.300 6.500 11 8z'],
  people:['M8.500 11.200a3.700 3.700 0 1 0 0-7.400 3.700 3.700 0 0 0 0 7.400zM2 20c0-4.500 2.700-7 6.500-7s6.500 2.500 6.500 7zM16.500 11.500a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM16.300 13c3.500 0 5.700 2.300 5.700 7h-5.300c0-2.800-.6-5-2-6.600.5-.3 1-.4 1.600-.4z'],
  sign:['M11 2h2v2h6.500L22 6.700l-2.500 2.800H13V12h6v5.500h-6V22h-2v-4.500H4.500L2 14.700 4.500 12H11V9.500H5V4h6z'],
  gem:['M6 3h12l4 6-10 12.500L2 9zM7.500 5.500l-2 3h4zM16.500 5.500l-2 3h4z'],
  hand:['M7 11V6a1.500 1.500 0 0 1 3 0V4.500a1.500 1.500 0 0 1 3 0V6a1.500 1.500 0 0 1 3 0v1.500a1.500 1.500 0 0 1 3 0V15c0 4-2.500 7-7 7-3.500 0-5-1.500-7-5l-2-4c-.6-1.500 1.500-2.500 2.500-1.200z'],
  blind:['','M3 12c2.500-4 5.500-6 9-6s6.500 2 9 6c-2.500 4-5.500 6-9 6s-6.500-2-9-6zM4 20L20 4'],
  deaf:['','M8 19c0-3-3-4.500-3-9a7 7 0 0 1 14 0c0 4-3 4.500-4 7.500-.7 2-1.700 3-3.500 3M9 10a3 3 0 0 1 6 0M3 21L21 3'],
  fear:['M12 2l2.200 4.600 5-1.200-1.300 4.900 4.100 3-4.700 1.900.6 5-4.600-2.200L12 22l-1.300-4-4.600 2.200.6-5L2 13.300l4.100-3-1.300-4.900 5 1.200zM11 7.500h2v5.500h-2zM11 14.500h2v2h-2z'],
  daze:['','M12 12c0-1.500 2.500-1.500 2.500.5 0 2.500-5 2.500-5-.8 0-4 8-4.200 8 .8 0 5.500-11 5.500-11-.8C6.500 4.500 20.500 4 20.500 12'],
  unseen:['','M12 3a4.500 4.500 0 0 1 4.500 4.500M12 12a4.500 4.500 0 0 1-4.500-4.500M4 21c0-2 .7-3.700 2-5M10 14.300c2.500-.5 5 0 7 1.700M19.500 18.500c.3.800.5 1.600.5 2.500'],
  stone:['M7 4h9l5 7-3 9H6l-3-8zM9 7l-2.500 5L9 17l3-5z'],
  prone:['M5.500 8a3 3 0 1 1 0 6 3 3 0 0 1 0-6zM10 9h9a3 3 0 0 1 3 3v3H10zM2 17.500h20V20H2z'],
  chain:['','M10 14a4 4 0 0 1 0-5.700l3-3a4 4 0 0 1 5.700 5.700l-1.500 1.500M14 10a4 4 0 0 1 0 5.700l-3 3a4 4 0 0 1-5.700-5.700l1.500-1.500'],
  hourglass:['M6 2h12v3c0 3-2 5-4.500 7 2.500 2 4.500 4 4.500 7v3H6v-3c0-3 2-5 4.500-7C8 10 6 8 6 5z'],
  offline:['','M3 3l18 18M8.500 16.500a5 5 0 0 1 7 0M5 13a10 10 0 0 1 4-2.500M15 10.500c1.500.5 2.900 1.400 4 2.500M12 20h.01'],
  back:['M10 5v4h11v6H10v4L2 12z'],down:['M9 3h6v10h5l-8 9-8-9h5z'],
  aim:['','M12 19a7 7 0 1 0 0-14 7 7 0 0 0 0 14zM12 2v5M12 17v5M2 12h5M17 12h5'],
  helm:['M12 2c5 0 8 3.500 8 9v8l-5 3v-7l2.500-3.500L13 12v10h-2V12l-4.500-.5L9 15v7l-5-3v-8c0-5.500 3-9 8-9z']
};
export function glyph(name,hint='',className=''){
  if(!Object.hasOwn(DRAWINGS,name))throw new Error('Unknown glyph: '+name);
  const [solid,lines]=DRAWINGS[name],svg=node('svg',{viewBox:'0 0 24 24','aria-hidden':'true'});
  if(solid)svg.append(node('path',{d:solid,fill:'currentColor','fill-rule':'evenodd'}));
  if(lines)svg.append(node('path',{d:lines,fill:'none',stroke:'currentColor','stroke-width':'2.2','stroke-linecap':'round','stroke-linejoin':'round'}));
  const box=document.createElement('span');box.className=('glyph '+className).trim();box.setAttribute('data-glyph',name);
  if(hint){box.setAttribute('role','img');box.setAttribute('aria-label',hint);box.setAttribute('data-hint',hint);}else box.setAttribute('aria-hidden','true');
  box.append(svg);
  return box;
}

// The sign of a rule's word: conditions, what a fighter is doing, damage types. It goes beside the word; only the skull and
// the sleep sign are read without one.
const WORDS={
  死亡:'skull',昏迷:'sleep',目盲:'blind',魅惑:'heart',耳聋:'deaf',恐慌:'fear',擒抱:'hand',失能:'daze',隐形:'unseen',麻痹:'bolt',石化:'stone',中毒:'flask',倒地:'prone',束缚:'chain',震慑:'star',力竭:'hourglass',被突袭:'fear',
  离线:'offline',已稳定:'heart',闪避中:'shield',撤离中:'back',狂暴:'fire',鲁莽攻击:'sword',攻势受挫:'down',减速:'hourglass',露出破绽:'aim',受牵制:'hand',
  钝击:'hammer',穿刺:'pierce',挥砍:'slash',火焰:'fire',寒冷:'cold',闪电:'bolt',强酸:'acid',酸蚀:'acid',毒素:'flask',黯蚀:'skull',死灵:'skull',光耀:'sun',心灵:'eye',雷鸣:'thunder',力场:'spark'
};
export const wordGlyph=(word,className='')=>{
  const name=Object.hasOwn(WORDS,word)?WORDS[word]:/^协助/.test(word)?'hand':/^力竭/.test(word)?'hourglass':'';
  return name?glyph(name,word,className):null;
};

// Remaining uses as pips while they fit; a larger pool as a number.
export function pips(current,maximum){
  const box=document.createElement('span');
  if(!(maximum>0&&maximum<=10)){box.className='sheet-count';box.textContent=current+' / '+maximum;return box;}
  box.className='sheet-pips';box.setAttribute('role','img');box.setAttribute('aria-label',current+' / '+maximum);
  for(let i=0;i<maximum;i++){const pip=document.createElement('i');if(i<current)pip.className='is-on';box.append(pip);}
  return box;
}
