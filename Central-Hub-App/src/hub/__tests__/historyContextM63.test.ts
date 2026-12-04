import { readFile as readText } from "node:fs/promises";
import { describe, expect, it, vi } from "vitest";
import type { AisTransport } from "../../ais/types";
import { ExecutionError, UserCancelledError, type ModelAdapter, type ModelRequest, type ModelResponse } from "../../adapters/types";
import { applyTurnFailureToSessions, applyTurnSuccessToSessions } from "../chatInteraction";
import { canStartNewHistoryContext, eligibleHistory, INVALID_HISTORY_BOUNDARY_WARNING, resolveMainHistory, startNewHistoryContext, useFullHistory } from "../historyContext";
import { runCentralHubTurn, type RunTurnInput } from "../orchestrator";
import { createNewSession, DEFAULT_APP_SETTINGS, exportSessionsToJson, normalizeChatSessions, parseAndMergeImportedSessions } from "../persistence";
import type { ChatSession } from "../types";
import { assertLocalBudget, DEFAULT_LOCAL_BUDGET, EMPTY_LEDGER, upsertUsage } from "../usageLedger";
import { createV22FixtureFiles, readerFromMap } from "./fixtures";

const p = { ...DEFAULT_APP_SETTINGS.profiles[0], id: "test:m63", secretRef: "" };
const route = JSON.stringify({ hub: { evidence: { needed: false, requirements: [] } }, portions: [{ id: "P1", scope: "fixture", selected_packages: [], evidence_requirement_ids: [], reason: "fixture" }] });
const response = (text: string): ModelResponse => ({ text, model: "fixture", usage: { inputTokens: 10, outputTokens: 2, totalTokens: 12, cachedTokens: 3 } });
const adapter = (fn: (req: ModelRequest) => ModelResponse | Promise<ModelResponse>, profile = p): ModelAdapter => ({
  profile, complete: async (req) => fn(req), stream: async (req, delta) => { const result = await fn(req); delta(result.text); return result; },
  testConnection: async () => ({ ok: true, detail: "fixture" }),
});
function session(n = 30, kind = "F1"): ChatSession {
  const result = createNewSession();
  for (let i = 1; i <= n; i++) {
    const fact = kind === "F1" && i === 1 ? "code=ORBIT-17" : kind === "F4" && i === 1 ? "code=ALPHA-3"
      : kind === "F4" && i === 5 ? "code=BETA-9" : kind === "F7" && i === 1 ? "base=40"
      : kind === "F7" && i === 5 ? "adjustment=2" : "neutral";
    result.messages.push({ id: `u${i}`, role: "user", content: `[T${i}] ${fact}`.padEnd(700, "."), createdAt: result.createdAt },
      { id: `a${i}`, role: "assistant", content: `[T${i}] acknowledged`.padEnd(718, "."), createdAt: result.createdAt });
  }
  return result;
}
function boundaryAfter(s: ChatSession, turn: number): ChatSession {
  const prefix = startNewHistoryContext({ ...s, messages: s.messages.slice(0, turn * 2) });
  return { ...prefix, messages: s.messages };
}
function evaluate(req: ModelRequest, kind: string) {
  const text = req.messages.slice(0, -1).map((m) => m.content).join("\n");
  if (kind === "F7") {
    const base = text.match(/base=(\d+)/)?.[1];
    return base ? String(Number(base) + Number(text.match(/adjustment=(\d+)/)?.[1] ?? 0)) : "MISSING_CONTEXT";
  }
  return [...text.matchAll(/code=([A-Z0-9-]+)/g)].at(-1)?.[1] ?? "MISSING_CONTEXT";
}
async function run(s: ChatSession, options: Partial<RunTurnInput> = {}, kind = "F1") {
  const calls: ModelRequest[] = [], router: ModelRequest[] = [];
  const result = await runCentralHubTurn({ readFile: readerFromMap(createV22FixtureFiles()), history: eligibleHistory(s.messages), historyContext: s,
    userText: "Current question", routerAdapter: adapter((r) => { router.push(r); return response(route); }),
    mainAdapter: adapter((r) => { calls.push(r); return response(evaluate(r, kind)); }), ...options });
  return { ...result, calls, router };
}

describe("M6.3B3 session boundary selection and storage", () => {
  it("defaults legacy/new sessions to full without writing default metadata", () => {
    const s = session(); const old = normalizeChatSessions(JSON.parse(JSON.stringify([s]))).sessions[0];
    for (const value of [old, createNewSession()]) {
      expect(value).not.toHaveProperty("historyContextMode"); expect(value).not.toHaveProperty("contextBoundaryAfterMessageId");
      expect(resolveMainHistory(eligibleHistory(value.messages), value).mode).toBe("full");
    }
  });
  it("starts at the eligible completed end, moves one anchor, and restores full without changing messages", () => {
    const s = session(16); const first = boundaryAfter(s, 10); const second = startNewHistoryContext({ ...first, messages: s.messages.slice(0, 30) });
    expect(first.contextBoundaryAfterMessageId).toBe("a10"); expect(second.contextBoundaryAfterMessageId).toBe("a15");
    const moved = { ...second, messages: s.messages };
    expect(resolveMainHistory(eligibleHistory(moved.messages), moved).history.map((m) => m.id)).toEqual(["u16", "a16"]);
    const restored = useFullHistory(moved); expect(restored.messages).toBe(s.messages);
    expect(restored).not.toHaveProperty("contextBoundaryAfterMessageId"); expect(resolveMainHistory(eligibleHistory(restored.messages), restored).history).toHaveLength(32);
    expect(canStartNewHistoryContext([])).toBe(false);
  });
  it("uses the existing error exclusion for setting and executing boundaries", () => {
    const s = session(2); const failed = applyTurnFailureToSessions({ sessions: [s], targetSessionId: s.id, sentPrompt: "failed prompt", errMsg: "ERROR_ONLY", executionState: "execution_unknown" })[0];
    const bounded = startNewHistoryContext(failed); expect(bounded.contextBoundaryAfterMessageId).toBe("a2");
    expect(bounded.messages).toBe(failed.messages); expect(eligibleHistory(bounded.messages)).toHaveLength(4);
    expect(resolveMainHistory(eligibleHistory(bounded.messages), bounded).history).toEqual([]);
  });
  it.each([
    { historyContextMode: "boundary", contextBoundaryAfterMessageId: "missing" },
    { historyContextMode: "boundary", contextBoundaryAfterMessageId: "u1" },
    { historyContextMode: "boundary", contextBoundaryAfterMessageId: 123 },
    { historyContextMode: "boundary" },
    { historyContextMode: "wrong", contextBoundaryAfterMessageId: "a1" },
    { contextBoundaryAfterMessageId: "a1" },
  ])("retains corrupt metadata and falls back to full: %j", async (metadata) => {
    const s = { ...session(2), ...metadata };
    const loaded = normalizeChatSessions(JSON.parse(JSON.stringify([s]))).sessions[0];
    expect(loaded).toMatchObject(metadata);
    const before = JSON.stringify(loaded); const r = await run(loaded);
    expect(r.calls[0].messages).toHaveLength(5); expect(r.trace.historyContextMode).toBe("full");
    expect(r.trace.warnings).toContain(INVALID_HISTORY_BOUNDARY_WARNING); expect(JSON.stringify(loaded)).toBe(before);
  });
  it("rejects ambiguous IDs and incomplete pairs without silently dropping history", () => {
    const s = boundaryAfter(session(2), 1); const history = eligibleHistory(s.messages);
    for (const bad of [[...history, { id: "u3", role: "user" as const, content: "incomplete" }],
      history.map((m, i) => i === 3 ? { ...m, id: "a1" } : m), history.map((m) => ({ ...m, id: undefined }))]) {
      const result = resolveMainHistory(bad, s); expect(result.mode).toBe("full"); expect(result.history).toBe(bad);
      expect(result.warning).toBe(INVALID_HISTORY_BOUNDARY_WARNING);
    }
    expect(startNewHistoryContext({ ...s, messages: s.messages.slice(0, 3) }).contextBoundaryAfterMessageId).toBe("a1");
  });
  it("round-trips boundary/full through session persistence and backup import while isolating sessions", async () => {
    const a = boundaryAfter(session(), 20), b = { ...session(2), id: "session-b" };
    const exported = exportSessionsToJson([a, b]);
    const loaded = parseAndMergeImportedSessions([], exported).sessions;
    const loadedA = loaded.find((s) => s.id === a.id)!, loadedB = loaded.find((s) => s.id === b.id)!;
    expect((await run(loadedA)).trace.historyMessageCount).toBe(20); expect((await run(loadedB)).trace.historyMessageCount).toBe(4);
    const restored = normalizeChatSessions(JSON.parse(JSON.stringify([useFullHistory(loadedA)]))).sessions[0];
    expect((await run(restored)).trace.historyMessageCount).toBe(60);
  });
});

describe("M6.3B3 production execution regressions", () => {
  it.each([["F1", "ORBIT-17"], ["F4", "BETA-9"], ["F7", "42"]])("preserves %s FULL, excludes dependencies at boundary, restores FULL", async (kind, expected) => {
    const s = session(30, kind); const bounded = boundaryAfter(s, 20);
    const full = await run(s, {}, kind), boundary = await run(bounded, {}, kind), restored = await run(useFullHistory(bounded), {}, kind);
    expect(full.answer).toBe(expected); expect(restored.answer).toBe(expected); expect(boundary.answer).toBe("MISSING_CONTEXT");
    expect(boundary.calls[0].instructions).toBe(full.calls[0].instructions); expect(restored.calls[0].messages).toEqual(full.calls[0].messages);
    expect(boundary.router[0].instructions).toBe(full.router[0].instructions);
    expect(full.router[0].messages).toEqual(full.calls[0].messages);
    expect(boundary.router[0].messages).toEqual(boundary.calls[0].messages);
    expect(restored.router[0].messages).toEqual(restored.calls[0].messages);
    expect(full.trace).toMatchObject({ historyContextMode: "full", historyMessageCount: 60, historyPayloadBytes: 42540 });
    expect(boundary.trace).toMatchObject({ historyContextMode: "boundary", historyMessageCount: 20, historyPayloadBytes: 14180 });
    expect(boundary.calls[0].messages).toEqual([...eligibleHistory(s.messages).slice(40), { role: "user", content: "Current question" }]);
    expect(JSON.stringify(boundary.calls[0].messages)).not.toMatch(/ORBIT-17|ALPHA-3|BETA-9|base=40|adjustment=2/);
  });
  it("measures exact Main payload reduction using current real Hub sources", async () => {
    const s = session(); const readFile = (rel: string) => readText(new URL(`../../../../Central Hub/${rel}`, import.meta.url), "utf8");
    const full = await run(s, { readFile }), boundary = await run(boundaryAfter(s, 20), { readFile });
    const bytes = (r: ModelRequest) => new TextEncoder().encode(r.instructions + r.messages.map((m) => m.content).join("")).byteLength;
    expect(bytes(full.calls[0]) - bytes(boundary.calls[0])).toBe(28360);
    console.log(`M63B3_PAYLOAD FULL=${bytes(full.calls[0])} BOUNDARY=${bytes(boundary.calls[0])} EXCLUDED=28360 HISTORY_MESSAGES=60/20`);
  });
  it.each(["/AT", "/AT P1", "/AT P2"])("preserves %s authoring history semantics without applying or mutating boundary", async (form) => {
    const s = boundaryAfter(session(), 20), before = JSON.stringify(s);
    const current = { role: "user", content: `${form}\nConstruct a prompt.` };
    const r = await run(s, { userText: current.content });
    expect(r.router).toHaveLength(0); expect(r.calls[0].messages).toEqual([...(form === "/AT" ? [] : eligibleHistory(s.messages)), current]);
    expect(r.trace).toMatchObject({ historyMessageCount: form === "/AT" ? 0 : 60, historyPayloadBytes: form === "/AT" ? 0 : 42540 });
    expect(r.trace.historyContextMode).toBeUndefined();
    expect(JSON.stringify(s)).toBe(before);
  });
  it("retry retains active policy, excludes error notices and uses a new turnId", async () => {
    const s = boundaryAfter(session(), 20); let partial;
    try { await run(s, { mainAdapter: adapter(() => { throw new ExecutionError("execution_unknown", "timeout"); }) }); }
    catch (error) { partial = (error as ExecutionError).partialTrace; }
    expect(partial).toMatchObject({ historyContextMode: "boundary", historyMessageCount: 20 });
    const failed = applyTurnFailureToSessions({ sessions: [s], targetSessionId: s.id, sentPrompt: "Current question", errMsg: "ERROR_ONLY", executionState: "execution_unknown", partialTrace: partial })[0];
    const retry = await run(failed); expect(retry.trace.turnId).not.toBe(partial?.turnId);
    expect(retry.trace.historyMessageCount).toBe(20); expect(JSON.stringify(retry.calls[0].messages)).not.toContain("ERROR_ONLY");
    expect(failed.contextBoundaryAfterMessageId).toBe("a20");
  });
  it("Main fallback reuses the same selected request and keeps ledger receipts separate", async () => {
    const seen: ModelRequest[] = []; let ledger = EMPTY_LEDGER;
    const fail = adapter((r) => { seen.push(r); throw new ExecutionError("execution_unknown", "quota exceeded 429"); }, { ...p, kind: "cli-codex", id: "test:m63:cli" });
    const fallback = adapter((r) => { seen.push(r); return response("fallback"); });
    const r = await run(boundaryAfter(session(), 20), { mainAdapter: fail, fallbackApiAdapter: fallback,
      onUsageRecords: (rs) => { ledger = upsertUsage(ledger, rs); } });
    expect(seen).toHaveLength(2); expect(seen[0]).toEqual(seen[1]); expect(r.trace.historyContextMode).toBe("boundary");
    expect(ledger.records).toHaveLength(3); expect(new Set(ledger.records.map((r) => r.id)).size).toBe(3);
    expect(r.trace.usageCompleteness?.total).toBe("partial");
  });
  it("Stop preserves partial trace and boundary without accepting a late result", async () => {
    const s = boundaryAfter(session(), 20), before = JSON.stringify(s), controller = new AbortController();
    await expect(run(s, { signal: controller.signal, mainAdapter: adapter(() => { controller.abort(); return response("LATE"); }) }))
      .rejects.toMatchObject({ partialTrace: { historyContextMode: "boundary", historyMessageCount: 20, warnings: ["user_cancelled"] } });
    expect(JSON.stringify(s)).toBe(before);
  });
  it("hard budget blocks before Main dispatch, preserves boundary and does not claim history was sent", async () => {
    const s = boundaryAfter(session(), 20), before = JSON.stringify(s); let calls = 0, ledger = EMPTY_LEDGER;
    const budgetProfile = { ...p, localBudget: { ...DEFAULT_LOCAL_BUDGET, enabled: true, tokenBudget: 12, hardBlockEnabled: true } };
    let failure: ExecutionError | undefined;
    try { await run(s, { routerAdapter: adapter(() => response(route), budgetProfile), mainAdapter: adapter(() => { calls++; return response("unused"); }, budgetProfile),
      onUsageRecords: (rs) => { ledger = upsertUsage(ledger, rs); }, beforeDispatch: (profile) => assertLocalBudget(profile, ledger) }); }
    catch (error) { failure = error as ExecutionError; }
    expect(failure?.executionState).toBe("not_executed"); expect(failure?.partialTrace).toBeDefined();
    expect(failure!.partialTrace).not.toHaveProperty("historyContextMode"); expect(failure!.partialTrace).not.toHaveProperty("historyMessageCount");
    expect(calls).toBe(0); expect(ledger.records).toHaveLength(1); expect(JSON.stringify(s)).toBe(before);
  });
  it("successful storage retains full conversation, old trace and active boundary", async () => {
    const s = boundaryAfter(session(), 20); const r = await run(s);
    const saved = applyTurnSuccessToSessions({ sessions: [s], targetSessionId: s.id,
      userMsg: { id: "u31", role: "user", content: "Current question", createdAt: s.updatedAt }, assistantAnswer: r.answer, trace: r.trace, wasManuallyRenamed: true })[0];
    expect(saved.messages).toHaveLength(62); expect(saved.messages.slice(0, 60)).toEqual(s.messages);
    expect(saved.contextBoundaryAfterMessageId).toBe("a20"); expect(saved.messages[61].trace).toBe(r.trace);
    expect(normalizeChatSessions(JSON.parse(JSON.stringify([saved]))).sessions[0].messages[61].trace).toEqual(r.trace);
  });
  it.each([false, true])("AIS keeps normal/expired evidence and continues Main under the same boundary (expired=%s)", async (expire) => {
    vi.useFakeTimers();
    try {
      const url = "https://example.org/m63";
      const transport: AisTransport = { hasBraveKey: async () => true, readCache: async () => ({ status: "miss" }), writeCache: async () => {},
        braveSearch: async () => [{ title: "fixture", url, description: "discovery" }],
        fetchPage: async () => ({ finalUrl: url, status: 200, contentType: "text/html", body: "<article>Fixture fact.</article>", truncated: false }),
        codexSearchTurn: async () => { throw new Error("unused"); }, claudeSearchTurn: async () => { throw new Error("unused"); } };
      const r = await run(boundaryAfter(session(), 20), { userText: "/SEARCH fixture #", aisTransport: transport,
        aisSettings: { preferredMode: "local_pipeline", preferredCliProfileId: null, fallbackLocalMode: "local_pipeline", braveSecretRef: "test:m63:brave", timeBudgetSecs: 1 },
        routerAdapter: adapter((req) => {
          if (req.instructions.includes("Search Contract Classifier")) return response("invalid");
          if (req.instructions.includes("Rewrite the locked")) return response('{"rewritten_query":"fixture"}');
          if (req.instructions.includes("Evidence Extractor")) {
            // Match the native transport: an aborted request rejects rather
            // than returning a successful response after cancellation.
            if (expire) { vi.advanceTimersByTime(1001); throw new UserCancelledError("execution_unknown"); }
            return response('{"supported_findings":["Fixture fact [S1]"],"material_inferences":[],"conflicts":[],"decisive_gaps":[],"sufficient":true}');
          }
          return response(route);
        }) });
      expect(r.trace.historyContextMode).toBe("boundary"); expect(r.calls[0].messages).toHaveLength(21);
      expect(r.trace.ais.status).toBe(expire ? "PARTIAL" : "EXECUTED"); expect(r.trace.ais.actualReads).toHaveLength(1);
      expect(r.trace.aisElapsedMs).toBeDefined(); expect(r.trace.warnings.includes("ais_time_budget")).toBe(expire);
      expect(r.trace.usageCompleteness?.total).toBe(expire ? "partial" : "complete"); expect(vi.getTimerCount()).toBe(0);
    } finally { vi.useRealTimers(); }
  });
});
