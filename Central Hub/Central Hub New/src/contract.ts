export type ExecutorTarget = { model: string; endpointId: string; configurationId: string };
export type ExecutorCapabilities = {
  streaming: boolean; toolCalls: boolean; structuredOutput: boolean;
  continuation: boolean; cancellation: boolean; controlledExecution: boolean;
};
export type InstructionBlock = {
  role: 'hub_control' | 'router_control' | 'package_control' | 'leaf_control' | 'task_context';
  sourceId?: string; content: string;
};
export type ModelItem = { type: 'model_output'; executorId: string; payload: Record<string, unknown> };
export type ExecutionState = 'not_executed' | 'execution_started' | 'executed_success' | 'executed_failed' | 'execution_unknown';
export type ExecutionError = { code: string; message: string; retryable: boolean };
export type ToolResult = {
  type: 'tool_result'; callId: string;
  execution: { state: ExecutionState; observedBy: 'hub' | 'executor' | 'tool'; evidence: string };
  result: { kind: 'output'; content: string } | { kind: 'rejected'; reason: string } | { kind: 'error'; error: ExecutionError };
};
export type ConversationItem =
  | { type: 'message'; role: 'user'; content: string }
  | { type: 'runtime_notice'; blocks: InstructionBlock[] }
  | ModelItem | ToolResult;
export type ToolDefinition = { name: string; description: string; inputSchema: Record<string, unknown>; execution: 'hub' };
export type ModelRequest = {
  requestId: string; target: ExecutorTarget; instructions: InstructionBlock[];
  input: ConversationItem[]; tools: ToolDefinition[];
  continuation: { mode: 'self_managed' }; requiredTool?: string;
};
export type ToolCall = { type: 'tool_call'; callId: string; name: string; arguments: unknown };
export type Terminal = { type: 'terminal' } & (
  | { status: 'model_complete' | 'tool_calls_ready' | 'cancelled' }
  | { status: 'incomplete'; reason: string }
  | { status: 'failed'; error: ExecutionError }
);
export type HubEvent =
  | { type: 'started' }
  | { type: 'text_delta'; text: string }
  | ToolCall
  | { type: 'continuation'; modelOutputItems: ModelItem[] }
  | { type: 'usage'; inputTokens: number; outputTokens: number }
  | Terminal;
export interface ModelExecutor {
  readonly id: string;
  capabilities(target: ExecutorTarget): Promise<ExecutorCapabilities>;
  run(request: ModelRequest, signal?: AbortSignal): AsyncIterable<HubEvent>;
}
export class HubError extends Error {
  constructor(public code: string, message: string, public retryable = false) { super(message); }
  toData(): ExecutionError { return { code: this.code, message: this.message, retryable: this.retryable }; }
}
export function asError(error: unknown): ExecutionError {
  if (error instanceof HubError) return error.toData();
  return { code: 'UNKNOWN', message: 'Không hoàn tất được thao tác. Chưa có bằng chứng thành công.', retryable: false };
}
export function checkCancelled(signal?: AbortSignal): void {
  if (signal?.aborted) throw new HubError('CANCELLED', 'Đã hủy tác vụ');
}
