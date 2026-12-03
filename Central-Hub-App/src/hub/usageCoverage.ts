import {
  classifyExecutionError,
  type ModelAdapter,
  type TokenUsage,
  type UsageCompleteness,
  type UsageCoverage,
} from "../adapters/types";

type Phase = "router" | "ais" | "main";

// Per-turn receipts: coverage never infers missing amounts. Retain returned usage even
// when Stop subsequently prevents the terminal result from being accepted as success.
export class TurnUsageCoverage {
  private attempts: Record<Phase, Array<{ known: boolean; complete: boolean; usage?: TokenUsage }>> = {
    router: [], ais: [], main: [],
  };

  async observe<T extends { usage?: (Pick<TokenUsage, "inputTokens" | "outputTokens" | "totalTokens"> & { cachedTokens?: number | null }) | null; usageCompleteness?: UsageCompleteness }>(
    phase: Phase, call: () => Promise<T>, codex = false
  ): Promise<T> {
    try {
      const result = await call();
      const u = result.usage;
      const known = !!u && [u.inputTokens, u.outputTokens, u.totalTokens]
        .every((n) => Number.isFinite(n) && n >= 0);
      this.attempts[phase].push({
        known,
        complete: known && !codex && (result.usageCompleteness ?? "complete") === "complete",
        ...(known && u ? { usage: { inputTokens: u.inputTokens, outputTokens: u.outputTokens,
          totalTokens: u.totalTokens, ...(u.cachedTokens ? { cachedTokens: u.cachedTokens } : {}) } } : {}),
      });
      return result;
    } catch (err) {
      // A proven pre-dispatch rejection contributes no token-consuming attempt.
      if (classifyExecutionError(err) !== "not_executed") {
        this.attempts[phase].push({ known: false, complete: false });
      }
      throw err;
    }
  }

  knownUsage(phase: Phase): TokenUsage | undefined {
    const items = this.attempts[phase].flatMap((attempt) => attempt.usage ? [attempt.usage] : []);
    if (items.length === 0) return undefined;
    const sum: TokenUsage = { inputTokens: 0, outputTokens: 0, totalTokens: 0 };
    for (const u of items) {
      sum.inputTokens += u.inputTokens; sum.outputTokens += u.outputTokens; sum.totalTokens += u.totalTokens;
      if (u.cachedTokens) sum.cachedTokens = (sum.cachedTokens ?? 0) + u.cachedTokens;
    }
    return sum;
  }

  adapter(adapter: ModelAdapter, phase: Phase, turnId: string): ModelAdapter {
    return {
      profile: adapter.profile, capabilities: adapter.capabilities,
      complete: (req) => this.observe(phase, () => adapter.complete({ ...req, turnId }), adapter.profile.kind === "cli-codex"),
      stream: (req, onDelta) => this.observe(phase, () => adapter.stream({ ...req, turnId }, onDelta), adapter.profile.kind === "cli-codex"),
      testConnection: () => adapter.testConnection(),
    };
  }

  get value(): UsageCoverage {
    const classify = (items: Array<{ known: boolean; complete: boolean }>): UsageCompleteness | undefined =>
      items.length === 0 ? undefined : items.every((a) => a.complete) ? "complete"
        : items.some((a) => a.known) ? "partial" : "unknown";
    return Object.fromEntries(Object.entries({
      router: classify(this.attempts.router), ais: classify(this.attempts.ais),
      main: classify(this.attempts.main), total: classify(Object.values(this.attempts).flat()),
    }).filter(([, value]) => value !== undefined)) as UsageCoverage;
  }
}
