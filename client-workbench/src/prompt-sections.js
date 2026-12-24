// Level-1 Markdown sections ("# 标题") of a prompt, for reading it in the request log.
const headingStarts=value=>[...value.matchAll(/^# /gm)].map(match=>match.index);
// The heading line's title: everything after "# ", without the CR of a CRLF line break.
const headingTitle=line=>{
  const end=line.indexOf('\n'),text=end<0?line:line.slice(0,end);
  return text.endsWith('\r')?text.slice(2,-1):text.slice(2);
};
// The same level-1 headings as exact consecutive slices of the original text: the concatenation of
// the returned texts is the input, unchanged. Previews and the request log use this to show the real
// bytes (heading line and line breaks included) instead of a normalized rewrite.
export function splitPromptRaw(text){
  const value=String(text??''),starts=headingStarts(value),blocks=[];
  if(!starts.length||starts[0]>0)blocks.push({title:null,text:value.slice(0,starts[0]??value.length)});
  starts.forEach((start,i)=>{
    const slice=value.slice(start,starts[i+1]??value.length);
    blocks.push({title:headingTitle(slice),text:slice});
  });
  return blocks;
}
