import { afterEach, describe, expect, it, vi } from "vitest";
import { ExecutionError, UserCancelledError, type ModelAdapter, type ModelRequest, type ModelResponse } from "../../adapters/types";
import { createAisBudgetScope } from "../../ais/timeBudget";
import type { AisTransport } from "../../ais/types";
import { runCentralHubTurn } from "../orchestrator";
import { DEFAULT_APP_SETTINGS, normalizeAppSettings, normalizeChatSessions } from "../persistence";
import { aggregateUsage, assertLocalBudget, budgetStatus, cycleStart, DEFAULT_LOCAL_BUDGET, EMPTY_LEDGER, parseUsageLedger, upsertUsage, usageRecordId, type UsageRecord } from "../usageLedger";
import type { ProviderProfile } from "../types";
import { createV22FixtureFiles, readerFromMap } from "./fixtures";
import { PRESETS } from "../../ui/providerPresets";

const p = { ...DEFAULT_APP_SETTINGS.profiles[0], id: "test:m62:profile", secretRef: "" };
const readFile = readerFromMap(createV22FixtureFiles());
const route = JSON.stringify({ hub: { evidence: { needed: false, requirements: [] } }, portions: [{ id: "P1", scope: "fixture", selected_packages: [], evidence_requirement_ids: [], reason: "fixture" }] });
const answer = (text = "answer", n = 10): ModelResponse => ({ text, model: "fixture", usage: { inputTokens: n, outputTokens: 0, totalTokens: n } });
const adapter = (fn: (r: ModelRequest) => ModelResponse | Promise<ModelResponse>, profile = p): ModelAdapter => ({
  profile, complete: async (r) => fn(r), stream: async (r) => fn(r), testConnection: async () => ({ ok: true, detail: "fixture" }),
});
const router = () => adapter((r) => answer(r.instructions.includes("Search Contract Classifier") ? "invalid" : route));
const settings = { preferredMode: "local_pipeline" as const, preferredCliProfileId: null,
  fallbackLocalMode: "local_pipeline" as const, braveSecretRef: `test:m62:${crypto.randomUUID()}:brave` };
const url = "https://example.org/m62";
function transport(overrides: Partial<AisTransport> = {}): AisTransport {
  return { hasBraveKey: async () => true, readCache: async () => ({ status: "miss" }), writeCache: async () => {},
    braveSearch: async () => [{ title: "fixture", url, description: "discovery" }],
    fetchPage: async () => ({ finalUrl: url, status: 200, contentType: "text/html", body: "<article>confirmed evidence</article>", truncated: false }),
    codexSearchTurn: async () => { throw new Error("unused"); }, claudeSearchTurn: async () => { throw new Error("unused"); }, ...overrides };
}
const record = (n?: number, completeness: UsageRecord["completeness"] = n === undefined ? "unknown" : "complete"): UsageRecord => ({
  id: usageRecordId("turn", "main", p.id), turnId: "turn", timestamp: new Date().toISOString(), profileId: p.id,
  executorKind: p.kind, phase: "main", completeness, ...(n !== undefined ? { usage: answer("", n).usage } : {}),
});
afterEach(() => { vi.useRealTimers(); vi.restoreAllMocks(); });

describe("M6.2 compatibility and templates", () => {
  it("defaults old settings to English and retains saved DeepSeek/custom profiles", () => {
    const old = { ...DEFAULT_APP_SETTINGS, uiLanguage: undefined, profiles: [
      { ...p, id: "deepseek", baseUrl: "https://api.deepseek.com/v1", model: "deepseek-chat" },
      { ...p, id: "custom", baseUrl: "https://custom.invalid/v1" }] };
    const loaded = normalizeAppSettings(old);
    expect(loaded.uiLanguage).toBe("en"); expect(loaded.profiles).toEqual(old.profiles);
    expect(normalizeAppSettings({ ...old, uiLanguage: "vi" }).uiLanguage).toBe("vi");
    expect(PRESETS).not.toHaveProperty("deepseek");
    expect(PRESETS.kimi).toMatchObject({ kind: "openai-compatible", model: "kimi-k3.1-pro", streaming: true });
    expect(PRESETS.gemini).toMatchObject({ kind: "openai-compatible", model: "gemini-4-hydrogen", streaming: true });
    expect(old.profiles[1].baseUrl).toBe("https://custom.invalid/v1");
    expect(normalizeChatSessions([{ id: "legacy", title: "unchanged", createdAt: new Date().toISOString(), updatedAt: new Date().toISOString(), messages: [] }]).sessions).toHaveLength(1);
  });
});

describe("M6.2 ledger and local budgets", () => {
  it("backup recovery never fabricates complete coverage or 100% remaining", () => {
    const recovered = parseUsageLedger(JSON.stringify({ ...EMPTY_LEDGER, incompleteBefore: new Date().toISOString() }));
    const profile = { ...p, localBudget: { ...DEFAULT_LOCAL_BUDGET, enabled: true, tokenBudget: 100, hardBlockEnabled: true } };
    expect(budgetStatus(profile, recovered)).toMatchObject({ completeness: "unknown", remaining: undefined, blocked: false });
    const next = upsertUsage(recovered, [record(30)]);
    expect(budgetStatus(profile, next)).toMatchObject({ completeness: "partial", remaining: 70 });
    expect(parseUsageLedger(JSON.stringify(next))).toEqual(next);
    const reset = { ...profile, localBudget: { ...profile.localBudget, cycle: "manual" as const, manualResetAt: new Date(Date.now() + 1000).toISOString() } };
    expect(budgetStatus(reset, next).completeness).toBe("complete");
  });
  it("dedupes reload/save retry and retains phase/profile accounting without text", async () => {
    let ledger = EMPTY_LEDGER;
    await runCentralHubTurn({ readFile, history: [], userText: "sensitive prompt", routerAdapter: router(), mainAdapter: adapter(() => answer("sensitive output", 20)),
      onUsageRecords: (rs) => { ledger = upsertUsage(ledger, rs); } });
    expect(ledger.records).toHaveLength(2); expect(aggregateUsage(ledger.records).knownUsed).toBe(30);
    const loaded = parseUsageLedger(JSON.stringify(ledger));
    expect(upsertUsage(loaded, loaded.records)).toEqual(loaded);
    expect(JSON.stringify(loaded)).not.toContain("sensitive");
    expect(parseUsageLedger(null)).toEqual(EMPTY_LEDGER);
    expect(() => parseUsageLedger('{"version":1,"records":[{}]}')).toThrow();
  });
  it("attributes failed CLI and fallback API to different profiles", async () => {
    let ledger = EMPTY_LEDGER;
    const cli = adapter(() => { throw new ExecutionError("execution_unknown", "quota exceeded 429"); }, { ...p, id: "cli", kind: "cli-codex" });
    await runCentralHubTurn({ readFile, history: [], userText: "fixture", routerAdapter: cli, mainAdapter: adapter(() => answer()),
      fallbackApiAdapter: router(), onUsageRecords: (rs) => { ledger = upsertUsage(ledger, rs); } });
    expect(ledger.records.find((r) => r.profileId === "cli")).toMatchObject({ phase: "router", completeness: "unknown" });
    expect(aggregateUsage(ledger.records).completeness).toBe("partial");
    expect(aggregateUsage(ledger.records).knownUsed).toBe(20);
  });
  it.each(["error", "cancel"])("retains Router known usage and unknown Main on %s", async (kind) => {
    let ledger = EMPTY_LEDGER;
    await expect(runCentralHubTurn({ readFile, history: [], userText: "fixture", routerAdapter: router(), mainAdapter: adapter(() => {
      throw kind === "cancel" ? new UserCancelledError("execution_unknown") : new ExecutionError("execution_unknown", "timeout");
    }), onUsageRecords: (rs) => { ledger = upsertUsage(ledger, rs); } })).rejects.toThrow();
    expect(aggregateUsage(ledger.records)).toMatchObject({ knownUsed: 10, completeness: "partial" });
    expect(ledger.records.find((r) => r.phase === "main")?.completeness).toBe("unknown");
  });
  it("warns at 20%, blocks only with opt-in and never invents unknown-only remaining", () => {
    const profile: ProviderProfile = { ...p, localBudget: { ...DEFAULT_LOCAL_BUDGET, enabled: true, tokenBudget: 100 } };
    const ledger = upsertUsage(EMPTY_LEDGER, [record(80)]);
    expect(budgetStatus(profile, ledger)).toMatchObject({ remaining: 20, warn: true, blocked: false });
    const hard = { ...profile, localBudget: { ...profile.localBudget!, hardBlockEnabled: true } };
    expect(() => assertLocalBudget(hard, ledger)).toThrow(/LOCAL_TOKEN_BUDGET/);
    expect(budgetStatus(hard, upsertUsage(EMPTY_LEDGER, [record()]))).toMatchObject({ remaining: undefined, remainingPercent: undefined, blocked: false, completeness: "unknown" });
    expect(budgetStatus(hard, upsertUsage(EMPTY_LEDGER, [record(80, "partial")]))).toMatchObject({ remaining: 20, completeness: "partial", blocked: true });
  });
  it("blocks Main before its adapter is called after Router uses the same budget", async () => {
    let ledger = EMPTY_LEDGER; const dispatch = vi.fn(() => answer());
    const profile = { ...p, localBudget: { ...DEFAULT_LOCAL_BUDGET, enabled: true, tokenBudget: 10, hardBlockEnabled: true } };
    await expect(runCentralHubTurn({ readFile, history: [], userText: "fixture", routerAdapter: adapter(() => answer(route), profile), mainAdapter: adapter(dispatch, profile),
      beforeDispatch: (profile) => assertLocalBudget(profile, ledger), onUsageRecords: (rs) => { ledger = upsertUsage(ledger, rs); } })).rejects.toMatchObject({ executionState: "not_executed" });
    expect(dispatch).not.toHaveBeenCalled(); expect(ledger.records).toHaveLength(1);
  });
  it("uses local daily/monthly boundaries and manual reset retains historical records", () => {
    const now = new Date(2026, 11, 3, 17, 15);
    expect(cycleStart({ ...DEFAULT_LOCAL_BUDGET, cycle: "daily" }, now)).toEqual(new Date(2026, 11, 3));
    expect(cycleStart(DEFAULT_LOCAL_BUDGET, now)).toEqual(new Date(2026, 11, 1));
    const ledger = upsertUsage(EMPTY_LEDGER, [record(80)]);
    const profile = { ...p, localBudget: { ...DEFAULT_LOCAL_BUDGET, cycle: "manual" as const, manualResetAt: new Date(Date.now() + 1000).toISOString() } };
    expect(budgetStatus(profile, ledger).knownUsed).toBe(0); expect(ledger.records).toHaveLength(1);
  });
});

describe("M6.2 scoped AIS time budget", () => {
  it("expires before classifier dispatch with no external AIS invocation", async () => {
    vi.useFakeTimers();
    const classify = vi.fn(() => answer("invalid"));
    const brave = vi.fn(async () => []);
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #",
      routerAdapter: adapter((req) => req.instructions.includes("Search Contract Classifier") ? classify() : answer(route)),
      mainAdapter: adapter(() => answer()), aisTransport: transport({ braveSearch: brave }),
      aisSettings: { ...settings, timeBudgetSecs: 1 },
      onPhase: (phase) => { if (phase === "ais_running") vi.advanceTimersByTime(1000); },
    });
    expect(classify).not.toHaveBeenCalled(); expect(brave).not.toHaveBeenCalled();
    expect(result.trace.ais.status).toBe("NOT_EXECUTED");
    expect(result.trace.warnings).toContain("ais_time_budget");
    expect(result.trace.usageCompleteness?.ais).toBeUndefined();
    expect(result.answer).toBe("answer"); expect(vi.getTimerCount()).toBe(0);
  });
  it("accepts AIS completed before the budget and removes its timer", async () => {
    vi.useFakeTimers(); const user = new AbortController();
    const r = adapter((req) => answer(req.instructions.includes("Search Contract Classifier") ? "invalid"
      : req.instructions.includes("Rewrite the locked") ? '{"rewritten_query":"fixture"}'
      : req.instructions.includes("Evidence Extractor") ? '{"supported_findings":["Fact [S1]"],"material_inferences":[],"conflicts":[],"decisive_gaps":[],"sufficient":true}' : route));
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #", signal: user.signal,
      routerAdapter: r, mainAdapter: adapter(() => answer()), aisTransport: transport(), aisSettings: { ...settings, timeBudgetSecs: 1 } });
    expect(result.trace.ais.status).toBe("EXECUTED"); expect(result.trace.ais.actualReads).toHaveLength(1);
    expect(result.trace.warnings).not.toContain("ais_time_budget"); expect(vi.getTimerCount()).toBe(0);
    vi.advanceTimersByTime(2000); expect(user.signal.aborted).toBe(false);
  });
  it("preserves a proven native pre-dispatch Stop without duplicating Main records", async () => {
    const user = new AbortController();
    try {
      await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #", routerAdapter: router(), mainAdapter: adapter(() => answer()), signal: user.signal,
        aisCliProfile: { ...p, kind: "cli-codex" }, aisTransport: transport({ codexSearchTurn: async () => {
          user.abort(); throw new UserCancelledError("not_executed");
        } }) });
      throw new Error("Expected cancellation");
    } catch (err) {
      expect(err).toBeInstanceOf(UserCancelledError);
      expect((err as UserCancelledError).executionState).toBe("not_executed");
      expect((err as UserCancelledError).partialTrace?.executionSteps?.filter((s) => s.phase === "main")).toHaveLength(1);
    }
  });
  it("cleans up timers and user listeners; user Stop dominates an expiry race", () => {
    vi.useFakeTimers(); const user = new AbortController();
    const scope = createAisBudgetScope(user.signal, 1); vi.advanceTimersByTime(1000);
    expect(scope.expired).toBe(true); expect(user.signal.aborted).toBe(false);
    user.abort(); expect(scope.expired).toBe(false); scope.dispose();
    const next = createAisBudgetScope(undefined, 1); next.dispose(); vi.advanceTimersByTime(1000);
    expect(next.signal.aborted).toBe(false); expect(vi.getTimerCount()).toBe(0);
  });
  it("expires classifier without cancelling Main and retains usage/timing", async () => {
    const user = new AbortController(); const activity: Array<number | null> = [];
    const r = adapter(async (req) => {
      if (!req.instructions.includes("Search Contract Classifier")) return answer(route);
      await new Promise<void>((resolve) => req.signal?.addEventListener("abort", () => resolve(), { once: true }));
      throw new UserCancelledError("execution_unknown");
    });
    const main = vi.fn(() => answer()); let ledger = EMPTY_LEDGER;
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #", routerAdapter: r, mainAdapter: adapter(main),
      aisSettings: { ...settings, timeBudgetSecs: 0.01 }, aisTransport: transport(), signal: user.signal,
      onAisActivity: (at) => activity.push(at), onUsageRecords: (rs) => { ledger = upsertUsage(ledger, rs); } });
    expect(main).toHaveBeenCalledOnce(); expect(user.signal.aborted).toBe(false);
    expect(result.trace.ais.status).toBe("PARTIAL"); expect(result.trace.warnings).toContain("ais_time_budget");
    expect(result.trace.warnings).not.toContain("user_cancelled");
    expect(result.trace.usageCompleteness?.ais).toBe("unknown");
    expect(result.trace.aisElapsedMs).toBeGreaterThan(0); expect(activity).toEqual([expect.any(Number), null]);
    expect(aggregateUsage(ledger.records).completeness).toBe("partial");
  });
  it("retains a completed READ, unknown active READ and continues Main after expiry", async () => {
    const main = vi.fn((_req: ModelRequest) => answer()); let calls = 0;
    const r = adapter((req) => answer(req.instructions.includes("Search Contract Classifier") ? "invalid"
      : req.instructions.includes("Rewrite the locked") ? '{"rewritten_query":"fixture"}' : route));
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #", routerAdapter: r, mainAdapter: adapter(main),
      aisSettings: { ...settings, timeBudgetSecs: 0.03 }, aisTransport: transport({
        braveSearch: async () => [{ title: "one", url, description: "one" }, { title: "two", url: url + "/two", description: "two" }],
        fetchPage: async (target, _maxBytes, signal) => {
          if (++calls === 1) return transport().fetchPage(target);
          await new Promise<void>((resolve) => signal?.addEventListener("abort", () => resolve(), { once: true }));
          throw new UserCancelledError("execution_unknown");
        },
      }) });
    expect(result.trace.ais.actualReads).toHaveLength(1);
    expect(result.trace.ais.actionsPerformed).toEqual(expect.arrayContaining([expect.objectContaining({ action: "READ", status: "EXECUTED" }), expect.objectContaining({ action: "READ", status: "UNKNOWN" })]));
    expect(JSON.stringify(result.trace.ais)).not.toContain("user_cancelled");
    expect(main).toHaveBeenCalledOnce();
    expect(main.mock.calls[0][0].instructions).toContain("ais_time_budget");
  });
  it("user Stop still cancels the whole turn and disposes the AIS scope", async () => {
    const user = new AbortController(); const main = vi.fn(() => answer()); const activity: Array<number | null> = [];
    const r = adapter((req) => {
      if (req.instructions.includes("Search Contract Classifier")) { user.abort(); throw new UserCancelledError("execution_unknown"); }
      return answer(route);
    });
    await expect(runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #", routerAdapter: r, mainAdapter: adapter(main), signal: user.signal,
      aisSettings: { ...settings, timeBudgetSecs: 1 }, aisTransport: transport(), onAisActivity: (at) => activity.push(at) })).rejects.toBeInstanceOf(UserCancelledError);
    expect(main).not.toHaveBeenCalled(); expect(activity.at(-1)).toBe(null);
  });
});
