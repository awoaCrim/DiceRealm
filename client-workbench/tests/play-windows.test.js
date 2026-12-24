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
  const ids=['story','map','events','party','host','detail','goal'];
  for(const [vw,vh] of [[500,860],[760,1000],[1024,700],[1280,720],[1456,816],[1920,1080]])for(const host of [false,true])for(const fighting of [false,true])for(const spread of [false,true])
    for(let bits=0;bits<128;bits++){
      const open=new Set(ids.filter((id,i)=>bits&1<<i&&(host||id!=='host')));if(spread)open.add('map');
      const {rects}=tile({vw,vh,open,host,fighting,spread,party:200,goal:160,sizes:bits%3?{}:{story:900,side:900,detail:2000}});if(rects.party)rects.party.h=200;if(rects.goal)rects.goal.h=160;
      apart(rects);for(const r of Object.values(rects))assert.ok(r.x>=0&&r.y>=0&&r.x+r.w<=vw&&r.y+r.h<=vh&&r.w>=280);
    }
});
test('a closed window gives its room away, and detail takes the side of the table',()=>{
  const at=(open,more)=>tile({vw:1456,vh:816,open:new Set(open),fighting:true,party:200,...more}).rects;
  const all=at(['story','map','events','party']),read=at(['story','map','events','party','detail']);
  assert.ok(at(['map','events','party']).map.w>all.map.w);
  assert.ok(at(['story','map']).map.w>all.map.w);
  assert.equal(read.party,undefined);assert.equal(read.events,undefined);assert.ok(read.detail.w>all.party.w&&read.map.w>=320);
});
test('where the page is too narrow the windows take turns, and what is behind can be brought up',()=>{
  const at=(vw,more)=>tile({vw,vh:900,open:new Set(['story','map','events','party']),fighting:true,party:200,...more});
  const middle=at(900);assert.deepEqual([middle.tabs,Object.keys(middle.rects).sort()],[['story','map'],['events','map','party']]);
  assert.deepEqual(Object.keys(at(900,{front:'story'}).rects).sort(),['events','party','story']);
  const phone=at(500);assert.deepEqual([phone.tabs,Object.keys(phone.rects)],[['story','map','party'],['map']]);
  assert.deepEqual(Object.keys(at(500,{front:'events'}).rects),['party','events']);
  assert.deepEqual(at(1456).tabs,[]);
});
test('one place for detail: the next page takes the place of the last, and closing it gives the table back',()=>{
  const windows=createWindows(),seen=[],gone=[];windows.add('party',{title:'队伍',body:[]});
  const detail=createDetail({onChange:id=>seen.push(id)});
  detail.attach(windows,[{id:'character',title:'角色',open(){}},{id:'journal',title:'手记',open(){}}]);windows.layout();
  const open=(id,title)=>detail.open({id,title,render:({body})=>body.append(h('p',{},title+'正文')),onClose:()=>gone.push(id)});
  const tile=windows.element.querySelector('[data-win=detail]');
  open('character','角色');assert.equal(tile.hidden,false);
  open('member','岚音');assert.deepEqual(gone,['character']);
  assert.deepEqual(tile.querySelectorAll('[role=tab]').map(t=>t.textContent+(t.getAttribute('aria-selected')==='true'?'*':'')),['角色','手记','岚音*']);
  assert.doesNotMatch(tile.textContent,/角色正文/);
  detail.close();assert.equal(tile.hidden,true);assert.equal(windows.element.querySelector('[data-win=party]').hidden,false);
  assert.deepEqual(seen,['character','member','']);windows.dispose();
});
