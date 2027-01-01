// How rule facts read on the player page: schools, casting terms, weapon properties, and the attack
// line of a held weapon. Display only: the server resolves every roll with its own numbers.
import {buildName} from '../rule-labels.js';

export const schools={A:'防护',C:'咒法',D:'预言',E:'惑控',V:'塑能',I:'幻术',N:'死灵',T:'变化'};
export const levelName=level=>level===0?'戏法':level+' 环';

const units=[[/(\d+) feet/g,'$1 尺'],[/(\d+) minutes?/g,'$1 分钟'],[/(\d+) hours?/g,'$1 小时'],[/(\d+) days?/g,'$1 天'],[/(\d+) rounds?/g,'$1 轮']];
const convert=text=>units.reduce((value,[from,to])=>value.replace(from,to),String(text||''));
export function castingTime(text){
  const [head]=String(text||'').split(' · ');
  return ({'1 action':'动作','1 bonus':'附赠动作','1 reaction':'反应'})[head]||convert(head);
}
// A reaction or a smite names what sets it off.
const shapes={sphere:'球形',cone:'锥形',cube:'立方',emanation:'光环',line:'直线'};
export function spellRange(text){
  const value=String(text||'');
  if(value==='self')return '自身';
  if(value==='touch')return '触及';
  const shape=/^(\w+) (\d+ feet)$/.exec(value);
  return shape&&shapes[shape[1]]?'自身（'+convert(shape[2])+shapes[shape[1]]+'）':convert(value);
}
export const spellDuration=(text,concentration)=>(concentration?'专注，至多 ':'')+(text==='instant'?'立即':convert(text));
// "V; S; M: a bit of fleece" → "言语、姿势、材料"; "V; S; M: a diamond worth 50+ GP; 5000 cp; consumed" → "言语、姿势、材料（值 50 金，用掉）".
// What a material is stands in the spell's own text; here is only what it costs.
export function spellComponents(text){
  const parts=String(text||'').split(';').map(part=>part.trim()),price=/^(\d+) cp$/;
  const cost=[...parts.filter(part=>price.test(part)).map(part=>'值 '+coins(+price.exec(part)[1])),...parts.includes('consumed')?['用掉']:[]].join('，');
  return parts.flatMap(part=>part==='V'?['言语']:part==='S'?['姿势']:part.startsWith('M')?['材料'+(cost?'（'+cost+'）':'')]:[]).join('、');
}

export const properties={F:'灵巧',L:'轻型',T:'投掷',V:'多用',H:'重型','2H':'双手',A:'弹药',LD:'装填',R:'触及'};
export const masteries={Vex:'侵扰',Topple:'失衡',Slow:'缓速',Sap:'弱化',Nick:'迅击',Push:'推离',Graze:'擦掠',Cleave:'横扫'};
export const kinds={M:'近战武器',R:'远程武器',A:'弹药',LA:'轻甲',MA:'中甲',HA:'重甲',S:'盾牌',G:'冒险装备',AT:'工匠工具',INS:'乐器',GS:'游戏套组',
  T:'工具',SCF:'施法法器',FD:'饮食',MNT:'坐骑',VEH:'载具',SHP:'船只',AIR:'飞艇',TAH:'鞍具'};
const damageTypes={
  钝击:['club','greatclub','light-hammer','mace','quarterstaff','staff','wooden-staff','sling','flail','maul','warhammer'],
  挥砍:['handaxe','sickle','battleaxe','glaive','greataxe','greatsword','halberd','longsword','scimitar','whip'],
  穿刺:['dagger','javelin','spear','dart','light-crossbow','shortbow','lance','morningstar','pike','rapier','shortsword','trident','war-pick','blowgun',
    'hand-crossbow','heavy-crossbow','longbow','musket','pistol']
};
export const damageType=id=>Object.keys(damageTypes).find(type=>damageTypes[type].includes(id))||'';
export function coins(copper){
  if(!Number.isFinite(copper))return '';
  const gold=Math.floor(copper/100),silver=Math.floor(copper%100/10),rest=copper%10;
  return [gold?gold+' 金':'',silver?silver+' 银':'',rest||(!gold&&!silver)?rest+' 铜':''].filter(Boolean).join(' ');
}

const modifier=(character,name)=>{
  const ability=(character.abilities||[]).find(a=>a.name===name);
  return ability?ability.modifier??Math.floor((ability.score-10)/2):0;
};
// What every d20 test loses: 2 for each level of Exhaustion, and the ordeal of coming back from the dead.
export const d20Tax=character=>2*(character.exhaustion||0)+(character.ordeal||0);
// The attack line of one weapon for this character: ability by the weapon's properties, proficiency
// when the character is trained in its category.
export function weaponAttack(character,equipment,{twoHanded=false}={}){
  if(!equipment?.weaponCategory)return null;
  const strength=modifier(character,'strength'),dexterity=modifier(character,'dexterity');
  const ranged=equipment.kind==='R',finesse=equipment.properties.includes('F');
  const ability=ranged?dexterity:finesse?Math.max(strength,dexterity):strength;
  const training=character.buildMechanics?.weaponTraining||[];
  const trained=training.includes(equipment.weaponCategory)||training.includes(equipment.id);
  const dice=twoHanded&&equipment.versatileDamage?equipment.versatileDamage:equipment.damage;
  return {
    hit:ability+(trained?character.proficiencyBonus||0:0)-d20Tax(character),trained,
    damage:dice+(ability?' '+(ability>0?'+':'−')+' '+Math.abs(ability):''),type:damageType(equipment.id),
    properties:equipment.properties.map(p=>properties[p]||p),
    versatile:twoHanded?'':equipment.versatileDamage||'',
    mastery:(character.buildMechanics?.masteries||[]).includes(equipment.id)?equipment.mastery.map(m=>masteries[m]||m):[]
  };
}
export const equipmentName=(id,name)=>buildName('equipment',id,name||id);
