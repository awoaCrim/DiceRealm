import test from 'node:test';
import assert from 'node:assert/strict';
import {pieceFor,pieces} from '../src/play/music.js';

test('music follows the place and the fight; a mood or a campfire colours only the quiet hours',()=>{
  assert.equal(pieceFor({music:'town'}),'town');
  assert.equal(pieceFor({music:'battle',mood:'sorrow',resting:true}),'battle');
  assert.equal(pieceFor({music:'boss',mood:'calm'}),'boss');
  assert.equal(pieceFor({music:'dungeon',mood:'tense'}),'tense');
  assert.equal(pieceFor({music:'wild',resting:true}),'rest');
  assert.equal(pieceFor({music:''}),'');
  for(const name of ['town','wild','dungeon','battle','boss','rest','calm','tense','mystery','sorrow'])assert.ok(pieces.includes(name),name);
});
