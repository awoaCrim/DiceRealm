import test from 'node:test';
import assert from 'node:assert/strict';
import {adminPages,siblingPages,adminSection} from '../src/navigation.js';
test('the sidebar lists the admin pages; the request log shares the AI settings entry',()=>{
  assert.deepEqual(adminPages.map(p=>p.id),['campaigns','users','ai']);
  assert.deepEqual(siblingPages('requests').map(p=>p.id),['ai','requests']);
  assert.deepEqual(siblingPages('users'),[]);
  assert.equal(adminSection('requests'),'ai');assert.equal(adminSection('users'),'users');
});
