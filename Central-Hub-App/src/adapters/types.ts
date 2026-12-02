import type { ExecutionState, ExecutorCapabilities, ProviderProfile } from "../hub/types";

export interface ModelMessage {
  role: "user" | "assistant";
  content: string;
}

export interface ModelRequest {
  instructions: string;
  messages: ModelMessage[];
  temperature?: number;
  jsonMode?: boolean;
  jsonSchema?: Record<string, unknown>;
}

export interface TokenUsage {
  inputTokens: number;
  outputTokens: number;
  totalTokens: number;
  cachedTokens?: number;
}

export interface ModelResponse {
  text: string;
  model: string;
  usage?: TokenUsage;
}

export class ExecutionError extends Error {
  readonly executionState: ExecutionState;

  constructor(executionState: ExecutionState, message: string) {
    super(message);
    this.name = "ExecutionError";
    this.executionState = executionState;
  }
}

export function classifyExecutionError(err: unknown): ExecutionState {
  if (err instanceof ExecutionError) {
    return err.executionState;
  }
  const msg = err instanceof Error ? err.message : String(err ?? "");
  if (
    /timed?\s*out|timeout|quá thời gian phản hồi|đóng kết nối trước khi hoàn tất|kết thúc stream.*thiếu|thiếu sự kiện 'result'|đứt kết nối|broken pipe|connection reset|unexpected eof|eof/i.test(
      msg
    )
  ) {
    return "execution_unknown";
  }
  if (/chặn chuyển hướng HTTP\s*3\d\d/i.test(msg)) {
    return "executed_failed";
  }
  if (
    /từ chối gửi credential|chưa cấu hình|không hợp lệ cho HTTP|chỉ cho phép HTTP|không cho phép ghi đè header|không tìm thấy .* trong PATH|executable.*unavailable|tool disabled|unavailable before submission/i.test(
      msg
    )
  ) {
    return "not_executed";
  }
  return "executed_failed";
}

export function getExecutorCapabilities(profile: ProviderProfile): ExecutorCapabilities {
  if (profile.kind === "openai-compatible") {
    return {
      supportsStreaming: profile.streaming,
      supportsTemperature: profile.supportsTemperature,
      supportsJsonMode: profile.supportsJsonMode,
      supportsJsonSchema: profile.supportsJsonMode && profile.apiMode === "responses",
      supportsNativeWebSearch: false,
      networkBoundary: "native_bound_http",
    };
  }
  return {
    supportsStreaming: profile.streaming,
    supportsTemperature: false,
    supportsJsonMode: profile.supportsJsonMode,
    supportsJsonSchema: profile.supportsJsonMode,
    supportsNativeWebSearch: true,
    networkBoundary: "external_cli_subprocess",
  };
}

export interface ModelAdapter {
  readonly profile: ProviderProfile;
  readonly capabilities?: ExecutorCapabilities;
  complete(req: ModelRequest): Promise<ModelResponse>;
  stream(req: ModelRequest, onDelta: (delta: string) => void): Promise<ModelResponse>;
  testConnection(): Promise<{ ok: boolean; detail: string }>;
}
