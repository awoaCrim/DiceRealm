// Combat on the player page: choices come only from the server's lists, closed ones keep their
// reason, the grid sits on the battle's frozen map, and the rail lists the initiative order.
import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';

installDom();
const {combatView,respondModel,reviewEntries,createCombatBar,unusedTurn,spellCard,groupPick,selfPick,onlySelf,oddsText,aimedCard,sitsOut}=await import('../src/play/combat.js');
const {battleMap,gridFrame,waysToLeave}=await import('../src/play/map.js');
const {HOVER_MS}=await import('../src/play/pop.js');
const {partyModel}=await import('../src/play/model.js');
const {prepare}=await import('../src/api.js');

const ECONOMY={'combat.move':'move','combat.attack':'action','combat.dodge':'action','combat.dash':'action','combat.cast':'action'};
const option=(kind,target='',label=kind,details={})=>({kind,target,label,details,economy:ECONOMY[kind]||'free'});
function snapshot(extra={}){
  const units=[
    {id:'player',name:'Arden',team:'party',x:3,y:4,hitPoints:9,maxHitPoints:12,armorClass:16,initiative:23,speed:30,movementRemaining:20,
      actionAvailable:false,bonusActionAvailable:true,reactionAvailable:true,standard:{conditions:[]}},
    {id:'g1',name:'堤道守卫',team:'enemy',x:6,y:3,hitPoints:20,maxHitPoints:50,initiative:2,standard:{conditions:['Prone']}}];
  const offered=[option('combat.move','2,3','移动至 2,3',{cost:'5 尺移动'}),option('combat.attack','g1','Greatsword / 堤道守卫',{cost:'1 个 Attack 动作'}),
    option('combat.dodge','','Dodge / 闪避',{cost:'1 个动作'}),{...option('combat.cast','spell/a','Shield'),name:'Shield'},{...option('combat.cast','spell/b','Sleep'),name:'Sleep'},
    option('combat.end_turn','','结束回合'),option('combat.start','','挑战')];
  return {combat:{id:'c1',status:'active',width:12,height:8,activeActorId:'player',turnOrder:['player','g1'],units,cells:[],
      boardLayout:{mapId:'m1',contentHash:'h1',firstColumn:2,firstRow:1,grid:{cellPixels:64,offsetX:10,offsetY:-6}}},
    party:{selfActorId:'player'},availableActions:offered,
    actionOptions:[...offered,option('combat.dash','','Dash / 疾走',{cost:'1 个动作',unavailableReason:'本回合动作已用完'})],...extra};
}

test('combat choices come from the whitelist and keep the server reason when closed', ()=>{
  const view=combatView(snapshot());
  assert.equal(view.mine,true);
  assert.deepEqual([...view.moves.keys()],['2,3']);
  assert.deepEqual([...view.attacks.keys()],['g1']);
  // Attack first, end turn last; the exploration start never shows in a fight.
  assert.deepEqual(view.groups.map(g=>g.kind),['combat.attack','combat.dodge','combat.cast','combat.dash','combat.end_turn']);
  const by=kind=>view.groups.find(g=>g.kind===kind);
  assert.deepEqual([by('combat.dodge').direct,by('combat.cast').direct,by('combat.attack').direct,by('combat.end_turn').direct],[false,false,false,true]);
  assert.deepEqual([by('combat.dash').available,by('combat.dash').reason],[false,'本回合动作已用完']);
  assert.equal(by('combat.cast').name,'施法');
  // Listed but not whitelisted is closed, even without a reason.
  const stale=combatView(snapshot({availableActions:[option('combat.end_turn','','结束回合')]}));
  assert.deepEqual([stale.groups.find(g=>g.kind==='combat.dodge').available,stale.moves.get('2,3').reason],[false,'当前不可用']);
  assert.equal(combatView({combat:{status:'victory'}}),null);
  const aid=combatView(snapshot({availableActions:[option('combat.dodge','','Dodge / 闪避'),option('combat.stabilize','u2','急救稳定 / 明灯'),option('combat.end_turn','','结束回合')],actionOptions:[]}));
  assert.equal(aid.groups[0].kind,'combat.stabilize','a dying teammate comes before the rest');
});

test('a ranged attack without ammunition stays targetable and closed, and a weapon change is a plain group', ()=>{
  const bow=option('combat.attack','g1','Longbow / 堤道守卫',{unavailableReason:'没有Arrow可用。'});
  const view=combatView(snapshot({availableActions:[option('combat.switch','set:ranged','换装 / 使用远程'),option('combat.end_turn','','结束回合')],
    actionOptions:[bow,option('combat.switch','set:ranged','换装 / 使用远程'),option('combat.end_turn','','结束回合')]}));
  const attack=view.groups.find(g=>g.kind==='combat.attack'),swap=view.groups.find(g=>g.kind==='combat.switch');
  assert.deepEqual([attack.available,attack.reason,view.attacks.get('g1')[0].available],[false,'没有Arrow可用。',false]);
  assert.deepEqual([swap.name,swap.available,swap.direct],['换装',true,false]);
});

test('with the main attack made, clicking a foe strikes with the off-hand', ()=>{
  const blow=option('combat.attack','g1','Shortsword / 堤道守卫'),off=option('combat.offhand','g1','副手Dagger / 堤道守卫'),end=option('combat.end_turn','','结束回合');
  assert.deepEqual(combatView(snapshot({availableActions:[blow,off,end],actionOptions:[blow,off,end]})).attacks.get('g1').map(o=>o.kind),['combat.attack']);
  assert.deepEqual(combatView(snapshot({availableActions:[off,end],actionOptions:[off,end]})).attacks.get('g1').map(o=>o.kind),['combat.offhand']);
});

test('the bar shows the turn budget and sends only open choices', async()=>{
  const picked=[],bar=createCombatBar({onGroup:g=>picked.push(g.kind)});
  bar.update(combatView(snapshot()));
  assert.equal(bar.element.hidden,false);
  assert.equal(bar.element.querySelector('.pl-budget').textContent,'9/12动作已用附赠移动20反应');
  assert.deepEqual([...bar.element.querySelectorAll('.pl-slot')].map(n=>n.getAttribute('aria-label')),['攻击','闪避','施法','疾走','其他行动'],'what is seldom used waits behind one slot');
  // Slots run in the turn's economy: what costs the action, then the rest; attacking is always 「攻击」 (the weapon is its picture).
  assert.deepEqual([...bar.element.querySelectorAll('.pl-hot')].map(n=>n.dataset.economy),['action']);
  const slots=[...bar.element.querySelectorAll('.pl-slot')];
  assert.deepEqual(slots.map(b=>b.getAttribute('aria-label')),['攻击','闪避','施法','疾走','其他行动']);
  slots[3].dispatchEvent('click');slots[1].dispatchEvent('click');
  assert.deepEqual(picked,['combat.dodge']);
  // Hovering a slot shows its price, effect and why it is closed in a card, not a native title.
  slots[3].isConnected=true;globalThis.innerWidth=1280;globalThis.innerHeight=800;slots[3].dispatchEvent('pointermove');await new Promise(done=>setTimeout(done,HOVER_MS+40));
  assert.match(bar.element.querySelector('.pop-card').textContent,/^疾走消耗动作.*本回合动作已用完/);
  picked.length=0;bar.update(combatView(snapshot()),{busy:true});
  [...bar.element.querySelectorAll('.pl-slot,.pl-act')].forEach(b=>b.dispatchEvent('click'));
  assert.deepEqual(picked,[]);
  bar.update(null);assert.equal(bar.element.hidden,true);
});

test('ending the turn asks only while an action or bonus action could still be used',()=>{
  const view=combatView(snapshot());
  assert.deepEqual(unusedTurn({...view,unit:{...view.unit,actionAvailable:true,bonusActionAvailable:false}}),['动作']);
  assert.deepEqual(unusedTurn({...view,unit:{...view.unit,actionAvailable:false,bonusActionAvailable:false}}),[]);
  assert.deepEqual(unusedTurn({...view,mine:false}),[]);
  // A Nick off-hand attack is part of the Attack action: it is named, and is no unused bonus action.
  const nick={kind:'combat.offhand',name:'副手攻击',options:[{kind:'combat.offhand',label:'副手匕首 / 陈七',available:true,economy:'extra'}],available:true};
  assert.deepEqual(unusedTurn({...view,groups:[nick],unit:{...view.unit,actionAvailable:false,bonusActionAvailable:true}}),['副手攻击']);
  // What is left of an Attack action already begun is named too.
  const blow={kind:'combat.attack',options:[{kind:'combat.attack',available:true,economy:'action'}]};
  assert.deepEqual(unusedTurn({...view,groups:[blow],unit:{...view.unit,actionAvailable:false,bonusActionAvailable:false,standard:{attacksRemaining:1}}}),['一次攻击']);
  // A bonus action whose only use is casting again the spell already held is no reason to ask.
  const faith={kind:'combat.cast',options:[{kind:'combat.cast',label:'Shield of Faith / 琳（牧师）',subject:'shield-of-faith',pay:'Spell Slots (1st) ×1',economy:'bonus',available:true}],available:true};
  const held={...view,groups:[...view.groups,faith],unit:{...view.unit,actionAvailable:false,bonusActionAvailable:true}};
  assert.deepEqual(unusedTurn(held),['附赠动作']);
  assert.deepEqual(unusedTurn({...held,focus:'shield-of-faith'}),[]);
});

test('a spell reads once: one line of what it does, each slot and each target once',()=>{
  const o=(target,slot,available=true)=>({kind:'combat.cast',target:target+slot,label:'Bane / '+target+(slot==='free'?'（feat）':''),subject:'bane',available,reason:available?'':'动作已用',
    economy:'action',pay:(slot==='free'?'Free: bane [feat:fey-touched]':'Spell Slots (1st)')+' ×1',effect:'目标攻击检定和豁免减1d4。',focusMinutes:10,details:{targetLabel:target}});
  const c=spellCard('Bane',[o('河匪甲','slot'),o('河匪乙','slot'),o('河匪甲','free'),o('河匪乙','free',false)]);
  assert.equal(c.summary,'动作 · 专注 10 分钟 · 目标攻击检定和豁免减1d4');
  assert.deepEqual(c.levels,['1 环法术位','免费']);
  assert.deepEqual(c.targets.map(t=>t.label),['河匪甲','河匪乙']);
  assert.equal(c.targets[1].by.get('免费').available,false);
});

test('the grid sits on the frozen map image, or stands alone', ()=>{
  const layout=snapshot().combat.boardLayout;
  assert.deepEqual(gridFrame(layout,true),{left:10+2*64,top:-6+64,cell:64});
  assert.deepEqual(gridFrame(layout,false),{left:0,top:0,cell:64});
  // A cave with rock all round is left at its ways out, not over its edge.
  const ring=[];for(let y=0;y<4;y++)for(let x=0;x<5;x++)if(!x||!y||x===4||y===3)ring.push({x,y,terrain:'blocked'});
  assert.deepEqual(waysToLeave({width:5,height:4,cells:ring,standard:{leave:[[1,1]]}}),{open:false,steps:[[1,1]]});
  assert.deepEqual(waysToLeave({width:5,height:4,cells:ring.slice(1)}),{open:true,steps:[]});
  const ready={id:'m1',contentHash:'h1',published:true,edition:'player',status:'ready'};
  assert.equal(battleMap({maps:[ready]},layout),ready);
  // A redrawn image under the same id is not the battle's map.
  assert.equal(battleMap({maps:[{...ready,contentHash:'h2'}]},layout),null);
  assert.equal(battleMap({maps:[{...ready,published:false}]},layout),null);
});

test('in a fight the rail lists initiative with own AC and how the others stand', ()=>{
  const rail=partyModel(snapshot());
  assert.deepEqual(rail.map(m=>[m.name,m.self,m.current,m.foe,m.ac,m.health]),
    [['Arden',true,true,false,16,'轻伤'],['堤道守卫',false,false,true,null,'浴血']]);
  assert.deepEqual(rail[1].tags,['倒地']);
  const s=snapshot(),own=s.combat.units.find(u=>u.id===rail[0].id);own.standard={...own.standard,temporaryHitPoints:7};
  assert.equal(partyModel(s)[0].spare,7,'temporary hit points stand beside the others');
});

test('a structured action sends kind and target only', ()=>{
  assert.deepEqual(prepare('actions/propose',{requestId:'r',expectedVersion:4,kind:'combat.move',target:'2,3',label:'x'}),
    {requestId:'r',expectedVersion:4,kind:'combat.move',target:'2,3',text:''});
});

test('a wait held for this seat asks for a response even in the enemy turn', async ()=>{
  const {noticeModel}=await import('../src/play/model.js');
  const s=snapshot({availableActions:[option('combat.react','spell/x','Shield'),option('combat.react','pass','放弃')],actionOptions:[]});
  s.combat.activeActorId='g1';
  s.combat.standard={wait:{kind:'reaction',actorId:'player',description:'攻击已命中；可用反应施法或明确放弃。'}};
  const notice=noticeModel({snapshot:s,session:null,mode:'business',ready:true,active:[]});
  assert.deepEqual([notice.label,notice.act,notice.text],['需要你回应','respond','攻击已命中；可用反应施法或明确放弃。']);
  s.combat.standard.wait.actorId='other';
  assert.equal(noticeModel({snapshot:s,session:null,mode:'business',ready:true,active:[]}),null);
  const view=combatView(s);
  assert.equal(view.mine,false);
  assert.deepEqual(view.groups.map(g=>[g.kind,g.direct,g.options.length]),[['combat.react',false,2]]);
});

test('a teammate away on their turn can be covered from the status bar, not the action bar', async ()=>{
  const {noticeModel}=await import('../src/play/model.js');
  const s=snapshot({availableActions:[option('combat.cover','ally','代岚音行动')],actionOptions:[]});
  s.combat.activeActorId='ally';s.combat.units=[...(s.combat.units||[]),{id:'ally',name:'岚音',team:'party'}];
  const notice=noticeModel({snapshot:s,session:null,mode:'business',ready:true,active:[]});
  assert.deepEqual([notice.label,notice.action,notice.act],['岚音不在桌前','代为行动','cover']);
  assert.deepEqual(combatView(s).groups,[]);
});

test('a missile allocation is answered from one card; a downed caster shows its death saves', ()=>{
  const allocate=[option('combat.missile_allocate','one/g1','Magic Missile / 分配一枚至 堤道守卫'),
    option('combat.missile_allocate','all/g1','Magic Missile / 剩余全部 2枚至 堤道守卫'),option('combat.missile_allocate','undo','撤销最后一枚飞弹分配')];
  const s=snapshot({availableActions:allocate,actionOptions:[]});
  s.combat.standard={turnSerial:3,wait:{kind:'missile-allocation',actorId:'player',targetId:'player',description:'Magic Missile已分配1/3枚。'}};
  const wait=respondModel(s);
  assert.deepEqual([wait.key,wait.title,wait.why,wait.options.map(o=>o.target)],
    ['c1:3:missile-allocation:player','分配魔法飞弹','魔法飞弹已分配1/3枚。',['one/g1','all/g1','undo']]);
  s.combat.standard.wait.actorId='other';
  assert.equal(respondModel(s),null);
  // The re-request of a cancelled death save only opens the server's consent card, so it goes straight.
  const down=snapshot({availableActions:[option('combat.death_save','','进行死亡豁免')],actionOptions:[]});
  assert.equal(combatView(down).groups[0].direct,true);
  const me=down.combat.units[0];
  Object.assign(me,{hitPoints:0,standard:{zeroHitPointUnconscious:true,deathSuccesses:1,deathFailures:2,conditions:['Unconscious','Prone']}});
  const row=partyModel(down)[0];
  assert.deepEqual([row.health,row.tags],['倒地',['昏迷','死亡豁免 成功1 · 失败2']]);
  me.standard={...me.standard,stable:true};
  assert.deepEqual(partyModel(down)[0].tags,['昏迷','已稳定']);
});

test('a spell aimed at one of several creatures is listed once and the creature is picked on the map', ()=>{
  const bolt=(id,name,why='')=>({...option('combat.cast','spell/'+id,'Fire Bolt / '+name,
    {targetLabel:name,cost:'1 Magic动作；戏法',range:'120 尺',note:'远程法术攻击',unavailableReason:why}),name:'Fire Bolt',aim:id});
  const offered=[bolt('g1','陈七'),bolt('g2','麻六'),{...option('combat.cast','spell/m','Mage Armor / Arden',{targetLabel:'Arden'}),name:'Mage Armor',aim:'player'}];
  const s=snapshot({availableActions:offered,actionOptions:offered});
  const entries=reviewEntries(combatView(s).groups.find(g=>g.kind==='combat.cast').options);
  // However few it can be aimed at, it is one pick that keeps the spell's effect line.
  assert.deepEqual(entries.map(e=>[e.label,!!e.pick]),[['火焰箭',true],['法师护甲',true]]);
  assert.deepEqual(entries[0].options.map(o=>o.aim),['g1','g2']);
  assert.deepEqual([entries[0].details.targetLabel,entries[0].details.note],['在地图上选择目标（2 个可选）','远程法术攻击']);
});

test('a spell keeps its place under its own cost when the action is spent', ()=>{
  const cast=(id,name,economy)=>({...option('combat.cast','spell/'+id,name+' / 陈七',{targetLabel:'陈七'}),name,subject:{kind:'spell',id},aim:'g1',economy});
  const bless=cast('bless','Bless','action'),shield=cast('shield-of-faith','Shield of Faith','bonus');
  const bar=createCombatBar({onGroup(){},onAid(){}}),shown=()=>[...bar.element.querySelectorAll('.pl-hot')].map(run=>[run.dataset.economy??run.getAttribute('data-economy'),
    [...run.querySelectorAll('.pl-slot')].map(n=>n.getAttribute('aria-label')).filter(n=>/祝福|护盾/.test(n))]);
  const tell=(offered,unit)=>{const view=combatView(snapshot({availableActions:offered,actionOptions:offered}));bar.update({...view,mine:true,unit:{...view.unit,...unit}});return shown();};
  const first=tell([bless,shield],{});
  assert.deepEqual(first.map(([id,names])=>[id,names.length]).filter(([,n])=>n),[['action',1],['bonus',1]]);
  assert.deepEqual(tell([shield],{actionAvailable:false}),first);
});

test('a shove at several foes is picked on the map; the card then holds that foe\'s two ways', ()=>{
  const cost='1 个 Attack 动作中的一次攻击';
  const shove=(mode,id,name)=>({...option('combat.shove',mode+'/'+id,(mode==='prone'?'推倒':'推开')+' / '+name,{targetLabel:name,cost,note:'目标STR或DEX豁免（DC11），失败则倒地；不造成伤害。'}),aim:id});
  const offered=[shove('prone','g1','陈七'),shove('push','g1','陈七'),shove('prone','g2','麻六'),shove('push','g2','麻六')];
  const group=combatView(snapshot({availableActions:offered,actionOptions:offered})).groups.find(g=>g.kind==='combat.shove');
  const pick=groupPick(group);
  assert.equal(pick.whole,true);assert.deepEqual([...new Set(pick.options.map(o=>o.aim))],['g1','g2']);
  const one=aimedCard('推搡',pick.options.filter(o=>o.aim==='g1'));
  assert.equal(one.title,'推搡 · 陈七');assert.deepEqual(one.options.map(o=>o.label),['推倒','推开']);
  // One foe only is still pressed on the map; a spell has a pick of its own.
  assert.equal(groupPick({...group,options:group.options.filter(o=>o.aim==='g1')}).options.length,2);assert.equal(groupPick({...group,kind:'combat.cast'}),null);
});

test('what one does by oneself is taken up first and done by a press on one\'s own piece; ending the turn and a death save are not',()=>{
  const offered=[option('combat.dodge','','Dodge / 闪避',{cost:'1 个动作'}),option('combat.end_turn','','结束回合',{}),option('combat.death_save','','死亡豁免',{})];
  const {groups}=combatView(snapshot({availableActions:offered,actionOptions:offered})),pick=kind=>selfPick(groups.find(g=>g.kind===kind),'player');
  assert.deepEqual([onlySelf(pick('combat.dodge'),'player'),pick('combat.dodge').options.map(o=>[o.kind,o.aim])],[true,[['combat.dodge','player']]]);
  assert.deepEqual([pick('combat.end_turn'),pick('combat.death_save'),selfPick(undefined,'player')],[null,null,null]);
  // Laying hands with nobody beside is for oneself too, whatever the amounts; with a teammate in reach it is aimed.
  const hands=(...aims)=>groupPick({kind:'combat.lay_on_hands',name:'圣疗',options:aims.map(aim=>({available:true,aim,aims:[aim]}))});
  assert.deepEqual([onlySelf(hands('player','player'),'player'),onlySelf(hands('player','ally'),'player'),onlySelf(null,'player')],[true,false,false]);
  // Beside a target stands its chance to hit, from the least to the most where the ways differ.
  assert.deepEqual([oddsText([{available:true,hitChance:45}]),oddsText([{available:true,hitChance:60},{available:true,hitChance:45},{available:false,hitChance:5}]),oddsText([{available:true}])],['45%','45–60%','']);
});

test('an area spell with many centres is listed once and its centre is picked on the map', ()=>{
  const area=(x,y,targets)=>({x,y,radius:1,targets});
  const splash=(x,y,targets,why='')=>({...option('combat.cast','spell/'+x+y,`Acid Splash / 中心(${x},${y})（class:wizard）`,
    {targetLabel:`中心(${x},${y})`,cost:'1 Magic动作',unavailableReason:why}),name:'Acid Splash',source:'class:wizard',area:area(x,y,targets)});
  const offered=[splash(5,3,['g1']),splash(3,4,['player','g1']),
    {...option('combat.cast','spell/t','Thunderclap / Arden（class:wizard）',{targetLabel:'Arden'}),name:'Thunderclap',source:'class:wizard',area:area(3,4,[])},
    option('combat.cast','spell/b','Blade Ward / Arden（class:wizard）',{targetLabel:'Arden'})];
  const s=snapshot({availableActions:offered,actionOptions:[...offered,splash(9,9,[],'超出60尺')]});
  const entries=reviewEntries(combatView(s).groups.find(g=>g.kind==='combat.cast').options);
  // One emanation stays an ordinary card entry; the centres become one map pick with their areas.
  assert.deepEqual(entries.map(e=>[e.label,!!e.pick]),
    // The server's source id and English spell names read in Chinese.
    [['酸液飞溅（法师）',true],['雷鸣迸发 / Arden（法师）',false],['剑刃防护 / Arden（法师）',false]]);
  assert.deepEqual(entries[0].options.map(o=>[o.area.x,o.area.targets.length,o.available]),[[5,1,true],[3,2,true],[9,0,false]]);
  assert.deepEqual([entries[0].available,entries[0].details.targetLabel],[true,'在地图上选择位置（2 处可选）']);
  // A lone cone is still picked on the map, so its cells are seen first.
  const cone={kind:'combat.cast',target:'spell/cone',label:'Burning Hands / 堤道守卫（法师）',name:'Burning Hands',source:'法师',available:true,
    details:{targetLabel:'堤道守卫',cost:'1 Magic动作'},area:{x:5,y:3,radius:0,targets:['g1'],cells:[[4,3],[5,2],[5,3],[5,4]]}};
  assert.deepEqual(reviewEntries([cone]).map(e=>[e.label,!!e.pick,e.details.targetLabel]),[['Burning Hands（法师）',true,'在地图上选择位置（1 处可选）']]);
  // The same place paid by another slot is still one place.
  const upcast={...cone,target:'spell/cone2',details:{...cone.details,cost:'1 Magic动作；Spell Slots (2nd) ×1'}};
  assert.equal(reviewEntries([cone,upcast])[0].details.targetLabel,'在地图上选择位置（1 处可选）');
  // The rail shows who is concentrating, from the character, not the battle unit: once, as its focus chip.
  s.character={concentration:{spellId:'blade-ward',source:'class:wizard',expiresAtSeconds:60}};
  assert.deepEqual(partyModel(s)[0].status.filter(c=>c.kind==='focus').map(c=>c.text),['专注：剑刃防护']);
  assert.ok(!partyModel(s)[0].tags.some(t=>t.startsWith('专注')));
});

test('a rail entry hovers a character card: own hit points, a wound word for everyone else', ()=>{
  const s=snapshot();
  s.character={name:'Arden',species:'Human',className:'Wizard',level:1,background:'Soldier',hitPoints:9,maxHitPoints:12,armorClass:16,conditions:[]};
  const [me,guard]=partyModel(s);
  // In a fight the battle unit holds the hit points; an enemy has no character to describe.
  assert.deepEqual(me.card,{sub:'人类 · 法师 1 级 · 士兵',rows:[['生命','9 / 12'],['护甲等级','16'],['先攻','23']],hint:'按 C 查看完整角色'});
  assert.deepEqual(guard.card,{sub:'敌人',rows:[['伤势','浴血'],['先攻','2']],hint:''});
  // Shield of Faith stands on the battle unit: the row and its card say the same armour class.
  const warded=structuredClone(s),own=warded.combat.units.find(u=>u.id===me.id);own.armorClass=16;own.standard={...own.standard,holds:[{mods:{ac:2}}]};
  const under=partyModel(warded)[0];assert.equal(under.ac,18);assert.deepEqual(under.card.rows[1],['护甲等级','18']);
  const bram={...s.character,name:'Bram',className:'Fighter',hitPoints:3,armorClass:18,concentration:{spellId:'blade-ward'}};
  const party=partyModel({character:s.character,party:{selfActorId:'player',members:[{id:'player',character:s.character},{id:'b',character:bram}]}});
  assert.deepEqual(party[1].card,{sub:'人类 · 战士 1 级 · 士兵',rows:[['生命','重伤'],['护甲等级','18'],['专注','剑刃防护']],hint:''});
});

test('pins: one per spot led by the place, never a GM pin or a hidden one', async ()=>{
  const {mapPins}=await import('../src/play/map.js');
  const marker=(id,kind,x,y,extra={})=>({id,kind,targetId:id,x,y,visibility:'player',label:id,summary:'',state:'discovered',...extra});
  const map={markers:[marker('harbor','scene',.1,.9),marker('beacon','scene',.9,.1,{visibility:'gm'}),marker('reed','scene',.5,.5,{state:'hidden'}),
      marker('watch','scene',.8,.8)],automaticMarkers:[marker('rumour','memory',.1,.9,{state:'active'})]};
  const pins=mapPins(map);
  assert.deepEqual(pins.map(p=>[p.lead.targetId,p.others.map(o=>o.targetId)]),[['harbor',['rumour']],['watch',[]]]);
  assert.deepEqual(mapPins(null),[]);
});

test('a card names what every choice shares once, and nothing the label or the card already says', async ()=>{
  const {cardLines}=await import('../src/play/combat.js');
  const missile=(label,target)=>({label,available:true,details:{targetLabel:target,cost:'只编辑分配',note:'已分配：；剩余3枚。'}});
  const lines=cardLines([missile('Magic Missile / 分配一枚至 Arden','Arden'),missile('Magic Missile / 分配一枚至 堤道守卫','堤道守卫'),
    {label:'取消本次飞弹分配',available:true,details:{targetLabel:'Arden',cost:'无消耗',note:'清除尚未施放的分配。'}}],'已分配：；剩余3枚。');
  assert.deepEqual(lines,{shared:[],each:[['只编辑分配'],['只编辑分配'],['Arden','无消耗','清除尚未施放的分配。']]});
  // The page's own map entry does not stop the server choices' common line from rising.
  const pick={label:'在地图上点选目标',pick:true,available:true,details:{targetLabel:'每次点击分配一枚'}};
  assert.deepEqual(cardLines([pick,missile('Magic Missile / 分配一枚至 Arden','Arden'),missile('Magic Missile / 分配一枚至 堤道守卫','堤道守卫')]).shared,
    ['只编辑分配','已分配：；剩余3枚。']);
  // An area spell grouped for a centre pick is a choice of its own: another spell's note stays with that spell.
  const ward=target=>({label:'Blade Ward / '+target,available:true,details:{targetLabel:target,cost:'1 Magic动作',note:'专注最多1分钟；每次针对自己的攻击掷骰减1d4。'}});
  const acid={label:'Acid Splash',pick:true,available:true,options:[{}],details:{targetLabel:'在地图上选择位置（24 处可选）',cost:'1 Magic动作'}};
  assert.deepEqual(cardLines([acid,ward('林砚'),ward('林砚（学者）')]),
    {shared:['动作'],each:[['在地图上选择位置（24 处可选）'],['专注最多1分钟；每次针对自己的攻击掷骰减1d4。'],['专注最多1分钟；每次针对自己的攻击掷骰减1d4。']]});
  // One choice keeps its own lines; nothing is hoisted.
  assert.deepEqual(cardLines([missile('Magic Missile / 分配一枚至 Arden','Arden')]).shared,[]);
});

test('a critical hit waiting for a smite is titled so; its choices stay on the card, not the turn bar', ()=>{
  const s=snapshot({availableActions:[option('combat.react','rider/x','神圣惩击 · 2d8 光耀（1环）'),option('combat.react','pass','直接结算伤害')],actionOptions:[]});
  s.combat.standard={turnSerial:2,wait:{kind:'strike',roll:'critical',actorId:'player',targetId:'g1',description:'攻击已命中守卫，重击；伤害骰尚未投掷，可以附加能力。'}};
  assert.equal(respondModel(s).title,'重击');
  s.combat.standard.wait.roll='hit';assert.equal(respondModel(s).title,'命中');
  s.combat.standard.wait.roll='miss';assert.equal(respondModel(s).title,'未命中');
  const bar=createCombatBar({onGroup(){}});bar.update(combatView(s));
  assert.equal(bar.element.querySelectorAll('.pl-act').length,0);
});

test('between one\'s turns the bar still says how hurt one is and whether the reaction is left',()=>{
  const bar=createCombatBar({onGroup(){}}),mine=combatView(snapshot()),read=kind=>bar.element.querySelector('[data-kind='+kind+']');
  bar.update(mine);
  bar.update({...mine,mine:false,unit:{...mine.unit,hitPoints:1,reactionAvailable:false}});
  assert.ok(bar.element.classList.contains('is-resting'));
  assert.match(read('life').textContent,new RegExp('^1/'+mine.unit.maxHitPoints));assert.ok(read('reaction').classList.contains('is-spent'));
});

test('combat bar slots keep their places as targets come and go', async () => {
  const {keep}=await import('../src/play/combat.js');
  const g=(kind,spell)=>({kind,spell,options:[{}],available:true,reason:''});
  const seen=[];
  keep(seen,[g('combat.attack'),g('combat.dodge')],'x');
  const near=keep(seen,[g('combat.attack'),g('combat.shove'),g('combat.dodge')],'x');
  assert.deepEqual(near.map(s=>s.kind),['combat.attack','combat.shove','combat.dodge']);
  const away=keep(seen,[g('combat.attack'),g('combat.dodge')],'没有目标');
  assert.deepEqual(away.map(s=>[s.kind,s.available,s.reason]),[['combat.attack',true,''],['combat.shove',false,'没有目标'],['combat.dodge',true,'']]);
});

test('a new slot follows the closed places kept after the one before it', async () => {
  const {keep}=await import('../src/play/combat.js');
  const g=kind=>({kind,options:[{}],available:true,reason:''});
  const seen=[{kind:'combat.shove',options:[]},{kind:'combat.help',options:[]}];
  const first=keep(seen,[g('combat.attack'),g('combat.dodge')],'x');
  assert.deepEqual(first.map(s=>[s.kind,s.available]),[['combat.attack',true],['combat.shove',false],['combat.help',false],['combat.dodge',true]]);
  const near=keep(seen,[g('combat.attack'),g('combat.shove'),g('combat.help'),g('combat.dodge')],'x');
  assert.deepEqual(near.map(s=>s.kind),['combat.attack','combat.shove','combat.help','combat.dodge']);
});

test('what does nothing says why: still settling, closed by the rules, not one\'s turn, or passed over',t=>{
  t.mock.timers.enable({apis:['setTimeout']});
  const unit=(standard={})=>({id:'a',team:'party',hitPoints:9,maxHitPoints:9,movementRemaining:30,speed:30,actionAvailable:true,bonusActionAvailable:true,reactionAvailable:true,standard});
  const option=(kind,available=true)=>({kind,target:'',label:kind,available,reason:available?'':'没有掩护',details:null,economy:'action',risks:[]});
  const group=(kind,name,available=true)=>({kind,name,available,reason:available?'':'没有掩护',options:[option(kind,available)]});
  const did=[],bar=createCombatBar({onGroup:g=>{did.push(g.kind);return did.length===1;},onAid(){}});
  const view=(mine,standard)=>({combat:{id:'c'},self:'a',mine,unit:unit(standard),groups:mine?[group('combat.dodge','闪避'),group('combat.hide','躲藏')]:[],focus:''});
  const word=()=>bar.word.hidden?'':bar.word.textContent,slot=name=>bar.element.querySelectorAll('.pl-slot').find(n=>n.getAttribute('aria-label')===name);
  bar.update(view(true),{busy:true});
  assert.equal(slot('闪避').getAttribute('aria-disabled'),null,'waiting is not forbidden');assert.equal(bar.element.getAttribute('aria-busy'),'true');
  assert.equal(slot('推搡擒抱'),undefined);slot('闪避').dispatchEvent('click');assert.deepEqual([did.length,word()],[0,'还在结算上一步']);
  // 躲藏 stands behind 其他: its first press takes it up and leaves the menu open, the same row again does it.
  bar.update(view(true));globalThis.innerWidth=1000;globalThis.innerHeight=800;bar.element.querySelector('.pl-others').dispatchEvent('click');
  const row=()=>bar.element.querySelectorAll('.pl-other').find(n=>n.getAttribute('aria-label')==='躲藏');let kept=0;
  const press=()=>row().dispatchEvent({type:'click',preventDefault(){kept++;}});
  press();assert.deepEqual([did,kept],[['combat.hide'],1]);const same=row();
  bar.update(view(true),{picking:{kind:'combat.hide',label:'躲藏',own:true}});assert.equal(row(),same);assert.match(row().textContent,/再点一次/);
  press();assert.deepEqual([did.length,kept],[2,1]);
  bar.update(view(false,{conditions:['Paralyzed']}));t.mock.timers.tick(2500);assert.equal(word(),'麻痹：轮到你时自动跳过');
  assert.equal(sitsOut(unit({conditions:['Stunned']}),true).endsWith('这回合只能结束'),true);
  assert.equal(sitsOut(unit({zeroHitPointUnconscious:true,conditions:['Unconscious']})),'','a death save has its own card');
  assert.match(sitsOut(unit({zeroHitPointUnconscious:true,stable:true})),/已稳定/);assert.equal(sitsOut(unit()),'');
});
