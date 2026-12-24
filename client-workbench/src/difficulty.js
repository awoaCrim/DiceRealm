// The room's difficulty, chosen when the admin opens it and changeable later. It changes how
// strong each foe is, never how many there are; the names say so.
import {h} from './dom.js';

const LEVELS=[['easy','轻松（敌人较弱）'],['standard','标准'],['hard','困难（敌人更强）']];
export function difficultyChoice(value,choose){
  return h('div.f',{},h('span',{},'难度'),h('div.room-levels',{role:'radiogroup','aria-label':'难度'},...LEVELS.map(([id,label])=>
    h('label.room-adventure',{},h('input',{type:'radio',name:'difficulty',value:id,checked:id===value,onchange:()=>choose(id)}),h('span',{},h('b',{},label))))));
}
