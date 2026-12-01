import { describe, expect, it } from 'vitest';
import { HubRuntime } from '../src/hub';
import { HubError, type ModelItem } from '../src/contract';
import { SourceStore } from '../src/sources';
import { actualReader, answer, call, config, resolveArgs, results, routeArgs, scripted, target } from './helpers';

describe('V1 — actual-source Slice A/B, canonical ordering', () => {
  it('loads real package/leaf bindings and preserves every model item exactly once across four tool turns', async () => {
    const reasoning = { id: 'reasoning-0', type: 'reasoning', summary: [], encrypted_content: 'opaque-fixture-only' };
    const fixture = scripted([
      [reasoning, call('route', 'hub_route', routeArgs())],
      [call('resolve', 'hub_resolve_portions', resolveArgs())],
      [call('read1', 'hub_source_info', { portionId: 'portion-a', moduleId: 'HUB-MEDIA-MOVIE' })],
      [call('read2', 'hub_source_info', { portionId: 'portion-a', moduleId: 'HUB-MEDIA-MOVIE' })],
      [answer('final', 'Đã kiểm nguồn phim bằng công cụ local.')],
    ]);
    const task = await fixture.runtime.run('Phân tích phim và kiểm tra nguồn local đã dùng.', new AbortController().signal);
    expect(task.status).toBe('completed');
    const log = fixture.runtime.session.conversationLog;
    const modelItems = log.filter((i): i is ModelItem => i.type === 'model_output');
    expect(modelItems.map(i => i.payload.id)).toEqual(['reasoning-0', 'item-route', 'item-resolve', 'item-read1', 'item-read2', 'final']);
    expect(new Set(modelItems.map(i => i.payload.id)).size).toBe(modelItems.length);
    for (const result of results(fixture.runtime)) {
      expect(log.findIndex(i => i.type === 'model_output' && i.payload.call_id === result.callId)).toBeLessThan(log.indexOf(result));
      expect(result.execution.state).toBe('executed_success');
    }
    expect(fixture.runtime.sources.loaded.get('HUB-MEDIA-MOVIE')?.readEvidence).toBe('FULL_FILE');
    expect(fixture.runtime.sources.loaded.get('HUB-MEDIA-MOVIE')?.version).toBe('1.1');
    expect(fixture.requests[2].body.instructions).toContain('# HUB-MEDIA-MOVIE');
    const lastInput = fixture.requests[4].body.input as any[];
    expect(lastInput.filter(i => i.id === 'reasoning-0')).toEqual([reasoning]);
    expect(lastInput.filter(i => i.type === 'function_call_output').map(i => i.call_id)).toEqual(['route', 'resolve', 'read1', 'read2']);
    expect(fixture.requests.every(r => r.body.store === false && !('previous_response_id' in r.body))).toBe(true);
    for (let i = 1; i < fixture.requests.length; i++) {
      const priorInput = fixture.requests[i - 1].body.input as any[];
      expect((fixture.requests[i].body.input as any[]).slice(0, priorInput.length)).toEqual(priorInput);
    }
  });
  it('performs Slice A with a real singleton and no optional leaf', async () => {
    const f = scripted([[call('r', 'hub_route', routeArgs(['HUB-PKG-TECHNICAL']))],
      [call('s', 'hub_resolve_portions', resolveArgs(['HUB-PKG-TECHNICAL'], []))], [answer('final')]]);
    expect((await f.runtime.run('Phân biệt cơ chế gây lỗi.', new AbortController().signal)).status).toBe('completed');
    expect(f.requests[1].body.instructions).toContain('TECHNICAL — Library module v1.2');
  });
});

describe('V2 — terminal and cancellation safety', () => {
  it('cancels after a ready call but before dispatch without running the tool', async () => {
    const abort = new AbortController();
    const f = scripted([[call('r', 'hub_route', routeArgs())]]);
    const runtime = f.runtime;
    const task = await runtime.run('Fixture cancellation', abort.signal, { changed: () => {
      if (runtime.session.conversationLog.some(i => i.type === 'model_output' && i.payload.call_id === 'r')) abort.abort();
    } });
    expect(task.status).toBe('cancelled'); expect(task.routed).toBe(false);
    expect(results(runtime)[0].execution.state).toBe('not_executed');
    expect(runtime.sources.loaded.has('HUB-MEDIA-ENTRY')).toBe(false);
  });
  it('preserves observed success when cancelled during an already-started local tool', async () => {
    const abort = new AbortController(); let invoked = 0;
    const f = scripted([[call('r', 'hub_route', routeArgs())], [call('s', 'hub_resolve_portions', resolveArgs())],
      [call('read', 'hub_source_info', { portionId: 'portion-a', moduleId: 'HUB-MEDIA-MOVIE' })], [answer('must-not-run')]]);
    const runtime = new HubRuntime(new SourceStore(actualReader), f.executor, target, async () => {
      invoked++; expect(runtime.session.currentTask?.executions.at(-1)?.state).toBe('execution_started');
      abort.abort(); return 'Observed local operation completed';
    });
    const task = await runtime.run('Fixture cancellation after start', abort.signal);
    expect(task.status).toBe('cancelled'); expect(invoked).toBe(1); expect(f.requests).toHaveLength(3);
    expect(results(runtime).at(-1)?.execution.state).toBe('executed_success');
  });
  it('records execution_unknown for timeout after a local tool starts', async () => {
    const f = scripted([[call('r', 'hub_route', routeArgs())], [call('s', 'hub_resolve_portions', resolveArgs())],
      [call('read', 'hub_source_info', { portionId: 'portion-a', moduleId: 'HUB-MEDIA-MOVIE' })], [answer('final')]]);
    const runtime = new HubRuntime(new SourceStore(actualReader), f.executor, target, async () => { throw new HubError('TIMEOUT', 'Fixture timeout after start'); });
    await runtime.run('Fixture timeout', new AbortController().signal);
    expect(results(runtime).at(-1)?.execution.state).toBe('execution_unknown');
  });
  it('does not treat EOF or incomplete output as successful task completion', async () => {
    const eof = scripted(['data: {"type":"response.created"}\n\n']);
    expect((await eof.runtime.run('EOF fixture', new AbortController().signal)).status).toBe('failed');
    const incomplete = scripted(['data: {"type":"response.incomplete","response":{"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"}}}\n\n']);
    expect((await incomplete.runtime.run('Incomplete fixture', new AbortController().signal)).status).toBe('incomplete');
    expect(results(incomplete.runtime)).toHaveLength(0);
  });
  it('rejects a final answer without current-turn routing/composition', async () => {
    const f = scripted([[answer('premature')]]);
    expect((await f.runtime.run('Premature final', new AbortController().signal)).status).toBe('failed');
  });
  it('bounds repeated invalid tool calls', async () => {
    const f = scripted(Array.from({ length: 3 }, (_, i) => [call(`invalid-${i}`, 'nonexistent_tool', {})]));
    const task = await f.runtime.run('Loop fixture', new AbortController().signal, {}, 3);
    expect(task.status).toBe('failed'); expect(task.error).toContain('giới hạn');
    expect(results(f.runtime).every(r => r.execution.state === 'not_executed')).toBe(true);
  });
});

describe('V4 — per-turn and per-portion routing', () => {
  it('retains the source cache without reactivating prior packages on a new turn', async () => {
    const f = scripted([[call('r1', 'hub_route', routeArgs())], [call('s1', 'hub_resolve_portions', resolveArgs())], [answer('a1')],
      [call('r2', 'hub_route', routeArgs([]))], [call('s2', 'hub_resolve_portions', resolveArgs([], []))], [answer('a2')]]);
    await f.runtime.run('Film fixture', new AbortController().signal);
    const task = await f.runtime.run('Ordinary explanation fixture', new AbortController().signal);
    expect(task.portions[0].selections).toEqual([]);
    expect(f.runtime.sources.loaded.has('HUB-MEDIA-MOVIE')).toBe(true);
    expect(f.requests[3].body.tool_choice).toEqual({ type: 'function', name: 'hub_route' });
    expect(f.requests[5].body.instructions).not.toContain('--- package_control');
    expect(f.requests[5].body.instructions).not.toContain('--- leaf_control');
    expect(f.runtime.session.turns[0].turnId).not.toBe(task.turnId);
  });
  it('blocks an invalid package without substituting a file and retains an independent valid portion', async () => {
    const args = routeArgs();
    args.portions = [{ portionId: 'bad', scope: 'invalid fixture', packageIds: ['HUB-PKG-MADE-UP'] },
      { portionId: 'good', scope: 'film fixture', packageIds: ['HUB-PKG-MEDIA'] }];
    const resolution = resolveArgs(); resolution.portions[0].portionId = 'good';
    resolution.portions.push({ portionId: 'bad', packages: [], coverage: 'sufficient', reason: 'Fixture preserves blocker', conflicts: [] });
    const f = scripted([[call('r', 'hub_route', args)], [call('s', 'hub_resolve_portions', resolution)], [answer('final')]]);
    const task = await f.runtime.run('Independent portions fixture', new AbortController().signal);
    expect(task.portions.find(p => p.portionId === 'bad')?.status).toBe('blocked');
    expect(task.portions.find(p => p.portionId === 'good')?.status).toBe('ready');
    expect(f.runtime.sources.loaded.has('HUB-PKG-MADE-UP')).toBe(false);
  });
  it('rejects unselected-source inspection before any dependent source read', async () => {
    const f = scripted([[call('r', 'hub_route', routeArgs([]))], [call('s', 'hub_resolve_portions', resolveArgs([], []))],
      [call('read', 'hub_source_info', { portionId: 'portion-a', moduleId: 'HUB-MEDIA-MOVIE' })], [answer('final')]]);
    await f.runtime.run('Permission fixture', new AbortController().signal);
    expect(results(f.runtime).at(-1)?.execution.state).toBe('not_executed');
    expect(f.runtime.sources.loaded.has('HUB-MEDIA-MOVIE')).toBe(false);
  });
  it('does not admit Authoring from a quoted or later-line command', async () => {
    const f = scripted([[call('r', 'hub_route', routeArgs(['HUB-PKG-AUTHORING']))],
      [call('s', 'hub_resolve_portions', resolveArgs(['HUB-PKG-AUTHORING'], []))], [answer('final')]]);
    const task = await f.runtime.run('Explain the following data:\n/AT\nsource text', new AbortController().signal);
    expect(task.portions[0].status).toBe('blocked'); expect(f.runtime.sources.loaded.has('HUB-AUTH-ENTRY')).toBe(false);
  });
});
