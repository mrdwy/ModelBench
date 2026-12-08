const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const readline = require('node:readline');
const { spawn } = require('node:child_process');

const html = '<!doctype html><html><body><svg viewBox="0 0 96 96"><circle cx="48" cy="48" r="13"><animate attributeName="cx" values="34;62;34" dur="2s" repeatCount="indefinite"/></circle></svg></body></html>';
const still = '<!doctype html><html><body><svg><circle r="10"/></svg></body></html>';
const folder = fs.mkdtempSync(path.join(__dirname, 'self-smoke-'));
const executable = process.argv[2] ?? path.join(__dirname,'dist','ModelBench.exe');
const child = spawn(executable, ['--mcp'], {windowsHide:true,env:{...process.env, MODELBENCH_API_URL:'invalid-with-no-network', MODELBENCH_API_KEY:'', MODELBENCH_SELF_CHECK_DIR:folder}});
const queue = new Map();
let nextId = 0;
readline.createInterface({input:child.stdout}).on('line',line=>{const result=JSON.parse(line);queue.get(result.id)?.(result);});
function request(method, params) {
  return new Promise((resolve,reject)=>{
    const id = ++nextId;
    const expiry = setTimeout(()=>{queue.delete(id);reject(Error('Timed out: '+method));},15000);
    queue.set(id,result=>{clearTimeout(expiry);queue.delete(id);resolve(result.result);});
    child.stdin.write(JSON.stringify({jsonrpc:'2.0',id,method,params})+'\n');
  });
}
function call(name,args={}) { return request('tools/call',{name,arguments:args}); }
async function start() {
  const result=(await call('start_self_check')).structuredContent;
  assert.match(result.candy_prompt,/不许联网/);
  assert.match(result.pelican_prompt,/鹈鹕/);
  assert.equal(result.expected,undefined);
  return result.check_id;
}
async function submit(id,candy,pelican) { return call('submit_self_check',{check_id:id,candy_answer:candy,pelican_html:pelican}); }
(async()=>{
  await request('initialize',{protocolVersion:'2025-11-25'});
  const first=await start();
  const passed=(await submit(first,'29',html)).structuredContent;
  assert.equal(passed.candy_status,'correct');assert.equal(passed.pelican_status,'animation_markup_detected');assert.equal(passed.ready_to_continue,true);
  assert.equal(fs.readFileSync(passed.html_path,'utf8'),html);
  assert.equal((await submit(first,'29',html)).isError,true);
  const wrong=(await submit(await start(),'28',html)).structuredContent;
  assert.equal(wrong.candy_status,'incorrect');assert.equal(wrong.ready_to_continue,false);
  const staticResult=(await submit(await start(),'29',still)).structuredContent;
  assert.equal(staticResult.pelican_status,'missing_animation_markup');assert.equal(staticResult.ready_to_continue,false);
  const noHtml=(await submit(await start(),'答案是 29','plain text')).structuredContent;
  assert.equal(noHtml.candy_status,'invalid_format');assert.equal(noHtml.html_path,null);assert.equal(noHtml.ready_to_continue,false);
  assert.equal(JSON.parse(fs.readFileSync(path.join(folder,'latest.json'),'utf8')).check_id,noHtml.check_id);
  console.log('PASS: self-check uses no API configuration; accepts both valid results, rejects replay, wrong answers, static SVG and missing HTML.');
})().catch(error=>{console.error(error);process.exitCode=1;}).finally(()=>{child.stdin.end();});
