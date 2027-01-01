import test from 'node:test';
import assert from 'node:assert/strict';
import {spot} from '../src/play/bubbles.js';

const area={x:0,y:0,w:800,h:600},face=(x,y,s=64)=>({x,y,w:s,h:s});
const over=(a,b)=>a.x<b.x+b.w&&b.x<a.x+a.w&&a.y<b.y+b.h&&b.y<a.y+a.h;

test('a bubble stands over its portrait, its tail on the face',()=>{
  const at=spot({face:face(400,300),w:200,tall:40,area});
  assert.deepEqual([at.side,at.x,at.y,at.tail],['over',332,248,100]);
});

test('five who stand together all talk at once without hiding a face or each other',()=>{
  const faces=[face(100,300),face(170,300),face(240,300),face(100,370),face(170,370)],taken=[];
  for(const f of faces){const p=spot({face:f,w:240,tall:40,area,others:faces,taken});taken.push({x:p.x,y:p.y,w:240,h:40});}
  taken.forEach((a,i)=>{
    assert.ok(a.x>=0&&a.y>=0&&a.x+a.w<=area.w&&a.y+a.h<=area.h);
    assert.ok(!faces.some(f=>over(a,f)),'bubble '+i+' leaves the faces free');
    assert.ok(!taken.some((b,j)=>j!==i&&over(a,b)),'bubble '+i+' leaves the others readable');
  });
});

test('a tail never runs across somebody else to reach who speaks',()=>{
  const speaker=face(400,60),below=face(400,130),at=spot({face:speaker,w:300,tall:64,area,others:[speaker,below]});
  assert.notEqual(at.side,'under');
});

test('whoever is out of sight speaks from the edge nearest to them',()=>{
  const from=f=>spot({face:f,w:200,tall:40,area,away:true});
  assert.equal(from(face(-300,280)).side,'beside');assert.equal(from(face(1200,280)).side,'before');
  assert.equal(from(face(400,-200)).side,'under');assert.equal(from(face(400,900)).side,'over');
  const one=from(face(-300,280)),two=spot({face:face(-300,280),w:200,tall:40,area,away:true,taken:[{x:one.x,y:one.y,w:200,h:40}]});
  assert.ok(!over({x:one.x,y:one.y,w:200,h:40},{x:two.x,y:two.y,w:200,h:40}));
});
