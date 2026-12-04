import { clearMocks, mockIPC } from "@tauri-apps/api/mocks";
import { describe, expect, it, vi } from "vitest";
import {
  ExecutionError,
  type ModelAdapter,
  type ModelRequest,
  type ModelResponse,
  type TokenUsage,
} from "../../adapters/types";
import { buildAisSearchContract, createMinimalAisContract } from "../../ais/contract";
import { runCliNativeAis, runLocalPipelineAis, runLocalToolLoopAis } from "../../ais/aisEngine";
import type { AisTransport, PartialAisEvidence } from "../../ais/types";
import { applyTurnFailureToSessions } from "../chatInteraction";
import { saveSessions } from "../../bridge/tauriBridge";
import { runCentralHubTurn } from "../orchestrator";
import { createNewSession, DEFAULT_APP_SETTINGS, normalizeChatSessions, PersistenceSaveTracker } from "../persistence";
import type { ProviderProfile, TurnTrace } from "../types";
import { createV22FixtureFiles, readerFromMap } from "./fixtures";

const profile: ProviderProfile = {
  id: "m61-fixture", name: "M6.1 fixture", kind: "openai-compatible",
  baseUrl: "https://example.invalid/v1", model: "fixture", apiMode: "responses",
  secretRef: "", supportsTemperature: false, supportsJsonMode: true, streaming: true,
};
const usage = (n: number): TokenUsage => ({ inputTokens: n, outputTokens: 0, totalTokens: n });
const response = (text: string, n?: number): ModelResponse => ({
  text, model: "fixture", ...(n === undefined ? {} : { usage: usage(n) }),
});
const route = JSON.stringify({ hub: { evidence: { needed: false, requirements: [] } }, portions: [{
  id: "P1", scope: "fixture", selected_packages: ["HUB-PKG-TECHNICAL"],
  evidence_requirement_ids: [], reason: "fixture",
}] });
const url = "https://example.org/fixture";
const readFile = readerFromMap(createV22FixtureFiles());

function adapter(
  complete: (req: ModelRequest) => ModelResponse | Promise<ModelResponse>,
  selectedProfile = profile
): ModelAdapter {
  return {
    profile: selectedProfile, complete: async (req) => complete(req),
    stream: async () => response("fixture answer", 90),
    testConnection: async () => ({ ok: true, detail: "fixture" }),
  };
}

function transport(overrides: Partial<AisTransport> = {}): AisTransport {
  return {
    hasBraveKey: async () => true,
    readCache: async () => ({ status: "miss" }), writeCache: async () => {},
    braveSearch: async () => [{ title: "fixture", url, description: "discovery only" }],
    fetchPage: async () => ({ finalUrl: url, status: 200, contentType: "text/html",
      body: "<article>Host-read fixture evidence.</article>", truncated: false }),
    codexSearchTurn: async () => ({
      text: JSON.stringify({ supported_findings: ["Confirmed [S1]"], material_inferences: [],
        sources: [{ index: 1, title: "fixture", url, read_level: "extracted_page" }],
        conflicts: [], decisive_gaps: [] }),
      usage: usage(40), webSearchQueries: ["fixture"], observedSearchQueries: ["fixture"],
      observedSearchUrls: [url], observedReadUrls: [url],
    }),
    claudeSearchTurn: async () => { throw new Error("unused fixture"); },
    ...overrides,
  };
}

function classifierAndRouter(req: ModelRequest): ModelResponse {
  return req.instructions.includes("Search Contract Classifier")
    ? response("invalid JSON", 70) : response(route, 30);
}

const localSettings = { preferredMode: "local_pipeline" as const, preferredCliProfileId: null,
  fallbackLocalMode: "local_pipeline" as const, braveSecretRef: "test:m61:inmemory" };

describe("M6.1A BUG-1 — observed classifier usage survives semantic failure", () => {
  it("keeps minimal contract fallback and all four completed phase usages (230 total)", async () => {
    const router = adapter(classifierAndRouter);
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #",
      routerAdapter: router, mainAdapter: adapter(classifierAndRouter), aisTransport: transport(),
      aisCliProfile: { ...profile, kind: "cli-codex" },
    });
    expect(result.trace.ais.contract?.question.target).toBe("fixture");
    expect(result.trace.ais.contract?.delegatedOperation).toBe("UNKNOWN");
    expect(result.trace.routerUsage?.totalTokens).toBe(30);
    expect(result.trace.aisUsage?.totalTokens).toBe(110);
    expect(result.trace.mainUsage?.totalTokens).toBe(90);
    expect(result.trace.totalUsage?.totalTokens).toBe(230);
  });

  it("does not invent usage when an invalid classifier response has none", async () => {
    const result = await buildAisSearchContract({ classifierAdapter: adapter(() => response("invalid")),
      userText: "fixture", delegatedQuestion: "fixture", requestedSpans: [], semanticScope: "fixture" });
    expect(result.usage).toBeUndefined();
  });
});

describe("M6.1A BUG-2 — completed AIS work survives a later error", () => {
  it.each(["timeout", "invalid JSON"])("retains host READ, SEARCH and observed usage after extraction %s", async (failure) => {
    const router = adapter((req) => {
      if (req.instructions.includes("Evidence Extractor")) {
        if (failure === "timeout") throw new ExecutionError("execution_unknown", "fixture extraction timeout");
        return response("invalid extraction JSON", 11);
      }
      if (req.instructions.includes("Rewrite the locked")) return response('{"rewritten_query":"fixture"}', 5);
      return classifierAndRouter(req);
    });
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #",
      routerAdapter: router, mainAdapter: adapter(classifierAndRouter),
      aisSettings: localSettings, aisTransport: transport() });
    const packet = result.trace.ais;
    expect(packet.status).toBe("PARTIAL");
    expect(packet.queries).toEqual(["fixture"]);
    expect(packet.actualReads).toEqual([expect.objectContaining({ url, readLevel: "extracted_page" })]);
    expect(packet.sources[0].content).toBeUndefined();
    expect(packet.actionsPerformed).toEqual(expect.arrayContaining([
      expect.objectContaining({ action: "SEARCH", status: "EXECUTED" }),
      expect.objectContaining({ action: "READ", status: "EXECUTED", target: url }),
    ]));
    expect(packet.supportedFindings).toEqual([]);
    expect(packet.decisiveGaps.join(" ")).toMatch(/extraction|JSON/);
    expect(packet.usage?.totalTokens).toBe(75 + (failure === "invalid JSON" ? 11 : 0));
    expect(result.trace.totalUsage?.totalTokens).toBe(195 + (failure === "invalid JSON" ? 11 : 0));
    expect(result.trace.executionSteps?.find((s) => s.phase === "ais")?.state)
      .toBe(failure === "timeout" ? "execution_unknown" : "executed_failed");
  });

  it("retains prior valid findings, CACHE_READ actions and usage when the next tool-loop call fails", async () => {
    const prior: PartialAisEvidence = {
      queries: ["earlier"], sources: [{ index: 1, title: "prior", url, readLevel: "extracted_page" }],
      supportedFindings: ["Prior verified finding [S1]"], conflicts: ["prior conflict"],
      materialInferences: ["prior inference"], decisiveGaps: ["prior gap"], toolAccessLimits: [],
      actionsPerformed: [{ action: "CACHE_READ", target: url, executor: "fixture", status: "EXECUTED", evidenceBasis: "fixture cache" }],
      usage: usage(9),
    };
    let partial: PartialAisEvidence | undefined;
    try {
      await runLocalToolLoopAis({ aisPipelineContract: "fixture", contract: createMinimalAisContract({ target: "fixture" }),
        priorEvidence: prior, braveSecretRef: "test:m61:inmemory", transport: transport(),
        modelAdapter: adapter(() => { throw new ExecutionError("execution_unknown", "tool-loop timeout"); }) });
    } catch (err) { partial = (err as { partialEvidence?: PartialAisEvidence }).partialEvidence; }
    expect(partial?.sources).toEqual(prior.sources);
    expect(partial?.supportedFindings).toEqual(prior.supportedFindings);
    expect(partial?.actionsPerformed).toEqual(prior.actionsPerformed);
    expect(partial?.usage).toEqual(usage(9));
    expect(partial?.decisiveGaps.join(" ")).toMatch(/prior gap.*tool-loop timeout/);
  });

  it("retains native host-observed reads and usage when the returned evidence JSON is invalid", async () => {
    let partial: PartialAisEvidence | undefined;
    try {
      await runCliNativeAis({ cliKind: "cli-codex", cliModel: "fixture", cliProfileName: "fixture",
        aisPipelineContract: "fixture", contract: createMinimalAisContract({ target: "fixture" }),
        transport: transport({ codexSearchTurn: async () => ({ text: "invalid JSON", usage: usage(40),
          webSearchQueries: ["fixture"], observedSearchQueries: ["fixture"], observedSearchUrls: [url], observedReadUrls: [url] }) }) });
    } catch (err) { partial = (err as { partialEvidence?: PartialAisEvidence }).partialEvidence; }
    expect(partial?.usage?.totalTokens).toBe(40);
    expect(partial?.queries).toEqual(["fixture"]);
    expect(partial?.sources).toEqual([expect.objectContaining({ url, readLevel: "verified_cli_read" })]);
    expect(partial?.supportedFindings).toEqual([]);
    expect(partial?.actionsPerformed).toEqual(expect.arrayContaining([
      expect.objectContaining({ action: "SEARCH", status: "EXECUTED" }),
      expect.objectContaining({ action: "READ", status: "EXECUTED" }),
    ]));
  });

  it("keeps completed local evidence when quota triggers CLI-to-API fallback", async () => {
    const cli = adapter((req) => {
      if (req.instructions.includes("Evidence Extractor")) throw new ExecutionError("executed_failed", "429 quota exceeded");
      if (req.instructions.includes("Rewrite the locked")) return response('{"rewritten_query":"fixture"}', 5);
      return classifierAndRouter(req);
    }, { ...profile, id: "m61-cli", kind: "cli-codex" });
    const fallback = adapter((req) => req.instructions.includes("Rewrite the locked")
      ? response('{"rewritten_query":"fixture"}', 6)
      : response('{"supported_findings":["Confirmed [S1]"],"material_inferences":[],"conflicts":[],"decisive_gaps":[],"sufficient":true}', 7));
    const result = await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #",
      routerAdapter: cli, mainAdapter: adapter(classifierAndRouter), fallbackApiAdapter: fallback,
      aisSettings: localSettings, aisTransport: transport() });
    expect(result.trace.fallbacks).toEqual([expect.objectContaining({ phase: "ais" })]);
    expect(result.trace.ais.actualReads).toHaveLength(1);
    expect(result.trace.aisUsage?.totalTokens).toBe(88); // classifier 70 + completed CLI 5 + fallback 6 + 7
  });

  it("retains actual cache reads when subsequent extraction fails", async () => {
    let partial: PartialAisEvidence | undefined;
    try {
      await runLocalPipelineAis({ contract: createMinimalAisContract({ target: "fixture" }),
        braveSecretRef: "test:m61:inmemory",
        modelAdapter: adapter((req) => {
          if (req.instructions.includes("Evidence Extractor")) throw new Error("extraction failed after cache read");
          return response('{"rewritten_query":"fixture"}', 5);
        }),
        transport: transport({ readCache: async (ns) => ({ status: "hit", data: ns === "pages"
          ? "Cached host-read fixture content."
          : JSON.stringify([{ title: "fixture", url, description: "discovery" }]) }) }),
      });
    } catch (err) { partial = (err as { partialEvidence?: PartialAisEvidence }).partialEvidence; }
    expect(partial?.sources[0]).toMatchObject({ url, readLevel: "extracted_page" });
    expect(partial?.actionsPerformed.map((a) => a.action)).toEqual(["CACHE_READ", "CACHE_READ"]);
    expect(partial?.usage?.totalTokens).toBe(5);
  });

  it("accounts for a returned tool-loop usage before rejecting late output after Stop", async () => {
    const controller = new AbortController();
    let partialUsage: TokenUsage | undefined;
    try {
      await runLocalToolLoopAis({ aisPipelineContract: "fixture", contract: createMinimalAisContract({ target: "fixture" }),
        braveSecretRef: "test:m61:inmemory", transport: transport(), signal: controller.signal,
        modelAdapter: adapter(() => {
          controller.abort();
          return response('{"action":"done","supported_findings":["must not be accepted"]}', 12);
        }) });
    } catch (err) {
      const partial = (err as { partialAis?: { usage?: TokenUsage; supportedFindings: string[] } }).partialAis;
      partialUsage = partial?.usage;
      expect(partial?.supportedFindings).toEqual([]);
    }
    expect(partialUsage?.totalTokens).toBe(12);
  });
});

describe("M6.1A BUG-3 — READ dispatch truth", () => {
  it.each([
    ["blocked", "NOT_EXECUTED"], ["timeout", "UNKNOWN"], ["unclassified error", "UNKNOWN"], ["complete", "EXECUTED"],
  ])("records %s as %s without promoting snippets to reads", async (mode, expected) => {
    const model = adapter((req) => req.instructions.includes("Rewrite the locked")
      ? response('{"rewritten_query":"fixture"}')
      : response('{"supported_findings":["Confirmed [S1]"],"material_inferences":[],"conflicts":[],"decisive_gaps":[],"sufficient":true}'));
    const packet = await runLocalPipelineAis({ contract: createMinimalAisContract({ target: "fixture" }),
      braveSecretRef: "test:m61:inmemory", modelAdapter: model,
      transport: transport(mode === "complete" ? {} : { fetchPage: async () => {
        throw mode === "unclassified error" ? new Error("connection interrupted")
          : new ExecutionError(mode === "blocked" ? "not_executed" : "execution_unknown", `fixture ${mode}`);
      } }),
    });
    expect(packet.actionsPerformed?.find((a) => a.action === "READ")?.status).toBe(expected);
    expect(packet.actualReads).toHaveLength(mode === "complete" ? 1 : 0);
    if (mode !== "complete") expect(packet.supportedFindings).toEqual([]);
  });

  it.each(["not_executed", "execution_unknown"] as const)("preserves a failed SEARCH as %s", async (state) => {
    let partial: PartialAisEvidence | undefined;
    try {
      await runLocalPipelineAis({ contract: createMinimalAisContract({ target: "fixture" }),
        braveSecretRef: "test:m61:inmemory", modelAdapter: adapter(() => response('{"rewritten_query":"fixture"}', 5)),
        transport: transport({ braveSearch: async () => { throw new ExecutionError(state, "fixture search failure"); } }) });
    } catch (err) { partial = (err as { partialEvidence?: PartialAisEvidence }).partialEvidence; }
    expect(partial?.actionsPerformed).toContainEqual(expect.objectContaining({ action: "SEARCH",
      status: state === "not_executed" ? "NOT_EXECUTED" : "UNKNOWN" }));
    expect(partial?.usage?.totalTokens).toBe(5);
  });
});

describe("M6.1A BUG-4 — Main error trace reaches persisted error records", () => {
  it.each(["execution_unknown", "executed_failed"] as const)("persists completed work when Main ends as %s", async (state) => {
    const main = adapter(classifierAndRouter);
    main.stream = async () => { throw new ExecutionError(state, `fixture Main ${state}`); };
    let failure: (ExecutionError & { partialTrace?: TurnTrace }) | undefined;
    try {
      await runCentralHubTurn({ readFile, history: [], userText: "/SEARCH fixture #",
        routerAdapter: adapter(classifierAndRouter), mainAdapter: main, aisTransport: transport(),
        aisCliProfile: { ...profile, kind: "cli-codex" } });
    } catch (err) { failure = err as typeof failure; }
    expect(failure?.partialTrace).toBeDefined();
    const trace = failure!.partialTrace!;
    expect(trace.executionState).toBe(state);
    expect(trace.routerUsage?.totalTokens).toBe(30);
    expect(trace.aisUsage?.totalTokens).toBe(110);
    expect(trace.mainUsage).toBeUndefined();
    expect(trace.ais.actualReads).toHaveLength(1);
    expect(trace.selectedPackages).toContain("HUB-PKG-TECHNICAL");
    expect(trace.readEvidence?.length).toBeGreaterThan(4);
    expect(trace.executionSteps?.at(-1)).toMatchObject({ phase: "main", state });
    expect(trace.warnings).not.toContain("user_cancelled");
    const session = createNewSession();
    const persisted = applyTurnFailureToSessions({ sessions: [session], targetSessionId: session.id,
      sentPrompt: "retry fixture", errMsg: failure!.message, executionState: state,
      partialTrace: trace,
    });
    vi.stubGlobal("window", {});
    let savedJson = "";
    try {
      mockIPC((command, args) => {
        expect(command).toBe("save_sessions");
        savedJson = (args as { sessionsJson: string }).sessionsJson;
      });
      const tracker = new PersistenceSaveTracker([session], DEFAULT_APP_SETTINGS);
      expect(await tracker.saveSessionsTracked(persisted, saveSessions)).toBe(true);
      const reloaded = normalizeChatSessions(JSON.parse(savedJson)).sessions;
      expect(reloaded[0].messages[0]).toMatchObject({ error: failure!.message, retryText: "retry fixture", trace });
      expect(reloaded[0].messages.filter((m) => !m.error)).toEqual([]);
    } finally { clearMocks(); vi.unstubAllGlobals(); }
  });

  it("preserves both Main attempts and the actual fallback executor when the fallback fails", async () => {
    const main = adapter(classifierAndRouter, { ...profile, id: "m61-main-cli", kind: "cli-codex" });
    main.stream = async () => { throw new ExecutionError("executed_failed", "429 quota exceeded"); };
    const fallback = adapter(classifierAndRouter, { ...profile, id: "m61-api-fallback", name: "Fallback API" });
    fallback.stream = async () => { throw new ExecutionError("execution_unknown", "fallback timeout"); };
    let trace: TurnTrace | undefined;
    try {
      await runCentralHubTurn({ readFile, history: [], userText: "fixture",
        routerAdapter: adapter(classifierAndRouter), mainAdapter: main, fallbackApiAdapter: fallback });
    } catch (err) { trace = (err as ExecutionError).partialTrace; }
    expect(trace?.mainProfileName).toBe("Fallback API");
    expect(trace?.fallbacks).toEqual([expect.objectContaining({ phase: "main", toProfile: "Fallback API" })]);
    expect(trace?.executionSteps?.filter((s) => s.phase === "main").map((s) => s.state))
      .toEqual(["executed_failed", "execution_unknown"]);
    expect(trace?.mainUsage).toBeUndefined();
    expect(trace?.warnings).not.toContain("user_cancelled");
  });
});
