// The game's mark and its dice: a d20 seen face-on, ten facets shaded as if lit from the upper left.
// The metal's colour is the CSS variable --die, so an outcome or a team can tint it.
const SVG='http://www.w3.org/2000/svg';
const node=(tag,attributes)=>{const n=document.createElementNS(SVG,tag);for(const [k,v] of Object.entries(attributes))n.setAttribute(k,String(v));return n;};
// Each facet: its corners and how much of the metal's colour shows over the dark body.
const FACETS=[['50,4 8,28 50,24',.95],['50,4 92,28 50,24',.7],['8,28 50,24 20,72',.78],['92,28 50,24 80,72',.42],
  ['8,28 8,76 20,72',.58],['92,28 92,76 80,72',.24],['20,72 80,72 50,100',.34],['8,76 20,72 50,100',.4],['92,76 80,72 50,100',.16]];
export function d20(className=''){
  const svg=node('svg',{viewBox:'0 0 100 104',class:('d20 '+className).trim(),'aria-hidden':'true'});
  svg.append(node('path',{class:'d20-body',d:'M50 4 92 28 92 76 50 100 8 76 8 28Z'}),
    ...FACETS.map(([points,light])=>node('polygon',{class:'d20-facet',points,'fill-opacity':light})),
    // The face towards the reader stays dark: a number is read on it.
    node('polygon',{class:'d20-face',points:'50,24 80,72 20,72'}));
  return svg;
}
