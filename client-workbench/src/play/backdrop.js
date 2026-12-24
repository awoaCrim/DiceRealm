// The scene picture: the current place's painted establishing shot, shown in the map window when the
// place has no map. No picture yet is nothing; one that finishes later fades in. Nothing waits for it.
// onChange(shown) says whether a picture is up.
import {h} from '../dom.js';

const FADE=2000; // matches the CSS opacity transition

export function createBackdrop(read,{onChange=()=>{}}={}){
  const element=h('div.pl-backdrop',{'aria-hidden':'true'});
  let shown='';
  function swap(next){
    for(const old of element.querySelectorAll('.pl-backdrop-img')){
      old.classList.remove('is-on');
      setTimeout(()=>{URL.revokeObjectURL(old.src);old.remove();},FADE);
    }
    onChange(!!next);
    if(!next)return;
    element.append(next);
    void next.offsetWidth; // start from transparent so the opacity transition runs
    next.classList.add('is-on');
  }
  async function show(art){
    const key=art?art.id+':'+art.contentHash:'';
    if(key===shown)return;
    shown=key;
    if(!art){swap(null);return;}
    try{
      const blob=await read('scene-art',{id:art.id,contentHash:art.contentHash});
      if(shown!==key)return;
      const image=h('img.pl-backdrop-img',{alt:'',src:URL.createObjectURL(blob)});
      await image.decode().catch(()=>{});
      if(shown!==key){URL.revokeObjectURL(image.src);return;}
      swap(image);
    }catch{if(shown===key)shown='';}
  }
  return {element,show};
}
