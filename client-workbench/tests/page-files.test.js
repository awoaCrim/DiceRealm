// The page's own lost files come back; somebody else's script never reloads the page.
import test from 'node:test';
import assert from 'node:assert/strict';
import vm from 'node:vm';
import {readFile} from 'node:fs/promises';

const source=await readFile(new URL('../src/page-files.js',import.meta.url),'utf8');
function page(){
  const on={},kept=new Map(),seen={reloads:0,waits:[]};
  vm.runInNewContext(source,{URL,Number,
    document:{addEventListener:(name,run)=>{on[name]=run;}},
    location:{origin:'https://game.test',reload:()=>{seen.reloads++;}},
    sessionStorage:{getItem:k=>kept.get(k)??null,setItem:(k,v)=>kept.set(k,String(v)),removeItem:k=>kept.delete(k)},
    setTimeout:(run,ms)=>{seen.waits.push(ms);run();}});
  return {on,seen};
}
const script=src=>({src,matches:s=>s==='script[type=module]'});

test('a lost module of the page loads it anew, three times at most',()=>{
  const {on,seen}=page(),main=script('https://game.test/play/src/main.js');
  for(let i=0;i<4;i++)on.error({target:main});
  assert.deepEqual([seen.reloads,seen.waits],[3,[400,1500,4000]]);
});
test('a script somebody else put into the page never loads it anew',()=>{
  const {on,seen}=page();
  on.load({target:script('https://game.test/play/src/main.js')});on.error({target:script('https://static.example/beacon.js')});
  assert.equal(seen.reloads,0);
});
test('a lost style sheet is asked for again in its own place',()=>{
  const {on,seen}=page(),put=[];
  const sheet=()=>({dataset:{},matches:s=>s==='link[rel=stylesheet]',cloneNode:sheet,replaceWith:next=>put.push(next)});
  on.error({target:sheet()});for(let i=0;i<4;i++)on.error({target:put.at(-1)});
  assert.deepEqual([put.length,seen.reloads],[3,0]);
});
