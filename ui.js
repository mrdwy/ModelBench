'use strict';
const $ = id => document.getElementById(id);
const bridge = window.chrome.webview;
const send = (action, details = {}) => bridge.postMessage({action, ...details});
const preview = 'https://animation.modelbench.local/';
const expected = 29;
const data = {pelican:[], candy:[]};
const selected = {pelican:null, candy:null};
const prompts = {};
let kind = 'pelican', pending = null, refKind = null;
let api = {model:'',endpoint:'',mode:'chat',key:''};
let modelRequest = 0;
const labels = {pelican:'鹦鹉测试', candy:'糖果测试'};
const statusLabels = {ok:'收到结果',format:'输出需检查',error:'请求失败',cancelled:'已取消'};
const make = (tag, cls, text) => { const el = document.createElement(tag); if(cls) el.className=cls; if(text!==undefined) el.textContent=text; return el; };
function setStatus(text, style='') { $('status').className = 'status ' + style; $('status-text').textContent=text; }
function frame(id, title) {
  const el = make('iframe');
  el.setAttribute('sandbox',id.startsWith('self-')?'':'allow-scripts');
  el.referrerPolicy='no-referrer';
  el.title=title;
  el.src=preview+id;
  return el;
}
function blank(symbol,title,note) {
  const el=make('div','placeholder');
  el.append(make('div','placeholder-symbol',symbol),make('strong','',title),make('p','',note));
  return el;
}
function dialog(title, text) {
  $('dialog-title').textContent=title;
  $('dialog-text').value=text;
  $('dialog-text').scrollTop=0;
  if(!$('dialog').open) $('dialog').showModal();
}
function grade(result) {
  if (!/^[+-]?\d+$/.test(result.answer)) return '格式不符';
  return Number(result.answer)===expected ? '答案正确' : '答案不符';
}
function candyScore(raw, reference=false) {
  const integer=/^[+-]?\d+$/.test(raw);
  const el=make('div','score');
  if(reference) {
    el.append(make('strong','',String(expected)),make('span','badge','标准答案'),make('p','','最坏情况可取 28 颗而不满足条件。'));
  } else {
    const right=integer && Number(raw)===expected;
    el.append(make('strong','',integer && raw.length<=12?raw:'—'),make('span',right?'badge':'badge warn',integer?(right?'答案正确':'答案不符'):'格式不符'),make('p','',integer?'已按整数与标准答案比对。':'题目要求只返回一个整数。'));
    const show=make('button','detail-only','查看原文'); show.addEventListener('click',()=>dialog('糖果测试 · 模型原文',raw)); el.append(show);
    if(!integer || raw.length>12) el.append(make('p','widget-raw',raw.length>140?raw.slice(0,139)+'…':raw));
  }
  return el;
}
function render() {
  const row=selected[kind];
  $('widget-title').textContent=row?.self?'Codex 自检 · '+labels[kind]:labels[kind]+' · 当前结果';
  $('self-summary').hidden=!row?.self;
  if(row?.self) $('self-summary').textContent=row.summary;
  for(const k of Object.keys(labels)) $('tab-'+k).setAttribute('aria-pressed',String(k===kind));
  $('output-title').textContent=kind==='pelican'?'本次生成':'模型答案';
  $('output-actions').hidden=!row?.id;
  $('ref-actions').hidden=kind!=='pelican';
  const ref=$('ref-stage');
  if(refKind!==kind) {
    refKind=kind;
    ref.replaceChildren(kind==='pelican'?frame('reference.html','附件参考动画'):candyScore(String(expected),true));
    $('ref-meta').textContent=kind==='pelican'?'附件样例 · gpt-6.2-astra · 不消耗 API':'本地计算 · 12 颗西瓜味 + 7 + 9 = 28；再取 1 颗才保证匹配。';
  }
  const stage=$('output-stage');
  stage.classList.toggle('blank',!row?.id && !(kind==='candy' && row?.answer));
  if(row?.id) {
    if (stage.dataset.preview!==row.id) stage.replaceChildren(frame(row.id,'模型生成动画'));
    stage.dataset.preview=row.id;
  } else {
    stage.dataset.preview='';
    if(row?.answer) stage.replaceChildren(kind==='candy'?candyScore(row.answer):make('pre','raw',row.answer));
    else if(row) stage.replaceChildren(blank(row.state==='cancelled'?'–':'!', statusLabels[row.state],row.error));
    else if(pending?.kind===kind) stage.replaceChildren(blank('…','等待模型回复','可切换标签查看另一项，或取消本次请求。'));
    else stage.replaceChildren(blank(kind==='pelican'?'▷':'#','暂无结果','点击「展开」进入测试。'));
  }
  $('output-meta').textContent=row ? `${row.model || '未填写模型'} · ${row.elapsed} 秒${row.notice?' · '+row.notice:''}` : pending?.kind===kind ? '请求进行中' : '尚未发起测试';
  const history=$('history'); history.replaceChildren();
  $('count').textContent=String(data[kind].length);
  if (!data[kind].length) history.append(make('p','empty','此标签还没有记录。\n每项保留本次窗口最近 10 条。'));
  for(const item of data[kind]) {
    const b=make('button','entry');
    b.setAttribute('aria-pressed',String(item===row));
    b.append(make('span','',item.started.slice(5)),make('span','',kind==='candy' && item.state==='ok'?grade(item):statusLabels[item.state]),make('small','',`${item.model || '未填写模型'} · ${item.elapsed} 秒`));
    b.addEventListener('click',()=>{selected[kind]=item;render();});
    history.append(b);
  }
}
$('tab-pelican').onclick=()=>{kind='pelican';render();};
$('tab-candy').onclick=()=>{kind='candy';render();};
$('pin').onclick=()=>send('pin');
$('size').onclick=()=>send('size');
function settings() {
  if($('settings-dialog').open) return;
  for(const id of ['endpoint','key','mode','model']) $(id).value=api[id];
  resetModelList();
  $('settings-dialog').showModal();
}
function resetModelList() {
  ++modelRequest;
  $('fetch-models').disabled=false;
  $('model-choices').hidden=true;
  $('model-select').replaceChildren();
  $('models-status').textContent='使用当前地址和 Key 拉取模型，不会发起生成请求。';
}
function configValues() { return {model:$('model').value.trim(),endpoint:$('endpoint').value.trim(),mode:$('mode').value,key:$('key').value.trim()}; }
for(const id of ['endpoint','key']) $(id).addEventListener('input',resetModelList);
$('fetch-models').onclick=()=>{
  const {endpoint,key}=configValues();
  if(!endpoint || !key) { $('models-status').textContent='请先填写 API 地址和 Key。'; return; }
  resetModelList();
  $('fetch-models').disabled=true;
  $('models-status').textContent='正在拉取模型列表…';
  send('listModels',{endpoint,key,requestId:String(modelRequest)});
};
$('model-select').addEventListener('change',()=>{ if($('model-select').value) $('model').value=$('model-select').value; });
$('open-settings').onclick=settings;
$('settings-cancel').onclick=()=>$('settings-dialog').close();
$('settings-dialog').addEventListener('close',()=>$('key').value='');
function setSize(compact) {
  document.documentElement.classList.toggle('widget',compact);
  $('size').textContent=compact?'展开':'缩成悬浮球';
  $('size').title=compact?'打开设置':'返回悬浮球';
  if(compact) {
    for(const id of ['settings-dialog','dialog']) if($(id).open) $(id).close();
  }
}
$('prompt').onclick=()=>dialog(labels[kind]+' · 提示词',prompts[kind] || '正在初始化…');
$('cancel').onclick=()=>{send('cancel');$('cancel').disabled=true;setStatus('正在取消…','busy');};
$('output-source').onclick=()=>send('openSource',{id:selected[kind]?.id});
$('output-save').onclick=()=>send('saveHtml',{id:selected[kind]?.id});
$('ref-source').onclick=()=>send('openSource',{id:'reference.html'});
$('dialog-close').onclick=()=>$('dialog').close();
$('api-form').addEventListener('submit',e=>{
  e.preventDefault();
  api=configValues();
  $('settings-dialog').close();
  if(!pending) setStatus('设置已应用 · '+api.model);
});
$('run').onclick=()=>{
  if(pending || $('run').disabled) return;
  if(!api.model || !api.endpoint || !api.key) { settings(); return; }
  const request={kind,...api};
  pending={kind,model:request.model,at:Date.now()};
  $('run').disabled=true; $('cancel').hidden=false; $('cancel').disabled=false;
  setStatus(`${labels[kind]} · ${request.model} · 等待回复`,'busy');
  send('run',request); render();
};
setInterval(()=>{if(pending && !$('cancel').disabled) setStatus(`${labels[pending.kind]} · ${pending.model} · 已等待 ${Math.floor((Date.now()-pending.at)/1000)} 秒`,'busy');},1000);
bridge.addEventListener('message',e=>{
  const msg=e.data;
  if(typeof msg.top==='boolean') {
    $('pin').setAttribute('aria-pressed',String(msg.top));
    $('pin-label').textContent=msg.top?'置顶中':'未置顶';
  }
  if(msg.type==='init' || msg.type==='size') {
    setSize(msg.compact);
    if(msg.openSettings && !msg.compact) settings();
  }
  if(msg.type==='init') {prompts.pelican=msg.pelican;prompts.candy=msg.candy;$('run').disabled=false;}
  if(msg.type==='selfCheck') {
    const r=msg.result;
    const candyLabel=r.candy_status==='correct'?'答对':r.candy_status==='invalid_format'?'格式不符':'答错';
    const animationOK=r.pelican_status==='animation_markup_detected';
    const summary=`Codex 自检${r.ready_to_continue?'通过':'未通过'} · 糖果${candyLabel} · ${animationOK?'SVG 动画外观待确认':'未识别到 SVG 动画'}`;
    const common={model:'当前 Codex',started:r.started,elapsed:r.duration_seconds,self:true,summary,notice:''};
    const candy={...common,state:r.candy_status==='invalid_format'?'format':'ok',answer:r.candy_answer,error:'未提交有效整数。'};
    const pelican={...common,state:animationOK?'ok':'format',id:msg.previewId,error:'未提交完整 HTML。'};
    for(const [k,row] of [['pelican',pelican],['candy',candy]]) {
      data[k].unshift(row); if(data[k].length>10) data[k].pop();
      selected[k]=row;
    }
    if(!pending) {kind='pelican';setStatus(summary);}
    render();
  }
  if(msg.type==='models' && $('settings-dialog').open && msg.requestId===modelRequest) {
    $('fetch-models').disabled=false;
    if(msg.error || !msg.models.length) { $('models-status').textContent=msg.error || '渠道没有返回模型，可手填模型 ID。'; return; }
    const choose=make('option','','选择一个模型'); choose.value='';
    const options=msg.models.map(id=>{const option=make('option','',id); option.value=id; return option;});
    $('model-select').replaceChildren(choose,...options);
    $('model-select').value=msg.models.includes($('model').value)?$('model').value:'';
    $('model-choices').hidden=false;
    $('models-status').textContent=`已拉取 ${msg.models.length} 个模型，可下拉选择，也可手填。`;
  }
  if(msg.type==='result') {
    pending=null;$('run').disabled=false;$('cancel').hidden=true;
    data[msg.kind].unshift(msg); if(data[msg.kind].length>10) data[msg.kind].pop();
    selected[msg.kind]=msg;
    setStatus(labels[msg.kind]+' · '+(msg.error || (msg.kind==='candy' && msg.state==='ok'?grade(msg):statusLabels[msg.state])+' · '+msg.elapsed+' 秒'),msg.state==='error'?'error':'');
    render();
  }
  if(msg.type==='source') dialog(msg.id==='reference.html'?'附件参考 · HTML 源码':'本次生成 · HTML 源码',msg.html);
  if(msg.type==='toast') setStatus(msg.text);
});
render(); send('ready');
