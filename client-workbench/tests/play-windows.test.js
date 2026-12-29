// The table's tiles: the open windows share the page and never lie over one another.
import test from 'node:test';
import assert from 'node:assert/strict';
import {installDom} from './dom-shim.mjs';
installDom();
const {tile,createWindows}=await import('../src/play/windows.js');
const {createDetail}=await import('../src/play/detail.js');
const {h}=await import('../src/dom.js');

const apart=rects=>{const all=Object.entries(rects);for(const [i,[a,r]] of all.entries())for(const [b,q] of all.slice(i+1))
  assert.ok(r.x+r.w<=q.x||q.x+q.w<=r.x||r.y+r.h<=q.y||q.y+q.h<=r.y,a+' lies over '+b);};
test('whatever is open, no tile lies over another and none leaves the page',()=>{
  const ids=['story','map','events','party','host','goal'];
  for(const [vw,vh] of [[500,860],[760,1000],[1024,700],[1280,720],[1456,816],[1920,1080]])for(const host of [false,true])for(const fighting of [false,true])for(const spread of [false,true])
    for(let bits=0;bits<64;bits++){
      const open=new Set(ids.filter((id,i)=>bits&1<<i&&(host||id!=='host')));if(spread)open.add('map');
      const {rects}=tile({vw,vh,open,host,fighting,spread,party:200,goal:160,sizes:bits%3?{}:{story:900,side:900}});if(rects.party)rects.party.h=200;if(rects.goal)rects.goal.h=160;
      apart(rects);for(const r of Object.values(rects))assert.ok(r.x>=0&&r.y>=0&&r.x+r.w<=vw&&r.y+r.h<=vh&&r.w>=280);
    }
});
test('a closed window gives its room away',()=>{
  const at=(open,more)=>tile({vw:1456,vh:816,open:new Set(open),fighting:true,party:200,...more}).rects;
  const all=at(['story','map','events','party']);
  assert.ok(at(['map']).map.w>all.map.w);
});
test('a fight gives the page to its map, with one column beside it that the story, the party and the events take in turns',()=>{
  for(const vw of [900,1324,1920]){
    const at=(open,fighting,more)=>tile({vw,vh:820,open:new Set(open),fighting,party:300,goal:200,...more});
    const all=['story','map','events','party'],fight=at(all,true);
    assert.deepEqual([fight.rail,fight.turns,fight.at,Object.keys(fight.rects)],[true,['story','party','events'],'story',['map','story']]);
    assert.deepEqual([fight.rects.map.y,fight.rects.map.h,fight.rects.map.x+fight.rects.map.w],[0,820,fight.rects.story.x],'edge to edge');
    assert.deepEqual(at(all,true,{front:'party'}).rects.party,fight.rects.story);
    const tale=at(['story','events','party','goal'],false);assert.ok(!tale.rail&&tale.rects.story);
  }
});
test('where the page is too narrow the windows take turns, and what is behind can be brought up',()=>{
  const at=(vw,more)=>tile({vw,vh:900,open:new Set(['story','map','events','party']),fighting:true,party:200,...more});
  const phone=at(500);assert.deepEqual([phone.tabs,Object.keys(phone.rects)],[['story','map','party'],['map']]);
  assert.deepEqual(Object.keys(at(500,{front:'events'}).rects),['party','events']);
});
test('one window for detail: the next page takes the place of the last, its keys turn the pages and close it',()=>{
  const page=h('div'),gone=[],detail=createDetail();
  const open=(id,title)=>detail.open({id,title,render:({body})=>body.append(h('p',{},title+'正文')),onClose:()=>gone.push(id)});
  detail.attach(page,[{id:'character',title:'角色',key:'c',open:()=>open('character','角色')},{id:'journal',title:'手记',key:'j',open:()=>open('journal','手记')}]);
  const shown=()=>page.querySelector('.pl-detail'),press=key=>shown().dispatchEvent({type:'keydown',key,preventDefault(){},stopPropagation(){}});
  open('character','角色');const first=shown();
  open('member','岚音');assert.equal(shown(),first,'the window stays while its page changes');assert.deepEqual(gone,['character']);
  assert.deepEqual(shown().querySelectorAll('[role=tab]').map(t=>t.textContent+(t.getAttribute('aria-selected')==='true'?'*':'')),['角色','手记','岚音*']);
  assert.doesNotMatch(shown().textContent,/角色正文/);
  press('j');assert.match(shown().textContent,/手记正文/);
  const back=()=>shown().querySelector('.pl-detail-news');
  assert.equal(back(),null);detail.news();detail.news();assert.equal(back().textContent,'剧情');open('journal','手记');assert.ok(back(),'kept while the pages turn');
  press('j');assert.equal(shown(),null);assert.deepEqual(gone,['character','member','journal','journal']);
  open('character','角色');assert.equal(back(),null,'read once the window is shut');detail.close();
});
