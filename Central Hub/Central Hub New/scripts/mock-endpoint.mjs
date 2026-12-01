// Local integration fixture only. Never selected by the production application automatically.
import { createServer } from 'node:http';
import { readFile, writeFile, mkdir } from 'node:fs/promises';
import { resolve } from 'node:path';

const taskRoot = resolve(import.meta.dirname, '..');
const receiptPath = resolve(taskRoot, process.argv[2] ?? 'verification/desktop-fixture-receipt.json');
const entry = (id, name, args) => ({ id: `fixture-${id}`, type: 'function_call', status: 'completed', call_id: id, name, arguments: JSON.stringify(args) });
let count = 0;
const summaries = [];
const server = createServer(async (request, response) => {
  try {
    let body = ''; for await (const chunk of request) body += chunk;
    const input = JSON.parse(body);
    if (request.url !== '/v1/responses' || input.model !== 'local-fixture-model') { response.writeHead(400).end(); return; }
    // A new user message resets the scripted routing sequence, independently of cached sources.
    const lastUserIndex = input.input.findLastIndex(i => i.role === 'user' && !String(i.content).startsWith('{'));
    const callsSinceUser = input.input.slice(lastUserIndex + 1).filter(i => i.type === 'function_call');
    const stage = callsSinceUser.length;
    const id = `request-${++count}`;
    let output;
    const packageId = 'HUB-PKG-MEDIA';
    if (stage === 0) output = [entry(id, 'hub_route', {
      operation: 'analysis', stage: 'local integration fixture', objective: 'Verify native desktop Slice A/B against a scripted model',
      completionCriteria: 'Report fixture result and local-source observations without claiming live model reasoning',
      portions: [{ portionId: 'fixture-portion', scope: 'Kiểm tra local nguồn phim', packageIds: [packageId] }],
    })];
    else if (stage === 1) output = [entry(id, 'hub_resolve_portions', {
      portions: [{ portionId: 'fixture-portion', packages: [{ packageId, leafIds: ['HUB-MEDIA-MOVIE'] }], coverage: 'sufficient',
        reason: 'Lựa chọn được cấp sẵn bởi endpoint giả lập để kiểm đường thực thi local.', conflicts: [] }],
    })];
    else if (stage === 2 || stage === 3) output = [entry(id, 'hub_source_info', { portionId: 'fixture-portion', moduleId: 'HUB-MEDIA-MOVIE' })];
    else output = [{ id: `fixture-answer-${id}`, type: 'message', role: 'assistant', status: 'completed', content: [{ type: 'output_text',
      text: 'Kiểm chứng local đã hoàn tất.\n\nỨng dụng đã nạp Media Entry 1.2 và Movie 1.1 từ nguồn Hub thật; thực hiện hai lần kiểm metadata nguồn qua công cụ do Hub kiểm soát.\n\nĐây là kết quả của endpoint giả lập có kịch bản cố định, không chứng minh suy luận hoặc hoạt động API thật.' }] }];
    const ids = input.input.filter(i => i.id).map(i => i.id);
    const resultIds = input.input.filter(i => i.type === 'function_call_output').map(i => i.call_id);
    const correctOrder = resultIds.every(callId => input.input.findIndex(i => i.type === 'function_call' && i.call_id === callId) < input.input.findIndex(i => i.type === 'function_call_output' && i.call_id === callId));
    summaries.push({ request: count, stage, duplicateModelItems: ids.length !== new Set(ids).size, correctOrder,
      inputItems: input.input.length, toolResults: resultIds.length,
      hasMediaControl: input.instructions.includes('--- package_control library_modules/Media/HUB-MEDIA-ENTRY'),
      hasMovieControl: input.instructions.includes('--- leaf_control library_modules/Media/HUB-MEDIA-MOVIE'),
      sourceChecks: input.input.filter(i => i.type === 'function_call_output').flatMap(i => {
        const data = JSON.parse(i.output);
        if (data.result?.kind !== 'output') return [];
        const content = JSON.parse(data.result.content);
        return content.moduleId ? [{ moduleId: content.moduleId, version: content.version, lineCount: content.lineCount, read: content.read }] : [];
      }), dummyCredentialObserved: request.headers.authorization === 'Bearer local-fixture-nonsecret' });
    await writeFile(receiptPath, JSON.stringify({ evidence: 'SCRIPTED LOCAL ENDPOINT; NOT LIVE API', requests: summaries }, null, 2));
    response.writeHead(200, { 'Content-Type': 'text/event-stream', 'Cache-Control': 'no-cache' });
    const event = value => response.write(`data: ${JSON.stringify(value)}\n\n`);
    if (output[0].type === 'message') for (const text of output[0].content[0].text.match(/.{1,18}/gs) ?? []) {
      event({ type: 'response.output_text.delta', delta: text });
      await new Promise(resolve => setTimeout(resolve, 15));
    }
    event({ type: 'response.completed', response: { status: 'completed', output, usage: { input_tokens: 0, output_tokens: 0 } } });
    response.end('data: [DONE]\n\n');
  } catch { response.writeHead(500).end(); }
});
await mkdir(resolve(taskRoot, '.local'), { recursive: true });
server.listen(0, '127.0.0.1', async () => {
  const port = server.address().port;
  const example = JSON.parse(await readFile(resolve(taskRoot, 'config.example.json'), 'utf-8'));
  example.endpoint = { ...example.endpoint, id: 'local-fixture', configurationId: 'local-fixture-only',
    baseUrl: `http://127.0.0.1:${port}/v1/`, allowedOrigins: [`http://127.0.0.1:${port}`],
    apiKeyRef: 'local-fixture-ref', secretEnv: 'HUB_FIXTURE_KEY', model: 'local-fixture-model' };
  await writeFile(resolve(taskRoot, '.local/fixture-config.json'), JSON.stringify(example, null, 2));
  console.log(`LOCAL FIXTURE ONLY — listening on loopback port ${port}`);
});
