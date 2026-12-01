import {
  asError, checkCancelled, HubError, type ConversationItem, type ExecutorCapabilities,
  type ExecutorTarget, type HubEvent, type ModelExecutor, type ModelItem, type ModelRequest,
} from './contract';
import { type PublicConfig, type Transport, targetFor } from './native';

export function encodeInput(log: ConversationItem[], executorId: string): Record<string, unknown>[] {
  return log.map(item => {
    if (item.type === 'message') return { role: item.role, content: item.content };
    if (item.type === 'runtime_notice') return { role: 'user', content: JSON.stringify({ kind: 'hub_runtime_context_data', instructionAuthority: false, blocks: item.blocks }) };
    if (item.type === 'model_output') {
      if (item.executorId !== executorId) throw new HubError('CONTINUATION_MISMATCH', 'Lịch sử thuộc executor khác');
      return item.payload;
    }
    return { type: 'function_call_output', call_id: item.callId, output: JSON.stringify({ execution: item.execution, result: item.result }) };
  });
}

export function encodeRequest(request: ModelRequest, executorId: string): Record<string, unknown> {
  const controls = request.instructions.filter(i => i.role !== 'task_context');
  const context = request.instructions.filter(i => i.role === 'task_context');
  const input = encodeInput(request.input, executorId);
  // Context is data in the canonical log, not an ephemeral input silently dropped on replay.
  if (context.length) {
    const notice = request.input.at(-1);
    if (notice?.type !== 'runtime_notice' || JSON.stringify(notice.blocks) !== JSON.stringify(context))
      throw new HubError('UNCOMMITTED_CONTEXT', 'Ngữ cảnh tác vụ chưa có trong canonical log');
  }
  return {
    model: request.target.model, stream: true, store: false,
    include: ['reasoning.encrypted_content'],
    instructions: controls.map(i => `--- ${i.role} ${i.sourceId ?? ''} ---\n${i.content}`).join('\n\n'),
    input,
    tools: request.tools.map(t => ({ type: 'function', name: t.name, description: t.description, parameters: t.inputSchema, strict: true })),
    parallel_tool_calls: false,
    tool_choice: request.requiredTool ? { type: 'function', name: request.requiredTool } : 'auto',
  };
}

export async function* readSse(chunks: AsyncIterable<Uint8Array>, signal?: AbortSignal): AsyncGenerator<Record<string, unknown>> {
  const decoder = new TextDecoder();
  let buffer = '';
  for await (const chunk of chunks) {
    checkCancelled(signal);
    buffer += decoder.decode(chunk, { stream: true });
    if (buffer.length > 8_000_000) throw new HubError('INVALID_OUTPUT', 'Sự kiện SSE vượt giới hạn local');
    // Normalise CRLF only after whole line boundaries, including a CR split from its LF.
    for (;;) {
      const match = /\r?\n\r?\n/.exec(buffer);
      if (!match || match.index === undefined) break;
      const block = buffer.slice(0, match.index);
      buffer = buffer.slice(match.index + match[0].length);
      const data = block.split(/\r?\n/).filter(l => l.startsWith('data:')).map(l => l.slice(5).replace(/^ /, '')).join('\n');
      if (!data || data === '[DONE]') continue;
      let parsed: unknown;
      try { parsed = JSON.parse(data); } catch { throw new HubError('INVALID_OUTPUT', 'Sự kiện SSE không phải JSON hợp lệ'); }
      if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) throw new HubError('INVALID_OUTPUT', 'Sự kiện SSE không hợp lệ');
      yield parsed as Record<string, unknown>;
    }
  }
  buffer += decoder.decode();
  if (buffer.trim()) throw new HubError('INVALID_OUTPUT', 'Luồng kết thúc giữa một sự kiện SSE');
}

export class ResponsesApiExecutor implements ModelExecutor {
  readonly id = 'responses-api';
  constructor(private config: PublicConfig, private transport: Transport) {}
  async capabilities(target: ExecutorTarget): Promise<ExecutorCapabilities> {
    if (JSON.stringify(target) !== JSON.stringify(targetFor(this.config))) {
      // Compare fields as well: object property order is not part of target identity.
      if (target.model !== this.config.model || target.endpointId !== this.config.endpointId || target.configurationId !== this.config.configurationId)
        throw new HubError('TARGET_MISMATCH', 'Target không khớp cấu hình native');
    }
    return { streaming: this.config.streaming, toolCalls: this.config.toolCalls, structuredOutput: this.config.structuredOutput,
      continuation: this.config.continuation, cancellation: true, controlledExecution: true };
  }
  async *run(request: ModelRequest, signal?: AbortSignal): AsyncIterable<HubEvent> {
    let terminal = false;
    try {
      checkCancelled(signal);
      const caps = await this.capabilities(request.target);
      if (!caps.streaming || !caps.continuation || !caps.controlledExecution || (request.tools.length > 0 && !caps.toolCalls))
        throw new HubError('CAPABILITY_UNSUPPORTED', 'Target chưa đáp ứng khả năng baseline đã cấu hình');
      yield { type: 'started' };
      const chunks = this.transport({ requestId: request.requestId, endpointId: request.target.endpointId,
        apiKeyRef: this.config.apiKeyRef, path: 'responses', body: encodeRequest(request, this.id) }, signal);
      const seenItems = new Set<string>();
      for await (const event of readSse(chunks, signal)) {
        if (terminal) throw new HubError('INVALID_OUTPUT', 'Có sự kiện sau terminal');
        if (event.type === 'response.output_text.delta') {
          if (typeof event.delta !== 'string') throw new HubError('INVALID_OUTPUT', 'Text delta không hợp lệ');
          yield { type: 'text_delta', text: event.delta };
        } else if (['response.completed', 'response.incomplete', 'response.failed'].includes(String(event.type))) {
          const response = event.response as Record<string, unknown> | undefined;
          if (!response) throw new HubError('INVALID_OUTPUT', 'Terminal thiếu response');
          const status = String(response.status);
          if (event.type === 'response.failed' || status === 'failed') {
            terminal = true;
            yield { type: 'terminal', status: 'failed', error: { code: 'PROVIDER_FAILED', message: 'Endpoint báo lần gọi mô hình thất bại', retryable: false } };
            continue;
          }
          if (event.type === 'response.incomplete' || status === 'incomplete') {
            terminal = true;
            yield { type: 'terminal', status: 'incomplete', reason: String((response.incomplete_details as Record<string, unknown>)?.reason ?? 'unknown') };
            continue;
          }
          if (status !== 'completed' || !Array.isArray(response.output)) throw new HubError('INVALID_OUTPUT', 'Terminal không nhất quán');
          const items: ModelItem[] = [];
          const calls: { type: 'tool_call'; callId: string; name: string; arguments: unknown }[] = [];
          const callIds = new Set<string>();
          for (const raw of response.output) {
            if (!raw || typeof raw !== 'object' || typeof raw.type !== 'string' || typeof raw.id !== 'string' || seenItems.has(raw.id))
              throw new HubError('INVALID_OUTPUT', 'Model output thiếu hoặc trùng định danh');
            if (raw.status && raw.status !== 'completed') throw new HubError('INVALID_OUTPUT', 'Model item chưa hoàn tất');
            seenItems.add(raw.id);
            // Hosted/external tools are never forwarded as if Hub owned their execution.
            if (!['message', 'function_call', 'reasoning'].includes(raw.type)) throw new HubError('INVALID_OUTPUT', 'Loại model output nằm ngoài baseline');
            items.push({ type: 'model_output', executorId: this.id, payload: raw });
            if (raw.type === 'function_call') {
              if (typeof raw.call_id !== 'string' || typeof raw.name !== 'string' || typeof raw.arguments !== 'string' || callIds.has(raw.call_id))
                throw new HubError('INVALID_OUTPUT', 'Function call không hợp lệ');
              let args: unknown;
              try { args = JSON.parse(raw.arguments); } catch { throw new HubError('INVALID_OUTPUT', 'Đối số function call chưa hoàn chỉnh'); }
              callIds.add(raw.call_id); calls.push({ type: 'tool_call', callId: raw.call_id, name: raw.name, arguments: args });
            }
          }
          yield { type: 'continuation', modelOutputItems: items };
          for (const call of calls) yield call;
          const usage = response.usage as Record<string, unknown> | undefined;
          if (usage) yield { type: 'usage', inputTokens: Number(usage.input_tokens ?? 0), outputTokens: Number(usage.output_tokens ?? 0) };
          terminal = true;
          yield { type: 'terminal', status: calls.length ? 'tool_calls_ready' : 'model_complete' };
        } else if (event.type === 'error') throw new HubError('PROVIDER_FAILED', 'Endpoint báo lỗi luồng mô hình');
      }
      if (!terminal) throw new HubError('INVALID_OUTPUT', 'Luồng đóng mà không có terminal hợp lệ');
    } catch (error) {
      // If a terminal has already been emitted, throw so the consumer rejects the whole turn.
      if (terminal) throw error;
      yield signal?.aborted || (error instanceof HubError && error.code === 'CANCELLED')
        ? { type: 'terminal', status: 'cancelled' }
        : { type: 'terminal', status: 'failed', error: asError(error) };
    }
  }
}
