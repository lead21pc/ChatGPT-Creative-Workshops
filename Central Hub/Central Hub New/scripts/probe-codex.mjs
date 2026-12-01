// Isolated CLI investigation, not an enabled ModelExecutor or app service.
// Only a dummy credential and loopback HTTP fixtures are used.
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { once } from 'node:events';
import { mkdir, mkdtemp, writeFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { join, resolve } from 'node:path';

const executable = process.env.HUB_CODEX_PROBE_EXE ?? join(process.env.APPDATA ?? '', 'npm/node_modules/@openai/codex/node_modules/@openai/codex-win32-x64/vendor/x86_64-pc-windows-msvc/bin/codex.exe');
const local = resolve(import.meta.dirname, '../.local/milestone2');
await mkdir(local, { recursive: true });
const root = await mkdtemp(join(local, 'codex-isolated-'));
// Do not inherit API keys, proxy credentials, Codex config or auth from the user.
const env = Object.fromEntries(['SystemRoot', 'SystemDrive', 'WINDIR', 'PATH'].filter(k => process.env[k]).map(k => [k, process.env[k]]));
Object.assign(env, { CODEX_HOME: root, USERPROFILE: root, HOME: root, APPDATA: root, LOCALAPPDATA: root, TEMP: root, TMP: root, HUB_PROBE_KEY: 'local-probe-nonsecret' });
const version = spawnSync(executable, ['--version'], { env, windowsHide: true, encoding: 'utf8', timeout: 5000 });
assert.equal(version.status, 0, 'Không chạy được Codex native; đặt HUB_CODEX_PROBE_EXE nếu cần.');
assert.equal(version.stdout.trim(), 'codex-cli 0.160.1', 'Phép thử này được ghim vào Codex CLI 0.160.1.');

async function probe(mode) {
  const requests = [], loadedInstructionSources = [];
  let child, completed = false, status, processExit, stderrBytes = 0, redirected = false;
  let stopReason, buffer = '', timer;
  const server = createServer(async (req, res) => {
    let raw = ''; for await (const chunk of req) raw += chunk;
    let body; try { body = JSON.parse(raw); } catch { res.writeHead(400).end(); return; }
    requests.push({ path: req.url, toolNames: (body.tools ?? []).map(t => t.name ?? t.type), authorizationMatchesDummy: req.headers.authorization === 'Bearer local-probe-nonsecret' });
    if (mode === 'cancel') { stopReason = 'cancel_requested'; child.kill(); return; }
    if (mode === 'redirect' && !redirected) { redirected = true; res.writeHead(307, { Location: '/redirect-sink' }).end(); return; }
    res.writeHead(200, { 'Content-Type': 'text/event-stream' });
    if (mode === 'malformed') { res.end('data: {invalid-json}\n\n'); return; }
    const item = { id: 'probe-message', type: 'message', role: 'assistant', status: 'completed', content: [{ type: 'output_text', text: 'PROBE_OK' }] };
    for (const event of [
      { type: 'response.created', response: { id: 'probe-response', status: 'in_progress' } },
      { type: 'response.output_item.added', output_index: 0, item: { ...item, status: 'in_progress', content: [] } },
      { type: 'response.output_text.delta', item_id: item.id, output_index: 0, content_index: 0, delta: 'PROBE_OK' },
      { type: 'response.output_item.done', output_index: 0, item },
      { type: 'response.completed', response: { id: 'probe-response', status: 'completed', output: [item], usage: { input_tokens: 1, output_tokens: 1, total_tokens: 2 } } },
    ]) res.write(`data: ${JSON.stringify(event)}\n\n`);
    res.end();
  });
  server.listen(0, '127.0.0.1'); await once(server, 'listening');
  const config = {
    model: 'hub-contract-probe-model', model_provider: 'hub_probe',
    'model_providers.hub_probe.name': 'Hub isolated fixture',
    'model_providers.hub_probe.base_url': `http://127.0.0.1:${server.address().port}/v1`,
    'model_providers.hub_probe.env_key': 'HUB_PROBE_KEY',
    'model_providers.hub_probe.wire_api': 'responses',
    'model_providers.hub_probe.requires_openai_auth': false,
    'model_providers.hub_probe.supports_websockets': false,
    'model_providers.hub_probe.request_max_retries': 0,
    'model_providers.hub_probe.stream_max_retries': 0,
    web_search: 'disabled', project_doc_max_bytes: 0,
    'tools.update_plan.enabled': false, 'tools.experimental_request_user_input.enabled': false,
    'features.skip_host_skill_discovery': true,
  };
  for (const feature of ['shell_tool', 'apps', 'plugins', 'hooks', 'multi_agent', 'view_image', 'image_generation', 'browser_use', 'computer_use', 'workspace_dependencies', 'skill_search', 'in_app_browser', 'sleep_tool', 'goals', 'code_mode', 'code_mode_host']) config[`features.${feature}`] = false;
  const args = ['app-server', '--stdio'];
  for (const [key, value] of Object.entries(config)) args.push('-c', `${key}=${JSON.stringify(value)}`);
  let finish;
  const finished = new Promise(resolveFinished => { finish = resolveFinished; });
  child = spawn(executable, args, { cwd: root, env, windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'] });
  const stop = reason => { stopReason ??= reason; child.kill(); };
  const send = message => child.stdin.write(`${JSON.stringify(message)}\n`);
  child.stdin.on('error', () => {});
  child.stderr.on('data', chunk => { stderrBytes += chunk.length; });
  child.on('error', () => { stopReason = 'spawn_error'; finish(); });
  child.on('exit', (code, signal) => { processExit = { code, signal }; finish(); });
  child.stdout.on('data', chunk => {
    buffer += chunk;
    if (buffer.length > 1_000_000) { stop('oversized_output'); return; }
    for (;;) {
      const end = buffer.indexOf('\n'); if (end < 0) break;
      const line = buffer.slice(0, end); buffer = buffer.slice(end + 1);
      let message; try { message = JSON.parse(line); } catch { stop('invalid_protocol'); return; }
      if (message.error) { stop('rpc_error'); return; }
      if (message.id === 1) {
        send({ method: 'initialized', params: {} });
        send({ id: 2, method: 'thread/start', params: { model: config.model, modelProvider: 'hub_probe', cwd: root,
          ephemeral: true, experimentalRawEvents: false, environments: [], baseInstructions: 'Return PROBE_OK.',
          developerInstructions: 'No external action.', approvalPolicy: 'never', sandbox: 'read-only', dynamicTools: [] } });
      } else if (message.id === 2) {
        loadedInstructionSources.push(...(message.result.instructionSources ?? []));
        send({ id: 3, method: 'turn/start', params: { threadId: message.result.thread.id, environments: [], input: [{ type: 'text', text: 'Return PROBE_OK', text_elements: [] }] } });
      } else if (message.method === 'turn/completed') {
        status = message.params.turn.status; completed = status === 'completed'; stop('turn_terminal');
      } else if (message.method === 'error' && !message.params.willRetry) stop('model_error');
    }
  });
  timer = setTimeout(() => stop('timeout'), 8000);
  send({ id: 1, method: 'initialize', params: { clientInfo: { name: 'hub_contract_probe', version: '0.1' }, capabilities: { experimentalApi: true } } });
  await finished; clearTimeout(timer); server.closeAllConnections(); await new Promise(r => server.close(r));
  return { mode, completed, status, stopReason, processExit, stderrPresent: stderrBytes > 0, requests, loadedInstructionSources };
}

const probes = [];
for (const mode of ['normal', 'redirect', 'cancel', 'malformed']) probes.push(await probe(mode));
const normal = probes[0], redirect = probes[1];
assert.equal(normal.completed, true);
assert.ok(normal.requests.length > 0 && probes.every(p => p.requests.every(r => r.toolNames.length === 0)));
assert.ok(probes.every(p => p.loadedInstructionSources.length === 0));
assert.equal(probes[2].completed, false); assert.ok(probes[2].processExit);
assert.equal(probes[3].completed, false);
const forwarded = redirect.requests.some(r => r.path === '/redirect-sink' && r.authorizationMatchesDummy);
const receipt = { cli: 'Codex CLI 0.160.1', mode: 'app-server --stdio', isolatedDummyOnly: true, probes,
  followedRedirectWithCredential: forwarded, verdict: forwarded ? 'BLOCKED' : 'REQUIRES_REVIEW',
  reason: forwarded ? 'Codex follows HTTP 307 to another path with Authorization; Hub requires no redirects.' : 'Observed behavior changed; re-audit before enabling.' };
await writeFile(join(local, 'codex-contract-receipt.json'), `${JSON.stringify(receipt, null, 2)}\n`);
console.log(JSON.stringify(receipt, null, 2));
assert.equal(forwarded, true, 'Hành vi CLI đã thay đổi; cần xem lại kết luận BLOCKED.');
