import { clearMocks, mockIPC } from "@tauri-apps/api/mocks";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ExecutionError, UserCancelledError, type ModelAdapter, type ModelRequest, type ModelResponse, type TokenUsage } from "../../adapters/types";
import { OpenAICompatibleAdapter } from "../../adapters/openaiCompat";
import { runCentralHubTurn } from "../orchestrator";
import { TurnUsageCoverage } from "../usageCoverage";
import { applyTurnCancelledToSessions, applyTurnFailureToSessions, applyTurnSuccessToSessions } from "../chatInteraction";
import { createNewSession, normalizeChatSessions } from "../persistence";
import { cliCodexTurn, httpJsonRequest } from "../../bridge/tauriBridge";
import { createTauriAisTransport } from "../../ais/tauriAisTransport";
import type { AisTransport } from "../../ais/types";
import type { ProviderProfile, TurnTrace } from "../types";
import { createV22FixtureFiles, readerFromMap } from "./fixtures";

const profile: ProviderProfile = { id: "m61b", name: "M61B", kind: "openai-compatible",
  baseUrl: "https://example.invalid/v1", model: "fixture", apiMode: "responses", secretRef: "",
  supportsTemperature: false, supportsJsonMode: true, streaming: true };
const usage: TokenUsage = { inputTokens: 20, outputTokens: 10, totalTokens: 30, cachedTokens: 5 };
const answer = (text = "answer", known = true): ModelResponse => ({ text, model: "fixture", ...(known ? { usage } : {}) });
const route = (packages: string[] = []) => JSON.stringify({ hub: { evidence: { needed: false, requirements: [] } }, portions: [{ id: "P1", scope: "fixture",
  selected_packages: packages, evidence_requirement_ids: [], reason: "fixture" }] });
const url = "https://example.org/m61b";
const readFile = readerFromMap(createV22FixtureFiles());
function adapter(fn: (req: ModelRequest) => ModelResponse | Promise<ModelResponse>, kind = profile.kind): ModelAdapter {
  return { profile: { ...profile, kind }, complete: async (req) => fn(req), stream: async (req) => fn(req),
    testConnection: async () => ({ ok: true, detail: "fixture" }) };
}
const router = () => adapter((req) => answer(req.instructions.includes("Search Contract Classifier") ? "invalid JSON" : route()));
const main = () => adapter(() => answer());
const localSettings = { preferredMode: "local_pipeline" as const, preferredCliProfileId: null,
  fallbackLocalMode: "local_pipeline" as const, braveSecretRef: "test:m61b:inmemory" };
function transport(overrides: Partial<AisTransport> = {}): AisTransport {
  return { hasBraveKey: async () => true, readCache: async () => ({ status: "miss" }), writeCache: async () => {},
    braveSearch: async () => [{ title: "fixture", url, description: "discovery" }],
    fetchPage: async () => ({ finalUrl: url, status: 200, contentType: "text/html", body: "<article>fixture evidence</article>", truncated: false }),
    codexSearchTurn: async () => ({ text: JSON.stringify({ supported_findings: ["Fact [S1]"], material_inferences: [],
      sources: [{ index: 1, title: "fixture", url, read_level: "extracted_page" }], conflicts: [], decisive_gaps: [] }),
      usage, observedSearchQueries: ["fixture"], observedSearchUrls: [url], observedReadUrls: [url] }),
    claudeSearchTurn: async () => { throw new Error("unused"); }, ...overrides };
}
function localRouter(changeClock?: () => void) {
  return adapter((req) => {
    if (req.instructions.includes("Search Contract Classifier")) { changeClock?.(); return answer("invalid classifier JSON"); }
    if (req.instructions.includes("Rewrite the locked")) return answer('{"rewritten_query":"fixture"}');
    if (req.instructions.includes("Evidence Extractor")) return answer('{"supported_findings":["Fact [S1]"],"material_inferences":[],"conflicts":[],"decisive_gaps":[],"sufficient":true}');
    return answer(route());
  });
}
afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); });

describe("M6.1B usage truth", () => {
  it("all observed amounts make complete coverage; cached tokens do not change the rule", async () => {
    const result = await runCentralHubTurn({ readFile, history: [], userText: "fixture", routerAdapter: router(), mainAdapter: main() });
    expect(result.trace.usageCompleteness).toMatchObject({ router: "complete", main: "complete", total: "complete" });
    expect(result.trace.usageCompleteness?.ais).toBeUndefined();
    expect(result.trace.totalUsage).toEqual({ inputTokens: 40, outputTokens: 20, totalTokens: 60, cachedTokens: 10 });
  });

  it("deterministic authoring does not fabricate Router or AIS token coverage", async () => {
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/AT\nfixture", routerAdapter: router(), mainAdapter: main() });
    expect(result.trace.usageCompleteness).toEqual({ main: "complete", total: "complete" });
    expect(result.trace).not.toHaveProperty("aisElapsedMs");
  });

  it.each([true, false])("missing Main usage is partial/unknown depending on known Router usage (%s)", async (knownRouter) => {
    const result = await runCentralHubTurn({ readFile, history: [], userText: "fixture",
      routerAdapter: adapter(() => answer(route(), knownRouter)), mainAdapter: adapter(() => answer("answer", false)) });
    expect(result.trace.usageCompleteness?.main).toBe("unknown");
    expect(result.trace.usageCompleteness?.total).toBe(knownRouter ? "partial" : "unknown");
    expect(result.trace.totalUsage?.totalTokens).toBe(knownRouter ? 30 : undefined);
  });

  it("includes missing leaf-call usage in Router coverage", async () => {
    const result = await runCentralHubTurn({ readFile, history: [], userText: "fixture media", mainAdapter: main(),
      routerAdapter: adapter((req) => req.instructions.includes("package-local")
        ? answer('{"selected_leaf_ids":[],"reason":"fixture"}', false) : answer(route(["HUB-PKG-MEDIA"]))) });
    expect(result.trace.usageCompleteness?.router).toBe("partial");
  });

  it("counts retained invalid-classifier usage and every local AIS model call as complete", async () => {
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #",
      routerAdapter: localRouter(), mainAdapter: main(), aisSettings: localSettings, aisTransport: transport() });
    expect(result.trace.aisUsage?.totalTokens).toBe(90);
    expect(result.trace.usageCompleteness).toMatchObject({ ais: "complete", total: "complete" });
  });

  it.each([true, false])("Codex last-usage coverage stays partial even when amount exists (%s)", async (known) => {
    const native = transport();
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #",
      routerAdapter: router(), mainAdapter: main(), aisCliProfile: { ...profile, kind: "cli-codex" },
      aisTransport: transport({ codexSearchTurn: async (req) => ({ ...await native.codexSearchTurn(req), usage: known ? usage : undefined }) }) });
    expect(result.trace.usageCompleteness?.ais).toBe("partial");
    expect(result.trace.usageCompleteness?.total).toBe("partial");
  });

  it("a failed primary plus known fallback usage is partial, preserving the same turnId", async () => {
    const seen: string[] = [];
    const cli = adapter((req) => { seen.push(req.turnId!); throw new ExecutionError("execution_unknown", "429 quota timeout"); }, "cli-codex");
    const fallback = { ...adapter((req) => { seen.push(req.turnId!); return answer(); }),
      profile: { ...profile, id: "m61b-fallback" } };
    const result = await runCentralHubTurn({ readFile, history: [], userText: "fixture", routerAdapter: router(),
      mainAdapter: cli, fallbackApiAdapter: fallback });
    expect(result.trace.usageCompleteness?.main).toBe("partial");
    expect(result.trace.usageCompleteness?.total).toBe("partial");
    expect(seen).toEqual([result.trace.turnId, result.trace.turnId]);
  });

  it("proven pre-dispatch failure creates no unknown consumption", async () => {
    const coverage = new TurnUsageCoverage();
    await expect(coverage.observe("main", async () => { throw new ExecutionError("not_executed", "blocked"); })).rejects.toThrow();
    expect(coverage.value.main).toBeUndefined();
    expect(coverage.value.total).toBeUndefined();
  });

  it("Main cancelled after dispatch without usage is unknown, with a partial known total", async () => {
    let trace: TurnTrace | undefined;
    try { await runCentralHubTurn({ readFile, history: [], userText: "fixture", routerAdapter: router(),
      mainAdapter: adapter(() => { throw new UserCancelledError("execution_unknown"); }) });
    } catch (err) { trace = (err as UserCancelledError).partialTrace; }
    expect(trace?.usageCompleteness).toMatchObject({ router: "complete", main: "unknown", total: "partial" });
    expect(trace?.totalUsage?.totalTokens).toBe(30);
  });

  it.each(["router", "main"] as const)("keeps already-returned usage when Stop rejects late %s success", async (phase) => {
    const controller = new AbortController();
    const late = adapter(() => { controller.abort(); return answer(phase === "router" ? route() : "late answer"); });
    let trace: TurnTrace | undefined;
    try { await runCentralHubTurn({ readFile, history: [], userText: "fixture", signal: controller.signal,
      routerAdapter: phase === "router" ? late : router(), mainAdapter: phase === "main" ? late : main() });
    } catch (err) { trace = (err as UserCancelledError).partialTrace; }
    expect(trace?.executionState).toBe("execution_unknown");
    expect(trace?.usageCompleteness?.[phase]).toBe("complete");
    expect((phase === "router" ? trace?.routerUsage : trace?.mainUsage)?.totalTokens).toBe(30);
    expect(trace?.warnings).toContain("user_cancelled");
  });

  it("API usage missing output details is partial rather than silently complete", async () => {
    const api = new OpenAICompatibleAdapter(profile, { json: async () => ({ status: 200,
      body: JSON.stringify({ output_text: "answer", usage: { input_tokens: 20, total_tokens: 30 } }) }),
      stream: async () => { throw new Error("unused"); } });
    expect((await api.complete({ instructions: "fixture", messages: [] })).usageCompleteness).toBe("partial");
  });
});

describe("M6.1B persisted IDs and partial trace metadata", () => {
  it("two consecutive dispatches/retries get distinct UUIDs and success survives serialization", async () => {
    const run = () => runCentralHubTurn({ readFile, history: [], userText: "fixture", routerAdapter: router(), mainAdapter: main() });
    const first = await run(); const retry = await run();
    expect(first.trace.turnId).toMatch(/^[a-f0-9-]{36}$/);
    expect(first.trace.turnId).not.toBe(retry.trace.turnId);
    const session = createNewSession();
    const sessions = applyTurnSuccessToSessions({ sessions: [session], targetSessionId: session.id,
      userMsg: { id: "u", role: "user", content: "fixture", createdAt: session.createdAt },
      assistantAnswer: first.answer, trace: first.trace, wasManuallyRenamed: false });
    expect(normalizeChatSessions(JSON.parse(JSON.stringify(sessions))).sessions[0].messages[1].trace?.turnId).toBe(first.trace.turnId);
    const legacy = JSON.parse(JSON.stringify(sessions)); delete legacy[0].messages[1].trace.turnId;
    expect(normalizeChatSessions(legacy).sessions).toHaveLength(1);
  });

  it("failed Main persists the same turnId and coverage of completed AIS", async () => {
    const turnId = crypto.randomUUID();
    let trace: TurnTrace | undefined;
    try { await runCentralHubTurn({ readFile, turnId, history: [], userText: "/SEARCH fixture #",
      routerAdapter: localRouter(), aisTransport: transport(), aisSettings: localSettings,
      mainAdapter: adapter(() => { throw new ExecutionError("execution_unknown", "Main timeout"); }) });
    } catch (err) { trace = (err as ExecutionError).partialTrace; }
    expect(trace).toMatchObject({ turnId, usageCompleteness: { router: "complete", ais: "complete", main: "unknown", total: "partial" } });
    expect(trace?.aisElapsedMs).toBeGreaterThanOrEqual(0);
    const session = createNewSession();
    const sessions = applyTurnFailureToSessions({ sessions: [session], targetSessionId: session.id,
      sentPrompt: "fixture", errMsg: "timeout", executionState: "execution_unknown", partialTrace: trace });
    expect(normalizeChatSessions(JSON.parse(JSON.stringify(sessions))).sessions[0].messages[0].trace).toMatchObject({ turnId, usageCompleteness: trace!.usageCompleteness });
  });
});

describe("M6.1B host AIS duration", () => {
  it("omits duration for AIS not needed", async () => {
    const result = await runCentralHubTurn({ readFile, history: [], userText: "fixture", routerAdapter: router(), mainAdapter: main() });
    expect(result.trace.aisElapsedMs).toBeUndefined();
  });

  it("covers classifier and executor but stops before Main", async () => {
    let now = 100;
    vi.spyOn(performance, "now").mockImplementation(() => now);
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #",
      routerAdapter: localRouter(() => { now += 20; }), aisSettings: localSettings,
      aisTransport: transport({ fetchPage: async () => { now += 50; return transport().fetchPage(url); } }),
      mainAdapter: adapter(() => { now += 1000; return answer(); }) });
    expect(result.trace.aisElapsedMs).toBeGreaterThanOrEqual(70);
    expect(result.trace.aisElapsedMs).toBeLessThan(1000);
  });

  it("retains duration on AIS partial failure", async () => {
    const r = localRouter(); const complete = r.complete;
    r.complete = (req) => req.instructions.includes("Evidence Extractor")
      ? Promise.reject(new ExecutionError("execution_unknown", "extraction timeout")) : complete(req);
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #",
      routerAdapter: r, mainAdapter: main(), aisTransport: transport(), aisSettings: localSettings });
    expect(result.trace.ais.status).toBe("PARTIAL");
    expect(result.trace.aisElapsedMs).toBeGreaterThanOrEqual(0);
    expect(result.trace.usageCompleteness?.ais).toBe("partial");
  });

  it("AIS fallback duration includes both executor attempts", async () => {
    let now = 0;
    vi.spyOn(performance, "now").mockImplementation(() => now);
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #",
      routerAdapter: localRouter(), mainAdapter: main(), aisCliProfile: { ...profile, kind: "cli-codex" },
      aisTransport: transport({ codexSearchTurn: async () => { now += 30; throw new Error("429 quota exceeded"); },
        fetchPage: async () => { now += 70; return transport().fetchPage(url); } }) });
    expect(result.trace.aisElapsedMs).toBeGreaterThanOrEqual(100);
    expect(result.trace.usageCompleteness?.ais).toBe("partial");
  });

  it("Stop after AIS start retains ID/duration/coverage in persisted cancellation trace", async () => {
    const controller = new AbortController(); const turnId = crypto.randomUUID();
    let trace: TurnTrace | undefined;
    try { await runCentralHubTurn({ readFile, turnId, history: [], userText: "/SEARCH fixture #",
      routerAdapter: localRouter(), mainAdapter: main(), aisSettings: localSettings, signal: controller.signal,
      aisTransport: transport({ fetchPage: async () => { controller.abort(); throw new UserCancelledError("execution_unknown"); } }) });
    } catch (err) { trace = (err as UserCancelledError).partialTrace; }
    expect(trace?.turnId).toBe(turnId);
    expect(trace?.aisElapsedMs).toBeGreaterThanOrEqual(0);
    expect(trace?.usageCompleteness).toMatchObject({ router: "complete", ais: "complete", total: "complete" });
    expect(trace?.usageCompleteness?.main).toBeUndefined();
    const session = createNewSession();
    const sessions = applyTurnCancelledToSessions({ sessions: [session], targetSessionId: session.id,
      sentPrompt: "fixture", executionState: "execution_unknown", partialTrace: trace });
    expect(normalizeChatSessions(JSON.parse(JSON.stringify(sessions))).sessions[0].messages[0].trace?.turnId).toBe(turnId);
  });
});

describe("M6.1B existing native request-ID correlation", () => {
  it("correlates API, CLI and AIS fetch/search with one turn without reusing request IDs", async () => {
    vi.stubGlobal("window", {});
    const turnId = crypto.randomUUID(); const ids: string[] = [];
    try {
      mockIPC((cmd, args) => {
        const payload = args as { requestId?: string; streamId?: string };
        ids.push(payload.requestId ?? payload.streamId!);
        return cmd === "cli_codex_turn" ? { text: "fixture" } : { status: 200, body: "{}", finalUrl: url };
      });
      await httpJsonRequest({ turnId, url, method: "POST" });
      await cliCodexTurn({ turnId, instructions: "fixture", userText: "fixture" });
      const ais = createTauriAisTransport(turnId);
      await ais.fetchPage(url); await ais.braveSearch("fixture", 1, "test:m61b:inmemory");
      expect(ids).toHaveLength(4);
      expect(ids.every((id) => id.startsWith(`${turnId}:`))).toBe(true);
      expect(new Set(ids).size).toBe(4);
    } finally { clearMocks(); }
  });
});
