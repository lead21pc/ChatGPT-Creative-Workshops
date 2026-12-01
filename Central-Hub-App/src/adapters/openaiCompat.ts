import type { HttpBridgeRequest, HttpBridgeResponse } from "../bridge/tauriBridge";
import type { ProviderProfile } from "../hub/types";
import type { ModelAdapter, ModelRequest, ModelResponse, TokenUsage } from "./types";

export interface HttpTransport {
  json(payload: HttpBridgeRequest): Promise<HttpBridgeResponse>;
  stream(payload: HttpBridgeRequest, onLine: (line: string) => void): Promise<HttpBridgeResponse>;
}

function normalizeBaseUrl(baseUrl: string): string {
  return baseUrl.trim().replace(/\/+$/, "");
}

function parseTokenUsage(raw: unknown): TokenUsage | undefined {
  if (!raw || typeof raw !== "object") return undefined;
  const u = raw as Record<string, unknown>;
  const input =
    typeof u.prompt_tokens === "number"
      ? u.prompt_tokens
      : typeof u.input_tokens === "number"
        ? u.input_tokens
        : null;
  const output =
    typeof u.completion_tokens === "number"
      ? u.completion_tokens
      : typeof u.output_tokens === "number"
        ? u.output_tokens
        : null;
  const total =
    typeof u.total_tokens === "number"
      ? u.total_tokens
      : input !== null && output !== null
        ? input + output
        : null;
  if (input === null && output === null && total === null) return undefined;

  const details = (u.prompt_tokens_details ?? u.input_tokens_details) as
    | Record<string, unknown>
    | undefined;
  const cached = typeof details?.cached_tokens === "number" ? details.cached_tokens : undefined;

  return {
    inputTokens: input ?? 0,
    outputTokens: output ?? 0,
    totalTokens: total ?? (input ?? 0) + (output ?? 0),
    ...(cached !== undefined && cached > 0 ? { cachedTokens: cached } : {}),
  };
}

function extractResponsesText(data: Record<string, unknown>): string {
  if (typeof data.output_text === "string" && data.output_text.length > 0) {
    return data.output_text;
  }
  const output = data.output;
  if (Array.isArray(output)) {
    const parts: string[] = [];
    for (const item of output) {
      if (item && typeof item === "object" && Array.isArray((item as Record<string, unknown>).content)) {
        for (const c of (item as Record<string, unknown>).content as Array<Record<string, unknown>>) {
          if (typeof c.text === "string") {
            parts.push(c.text);
          }
        }
      }
    }
    if (parts.length > 0) return parts.join("");
  }
  return "";
}

function extractChatCompletionText(data: Record<string, unknown>): string {
  const choices = data.choices;
  if (!Array.isArray(choices) || choices.length === 0) return "";
  const first = choices[0] as Record<string, unknown>;
  const msg = first.message as Record<string, unknown> | undefined;
  return typeof msg?.content === "string" ? msg.content : "";
}

function summarizeHttpError(status: number, body: string): string {
  try {
    const parsed = JSON.parse(body) as { error?: { message?: string } };
    if (parsed?.error?.message) {
      return `HTTP ${status}: ${parsed.error.message}`;
    }
  } catch {
    // ignore JSON parse failure
  }
  const snippet = body.trim().slice(0, 240);
  return snippet ? `HTTP ${status}: ${snippet}` : `HTTP ${status}`;
}

export class OpenAICompatibleAdapter implements ModelAdapter {
  readonly profile: ProviderProfile;
  private readonly transport: HttpTransport;

  constructor(profile: ProviderProfile, transport: HttpTransport) {
    this.profile = profile;
    this.transport = transport;
  }

  private endpointUrl(): string {
    const base = normalizeBaseUrl(this.profile.baseUrl);
    if (this.profile.apiMode === "responses") {
      return base.endsWith("/responses") ? base : `${base}/responses`;
    }
    return base.endsWith("/chat/completions") ? base : `${base}/chat/completions`;
  }

  private buildBody(req: ModelRequest, stream: boolean): Record<string, unknown> {
    if (this.profile.apiMode === "responses") {
      const body: Record<string, unknown> = {
        model: this.profile.model,
        instructions: req.instructions,
        input: req.messages.map((m) => ({ role: m.role, content: m.content })),
        store: false,
        stream,
      };
      if (this.profile.supportsTemperature && typeof req.temperature === "number") {
        body.temperature = req.temperature;
      }
      if (this.profile.supportsJsonMode && req.jsonMode) {
        body.text = req.jsonSchema
          ? {
              format: {
                type: "json_schema",
                name: "central_hub_route",
                strict: true,
                schema: req.jsonSchema,
              },
            }
          : { format: { type: "json_object" } };
      }
      return body;
    }

    // Universal OpenAI-compatible Chat Completions (OpenAI, OpenRouter, DeepSeek, Groq, Gemini-compat, Ollama...)
    const messages = [
      { role: "system", content: req.instructions },
      ...req.messages.map((m) => ({ role: m.role, content: m.content })),
    ];
    const body: Record<string, unknown> = {
      model: this.profile.model,
      messages,
      stream,
    };
    if (stream) {
      body.stream_options = { include_usage: true };
    }
    if (this.profile.supportsTemperature && typeof req.temperature === "number") {
      body.temperature = req.temperature;
    }
    if (this.profile.supportsJsonMode && req.jsonMode) {
      body.response_format = { type: "json_object" };
    }
    return body;
  }

  async complete(req: ModelRequest): Promise<ModelResponse> {
    const body = this.buildBody(req, false);
    const resp = await this.transport.json({
      url: this.endpointUrl(),
      method: "POST",
      secretRef: this.profile.secretRef || undefined,
      body: JSON.stringify(body),
      timeoutSecs: 120,
    });

    if (resp.status >= 400) {
      throw new Error(`Lỗi gọi ${this.profile.name}: ${summarizeHttpError(resp.status, resp.body)}`);
    }

    let parsed: Record<string, unknown>;
    try {
      parsed = JSON.parse(resp.body) as Record<string, unknown>;
    } catch {
      throw new Error(`${this.profile.name} trả về JSON không hợp lệ.`);
    }

    const text =
      this.profile.apiMode === "responses"
        ? extractResponsesText(parsed)
        : extractChatCompletionText(parsed);

    if (!text.trim()) {
      throw new Error(`${this.profile.name} trả về phản hồi rỗng.`);
    }
    return {
      text,
      model: this.profile.model,
      usage: parseTokenUsage(parsed.usage),
    };
  }

  async stream(req: ModelRequest, onDelta: (delta: string) => void): Promise<ModelResponse> {
    if (!this.profile.streaming) {
      const res = await this.complete(req);
      onDelta(res.text);
      return res;
    }

    const runStream = async (includeUsageOption: boolean) => {
      const body = this.buildBody(req, true);
      if (!includeUsageOption) {
        delete body.stream_options;
      }
      let accumulated = "";
      let capturedUsage: TokenUsage | undefined;

      const resp = await this.transport.stream(
        {
          url: this.endpointUrl(),
          method: "POST",
          secretRef: this.profile.secretRef || undefined,
          body: JSON.stringify(body),
          timeoutSecs: 180,
        },
        (rawLine) => {
          const line = rawLine.trim();
          if (!line.startsWith("data:")) return;
          const payload = line.slice(5).trim();
          if (!payload || payload === "[DONE]") return;

          try {
            const evt = JSON.parse(payload) as Record<string, unknown>;
            if (this.profile.apiMode === "responses") {
              if (evt.type === "response.output_text.delta" && typeof evt.delta === "string") {
                accumulated += evt.delta;
                onDelta(evt.delta);
              } else if (evt.type === "response.completed" && evt.response && typeof evt.response === "object") {
                const u = parseTokenUsage((evt.response as Record<string, unknown>).usage);
                if (u) capturedUsage = u;
              }
            } else {
              const u = parseTokenUsage(evt.usage);
              if (u) capturedUsage = u;
              const choices = evt.choices;
              if (Array.isArray(choices) && choices.length > 0) {
                const delta = (choices[0] as Record<string, unknown>).delta as
                  | Record<string, unknown>
                  | undefined;
                if (typeof delta?.content === "string" && delta.content.length > 0) {
                  accumulated += delta.content;
                  onDelta(delta.content);
                }
              }
            }
          } catch {
            // ignore non-JSON keepalive lines
          }
        }
      );

      return { resp, accumulated, capturedUsage };
    };

    let attempt = await runStream(true);
    if (
      attempt.resp.status === 400 &&
      this.profile.apiMode === "chat_completions" &&
      /stream_options/i.test(attempt.resp.body)
    ) {
      attempt = await runStream(false);
    }

    if (attempt.resp.status >= 400) {
      throw new Error(
        `Lỗi stream ${this.profile.name}: ${summarizeHttpError(attempt.resp.status, attempt.resp.body)}`
      );
    }
    if (!attempt.accumulated.trim()) {
      throw new Error(`${this.profile.name} kết thúc stream nhưng không có nội dung trả về.`);
    }
    return {
      text: attempt.accumulated,
      model: this.profile.model,
      usage: attempt.capturedUsage,
    };
  }

  async testConnection(): Promise<{ ok: boolean; detail: string }> {
    const base = normalizeBaseUrl(this.profile.baseUrl);
    const modelsUrl = `${base}/models`;
    try {
      const resp = await this.transport.json({
        url: modelsUrl,
        method: "GET",
        secretRef: this.profile.secretRef || undefined,
        timeoutSecs: 15,
      });
      if (resp.status >= 200 && resp.status < 300) {
        return { ok: true, detail: `Kết nối thành công tới ${modelsUrl} (HTTP ${resp.status}).` };
      }
      return { ok: false, detail: summarizeHttpError(resp.status, resp.body) };
    } catch (err) {
      return { ok: false, detail: err instanceof Error ? err.message : String(err) };
    }
  }
}
