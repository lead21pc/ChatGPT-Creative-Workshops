import { readFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import type { PublicConfig, NativeHttpRequest, Transport } from '../src/native';
import { ResponsesApiExecutor } from '../src/responses';
import { SourceStore } from '../src/sources';
import { HubRuntime } from '../src/hub';
import type { HubEvent, ToolResult } from '../src/contract';

export const config: PublicConfig = {
  endpointId: 'test', configurationId: 'test-config', apiKeyRef: 'dummy-ref', model: 'fixture-model',
  keyAvailable: true, credentialSource: 'environment', streaming: true, toolCalls: true, structuredOutput: false, continuation: true,
};
export const target = { model: config.model, endpointId: config.endpointId, configurationId: config.configurationId };
export const actualReader = (path: string) => readFile(resolve(process.cwd(), '..', path), 'utf-8');
export const routeArgs = (packageIds = ['HUB-PKG-MEDIA'], portionId = 'portion-a') => ({
  operation: 'analysis', stage: 'exploration', objective: 'Inspect a scoped contribution', completionCriteria: 'Return supported result or scoped blocker',
  portions: [{ portionId, scope: 'film analysis', packageIds }],
});
export const resolveArgs = (packageIds = ['HUB-PKG-MEDIA'], leafIds = ['HUB-MEDIA-MOVIE'], portionId = 'portion-a') => ({
  portions: [{ portionId, packages: packageIds.map(packageId => ({ packageId, leafIds })), coverage: 'sufficient', reason: 'Fixture declares semantic scope and coverage', conflicts: [] }],
});
export const call = (id: string, name: string, args: unknown) => ({ id: `item-${id}`, type: 'function_call', status: 'completed', call_id: id, name, arguments: JSON.stringify(args) });
export const answer = (id: string, text = 'Kết quả từ mô hình giả lập; chưa phải kiểm chứng API thật.') => ({ id, type: 'message', status: 'completed', role: 'assistant', content: [{ type: 'output_text', text }] });
export const sse = (value: unknown) => `data: ${JSON.stringify(value)}\r\n\r\n`;
export function completed(output: any[]): string {
  const text = output.filter(i => i.type === 'message').flatMap(i => i.content).map(c => c.text ?? '').join('');
  return (text ? sse({ type: 'response.output_text.delta', delta: text }) : '') + sse({ type: 'response.completed', response: { status: 'completed', output, usage: { input_tokens: 10, output_tokens: 20 } } }) + 'data: [DONE]\r\n\r\n';
}
export async function* bytes(text: string, width = 7): AsyncGenerator<Uint8Array> {
  const encoded = new TextEncoder().encode(text);
  for (let i = 0; i < encoded.length; i += width) yield encoded.slice(i, i + width);
}
export function scripted(outputs: any[][] | string[], options: { before?: (index: number) => void } = {}) {
  const requests: NativeHttpRequest[] = [];
  const transport: Transport = async function* (request) {
    const index = requests.length; requests.push(structuredClone(request)); options.before?.(index);
    if (index >= outputs.length) throw new Error('Fixture exhausted');
    const output = outputs[index];
    yield* bytes(typeof output === 'string' ? output : completed(output));
  };
  const executor = new ResponsesApiExecutor(config, transport);
  const runtime = new HubRuntime(new SourceStore(actualReader), executor, target);
  return { requests, transport, executor, runtime };
}
export const results = (runtime: HubRuntime) => runtime.session.conversationLog.filter((i): i is ToolResult => i.type === 'tool_result');
export async function events(iterable: AsyncIterable<HubEvent>): Promise<HubEvent[]> { const result = []; for await (const event of iterable) result.push(event); return result; }
