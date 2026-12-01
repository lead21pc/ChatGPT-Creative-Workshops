import { expect, it } from 'vitest';
import { createServer } from 'node:http';
import { once } from 'node:events';
import { ResponsesApiExecutor, encodeRequest } from '../src/responses';
import { HubRuntime } from '../src/hub';
import { SourceStore } from '../src/sources';
import type { ModelRequest } from '../src/contract';
import { actualReader, answer, bytes, call, completed, config, events, resolveArgs, routeArgs, sse, target } from './helpers';

const request = (): ModelRequest => ({ requestId: 'r', target, input: [{ type: 'message', role: 'user', content: 'user data' },
  { type: 'runtime_notice', blocks: [{ role: 'task_context', content: 'untrusted task data' }] }],
  instructions: [{ role: 'hub_control', content: 'trusted control' }, { role: 'task_context', content: 'untrusted task data' }],
  tools: [], continuation: { mode: 'self_managed' } });

it('keeps task data outside provider instructions and preserves opaque history', () => {
  const body = encodeRequest(request(), 'responses-api');
  expect(body.instructions).toContain('trusted control'); expect(body.instructions).not.toContain('untrusted task data');
  expect(body.input).toContainEqual(expect.objectContaining({ role: 'user', content: expect.stringContaining('untrusted task data') }));
});
it('rejects context that was not committed to canonical input history', () => {
  const r = request(); r.input.pop();
  expect(() => encodeRequest(r, 'responses-api')).toThrow('canonical log');
});
it('assembles fragmented Unicode SSE and never exposes partial arguments as executable calls', async () => {
  const partial = sse({ type: 'response.function_call_arguments.delta', delta: '{"incomplete":' });
  const executor = new ResponsesApiExecutor(config, async function* () { yield* bytes(partial, 1); });
  const observed = await events(executor.run(request()));
  expect(observed.some(e => e.type === 'tool_call')).toBe(false);
  expect(observed.at(-1)).toMatchObject({ type: 'terminal', status: 'failed', error: { code: 'INVALID_OUTPUT' } });
  const complete = new ResponsesApiExecutor(config, async function* () { yield* bytes(completed([answer('unicode', 'Tiếng Việt: hủy, nguồn, kết quả.')]), 1); });
  expect((await events(complete.run(request()))).filter(e => e.type === 'text_delta')).toEqual([{ type: 'text_delta', text: 'Tiếng Việt: hủy, nguồn, kết quả.' }]);
});
it('rejects target mismatch and unsupported declared capabilities', async () => {
  const e = new ResponsesApiExecutor(config, async function* () {});
  await expect(e.capabilities({ ...target, model: 'different' })).rejects.toThrow('Target');
  const unsupported = new ResponsesApiExecutor({ ...config, toolCalls: false }, async function* () {});
  const req = request(); req.tools = [{ name: 'x', description: 'x', execution: 'hub', inputSchema: {} }];
  expect((await events(unsupported.run(req))).at(-1)).toMatchObject({ status: 'failed', error: { code: 'CAPABILITY_UNSUPPORTED' } });
});
it('rejects malformed calls and duplicate output IDs', async () => {
  for (const output of [[{ ...call('bad', 'x', {}), arguments: '{' }], [answer('dup'), answer('dup')]]) {
    const e = new ResponsesApiExecutor(config, async function* () { yield* bytes(completed(output)); });
    expect((await events(e.run(request()))).at(-1)).toMatchObject({ status: 'failed', error: { code: 'INVALID_OUTPUT' } });
  }
});
it('LOCAL INTEGRATION: actual Hub source resolution + Responses adapter over a loopback SSE fixture', async () => {
  const outputs = [[call('route', 'hub_route', routeArgs())], [call('resolve', 'hub_resolve_portions', resolveArgs())],
    [call('source', 'hub_source_info', { portionId: 'portion-a', moduleId: 'HUB-MEDIA-MOVIE' })], [answer('final')]];
  const bodies: any[] = [];
  const server = createServer(async (req, res) => {
    let raw = ''; for await (const chunk of req) raw += chunk;
    const body = JSON.parse(raw); bodies.push(body);
    res.writeHead(200, { 'Content-Type': 'text/event-stream' });
    const response = completed(outputs[bodies.length - 1]);
    for (let i = 0; i < response.length; i += 17) res.write(response.slice(i, i + 17));
    res.end();
  });
  server.listen(0, '127.0.0.1'); await once(server, 'listening');
  const address = server.address() as { port: number };
  const executor = new ResponsesApiExecutor(config, async function* (req, signal) {
    const response = await fetch(`http://127.0.0.1:${address.port}/responses`, { method: 'POST', body: JSON.stringify(req.body), signal });
    for await (const chunk of response.body!) yield chunk;
  });
  try {
    const runtime = new HubRuntime(new SourceStore(actualReader), executor, target);
    expect((await runtime.run('Local integration fixture', new AbortController().signal)).status).toBe('completed');
    expect(bodies).toHaveLength(4); expect(bodies[2].instructions).toContain('# HUB-MEDIA-MOVIE');
    expect(bodies[3].input.filter((i: any) => i.type === 'function_call_output')).toHaveLength(3);
  } finally { server.closeAllConnections(); server.close(); }
});
