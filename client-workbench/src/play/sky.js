// The light and weather over the table (spec/frontend/visual-game.md), from the server's world clock and
// the script's weather for the place (SceneView.minute / weather). Display only.

// The colour the map is multiplied by through the day: deep blue at night, rose at dawn, none by day,
// amber at dusk. [minute, [r,g,b], strength]
const STOPS=[[0,[16,24,52],.5],[300,[16,24,52],.5],[390,[255,176,150],.18],[480,[255,255,255],0],
  [960,[255,255,255],0],[1050,[255,140,70],.32],[1170,[16,24,52],.5],[1440,[16,24,52],.5]];
const GREY=[120,130,150];
const mix=(a,b,t)=>a+(b-a)*t;

// {color, dark}: the multiply colour for the map and how dark the hour is (0 day … 1 night), or null when
// the script keeps no clock and the weather is clear.
export function skyLight(minute,weather){
  let color=[255,255,255],strength=0;
  if(Number.isFinite(minute)){
    const m=((minute%1440)+1440)%1440,i=STOPS.findIndex(s=>s[0]>m)-1,[m0,c0,a0]=STOPS[i],[m1,c1,a1]=STOPS[i+1],t=(m-m0)/(m1-m0);
    color=c0.map((v,k)=>mix(v,c1[k],t));strength=mix(a0,a1,t);
  }
  // Rain and fog grey the light a little.
  if(weather==='rain'||weather==='fog'){color=color.map((v,k)=>strength?mix(v,GREY[k],.35):GREY[k]);strength+=.1;}
  if(!strength)return null;
  // Multiplying by white leaves the map as it is: the colour is pulled toward white by what is left.
  const rgb=color.map(v=>Math.round(mix(255,v,strength)));
  return {color:`rgb(${rgb.join(',')})`,dark:Math.min(1,strength/.5)};
}

export const WEATHER={clear:'晴',rain:'雨',fog:'雾'};
