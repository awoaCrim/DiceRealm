// The page's own files can get lost on the way (a server that just restarted, a bad line). Runs before everything else,
// as a plain script, because the modules are among what may be lost.
(()=>{
  const WAITS=[400,1500,4000],KEY='dicerealm:lost-script';
  // Only the page's own: Cloudflare puts a script of its own into the live page, which the page's rules always refuse.
  const own=node=>node.matches?.('script[type=module]')&&new URL(node.src).origin===location.origin;
  document.addEventListener('error',event=>{
    const lost=event.target;
    // A style sheet is asked for again in its own place, so the order of the rules stays.
    if(lost.matches?.('link[rel=stylesheet]')){
      const tries=Number(lost.dataset.tries??0);if(tries>=WAITS.length)return;
      setTimeout(()=>{const again=lost.cloneNode();again.dataset.tries=tries+1;lost.replaceWith(again);},WAITS[tries]);
    }
    // Without one of its modules nothing of the page has started: it is loaded anew.
    else if(own(lost)){
      const tries=Number(sessionStorage.getItem(KEY)??0);
      if(tries>=WAITS.length){sessionStorage.removeItem(KEY);return;}
      sessionStorage.setItem(KEY,tries+1);setTimeout(()=>location.reload(),WAITS[tries]);
    }
  },true);
  document.addEventListener('load',event=>{if(own(event.target))sessionStorage.removeItem(KEY);},true);
})();
