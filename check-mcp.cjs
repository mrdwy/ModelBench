const assert=require('node:assert/strict'), fs=require('node:fs'), path=require('node:path'), http=require('node:http'), {spawn}=require('node:child_process'), readline=require('node:readline');
(async()=>{
const calls=[];const mock=http.createServer(async(req,res)=>{
try{
  assert.equal(req.headers.authorization,'Bearer local-mock-key');
  calls.push(req.method+' '+req.url);
  const reply=x=>{res.setHeader('Content-Type','application/json');res.end(JSON.stringify(x));};
  if(req.method==='GET'&&req.url==='/team/v1/models')return reply({data:[{id:'m-two'},{id:'m-one'},{id:'m-one'},{id:'other'}, {id:null}]});
  const b=[];for await(const x of req)b.push(x);const input=JSON.parse(Buffer.concat(b).toString());
  const isResponses=req.url==='/team/v1/responses'; const prompt=isResponses?input.input:input.messages[0].content;
  assert.equal(req.method,'POST');assert.ok(isResponses||req.url==='/team/v1/chat/completions');assert.equal(input.model,'m-one');assert.equal(input.tools,undefined);
  if(isResponses){assert.equal(input.store,false);assert.match(prompt,/鹈鹕/);return reply({status:'completed',output:[{type:'message',content:[{type:'output_text',text:'```html\n<!doctype html><html><body><svg></svg></body></html>\n```'}]}]});}
  assert.match(prompt,/不许联网/);reply({choices:[{message:{content:'29'},finish_reason:'stop'}]});
}catch(err){res.statusCode=400;res.end();console.error(err.message);}
});
await new Promise(r=>mock.listen(0,'127.0.0.1',r));
const url=`http://127.0.0.1:${mock.address().port}/team/v1`;const clients=[];
function client(mode){
 const p=spawn(process.argv[2] ?? path.join(__dirname,'dist','ModelBench.exe'),['--mcp'],{windowsHide:true,env:{...process.env,MODELBENCH_API_URL:url+'/'+(mode==='responses'?'responses':'chat/completions'),MODELBENCH_API_KEY:'local-mock-key',MODELBENCH_MODEL:'m-one',MODELBENCH_API_MODE:mode}});clients.push(p);
 const pending=new Map();let id=0;
 readline.createInterface({input:p.stdout}).on('line',line=>{const x=JSON.parse(line);pending.get(x.id)?.(x);});
 return (method,params)=>new Promise((resolve,reject)=>{const n=++id;const expiry=setTimeout(()=>reject(Error('MCP check timed out: '+method)),10000);pending.set(n,x=>{clearTimeout(expiry);pending.delete(n);resolve(x);});p.stdin.write(JSON.stringify({jsonrpc:'2.0',id:n,method,params})+'\n');});
}
try{
 const chat=client('chat');const init=await chat('initialize',{protocolVersion:'2025-06-18'});assert.equal(init.result.protocolVersion,'2025-06-18');assert.equal((await chat('tools/list',{})).result.tools.length,5);
 const check=(c,name,a)=>c('tools/call',{name,arguments:a}).then(r=>r.result);
 const models=await check(chat,'list_models',{prefix:'m-',limit:1});assert.deepEqual(models.structuredContent,{models:['m-one'],matches:2,truncated:true});
 const deny=await check(chat,'list_models',{key:'should-not-go-through'});assert.equal(deny.isError,true);
 const candy=await check(chat,'run_candy_test',{});assert.equal(candy.structuredContent.grade,'correct');assert.equal(candy.structuredContent.answer,'29');
 const response=client('responses');await response('initialize',{protocolVersion:'2025-11-25'});const pelican=await check(response,'run_pelican_test',{});
 assert.equal(pelican.isError,false,JSON.stringify(pelican));const file=pelican.structuredContent.html_path;
 try {assert.match(fs.readFileSync(file,'utf8'),/^<!doctype html>/);assert.equal(path.basename(path.dirname(file)),'McpOutputs');}finally{fs.unlinkSync(file);}
 assert.deepEqual(calls,['GET /team/v1/models','POST /team/v1/chat/completions','POST /team/v1/responses']);
 console.log('PASS: stdio negotiation, tools/list, authenticated GET and filter, Chat candy, Responses pelican and local HTML');
}finally{for(const p of clients)p.stdin.end();mock.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
