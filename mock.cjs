const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const reference = fs.readFileSync(path.join(__dirname, 'reference.html'), 'utf8').replace('鹈鹕的海边骑行', '模拟接口返回的动画');
const server = http.createServer(async (request, response) => {
  try {
    let body = '';
    for await (const part of request) body += part.toString('utf8');
    const input = JSON.parse(body);
    const isChat = request.url === '/v1/chat/completions';
    if ((!isChat && request.url !== '/v1/responses') || request.method !== 'POST' || request.headers.authorization !== 'Bearer local-mock' || input.model !== 'mock-model') throw new Error('Malformed request');
    const prompt = isChat ? input.messages[0].content : input.input;
    const isCandy = prompt.includes('不许联网');
    if (!isCandy && !prompt.includes('鹈鹕骑自行车')) throw new Error('Missing prompt');
    if (isCandy && (input.tools || !prompt.includes('只回答最少取出的糖果总数'))) throw new Error('Unexpected candy payload');
    const answer = isCandy ? '29' : '```html\n' + reference + '\n```';
    const result = isChat ? {choices:[{message:{content:answer},finish_reason:'stop'}]} : {status:'completed',output:[{type:'message',content:[{type:'output_text',text:answer}]}]};
    response.writeHead(200, {'content-type':'application/json; charset=utf-8'});
    response.end(JSON.stringify(result));
    console.log(request.url, isCandy ? 'candy' : 'pelican');
  } catch (error) { response.writeHead(400); response.end(); console.error(error.message); }
});
server.listen(49351, '127.0.0.1', () => console.log('Mock ready'));
