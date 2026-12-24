// The table's music, played by the page itself: short pieces written here for a few synthesised instruments (a plucked
// string, a wooden flute, a bell, low strings, drums, a held chord), so there is nothing to download and nothing to license.
// Which piece is the server's to say (scene.music, scene.mood); a change fades over, and a fight breaks in at once.
const hz=midi=>440*2**((midi-69)/12);
// A chord is its root and its notes above it.
const MAJOR=[0,4,7],MINOR=[0,3,7];
const chord=(root,kind=MAJOR)=>kind.map(n=>root+n);

function instruments(audio,out){
  const wet=audio.createConvolver(),send=audio.createGain(),dry=audio.createGain();
  // A stone hall: noise dying away over a little under three seconds.
  const hall=audio.createBuffer(2,audio.sampleRate*2.8,audio.sampleRate);
  for(let c=0;c<2;c++){const d=hall.getChannelData(c);for(let i=0;i<d.length;i++)d[i]=(Math.random()*2-1)*(1-i/d.length)**3.2;}
  wet.buffer=hall;send.gain.value=.32;dry.connect(out);send.connect(wet).connect(out);
  const bus=()=>{const g=audio.createGain();g.connect(dry);g.connect(send);return g;};
  const strings=new Map();
  // Karplus–Strong: a burst of noise going round a short loop that dulls it, which is what a plucked string does.
  function string(midi,seconds,dull){
    const key=midi+':'+dull;
    if(!strings.has(key)){
      const rate=audio.sampleRate,buffer=audio.createBuffer(1,rate*seconds,rate),d=buffer.getChannelData(0),n=Math.max(2,Math.round(rate/hz(midi)));
      const loop=new Float32Array(n);let last=0;for(let i=0;i<n;i++){last+=(Math.random()*2-1-last)*dull;loop[i]=last;}
      for(let i=0,p=0;i<d.length;i++){const next=(p+1)%n;d[i]=loop[p];loop[p]=(loop[p]+loop[next])*.4985;p=next;}
      strings.set(key,buffer);
    }
    return strings.get(key);
  }
  const envelope=(g,at,peak,attack,hold,release)=>{g.gain.setValueAtTime(0,at);g.gain.linearRampToValueAtTime(peak,at+attack);g.gain.setValueAtTime(peak,at+attack+hold);g.gain.setTargetAtTime(0,at+attack+hold,release/4);};
  const osc=(type,frequency,at,end,to,detune=0)=>{const o=audio.createOscillator();o.type=type;o.frequency.value=frequency;o.detune.value=detune;o.connect(to);o.start(at);o.stop(end);return o;};
  const low=(frequency,q=.6)=>{const f=audio.createBiquadFilter();f.type='lowpass';f.frequency.value=frequency;f.Q.value=q;return f;};
  const hiss=audio.createBuffer(1,audio.sampleRate,audio.sampleRate);{const d=hiss.getChannelData(0);for(let i=0;i<d.length;i++)d[i]=Math.random()*2-1;}
  return {
    pluck(at,midi,level=.3,dull=.5){const s=audio.createBufferSource(),g=bus();s.buffer=string(midi,2.4,dull);g.gain.value=level*(.9+Math.random()*.2);s.connect(g);s.start(at+Math.random()*.012);},
    flute(at,midi,length,level=.09){
      const g=bus(),end=at+length+.5,o=osc('sine',hz(midi),at,end,g),over=audio.createGain();over.gain.value=.18;over.connect(g);osc('triangle',hz(midi)*2,at,end,over);
      const wave=audio.createOscillator(),depth=audio.createGain();wave.frequency.value=4.8;depth.gain.setValueAtTime(0,at);depth.gain.linearRampToValueAtTime(hz(midi)*.006,at+Math.min(.6,length));wave.connect(depth).connect(o.frequency);wave.start(at);wave.stop(end);
      envelope(g,at,level,.09,Math.max(.05,length-.15),.5);
    },
    bell(at,midi,level=.08){for(const [ratio,share,last] of [[1,1,3.4],[2.76,.45,1.6],[5.4,.2,.8]]){const g=bus();g.gain.setValueAtTime(level*share,at);g.gain.exponentialRampToValueAtTime(.0001,at+last);osc('sine',hz(midi)*ratio,at,at+last+.05,g);}},
    pad(at,notes,length,level=.05,bright=700){const g=bus(),f=low(bright);f.connect(g);for(const n of notes)for(const cents of [-7,6])osc('sawtooth',hz(n),at,at+length+2.5,f,cents);envelope(g,at,level,Math.min(1.8,length*.45),Math.max(.1,length*.5),2.4);},
    strings(at,midi,length,level=.12,bright=900){const g=bus(),f=low(bright,1.1);f.connect(g);osc('sawtooth',hz(midi),at,at+length+.4,f,-5);osc('sawtooth',hz(midi),at,at+length+.4,f,5);envelope(g,at,level,.015,length*.5,.22);},
    drum(at,level=.5,pitch=92){const g=bus();g.gain.setValueAtTime(level,at);g.gain.exponentialRampToValueAtTime(.0001,at+.55);const o=osc('sine',pitch,at,at+.6,g);o.frequency.setValueAtTime(pitch*1.5,at);o.frequency.exponentialRampToValueAtTime(pitch*.55,at+.28);},
    tick(at,level=.08,tone=2400){const s=audio.createBufferSource(),f=audio.createBiquadFilter(),g=bus();s.buffer=hiss;f.type='bandpass';f.frequency.value=tone;f.Q.value=1.4;g.gain.setValueAtTime(level,at);g.gain.exponentialRampToValueAtTime(.0001,at+.09);s.connect(f).connect(g);s.start(at,Math.random()*.8);s.stop(at+.1);}
  };
}

// One tune line: [beat, midi, beats] within a phrase.
const TUNES={
  town:[[0,79,1],[1,83,1],[2,86,1],[3,84,2],[5,83,1],[6,81,1],[7,79,1],[8,76,1],[9,79,3],[12,76,1],[13,79,1],[14,83,1],[15,81,2],[17,79,1],[18,78,1],[19,76,1],[20,78,1],[21,79,3]],
  wild:[[0,76,3],[4,79,2],[6,81,2],[8,84,4],[13,83,1],[14,79,2],[16,81,4],[22,76,2],[24,79,3],[28,74,4]],
  sorrow:[[0,76,3],[3,74,1],[4,72,4],[8,71,3],[11,72,1],[12,69,4],[16,72,3],[19,74,1],[20,76,4],[24,74,3],[27,71,1],[28,69,4]]
};
const line=(i,name,bar,beats,at,beat,{bars,level,shift=0})=>{for(const [when,note,length] of TUNES[name])if(Math.floor(when/beats)===bar%bars)i.flute(at+(when%beats)*beat,note+shift,length*beat*.95,level);};
const pick=list=>list[Math.floor(Math.random()*list.length)];
// Each piece: beats a minute, beats a bar, and what a bar plays. `bar` counts from the piece's beginning.
const PIECES={
  town:{tempo:112,beats:3,bar(i,bar,at,beat){
    const c=[chord(55),chord(62),chord(52,MINOR),chord(60),chord(55),chord(52,MINOR),chord(57,MINOR),chord(62)][bar%8];
    i.pluck(at,c[0]-12,.34,.35);i.pluck(at+beat,c[1]+12,.2);i.pluck(at+beat*1.5,c[2],.16);i.pluck(at+beat*2,c[0]+12,.2);
    if(bar%16>=8)line(i,'town',bar,3,at,beat,{bars:8,level:.07});
    if(bar%4===3)i.tick(at+beat*2,.03);
  }},
  wild:{tempo:76,beats:4,bar(i,bar,at,beat){
    const c=[chord(57,MINOR),chord(53),chord(60),chord(55)][bar%4];
    if(bar%2===0)i.pad(at,[c[0]-12,...c],beat*8,.024,620);
    [0,1,2,1,2,1].forEach((n,k)=>i.pluck(at+beat*k*.5+(k>3?beat*.5:0),c[n]+(k===2?12:0),k?.13:.2,.4));
    if(bar%16>=8)line(i,'wild',bar,4,at,beat,{bars:8,level:.06});
  }},
  dungeon:{tempo:52,beats:4,bar(i,bar,at,beat){
    if(bar%2===0)i.pad(at,[26,38,bar%8===6?39:45],beat*8,.05,240);
    if(Math.random()<.55)i.bell(at+beat*pick([0,1.5,2,3]),pick([62,63,65,69,70,74]),.035);
    if(bar%4===2)i.strings(at,38,beat*3,.05,320);
    if(bar%4===3){i.drum(at+beat*2,.2,56);i.drum(at+beat*2.4,.12,52);}
    if(Math.random()<.3)i.tick(at+beat*3.3,.02,5200);
  }},
  battle:{tempo:132,beats:4,bar(i,bar,at,beat){
    const root=[38,38,34,36][Math.floor(bar/2)%4],low=[0,0,3,0,0,5,3,-2];
    low.forEach((n,k)=>i.strings(at+beat*k/2,root+n,beat*.4,k%4?.1:.15,760));
    for(const [b,v] of [[0,.55],[1.5,.32],[2,.42],[3,.36],[3.5,.3]])i.drum(at+beat*b,v,b===0?78:98);
    for(let k=0;k<8;k++)i.tick(at+beat*k/2,k%2?.035:.05,3200);
    if(bar%2===0)i.pad(at,chord(root+24,root===38?MINOR:MAJOR),beat*7,.03,1100);
    if(bar%8>=4)i.strings(at,root+(bar%2?31:36),beat*1.8,.07,1800),i.strings(at+beat*2,root+(bar%2?34:39),beat*1.8,.07,1800);
  }},
  boss:{tempo:148,beats:4,bar(i,bar,at,beat){
    const root=[38,39,38,36][Math.floor(bar/2)%4],low=[0,0,1,0,6,0,1,-1];
    low.forEach((n,k)=>i.strings(at+beat*k/2,root+n,beat*.4,k%4?.12:.17,900));
    for(const [b,v] of [[0,.62],[.5,.3],[1.5,.4],[2,.5],[2.75,.3],[3,.42],[3.5,.36]])i.drum(at+beat*b,v,b===0?64:88);
    for(let k=0;k<16;k++)i.tick(at+beat*k/4,k%4?.022:.05,3600);
    if(bar%2===0)i.pad(at,[root+12,root+19,root+24,root+25],beat*7,.03,1500);
    if(bar%4>=2)for(let k=0;k<8;k++)i.strings(at+beat*k/2,root+36+[0,1,0,-1,0,3,1,0][k],beat*.32,.055,2600);
  }},
  rest:{tempo:66,beats:3,fire:true,bar(i,bar,at,beat){
    const c=[chord(60),chord(57,MINOR),chord(53),chord(55)][bar%4];
    i.pluck(at,c[0]-12,.26,.3);[1,2,1,0].forEach((n,k)=>i.pluck(at+beat*(.5+k*.5),c[n]+(k===1?12:0),.15,.3));
    if(bar%4===0)i.pad(at,c,beat*12,.016,480);
    if(bar%8===6)i.pluck(at+beat*2,79,.12,.4);
  }},
  calm:{tempo:62,beats:4,bar(i,bar,at,beat){
    const c=[chord(60),chord(53),chord(57,MINOR),chord(55)][bar%4];
    i.pad(at,c,beat*4,.022,560);[0,2,1,2].forEach((n,k)=>i.pluck(at+beat*k,c[n]+12,.12,.35));
  }},
  tense:{tempo:92,beats:4,bar(i,bar,at,beat){
    for(let k=0;k<8;k++)i.strings(at+beat*k/2,38,beat*.3,k%4?.045:.075,420);
    if(bar%4===0)i.pad(at,[50,53,bar%8?56:57],beat*14,.026,820);
    if(bar%2)i.drum(at+beat*3,.18,60);
    if(bar%4===3)i.bell(at+beat*2,75,.02);
  }},
  mystery:{tempo:58,beats:4,bar(i,bar,at,beat){
    if(bar%2===0)i.pad(at,[[45,52,59],[43,50,57],[41,48,59],[43,52,57]][bar/2%4],beat*8,.028,640);
    const scale=[69,71,74,76,78,81,83];for(const b of [0,1,2.5,3])if(Math.random()<.6)i.bell(at+beat*b,pick(scale),.03);
  }},
  sorrow:{tempo:60,beats:4,bar(i,bar,at,beat){
    const c=[chord(57,MINOR),chord(53),chord(60),chord(52,MINOR)][Math.floor(bar/2)%4];
    if(bar%2===0)i.pad(at,[c[0]-12,...c],beat*8,.022,520);
    i.pluck(at,c[0],.18,.3);i.pluck(at+beat*2,c[2],.12,.3);
    if(bar%16>=8)line(i,'sorrow',bar,4,at,beat,{bars:8,level:.05});
  }}
};
export const pieces=Object.keys(PIECES);
// A mood is the host's; without one the place's own piece plays.
export const pieceFor=({music='',mood='',resting=false}={})=>music==='battle'||music==='boss'?music:resting?'rest':PIECES[mood]?mood:PIECES[music]?music:'';

// play(name) brings a piece in and lets the last one go; '' is silence. AHEAD is written out ahead of time because a page
// behind another gets its timers only once a second.
const AHEAD=2.5;
export function createMusic(audio,out){
  let now=null,players=null;
  const volume=audio.createGain();volume.connect(out);
  function stop(piece,seconds){
    clearInterval(piece.timer);piece.gain.gain.cancelScheduledValues(audio.currentTime);piece.gain.gain.setTargetAtTime(0,audio.currentTime,seconds/3);
    setTimeout(()=>piece.gain.disconnect(),(seconds+AHEAD)*1000);
  }
  function play(name){
    if((now?.name||'')===name)return;
    const sudden=name==='battle'||name==='boss',fade=sudden?.5:1.8;
    if(now)stop(now,fade);now=null;
    const piece=PIECES[name];if(!piece)return;
    const gain=audio.createGain();gain.gain.value=0;gain.connect(volume);gain.gain.setTargetAtTime(1,audio.currentTime,fade/3);
    // The instruments keep their strings and hall; only where they sound changes.
    players=instruments(audio,gain);
    const beat=60/piece.tempo,i=players;let bar=0,at=audio.currentTime+(sudden?.05:.4);
    const write=()=>{
      if(audio.state!=='running')return;
      if(at<audio.currentTime)at=audio.currentTime+.05;
      while(at<audio.currentTime+AHEAD){
        piece.bar(i,bar,at,beat);
        if(piece.fire)for(let k=0;k<5;k++)if(Math.random()<.6)i.tick(at+Math.random()*beat*piece.beats,.012+Math.random()*.03,1200+Math.random()*3200);
        bar++;at+=beat*piece.beats;
      }
    };
    now={name,gain,timer:setInterval(write,400)};write();
  }
  return {play,volume(value){volume.gain.setTargetAtTime(value,audio.currentTime,.05);},get playing(){return now?.name||'';}};
}
