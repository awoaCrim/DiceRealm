import {h,card,confirmDialog,pageHead} from './dom.js';
import {newUuid} from './api.js';

// Reasoning effort, set apart for the DM model's exploration and fights and for the helper: lower answers faster,
// higher judges and narrates more carefully.
const THINKING=[['high','高'],['medium','中'],['low','低'],['minimal','最低'],['off','关闭']];

// What the running service waits for, repeats and allows; the server gives value and range. An empty limit is no limit.
const RUNTIME=[
  ['主持',[['Harness:TimeoutSeconds','一次主持最长','秒'],['HarnessAi:AttemptTimeoutSeconds','单次请求最长','秒'],
    ['HarnessAi:FirstAnswerSeconds','等待开始回答最长','秒'],['HarnessAi:SilenceSeconds','回答中途停顿最长','秒'],['HarnessAi:RetryCount','失败后重试','次'],
    ['HarnessAi:RetryInitialDelayMilliseconds','首次重试前等待','毫秒'],['Harness:MaxModelCalls','一次主持最多调用模型','次'],
    ['Harness:MaxToolCalls','一次主持最多使用工具','次'],['HarnessAi:StoryTemperature','只写正文的温度（仅 Gemini）'],
    ['HarnessAi:Temperature','判定和用工具的温度（仅 Gemini）'],['HarnessAi:IncludeThoughts','返回思考内容（仅 Gemini）']]],
  ['辅助与图片',[['TextAi:TimeoutSeconds','理解与叙事最长','秒'],['TextAi:RetellingTimeoutSeconds','私信转述最长','秒'],
    ['PreparationAi:TimeoutSeconds','剧本整理最长','秒'],['ImageAi:TimeoutSeconds','单张图片最长','秒']]],
  ['调用上限',[['ProviderLimits:TextDaily','文字 · 每天','次'],['ProviderLimits:ImageDaily','图片 · 每天','次'],
    ['ProviderLimits:TextCampaignDaily','文字 · 每个房间每天','次'],['ProviderLimits:ImageCampaignDaily','图片 · 每个房间每天','次'],
    ['ProviderLimits:TextTotal','文字 · 累计','次'],['ProviderLimits:ImageTotal','图片 · 累计','次']]]
];

// The admin's own authority; never passes through campaign pending/session storage.
export function createOperatorApi({fetchImpl=fetch,accessToken=''}={}){
  const endpoint='/api/v1/operator/ai-settings';
  async function request(method,path='',body=null){
    let response;
    try{response=await fetchImpl(endpoint+path,{method,headers:{...(accessToken?{Authorization:'Bearer '+accessToken}:{}),...(body?{'Content-Type':'application/json'}:{})},
      ...(body?{body}:{}),cache:'no-store',credentials:'omit',redirect:'error'});}
    catch{throw Object.assign(Error('服务管理请求结果未确认，请保留当前页面并重试原请求。'),{unconfirmed:true});}
    let value;
    try{const raw=await response.text();if(raw.length>65536)throw Error();value=JSON.parse(raw);}
    catch{throw Object.assign(Error('服务管理响应不完整；不会自动重发。'),{unconfirmed:true});}
    if(!response.ok)throw Object.assign(Error(typeof value.message==='string'?value.message:'服务管理请求失败。'),{status:response.status,unconfirmed:![400,401,403,404,409,413,422].includes(response.status)});
    if(path.startsWith('/test')){
      const expectedId=body?JSON.parse(body).requestId:decodeURIComponent(path.slice('/tests/'.length));
      if(value?.requestId!==expectedId||!Number.isSafeInteger(value?.version)||!['main','helper'].includes(value?.role)||!['success','failed','unknown'].includes(value.status)||typeof value.message!=='string')throw Object.assign(Error('测试回执不完整。'),{unconfirmed:true});
    }else{
      const image=value?.image;
      if(!Number.isSafeInteger(value?.version)||![value.thinkingLevel,value.combatThinkingLevel,value.reportThinkingLevel,value.helperThinkingLevel].every(v=>THINKING.some(([level])=>level===v))||!value.main||!value.helper||[value.main,value.helper].some(p=>typeof p.hasApiKey!=='boolean'||typeof p.model!=='string'||typeof p.baseUrl!=='string'||Object.hasOwn(p,'apiKey'))
        ||!Array.isArray(value.runtime)||value.runtime.some(r=>typeof r?.key!=='string'||![r.value,r.minimum,r.maximum,r.scale].every(Number.isSafeInteger)||r.scale<1||typeof r.flag!=='boolean')
        ||!image||(typeof image.endpoint!=='string'||typeof image.editsEndpoint!=='string'||typeof image.model!=='string'
          ||typeof image.hasApiKey!=='boolean'||typeof image.allowReferenceUpload!=='boolean'||typeof image.sendResponseFormat!=='boolean'||Object.hasOwn(image,'apiKey')))
        throw Object.assign(Error('AI 配置响应不完整或包含不应返回的密钥。'),{unconfirmed:true});
    }
    if(method==='POST'&&path===''&&value.version!==JSON.parse(body).expectedVersion+1)throw Object.assign(Error('配置回执版本不匹配。'),{unconfirmed:true});
    return value;
  }
  return {read:()=>request('GET'),save:body=>request('POST','',body),test:body=>request('POST','/test',body),probe:id=>request('GET','/tests/'+encodeURIComponent(id))};
}

export function renderAiSettings(mount,ctx){
  let disposed=false,api=null,state=null,busy=false,dirty=false,verified=true,pending=null,probeId=null,drawGeneration=0,activeRole='main';
  const current=()=>!disposed;
  const message=h('p',{role:'status'}),editor=h('div');
  const reloadInitial=h('button.btn',{type:'button',onclick:connect},'重新读取 AI 配置');
  const panel=card('','',editor,reloadInitial,message);panel.classList.add('ai-settings-panel');
  mount.append(panel);
  mount.addEventListener('dispose',()=>{disposed=true;for(const field of editor.querySelectorAll('input[type="password"]'))field.value='';api=null;pending=null;},{once:true});
  async function connect(){
    if(busy||disposed)return;
    busy=true;reloadInitial.disabled=true;
    const candidate=createOperatorApi({accessToken:ctx.account?.accessToken||''});
    try{const value=await candidate.read();if(!current())return;api=candidate;state=value;reloadInitial.hidden=true;busy=false;draw();}
    catch(error){if(current())message.textContent=error.message;}
    finally{busy=false;if(current())reloadInitial.disabled=false;}
  }
  void connect();
  function draw(){
    const generation=++drawGeneration;
    editor.replaceChildren();dirty=false;
    const form=h('fieldset.ai-provider-grid'),fields={};
    const label=(text,input)=>h('label.f',{},h('span',{},text),input);
    const imageState=state.image;
    const save=h('button.btn.btn-primary',{type:'button',onclick:saveSettings},'保存 AI 配置');
    const retry=h('button.btn.btn-ghost',{type:'button',hidden:true,onclick:retryOriginal},'重试原请求');
    const readProbe=h('button.btn.btn-ghost',{type:'button',hidden:!probeId,onclick:readTest},'查看测试结果');
    const reload=h('button.btn.btn-ghost',{type:'button',onclick:reloadSettings},'重新读取配置');
    const tests=[];
    const levels=()=>THINKING.map(([level,name])=>h('option',{value:level},name));
    const thinking=h('select',{'aria-label':'探索思考等级',onchange:()=>update()},...levels());
    const combatThinking=h('select',{'aria-label':'战斗思考等级',onchange:()=>update()},...levels());
    const reportThinking=h('select',{'aria-label':'战报思考等级',onchange:()=>update()},...levels());
    const helperThinking=h('select',{'aria-label':'辅助思考等级',onchange:()=>update()},...levels());
    thinking.value=state.thinkingLevel;combatThinking.value=state.combatThinkingLevel;reportThinking.value=state.reportThinkingLevel;helperThinking.value=state.helperThinkingLevel;
    for(const [role,title] of [['main','DM 叙事主模型'],['helper','轻量辅助模型']]){
      const value=state[role];
      const provider=h('select',{'aria-label':title+' Provider'},h('option',{value:'openai-responses'},'OpenAI Responses'),h('option',{value:'openai-chat'},'OpenAI-compatible Chat'),h('option',{value:'gemini'},'Gemini 原生'));provider.value=value.provider;
      const endpointMode=h('select',{'aria-label':title+'地址模式'},h('option',{value:'base'},'基础地址'),h('option',{value:'complete'},'完整 OpenAI Endpoint（兼容自定义代理）'));endpointMode.value=value.endpointIsComplete?'complete':'base';
      const baseUrl=h('input',{type:'text',value:value.baseUrl,maxLength:2048,placeholder:'https://…/v1','aria-label':title+' Base URL'});
      provider.addEventListener('change',()=>{endpointMode.disabled=provider.value!=='openai-chat';if(endpointMode.disabled)endpointMode.value='base';});
      endpointMode.disabled=provider.value!=='openai-chat';
      const model=h('input',{type:'text',value:value.model,maxLength:256,'aria-label':title+'模型名称'});
      const keyAction=h('select',{'aria-label':title+'密钥操作'},h('option',{value:'keep'},value.hasApiKey?'保留已保存的密钥':'未配置密钥'),h('option',{value:'replace'},'设置新密钥'),h('option',{value:'clear'},'清除密钥'));
      const apiKey=h('input',{type:'password',autocomplete:'new-password',maxLength:8192,hidden:true,'aria-label':title+' API Key'});
      keyAction.addEventListener('change',()=>{apiKey.hidden=keyAction.value!=='replace';if(apiKey.hidden)apiKey.value='';});
      const testHint=h('p.hint',{id:'ai-test-'+role,role:'status'}),testResult=h('p',{role:'status'});
      const test=h('button.btn.btn-ghost',{type:'button','aria-label':'测试'+title+'连通性','aria-describedby':'ai-test-'+role,onclick:()=>testModel(role)},'测试连通');tests.push({test,testHint,testResult,role});
      form.append(h('section.ai-provider',{'data-ai-role':role},h('h4',{},title),
        h('div.ai-field-row',{},label('接口协议',provider),label('模型名称',model)),
        h('div.ai-field-row',{},label('地址模式',endpointMode),label('接口地址',baseUrl)),label('密钥',keyAction),apiKey,
        role==='main'?h('div.ai-field-row',{},label('探索思考等级',thinking),label('战斗思考等级',combatThinking),label('战报思考等级',reportThinking)):h('div.ai-field-row',{},label('思考等级',helperThinking)),
        h('div.ai-test',{},testHint,test,testResult)));
      fields[role]={provider,baseUrl,model,keyAction,apiKey,endpointMode};
      for(const input of Object.values(fields[role]))for(const event of ['input','change'])input.addEventListener(event,update);
    }
    const imageTitle='生图模型';
    const endpoint=h('input',{type:'text',value:imageState.endpoint,maxLength:2048,placeholder:'https://api.example.com/v1/images/generations','aria-label':imageTitle+'生成接口'});
    const editsEndpoint=h('input',{type:'text',value:imageState.editsEndpoint,maxLength:2048,placeholder:'https://api.example.com/v1/images/edits','aria-label':imageTitle+'编辑接口'});
    const model=h('input',{type:'text',value:imageState.model,maxLength:256,placeholder:'gpt-image-2.6-flare','aria-label':imageTitle+'模型名称'});
    const keyAction=h('select',{'aria-label':imageTitle+'密钥操作'},h('option',{value:'keep'},imageState.hasApiKey?'保留已保存的密钥':'未配置密钥'),h('option',{value:'replace'},'设置新密钥'),h('option',{value:'clear'},'清除密钥'));
    const apiKey=h('input',{type:'password',autocomplete:'new-password',maxLength:8192,hidden:true,'aria-label':imageTitle+' API Key'});
    keyAction.addEventListener('change',()=>{apiKey.hidden=keyAction.value!=='replace';if(apiKey.hidden)apiKey.value='';});
    const allowReferenceUpload=h('input',{type:'checkbox',checked:imageState.allowReferenceUpload,'aria-label':imageTitle+'允许上传参考图'});
    const sendResponseFormat=h('input',{type:'checkbox',checked:imageState.sendResponseFormat,'aria-label':imageTitle+'发送 response_format'});
    fields.image={endpoint,editsEndpoint,model,keyAction,apiKey,allowReferenceUpload,sendResponseFormat};
    for(const input of Object.values(fields.image))for(const event of ['input','change'])input.addEventListener(event,update);
    form.append(h('section.ai-provider',{'data-ai-role':'image'},h('h4',{},imageTitle),
      label('完整生成接口（/images/generations）',endpoint),label('完整编辑接口（/images/edits，使用参考图时需要）',editsEndpoint),
      label('图片模型名称',model),label('密钥',keyAction),apiKey,
      h('label.check',{},allowReferenceUpload,'允许上传选中的参考图'),h('label.check',{},sendResponseFormat,'发送 response_format=b64_json')));
    const runtime=new Map();
    for(const saved of state.runtime)runtime.set(saved.key,{...saved,input:saved.flag?h('input',{type:'checkbox',checked:saved.value===1})
      :h('input',{type:'number',step:String(1/saved.scale),min:String(Math.max(0,saved.minimum)/saved.scale),max:String(saved.maximum/saved.scale),value:saved.value<0?'':String(saved.value/saved.scale),placeholder:saved.minimum<0?'不限':''})});
    for(const {input} of runtime.values())for(const event of ['input','change'])input.addEventListener(event,update);
    form.append(h('section.ai-provider',{'data-ai-role':'runtime'},h('h4',{},'运行参数'),...RUNTIME.map(([title,rows])=>
      h('section.ai-runtime',{},h('h5',{},title),h('div.ai-field-row',{},...rows.filter(([key])=>runtime.has(key)).map(([key,name,unit])=>{
        const {input,flag}=runtime.get(key);input.setAttribute('aria-label',name);
        return flag?h('label.check',{},input,name):label(name,h('div.ai-unit',{},input,unit));
      }))))));
    // null when a number is missing or out of its range.
    const runtimeValue=({input,flag,minimum,maximum,scale})=>{
      if(flag)return input.checked?1:0;
      const text=String(input.value).trim(),parts=text===''&&minimum<0?-1:text===''?NaN:Number(text)*scale,number=Math.abs(parts-Math.round(parts))<1e-6?Math.round(parts):NaN;
      return Number.isInteger(number)&&number>=minimum&&number<=maximum&&!(input.validity?.badInput)?number:null;
    };
    // Switching the directory retains the same controls and the single save payload.
    const providerNav=h('nav.ai-provider-nav',{'aria-label':'AI 服务目录'});
    function selectProvider(role){
      activeRole=role;
      for(const section of form.querySelectorAll('[data-ai-role]'))section.hidden=section.dataset.aiRole!==role;
      for(const button of providerNav.children)button.setAttribute('aria-pressed',String(button.dataset.providerRole===role));
    }
    providerNav.append(...[['main','DM 叙事主模型'],['helper','轻量辅助模型'],['image',imageTitle],['runtime','运行参数']].map(([role,title])=>
      h('button.btn.sheet-entry',{type:'button','data-provider-role':role,onclick:()=>selectProvider(role)},h('strong',{},title))));
    form.append(providerNav);selectProvider(activeRole);
    // The save bar applies to all providers, including hidden, edited sections.
    const actions=h('div.btn-row.sticky-actions.ai-save-actions',{},save,retry,readProbe,reload);editor.append(form,actions);
    function update(){
      if(disposed||generation!==drawGeneration)return;
      dirty=['main','helper'].some(role=>{
        const edited=value(role),saved=state[role];
        return edited.provider!==saved.provider||edited.baseUrl!==saved.baseUrl
          ||edited.model!==saved.model||edited.endpointIsComplete!==!!saved.endpointIsComplete||edited.keyAction!=='keep';
      })||imageChanged()||thinking.value!==state.thinkingLevel||combatThinking.value!==state.combatThinkingLevel||reportThinking.value!==state.reportThinkingLevel||helperThinking.value!==state.helperThinkingLevel
        ||[...runtime.values()].some(r=>runtimeValue(r)!==r.value);
      form.disabled=busy||!!pending||!verified;save.disabled=busy||!!pending||!verified;
      retry.hidden=!pending;retry.disabled=busy;reload.disabled=busy||!!pending;readProbe.hidden=!probeId;readProbe.disabled=busy;
      for(const {test,testHint,role} of tests){
        test.disabled=busy||!!pending||dirty||!verified;
        const reason=busy?'请求处理中…':pending?'上次请求结果未确认，请重试原请求。':!verified?'请重新读取最新配置后测试。'
          :dirty?'有未保存的修改，请先保存 AI 配置后测试。':!state[role].model||!state[role].hasApiKey?'尚未配置':'';
        if(testHint.textContent!==reason)testHint.textContent=reason;test.title=reason;
      }
    }
    function imageChanged(){
      const edited=value('image');
      return edited.endpoint!==imageState.endpoint||edited.editsEndpoint!==imageState.editsEndpoint
        ||edited.model!==imageState.model||edited.allowReferenceUpload!==imageState.allowReferenceUpload
        ||edited.sendResponseFormat!==imageState.sendResponseFormat||edited.keyAction!=='keep';
    }
    function value(role){
      const f=fields[role];
      if(role==='image')return {endpoint:f.endpoint.value.trim(),editsEndpoint:f.editsEndpoint.value.trim(),model:f.model.value.trim(),
        keyAction:f.keyAction.value,apiKey:f.apiKey.value,allowReferenceUpload:f.allowReferenceUpload.checked,sendResponseFormat:f.sendResponseFormat.checked};
      return {provider:f.provider.value,baseUrl:f.baseUrl.value.trim(),model:f.model.value.trim(),keyAction:f.keyAction.value,apiKey:f.apiKey.value,endpointIsComplete:f.endpointMode.value==='complete'};
    }
    async function sendOriginal(){
      const original=pending,transport=api;if(!original||!transport||busy||disposed)return;
      busy=true;update();
      try{
        const result=await (original.kind==='save'?transport.save(original.body):transport.test(original.body));
        if(!current())return;
        pending=null;
        if(original.kind==='save'){
          state=result;verified=false;for(const f of Object.values(fields))f.apiKey.value='';
          try{
            const latest=await transport.read();if(!current())return;
            state=latest;verified=true;
            message.textContent=latest.version===result.version?'AI 配置已保存。':'原保存请求已确认，但配置随后已被更新；现显示服务端最新配置。';
          }catch{if(current())message.textContent='保存请求已确认，但最新配置读取失败。当前仅显示原回执；请重新读取后再编辑或测试。';}
          if(current()){busy=false;draw();}
        }else{probeId=result.requestId;showTest(result.role,result.message);}
      }catch(error){
        if(current()){
          if(error.unconfirmed===false)pending=null;
          if(original.kind==='test')showTest(JSON.parse(original.body).role,error.message);else message.textContent=error.message;
        }
      }
      finally{busy=false;if(current())update();}
    }
    async function saveSettings(){
      if(busy||pending||disposed||!verified)return;
      const wrong=[...runtime.values()].find(r=>runtimeValue(r)===null);
      if(wrong){selectProvider('runtime');wrong.input.focus();message.textContent=`「${wrong.input.getAttribute('aria-label')}」只能填 ${Math.max(0,wrong.minimum)/wrong.scale}–${wrong.maximum/wrong.scale} 的${wrong.scale===1?'整数':'数，最多两位小数'}。`;return;}
      const payload={requestId:newUuid(),expectedVersion:state.version,main:value('main'),helper:value('helper'),image:value('image'),thinkingLevel:thinking.value,combatThinkingLevel:combatThinking.value,reportThinkingLevel:reportThinking.value,helperThinkingLevel:helperThinking.value,
        runtime:Object.fromEntries([...runtime].map(([key,r])=>[key,runtimeValue(r)]))};
      pending={kind:'save',body:JSON.stringify(payload)};await sendOriginal();
    }
    async function testModel(role){
      if(busy||pending||disposed||dirty||!verified)return;
      probeId=newUuid();pending={kind:'test',body:JSON.stringify({requestId:probeId,expectedVersion:state.version,role,confirmProviderUse:true})};await sendOriginal();
    }
    // The result belongs next to the button that started the test, not at the foot of the page.
    function showTest(role,text){for(const t of tests)t.testResult.textContent=t.role===role?text:'';}
    async function retryOriginal(){await sendOriginal();}
    async function readTest(){
      if(!probeId||busy||disposed)return;const transport=api;busy=true;update();
      try{const result=await transport.probe(probeId);if(current()){showTest(result.role,result.message);if(result.status!=='unknown'&&pending?.kind==='test')pending=null;}}
      catch(error){if(current())message.textContent=error.message;}
      finally{busy=false;if(current())update();}
    }
    async function reloadSettings(){
      if(busy||pending||disposed)return;
      if(dirty&&!await confirmDialog({title:'放弃表单改动并重新读取？',lines:['尚未保存的 API Key 和模型改动将丢弃。'],confirmText:'重新读取'}))return;
      if(disposed)return;const transport=api;busy=true;update();
      try{const value=await transport.read();if(current()){state=value;verified=true;busy=false;draw();message.textContent='已重新读取服务端配置。';}}
      catch(error){if(current())message.textContent=error.message;}
      finally{busy=false;if(current())update();}
    }
    update();
  }
}

export function renderAiPage(mount,ctx){
  const view=h('div.view',{},pageHead('AI 设置'));
  mount.append(view);mount.addEventListener('dispose',()=>view.dispatchEvent(new Event('dispose')),{once:true});
  if(!ctx.account?.user.isAdmin){view.append(h('p.error-box',{},'只有管理员可以修改 AI 设置。'));return;}
  renderAiSettings(view,ctx);
}
