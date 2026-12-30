// The nodes of a layer that is drawn again and again (the squares and pieces of the map) stay the same nodes from one drawing to
// the next, so that what the pointer rests on, what has the focus and the card that is open are still there afterwards.
const EVENTS=['click','pointerenter','pointerleave','focus','blur'];

// What the page itself put on a node since (a light, a mark) is left alone: only what the drawing gave is changed.
function match(node,fresh){
  const names=new Set([...fresh.attributes].map(a=>a.name)),classes=new Set(fresh.classList);
  for(const name of node.given.names)if(!names.has(name)&&name!=='class'&&name!=='style')node.removeAttribute(name);
  for(const {name,value} of fresh.attributes)if(name!=='class'&&name!=='style'&&node.getAttribute(name)!==value)node.setAttribute(name,value);
  for(const name of node.given.classes)if(!classes.has(name))node.classList.remove(name);
  for(const name of classes)if(!node.classList.contains(name))node.classList.add(name);
  if(node.style.cssText!==fresh.style.cssText)node.style.cssText=fresh.style.cssText;
  const was=[...node.childNodes],now=[...fresh.childNodes];
  if(was.length!==now.length||was.some((child,i)=>!child.isEqualNode(now[i])))node.replaceChildren(...now);
  node.given={names,classes};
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
        node=fresh;node.given={names:new Set([...fresh.attributes].map(a=>a.name)),classes:new Set(fresh.classList)};
        for(const type of EVENTS)node.addEventListener(type,event=>node.does?.[type]?.(event));
        made?.(node);
      }
      node.does=does;next.set(key,node);return node;
    },
    lay(){
      const wanted=new Set(next.values());
      for(const node of [...layer.childNodes])if(!wanted.has(node))node.remove();
      let at=layer.firstChild;
      for(const node of wanted){if(node===at)at=at.nextSibling;else layer.insertBefore(node,at);}
      kept=next;next=new Map();
    }
  };
}
