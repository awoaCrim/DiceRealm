// The nodes of a layer that is drawn again and again (the squares and pieces of the map) stay the same nodes from one drawing to
// the next, so that what the pointer rests on, what has the focus, the card that is open and a movement under way are still there
// afterwards.
const EVENTS=['click','pointerenter','pointerleave','focus','blur'];

// What the page itself put on a node since (a light, a mark, a style) is left alone: only what the drawing gave is changed.
const drawn=node=>({names:new Set([...node.attributes].map(a=>a.name)),classes:new Set(node.classList),styles:new Set(node.style)});
function match(node,fresh){
  const now=drawn(fresh);
  for(const name of node.given.names)if(!now.names.has(name)&&name!=='class'&&name!=='style')node.removeAttribute(name);
  for(const {name,value} of fresh.attributes)if(name!=='class'&&name!=='style'&&node.getAttribute(name)!==value)node.setAttribute(name,value);
  for(const name of node.given.classes)if(!now.classes.has(name))node.classList.remove(name);
  for(const name of now.classes)if(!node.classList.contains(name))node.classList.add(name);
  for(const name of node.given.styles)if(!now.styles.has(name))node.style.removeProperty(name);
  for(const name of now.styles)if(node.style.getPropertyValue(name)!==fresh.style.getPropertyValue(name))node.style.setProperty(name,fresh.style.getPropertyValue(name));
  within(node,fresh);
  node.given=now;
}
// What is inside belongs to the drawing alone. A part that is still there is changed where it stands (a face goes on flashing, a
// bar runs down); only what is new comes and what is over goes. The first class says which part it is.
const part=node=>node.nodeName+'.'+(node.classList?.[0]||'');
function within(node,fresh){
  const left=[...node.childNodes];
  const now=[...fresh.childNodes].map(next=>{
    const i=left.findIndex(old=>part(old)===part(next));if(i<0)return next;
    const [old]=left.splice(i,1);if(old.isEqualNode(next))return old;
    if(old.nodeType!==1){old.data=next.data;return old;}
    for(const {name} of [...old.attributes])if(!next.hasAttribute(name))old.removeAttribute(name);
    for(const {name,value} of next.attributes)if(name!=='style'&&old.getAttribute(name)!==value)old.setAttribute(name,value);
    if(old.style.cssText!==next.style.cssText)old.style.cssText=next.style.cssText;
    within(old,next);return old;
  });
  for(const old of left)old.remove();
  settle(node,now);
}
// In this order, and none taken out that stands right already: a node put in again starts its movements anew.
function settle(host,nodes){
  let at=host.firstChild;
  for(const node of nodes){if(node===at)at=at.nextSibling;else host.insertBefore(node,at);}
}

// add(key, node as it would be drawn now, what it does, once for a node that is new) gives the node that stands there; lay() puts
// them in their order and takes away the rest.
export function createKeeper(layer){
  let kept=new Map(),next=new Map();
  return {
    add(key,fresh,does=null,made=null){
      while(next.has(key))key+='+';
      let node=kept.get(key);
      if(node&&node!==fresh)match(node,fresh);
      else if(!node){
        node=fresh;node.given=drawn(fresh);
        for(const type of EVENTS)node.addEventListener(type,event=>node.does?.[type]?.(event));
        made?.(node);
      }
      node.does=does;next.set(key,node);return node;
    },
    lay(){
      const wanted=new Set(next.values());
      for(const node of [...layer.childNodes])if(!wanted.has(node))node.remove();
      settle(layer,wanted);
      kept=next;next=new Map();
    }
  };
}
