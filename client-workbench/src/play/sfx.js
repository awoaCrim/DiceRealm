// The player page's sound: short CC0 clips (client-workbench/sfx/) for what happens, and a quiet bed of
// sound for where the party is (rain, an inn's room, a fight), all through one
// AudioContext and one master volume. Browsers block audio until the first gesture, so the context and
// the clips load on the first press.
import {createMusic} from './music.js';
const LEVEL={hover:.08,press:.45,open:.55,close:.5,page:.45,dice:.9,success:.45,failure:.45,hit:.6,critical:.5,miss:.6,draw:1};
const MUSIC_KEY='dicerealm.play.music.v1',KEY='dicerealm.play.sound.v1',AMBIENCE_KEY='dicerealm.play.ambience.v1',VOLUME_KEY='dicerealm.play.volume.v1';
const CONTROLS='button,[role="button"],a[href],summary,select,input[type="checkbox"],input[type="radio"]';
let audio=null,master=null,muted=false,quiet=false,volume=.8,musicLevel=.5,band=null,tune='';
const clips=new Map();
try{muted=localStorage.getItem(KEY)==='off';quiet=localStorage.getItem(AMBIENCE_KEY)==='off';
  const v=Number(localStorage.getItem(VOLUME_KEY));if(localStorage.getItem(VOLUME_KEY)!==null&&v>=0&&v<=1)volume=v;
  const m=Number(localStorage.getItem(MUSIC_KEY));if(localStorage.getItem(MUSIC_KEY)!==null&&m>=0&&m<=1)musicLevel=m;}catch{}
const keep=(key,value)=>{try{localStorage.setItem(key,value);}catch{}};

export const soundOn=()=>!muted;
export function setSound(on){muted=!on;keep(KEY,on?'on':'off');}
export const ambienceOn=()=>!quiet;
export function setAmbienceOn(on){quiet=!on;keep(AMBIENCE_KEY,on?'on':'off');ambience(wanted);}
export const soundVolume=()=>volume;
export function setVolume(value){volume=Math.max(0,Math.min(1,value));keep(VOLUME_KEY,String(volume));if(master)master.gain.value=volume;}

// The piece the table hears (music.js); each player sets how loud it is for themselves, down to nothing.
export const musicVolume=()=>musicLevel;
export function setMusicVolume(value){musicLevel=Math.max(0,Math.min(1,value));keep(MUSIC_KEY,String(musicLevel));band?.volume(musicLevel);music(tune);}
export function music(name){
  tune=name;if(!audio)return;
  if(musicLevel>0&&!band){band=createMusic(audio,master);band.volume(musicLevel);}
  band?.play(musicLevel>0?tune:'');
}

export function play(name){
  const clip=clips.get(name);
  if(muted||!clip||document.hidden)return;
  const source=audio.createBufferSource(),gain=audio.createGain();
  source.buffer=clip;gain.gain.value=LEVEL[name];
  source.connect(gain).connect(master);source.start();
}

// Two soft bell notes: the table waits on this player. Heard in a tab behind others too, that is what it is for.
export function chime(){
  if(muted||audio?.state!=='running')return;
  for(const [note,after] of [[659.3,0],[987.8,.16]]){
    const at=audio.currentTime+after,o=audio.createOscillator(),g=audio.createGain();
    o.type='sine';o.frequency.value=note;
    g.gain.setValueAtTime(0,at);g.gain.linearRampToValueAtTime(.22,at+.015);g.gain.exponentialRampToValueAtTime(.0001,at+1.1);
    o.connect(g).connect(master);o.start(at);o.stop(at+1.15);
  }
}

// A teammate points at something or signals: one soft knock.
export function beckon(){
  if(muted||audio?.state!=='running')return;
  const at=audio.currentTime,o=audio.createOscillator(),g=audio.createGain();
  o.type='triangle';o.frequency.setValueAtTime(520,at);o.frequency.exponentialRampToValueAtTime(390,at+.12);
  g.gain.setValueAtTime(.18,at);g.gain.exponentialRampToValueAtTime(.0001,at+.3);o.connect(g).connect(master);o.start(at);o.stop(at+.32);
}

// Something comes over a fighter: a soft shimmer rising for good, two notes sinking for ill.
export function shimmer(good){
  if(muted||audio?.state!=='running')return;
  (good?[587.3,880,1174.7]:[311.1,233.1]).forEach((note,i)=>{
    const at=audio.currentTime+i*.08,o=audio.createOscillator(),g=audio.createGain();
    o.type='sine';o.frequency.value=note;
    g.gain.setValueAtTime(0,at);g.gain.linearRampToValueAtTime(.13,at+.03);g.gain.exponentialRampToValueAtTime(.0001,at+.9);
    o.connect(g).connect(master);o.start(at);o.stop(at+.95);
  });
}

// A natural 20 or 1, as the party feels it: a bright chord climbing, or a sour one sinking onto a drum.
export function fate(best){
  if(muted||audio?.state!=='running')return;
  const notes=best?[523.3,659.3,784,1046.5,1318.5]:[233.1,220,164.8,155.6];
  notes.forEach((note,i)=>{
    const at=audio.currentTime+i*(best?.07:.14),o=audio.createOscillator(),f=filter('lowpass',best?3200:900),g=audio.createGain();
    o.type=best?'triangle':'sawtooth';o.frequency.setValueAtTime(note,at);if(!best)o.frequency.linearRampToValueAtTime(note*.92,at+.6);
    g.gain.setValueAtTime(0,at);g.gain.linearRampToValueAtTime(best?.16:.12,at+.02);g.gain.exponentialRampToValueAtTime(.0001,at+(best?1.5:.8));
    o.connect(f).connect(g).connect(master);o.start(at);o.stop(at+1.6);
  });
  const at=audio.currentTime+(best?0:.42),o=audio.createOscillator(),g=audio.createGain();o.frequency.setValueAtTime(120,at);o.frequency.exponentialRampToValueAtTime(38,at+.35);
  g.gain.setValueAtTime(.5,at);g.gain.exponentialRampToValueAtTime(.0001,at+.7);o.connect(g).connect(master);o.start(at);o.stop(at+.75);
}

// ── ambience ──
// Rain and an inn's room are recorded loops (sfx/rain.m4a, sfx/inn.m4a, CC0, sfx/LICENSE.txt): the inn's
// voices low-passed until no word is heard, and on a rainy night the rain muffled behind its walls.
let wanted='',bed=null;
function filter(type,frequency,q=1){const f=audio.createBiquadFilter();f.type=type;f.frequency.value=frequency;f.Q.value=q;return f;}
// Each loop's length in seconds. AAC starts with the encoder's padding, so a loop runs from where its
// sound begins for exactly this long, and the seam (crossfaded when it was cut) never clicks.
const LOOPS={rain:40,inn:30},loops=new Map();
const loopBuffer=name=>{
  if(!loops.has(name))loops.set(name,fetch('./sfx/'+name+'.m4a').then(r=>r.arrayBuffer()).then(data=>audio.decodeAudioData(data)).catch(()=>null));
  return loops.get(name);
};
// A recorded loop into `out` at `level`, through a low-pass at `muffle` Hz (0: none) and a gentle compressor
// that keeps a big drop or a laugh from standing out.
function recording(out,name,level,muffle=0){
  let source=null,stopped=false;
  void loopBuffer(name).then(buffer=>{
    if(!buffer||stopped)return;
    const data=buffer.getChannelData(0);let first=0;
    while(first<data.length&&Math.abs(data[first])<.001)first++;
    source=audio.createBufferSource();source.buffer=buffer;source.loop=true;
    source.loopStart=first/buffer.sampleRate;source.loopEnd=Math.min(buffer.duration,source.loopStart+LOOPS[name]);
    const squeeze=audio.createDynamicsCompressor();squeeze.threshold.value=-30;squeeze.ratio.value=4;
    const g=audio.createGain();g.gain.value=level;
    (muffle?source.connect(filter('lowpass',muffle,.5)):source).connect(squeeze).connect(g).connect(out);
    source.start(0,source.loopStart);
  });
  return ()=>{stopped=true;source?.stop();};
}
const BEDS={
  rain:out=>recording(out,'rain',2.5),
  tavern:out=>recording(out,'inn',2.5,900),
  'tavern-rain'(out){
    const voices=recording(out,'inn',2.2,900),rain=recording(out,'rain',2.2,700);
    return ()=>{voices();rain();};
  }
};
// The bed for where the party is ('' for none). It fades between beds and is silent while ambience is off.
export function ambience(kind){
  wanted=BEDS[kind]?kind:'';
  if(!audio)return;
  const next=quiet?'':wanted;
  if((bed?.kind||'')===next)return;
  if(bed){const old=bed;old.gain.gain.setTargetAtTime(0,audio.currentTime,.6);setTimeout(()=>{old.stop();old.gain.disconnect();},2500);bed=null;}
  if(!next)return;
  const gain=audio.createGain();gain.gain.value=0;gain.connect(master);
  gain.gain.setTargetAtTime(.35,audio.currentTime,1);
  bed={kind:next,gain,stop:BEDS[next](gain)};
}

function start(){
  if(!audio){
    audio=new AudioContext();master=audio.createGain();master.gain.value=volume;master.connect(audio.destination);
    for(const name of Object.keys(LEVEL))
      fetch('./sfx/'+name+'.ogg').then(r=>r.arrayBuffer()).then(data=>audio.decodeAudioData(data)).then(clip=>clips.set(name,clip)).catch(()=>{});
  }
  if(audio.state==='suspended')void audio.resume();
  ambience(wanted);music(tune);
}

const live=control=>control&&!control.disabled&&control.getAttribute('aria-disabled')!=='true';

// Controls answer the pointer (a soft tick on hover, a click on press); windows open and close like a book.
export function installSounds(root=document){
  let hovered=null,ticked=0;
  root.addEventListener('keydown',start,{capture:true});
  root.addEventListener('pointerdown',event=>{
    start();
    if(live(event.target.closest?.(CONTROLS)))play('press');
  },{capture:true});
  root.addEventListener('pointerover',event=>{
    const control=event.target.closest?.(CONTROLS);
    if(control===hovered)return;
    hovered=control;
    // Sweeping across a row of buttons is one soft tick, not a rattle.
    if(live(control)&&event.timeStamp-ticked>90){ticked=event.timeStamp;play('hover');}
  });
  new MutationObserver(records=>{
    for(const record of records)if(record.target.tagName==='DIALOG')play(record.target.open?'open':'close');
  }).observe(root.body||root,{subtree:true,attributes:true,attributeFilter:['open']});
}

// New story lines: the loudest blow among them, otherwise a turned page for fresh narration.
export function storySound(nodes){
  const attacks=nodes.map(node=>node.dataset?.attack).filter(Boolean);
  for(const kind of ['critical','hit','graze','miss'])if(attacks.includes(kind)){play(kind==='graze'?'hit':kind);return;}
  if(nodes.some(node=>node.classList.contains('msg-narrative')||node.classList.contains('msg-private')))play('page');
}
