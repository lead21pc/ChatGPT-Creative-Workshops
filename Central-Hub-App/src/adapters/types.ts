import type { ProviderProfile } from "../hub/types";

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

export interface ModelAdapter {
  readonly profile: ProviderProfile;
  complete(req: ModelRequest): Promise<ModelResponse>;
  stream(req: ModelRequest, onDelta: (delta: string) => void): Promise<ModelResponse>;
  testConnection(): Promise<{ ok: boolean; detail: string }>;
}
