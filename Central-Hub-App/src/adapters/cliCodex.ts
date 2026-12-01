import type { ProviderProfile } from "../hub/types";
import { formatMessagesForCli, type CliTransport } from "./cliShared";
import type { ModelAdapter, ModelRequest, ModelResponse, TokenUsage } from "./types";

export class CodexCliAdapter implements ModelAdapter {
  readonly profile: ProviderProfile;
  private readonly transport: CliTransport;

  constructor(profile: ProviderProfile, transport: CliTransport) {
    this.profile = profile;
    this.transport = transport;
  }

  private mapUsage(raw?: {
    inputTokens: number;
    outputTokens: number;
    totalTokens: number;
    cachedTokens?: number | null;
  } | null): TokenUsage | undefined {
    if (!raw) return undefined;
    return {
      inputTokens: raw.inputTokens,
      outputTokens: raw.outputTokens,
      totalTokens: raw.totalTokens,
      ...(raw.cachedTokens && raw.cachedTokens > 0 ? { cachedTokens: raw.cachedTokens } : {}),
    };
  }

  async complete(req: ModelRequest): Promise<ModelResponse> {
    const res = await this.transport.codexTurn({
      model: this.profile.model.trim() || undefined,
      instructions: req.instructions,
      userText: formatMessagesForCli(req.messages),
      outputSchema: this.profile.supportsJsonMode && req.jsonMode ? req.jsonSchema : undefined,
      timeoutSecs: 180,
    });
    return {
      text: res.text,
      model: this.profile.model.trim() || "codex-default",
      usage: this.mapUsage(res.usage),
    };
  }

  async stream(req: ModelRequest, onDelta: (delta: string) => void): Promise<ModelResponse> {
    let emitted = false;
    const res = await this.transport.codexTurn(
      {
        model: this.profile.model.trim() || undefined,
        instructions: req.instructions,
        userText: formatMessagesForCli(req.messages),
        outputSchema: this.profile.supportsJsonMode && req.jsonMode ? req.jsonSchema : undefined,
        timeoutSecs: 240,
      },
      this.profile.streaming
        ? (delta) => {
            emitted = true;
            onDelta(delta);
          }
        : undefined
    );
    if (!emitted && res.text) {
      onDelta(res.text);
    }
    return {
      text: res.text,
      model: this.profile.model.trim() || "codex-default",
      usage: this.mapUsage(res.usage),
    };
  }

  async testConnection(): Promise<{ ok: boolean; detail: string }> {
    const res = await this.transport.checkTool("codex");
    if (res.available) {
      return {
        ok: true,
        detail: `Codex CLI sẵn sàng (${res.version}) tại ${res.path}. Dùng gói thuê bao cục bộ.`,
      };
    }
    return { ok: false, detail: res.error || "Không tìm thấy Codex CLI." };
  }
}
