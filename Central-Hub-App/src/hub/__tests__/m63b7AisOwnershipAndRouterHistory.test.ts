import { describe, expect, it, vi } from "vitest";
import {
  ExecutionError,
  getExecutorCapabilities,
  UserCancelledError,
  type ModelAdapter,
  type ModelRequest,
  type ModelResponse,
  type TokenUsage,
} from "../../adapters/types";
import type { AisTransport } from "../../ais/types";
import {
  eligibleHistory,
  INVALID_HISTORY_BOUNDARY_WARNING,
  resolveActiveHistory,
  resolveMainHistory,
  startNewHistoryContext,
  useFullHistory,
} from "../historyContext";
import { loadHubSnapshot } from "../loader";
import { runCentralHubTurn } from "../orchestrator";
import { createNewSession, DEFAULT_APP_SETTINGS } from "../persistence";
import { buildCompactRouterPrompt, parseAndValidateRoute, ROUTE_JSON_SCHEMA } from "../router";
import type { ChatSession, ProviderProfile, TurnTrace } from "../types";
import { EMPTY_LEDGER, upsertUsage } from "../usageLedger";
import { createV22FixtureFiles, readerFromMap } from "./fixtures";

const PROFILE: ProviderProfile = {
  ...DEFAULT_APP_SETTINGS.profiles[0],
  id: "test:m63b7",
  name: "M63B7 Mock",
  secretRef: "",
};

const USAGE_ROUTER: TokenUsage = { inputTokens: 120, outputTokens: 30, totalTokens: 150 };
const USAGE_MAIN: TokenUsage = { inputTokens: 200, outputTokens: 50, totalTokens: 250 };

function makeAdapter(
  fn: (req: ModelRequest, callIdx: number) => ModelResponse | Promise<ModelResponse>,
  profile = PROFILE
): { adapter: ModelAdapter; requests: ModelRequest[] } {
  const requests: ModelRequest[] = [];
  const adapter: ModelAdapter = {
    profile,
    capabilities: getExecutorCapabilities(profile),
    async complete(req: ModelRequest): Promise<ModelResponse> {
      const idx = requests.length;
      requests.push(req);
      return fn(req, idx);
    },
    async stream(req: ModelRequest, onDelta: (d: string) => void): Promise<ModelResponse> {
      const idx = requests.length;
      requests.push(req);
      const res = await fn(req, idx);
      onDelta(res.text);
      return res;
    },
    async testConnection() {
      return { ok: true, detail: "ok" };
    },
  };
  return { adapter, requests };
}

function makeAisTransport(overrides: Partial<AisTransport> = {}): AisTransport {
  const url = "https://example.org/m63b7";
  return {
    hasBraveKey: async () => true,
    readCache: async () => ({ status: "miss" }),
    writeCache: async () => {},
    braveSearch: async () => [{ title: "Source", url, description: "Snippet" }],
    fetchPage: async () => ({
      finalUrl: url,
      status: 200,
      contentType: "text/html",
      body: "<article>Verified external fact for M6.3B7.</article>",
      truncated: false,
    }),
    codexSearchTurn: async () => {
      throw new Error("unused");
    },
    claudeSearchTurn: async () => {
      throw new Error("unused");
    },
    ...overrides,
  };
}

function makeRichSession(
  turn1User: string,
  turn1Assistant: string,
  interveningTurns = 8,
  overrides: Record<number, { user: string; assistant: string }> = {}
): ChatSession {
  const s = createNewSession("2026-12-04T00:00:00.000Z");
  s.messages.push(
    {
      id: "u1",
      role: "user",
      content: turn1User,
      createdAt: "2026-12-04T00:01:00.000Z",
    },
    {
      id: "a1",
      role: "assistant",
      content: turn1Assistant,
      createdAt: "2026-12-04T00:01:05.000Z",
    }
  );

  for (let i = 2; i <= interveningTurns + 1; i++) {
    const custom = overrides[i];
    s.messages.push(
      {
        id: `u${i}`,
        role: "user",
        content: custom?.user ?? `Intervening turn ${i} unrelated check-in about scheduling and formatting.`,
        createdAt: `2026-12-04T00:${String(i).padStart(2, "0")}:00.000Z`,
      },
      {
        id: `a${i}`,
        role: "assistant",
        content: custom?.assistant ?? `Acknowledged turn ${i}; formatting and schedule notes updated.`,
        createdAt: `2026-12-04T00:${String(i).padStart(2, "0")}:05.000Z`,
      }
    );
  }
  return s;
}

function boundaryAfterTurn(session: ChatSession, turn: number): ChatSession {
  const prefix = startNewHistoryContext({
    ...session,
    messages: session.messages.slice(0, turn * 2),
  });
  return { ...prefix, messages: session.messages };
}

function utf8Bytes(messages: Array<{ content: string }>): number {
  return new TextEncoder().encode(messages.map((m) => m.content).join("")).byteLength;
}

describe("M6.3B7 Section A — AIS ownership split (Hub CI -> Router -> AIS)", () => {
  it("schema and prompt separate hub.evidence ownership from Router portions in one call", async () => {
    const snap = await loadHubSnapshot(readerFromMap(createV22FixtureFiles()));
    const prompt = buildCompactRouterPrompt(snap);

    expect(prompt.length).toBeLessThan(4000);
    expect(prompt).toContain("Root Semantic Router");
    expect(prompt).toContain("Hub CI");
    expect(prompt).toContain("hub.evidence");
    expect(prompt).toContain("evidence_requirement_ids");
    expect(prompt).not.toContain("needs_ais");
    expect(prompt).not.toContain("ais_scope");

    expect(ROUTE_JSON_SCHEMA.required).toEqual(["hub", "portions"]);
    expect(ROUTE_JSON_SCHEMA.properties.portions.items.required).not.toContain("needs_ais");
    expect(ROUTE_JSON_SCHEMA.properties.portions.items.required).not.toContain("ais_scope");
  });

  it("A1: Hub says no external evidence -> Router cannot independently cause AIS execution", async () => {
    const braveSpy = vi.fn(async () => []);
    const router = makeAdapter(() => ({
      text: JSON.stringify({
        hub: { evidence: { needed: false, requirements: [] } },
        portions: [
          {
            id: "P1",
            scope: "Explain concept",
            selected_packages: [],
            evidence_requirement_ids: [],
            reason: "self-contained",
          },
        ],
      }),
      model: PROFILE.model,
      usage: USAGE_ROUTER,
    }));
    const main = makeAdapter(() => ({
      text: "Direct explanation without AIS.",
      model: PROFILE.model,
      usage: USAGE_MAIN,
    }));

    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "Giải thích khái niệm thermal throttling là gì.",
      routerAdapter: router.adapter,
      mainAdapter: main.adapter,
      aisTransport: makeAisTransport({ braveSearch: braveSpy }),
    });

    expect(router.requests).toHaveLength(1);
    expect(braveSpy).not.toHaveBeenCalled();
    expect(res.trace.hubEvidence).toEqual({ needed: false, requirements: [] });
    expect(res.trace.ais.status).toBe("NOT_NEEDED");
  });

  it("A2: Hub says evidence required for P2 -> P2 dispatches AIS with Hub-owned scope", async () => {
    const router = makeAdapter((req) => {
      if (req.instructions.includes("Search Contract Classifier")) {
        expect(req.messages[0].content).toContain("Hub CI bounded evidence requirements");
        expect(req.messages[0].content).toContain("[P1/E1] Current GPU retail price in Vietnam");
        return { text: "invalid", model: PROFILE.model, usage: USAGE_ROUTER };
      }
      if (req.instructions.includes("Rewrite the locked")) {
        return { text: '{"rewritten_query":"GPU retail price Vietnam"}', model: PROFILE.model, usage: USAGE_ROUTER };
      }
      if (req.instructions.includes("Evidence Extractor")) {
        return {
          text: '{"supported_findings":["Verified external fact [S1]"],"material_inferences":[],"conflicts":[],"decisive_gaps":[],"sufficient":true}',
          model: PROFILE.model,
          usage: USAGE_ROUTER,
        };
      }
      return {
        text: JSON.stringify({
          hub: {
            evidence: {
              needed: true,
              requirements: [{ id: "E1", scope: "Current GPU retail price in Vietnam" }],
            },
          },
          portions: [
            {
              id: "P1",
              scope: "GPU purchase advice",
              selected_packages: ["HUB-PKG-SHOPPING"],
              evidence_requirement_ids: ["E1"],
              reason: "shopping + price lookup",
            },
          ],
        }),
        model: PROFILE.model,
        usage: USAGE_ROUTER,
      };
    });
    const main = makeAdapter(() => ({
      text: "Price verified via AIS [S1].",
      model: PROFILE.model,
      usage: USAGE_MAIN,
    }));

    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "Kiểm tra giá bán lẻ GPU RTX hiện tại ở Việt Nam giúp tôi.",
      routerAdapter: router.adapter,
      mainAdapter: main.adapter,
      aisSettings: {
        preferredMode: "local_pipeline",
        preferredCliProfileId: null,
        fallbackLocalMode: "local_pipeline",
        braveSecretRef: "test:m63b7",
      },
      aisTransport: makeAisTransport(),
    });

    expect(res.trace.hubEvidence).toEqual({
      needed: true,
      requirements: [{ id: "E1", scope: "Current GPU retail price in Vietnam" }],
    });
    expect(res.trace.portions?.[0]).toMatchObject({
      id: "P1",
      evidenceRequirementIds: ["E1"],
      needsAis: true,
      aisScope: "Current GPU retail price in Vietnam",
    });
    expect(res.trace.ais.status).toBe("EXECUTED");
    expect(res.trace.ais.contract?.question.target).toBe("Current GPU retail price in Vietnam");
  });

  it("A3: Mixed portions preserve independent P1/P3 when P2 AIS fails and preserve separate Hub requirements", async () => {
    const router = makeAdapter((req) => {
      if (req.instructions.includes("package-local")) {
        return {
          text: '{"selected_leaf_ids":[],"reason":"entrypoint suffices"}',
          model: PROFILE.model,
        };
      }
      return {
        text: JSON.stringify({
          hub: {
            evidence: {
              needed: true,
              requirements: [{ id: "E1", scope: "Current laptop price" }],
            },
          },
          portions: [
            {
              id: "P1",
              scope: "Diagnose CPU throttling",
              selected_packages: ["HUB-PKG-TECHNICAL"],
              evidence_requirement_ids: [],
              reason: "technical",
            },
            {
              id: "P2",
              scope: "Check current laptop price",
              selected_packages: ["HUB-PKG-SHOPPING"],
              evidence_requirement_ids: ["E1"],
              reason: "shopping price",
            },
            {
              id: "P3",
              scope: "Compare film pacing",
              selected_packages: ["HUB-PKG-MEDIA"],
              evidence_requirement_ids: [],
              reason: "media",
            },
          ],
        }),
        model: PROFILE.model,
        usage: USAGE_ROUTER,
      };
    });
    const main = makeAdapter(() => ({
      text: "Answered P1 and P3; noted P2 AIS unavailable.",
      model: PROFILE.model,
      usage: USAGE_MAIN,
    }));

    // AIS unavailable (no transport) -> P2 AIS returns NOT_EXECUTED, P1 and P3 remain ready!
    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "Chẩn đoán tụt xung CPU, xem giá laptop mới và phân tích nhịp phim.",
      routerAdapter: router.adapter,
      mainAdapter: main.adapter,
    });

    const p1 = res.trace.portions?.find((p) => p.id === "P1");
    const p2 = res.trace.portions?.find((p) => p.id === "P2");
    const p3 = res.trace.portions?.find((p) => p.id === "P3");
    expect(p1).toMatchObject({ status: "ready", needsAis: false, evidenceRequirementIds: [] });
    expect(p2).toMatchObject({
      status: "ready",
      needsAis: true,
      evidenceRequirementIds: ["E1"],
      aisScope: "Current laptop price",
    });
    expect(p3).toMatchObject({ status: "ready", needsAis: false, evidenceRequirementIds: [] });
    expect(res.trace.selectedPackages).toEqual([
      "HUB-PKG-TECHNICAL",
      "HUB-PKG-SHOPPING",
      "HUB-PKG-MEDIA",
    ]);
    expect(res.trace.ais.status).toBe("NOT_EXECUTED");
    expect(main.requests[0].instructions).toContain("HUB-TECH-ENTRY");
    expect(main.requests[0].instructions).toContain("HUB-MEDIA-ENTRY");
    expect(main.requests[0].instructions).toContain("[P2] status=ready");
    expect(main.requests[0].instructions).toContain("evidence: E1 (Current laptop price)");

    // Separate multiple Hub requirements across two portions are preserved distinctly
    const classifierPrompts: string[] = [];
    const multiReqRouter = makeAdapter((req) => {
      if (req.instructions.includes("Search Contract Classifier")) {
        classifierPrompts.push(req.messages[0].content);
        return { text: "invalid", model: PROFILE.model };
      }
      if (req.instructions.includes("Rewrite the locked")) {
        return { text: '{"rewritten_query":"specs"}', model: PROFILE.model };
      }
      if (req.instructions.includes("Evidence Extractor")) {
        return {
          text: '{"supported_findings":["Verified external fact [S1]"],"material_inferences":[],"conflicts":[],"decisive_gaps":[],"sufficient":true}',
          model: PROFILE.model,
        };
      }
      return {
        text: JSON.stringify({
          hub: {
            evidence: {
              needed: true,
              requirements: [
                { id: "E1", scope: "Current price of laptop A" },
                { id: "E2", scope: "Current release date of framework B" },
              ],
            },
          },
          portions: [
            {
              id: "P1",
              scope: "Laptop A pricing",
              selected_packages: [],
              evidence_requirement_ids: ["E1"],
              reason: "shop",
            },
            {
              id: "P2",
              scope: "Framework B release",
              selected_packages: [],
              evidence_requirement_ids: ["E2"],
              reason: "tech",
            },
          ],
        }),
        model: PROFILE.model,
      };
    });
    await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "Check both laptop A price and framework B release date.",
      routerAdapter: multiReqRouter.adapter,
      mainAdapter: main.adapter,
      aisSettings: {
        preferredMode: "local_pipeline",
        preferredCliProfileId: null,
        fallbackLocalMode: "local_pipeline",
        braveSecretRef: "test:m63b7",
      },
      aisTransport: makeAisTransport(),
    });
    expect(classifierPrompts[0]).toContain("[P1/E1] Current price of laptop A");
    expect(classifierPrompts[0]).toContain("[P2/E2] Current release date of framework B");
  });

  it("A4: Explicit valid /SEARCH remains admitted even when Hub returns needed=false", async () => {
    const braveSpy = vi.fn(async () => [
      { title: "Spec", url: "https://example.org/spec", description: "Spec desc" },
    ]);
    const router = makeAdapter((req) => {
      if (req.instructions.includes("Search Contract Classifier")) {
        return { text: "invalid", model: PROFILE.model };
      }
      if (req.instructions.includes("Rewrite the locked")) {
        return { text: '{"rewritten_query":"vitest 4 release"}', model: PROFILE.model };
      }
      if (req.instructions.includes("Evidence Extractor")) {
        return {
          text: '{"supported_findings":["Verified external fact [S1]"],"material_inferences":[],"conflicts":[],"decisive_gaps":[],"sufficient":true}',
          model: PROFILE.model,
        };
      }
      // Hub/Router returns needed=false, yet /SEARCH was admitted deterministically!
      return {
        text: JSON.stringify({
          hub: { evidence: { needed: false, requirements: [] } },
          portions: [
            {
              id: "P1",
              scope: "Explain vitest",
              selected_packages: [],
              evidence_requirement_ids: [],
              reason: "model thought no search needed",
            },
          ],
        }),
        model: PROFILE.model,
        usage: USAGE_ROUTER,
      };
    });
    const main = makeAdapter(() => ({ text: "Done [S1].", model: PROFILE.model, usage: USAGE_MAIN }));

    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "/SEARCH vitest 4 release #",
      routerAdapter: router.adapter,
      mainAdapter: main.adapter,
      aisSettings: {
        preferredMode: "local_pipeline",
        preferredCliProfileId: null,
        fallbackLocalMode: "local_pipeline",
        braveSecretRef: "test:m63b7",
      },
      aisTransport: makeAisTransport({ braveSearch: braveSpy }),
    });

    expect(braveSpy).toHaveBeenCalledTimes(1);
    expect(res.trace.ais.status).toBe("EXECUTED");
    expect(res.trace.ais.requestedSpans).toEqual(["vitest 4 release"]);
  });

  it("A5: Inconsistent Hub/Router outputs fail closed on AIS while keeping independent package work", async () => {
    const snap = await loadHubSnapshot(readerFromMap(createV22FixtureFiles()));

    // 1. Legacy needs_ais / ais_scope must be rejected cleanly
    expect(() =>
      parseAndValidateRoute(
        JSON.stringify({
          hub: { evidence: { needed: true, requirements: [{ id: "E1", scope: "x" }] } },
          portions: [
            {
              id: "P1",
              scope: "x",
              selected_packages: [],
              needs_ais: true,
              ais_scope: "x",
              reason: "legacy",
            },
          ],
        }),
        snap
      )
    ).toThrow(/needs_ais/);

    // 2. Fallback Router output is also validated under the new schema (rejects legacy needs_ais)
    const cliFail = makeAdapter(
      () => {
        throw new ExecutionError("executed_failed", "429 quota exceeded");
      },
      { ...PROFILE, id: "cli-router", kind: "cli-codex" }
    );
    const legacyFallback = makeAdapter(() => ({
      text: '{"portions":[{"id":"P1","scope":"x","selected_packages":[],"needs_ais":false,"ais_scope":"","reason":"old"}]}',
      model: PROFILE.model,
    }));
    const mainUnused = makeAdapter(() => ({ text: "unused", model: PROFILE.model }));

    await expect(
      runCentralHubTurn({
        readFile: readerFromMap(createV22FixtureFiles()),
        history: [],
        userText: "Test fallback validation",
        routerAdapter: cliFail.adapter,
        mainAdapter: mainUnused.adapter,
        fallbackApiAdapter: legacyFallback.adapter,
        fallbackSettings: { enabled: true, apiProfileId: PROFILE.id },
      })
    ).rejects.toThrow(/thiếu trường 'hub'/);
    expect(mainUnused.requests).toHaveLength(0);

    // 3. Hub needed=false + Portion requests E1 -> dependent AIS fails closed; P1 valid package still loads!
    const braveSpy = vi.fn(async () => []);
    const inconsistentRouter = makeAdapter(() => ({
      text: JSON.stringify({
        hub: { evidence: { needed: false, requirements: [] } },
        portions: [
          {
            id: "P1",
            scope: "Technical diagnosis",
            selected_packages: ["HUB-PKG-TECHNICAL"],
            evidence_requirement_ids: [],
            reason: "valid tech",
          },
          {
            id: "P2",
            scope: "Invented search",
            selected_packages: [],
            evidence_requirement_ids: ["E1"],
            reason: "router tried to originate AIS",
          },
        ],
      }),
      model: PROFILE.model,
      usage: USAGE_ROUTER,
    }));
    const main = makeAdapter(() => ({
      text: "Answered P1 with HUB-PKG-TECHNICAL.",
      model: PROFILE.model,
      usage: USAGE_MAIN,
    }));

    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "Diagnose throttling and invent search",
      routerAdapter: inconsistentRouter.adapter,
      mainAdapter: main.adapter,
      aisTransport: makeAisTransport({ braveSearch: braveSpy }),
    });

    expect(braveSpy).not.toHaveBeenCalled();
    expect(res.trace.ais.status).toBe("NOT_NEEDED");
    expect(res.trace.selectedPackages).toEqual(["HUB-PKG-TECHNICAL"]);
    expect(res.trace.portions?.find((p) => p.id === "P1")?.status).toBe("ready");
    expect(res.trace.portions?.find((p) => p.id === "P2")).toMatchObject({
      needsAis: false,
      evidenceRequirementIds: [],
      status: "partial_blocked",
    });
    expect(res.trace.blockers.some((b) => b.includes("[P2]") && b.includes("fail-closed"))).toBe(true);
    expect(main.requests[0].instructions).toContain("HUB-TECH-ENTRY");

    // 4. Hub needed=true with E1 + Router references unknown E999 -> fails closed
    const unknownRefDecision = parseAndValidateRoute(
      JSON.stringify({
        hub: { evidence: { needed: true, requirements: [{ id: "E1", scope: "valid scope" }] } },
        portions: [
          {
            id: "P1",
            scope: "task",
            selected_packages: ["HUB-PKG-FOOD"],
            evidence_requirement_ids: ["E999"],
            reason: "bad ref",
          },
        ],
      }),
      snap
    );
    expect(unknownRefDecision.needsAis).toBe(false);
    expect(unknownRefDecision.portions[0].evidenceBlockers?.[0]).toContain("E999");
    expect(unknownRefDecision.selectedPackages).toEqual(["HUB-PKG-FOOD"]);

    // 5. Hub needed=true with empty requirements -> fails closed
    const emptyReqDecision = parseAndValidateRoute(
      JSON.stringify({
        hub: { evidence: { needed: true, requirements: [] } },
        portions: [
          {
            id: "P1",
            scope: "task",
            selected_packages: [],
            evidence_requirement_ids: [],
            reason: "empty reqs",
          },
        ],
      }),
      snap
    );
    expect(emptyReqDecision.needsAis).toBe(false);
    expect(emptyReqDecision.evidenceBlockers?.[0]).toContain("fail-closed");
  });

  it("accounts ONE Router/Hub model call as ONE router usage record and preserves Stop truth", async () => {
    let ledger = EMPTY_LEDGER;
    const router = makeAdapter(() => ({
      text: JSON.stringify({
        hub: { evidence: { needed: false, requirements: [] } },
        portions: [
          {
            id: "P1",
            scope: "chat",
            selected_packages: [],
            evidence_requirement_ids: [],
            reason: "baseline",
          },
        ],
      }),
      model: PROFILE.model,
      usage: USAGE_ROUTER,
    }));
    const main = makeAdapter(() => ({
      text: "ok",
      model: PROFILE.model,
      usage: USAGE_MAIN,
    }));

    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "Xin chào",
      routerAdapter: router.adapter,
      mainAdapter: main.adapter,
      onUsageRecords: (rs) => {
        ledger = upsertUsage(ledger, rs);
      },
    });

    expect(router.requests).toHaveLength(1);
    expect(ledger.records.filter((r) => r.phase === "router")).toHaveLength(1);
    expect(res.trace.routerUsage).toEqual(USAGE_ROUTER);

    // Stop before Router dispatch -> not_executed
    const preAbort = new AbortController();
    preAbort.abort();
    await expect(
      runCentralHubTurn({
        readFile: readerFromMap(createV22FixtureFiles()),
        history: [],
        userText: "Xin chào",
        routerAdapter: router.adapter,
        mainAdapter: main.adapter,
        signal: preAbort.signal,
      })
    ).rejects.toMatchObject({ executionState: "not_executed" });

    // Stop after Router dispatch before acceptance -> execution_unknown
    const postAbort = new AbortController();
    const lateRouter = makeAdapter(() => {
      postAbort.abort();
      return {
        text: JSON.stringify({
          hub: { evidence: { needed: false, requirements: [] } },
          portions: [
            {
              id: "P1",
              scope: "chat",
              selected_packages: [],
              evidence_requirement_ids: [],
              reason: "late",
            },
          ],
        }),
        model: PROFILE.model,
        usage: USAGE_ROUTER,
      };
    });
    let cancelledTrace: TurnTrace | undefined;
    try {
      await runCentralHubTurn({
        readFile: readerFromMap(createV22FixtureFiles()),
        history: [],
        userText: "Xin chào",
        routerAdapter: lateRouter.adapter,
        mainAdapter: main.adapter,
        signal: postAbort.signal,
      });
    } catch (err) {
      cancelledTrace = (err as UserCancelledError).partialTrace;
    }
    expect(cancelledTrace?.executionState).toBe("execution_unknown");
  });
});

describe("M6.3B7 Sections B, C, D, E — Router history, B6 regressions, counterexamples, boundary & payload", () => {
  function semanticMockRouter() {
    return makeAdapter((req) => {
      const priorText = req.messages.slice(0, -1).map((m) => m.content).join("\n");
      const currentText = req.messages.at(-1)?.content ?? "";

      // Simple standalone task -> baseline [] regardless of old shopping/tech/media history (R5)
      if (currentText.includes("Dịch câu sau sang tiếng Nhật")) {
        return {
          text: JSON.stringify({
            hub: { evidence: { needed: false, requirements: [] } },
            portions: [
              {
                id: "P1",
                scope: "Simple translation",
                selected_packages: [],
                evidence_requirement_ids: [],
                reason: "ordinary translation needs no package",
              },
            ],
          }),
          model: PROFILE.model,
          usage: USAGE_ROUTER,
        };
      }

      // Self-sufficient Media request -> Media ONLY even when old Shopping context is visible (R6)
      if (currentText.includes("Phân tích nhịp dựng phim Oppenheimer")) {
        return {
          text: JSON.stringify({
            hub: { evidence: { needed: false, requirements: [] } },
            portions: [
              {
                id: "P1",
                scope: "Film pacing analysis",
                selected_packages: ["HUB-PKG-MEDIA"],
                evidence_requirement_ids: [],
                reason: "self-sufficient media request",
              },
            ],
          }),
          model: PROFILE.model,
          usage: USAGE_ROUTER,
        };
      }

      // Superseded context check (R4)
      if (currentText.includes("chốt cấu hình cuối cùng")) {
        const latestBudget = [...priorText.matchAll(/ngân sách mới nhất là (\d+) triệu/g)].at(-1)?.[1];
        return {
          text: JSON.stringify({
            hub: { evidence: { needed: false, requirements: [] } },
            portions: [
              {
                id: "P1",
                scope: `Finalize build under ${latestBudget ?? "unknown"}M`,
                selected_packages: latestBudget ? ["HUB-PKG-SHOPPING"] : [],
                evidence_requirement_ids: [],
                reason: latestBudget ? "latest shopping constraint applied" : "missing budget",
              },
            ],
          }),
          model: PROFILE.model,
          usage: USAGE_ROUTER,
        };
      }

      // Elliptical follow-ups that depend on turn-1 context outside the former 6-message window (R1-R3)
      const selected: string[] = [];
      if (priorText.includes("mua laptop workstation tầm 35 triệu")) selected.push("HUB-PKG-SHOPPING");
      else if (priorText.includes("PSU 650W sụt áp rail 12V")) selected.push("HUB-PKG-TECHNICAL");
      else if (priorText.includes("nhạc phim Interstellar của Hans Zimmer")) selected.push("HUB-PKG-MEDIA");

      return {
        text: JSON.stringify({
          hub: { evidence: { needed: false, requirements: [] } },
          portions: [
            {
              id: "P1",
              scope: currentText,
              selected_packages: selected,
              evidence_requirement_ids: [],
              reason: selected.length > 0 ? "resolved from full active history" : "missing old context",
            },
          ],
        }),
        model: PROFILE.model,
        usage: USAGE_ROUTER,
      };
    });
  }

  it("R1-R3: old Shopping/Technical/Media context outside former 6-message window reaches Router and routes accurately", async () => {
    const r1 = makeRichSession(
      "Tôi đang cân nhắc mua laptop workstation tầm 35 triệu để render Blender.",
      "Đã ghi nhận tiêu chí mua laptop workstation 35 triệu.",
      8
    );
    const r2 = makeRichSession(
      "Máy bàn của tôi dùng PSU 650W sụt áp rail 12V khi chạy tải nặng.",
      "Đã ghi nhận triệu chứng sụt áp rail 12V trên PSU 650W.",
      8
    );
    const r3 = makeRichSession(
      "Hãy phân tích motif organ trong nhạc phim Interstellar của Hans Zimmer.",
      "Đã phân tích cấu trúc motif organ trong Interstellar.",
      8
    );

    const cases = [
      { label: "R1", session: r1, userText: "Vậy phương án đầu tiên có ổn không?", expectedPkg: "HUB-PKG-SHOPPING", marker: "mua laptop workstation tầm 35 triệu" },
      { label: "R2", session: r2, userText: "Kiểm tra tiếp nguyên nhân gốc giúp tôi.", expectedPkg: "HUB-PKG-TECHNICAL", marker: "PSU 650W sụt áp rail 12V" },
      { label: "R3", session: r3, userText: "So sánh thêm đoạn cao trào cuối nữa.", expectedPkg: "HUB-PKG-MEDIA", marker: "nhạc phim Interstellar của Hans Zimmer" },
    ];

    for (const c of cases) {
      const router = semanticMockRouter();
      const main = makeAdapter(() => ({ text: "ok", model: PROFILE.model, usage: USAGE_MAIN }));
      const res = await runCentralHubTurn({
        readFile: readerFromMap(createV22FixtureFiles()),
        history: eligibleHistory(c.session.messages),
        historyContext: c.session,
        userText: c.userText,
        routerAdapter: router.adapter,
        mainAdapter: main.adapter,
      });

      expect(router.requests[0].messages).toHaveLength(19); // 18 historical + 1 current (was 6+1 under slice(-6))
      expect(router.requests[0].messages[0].content).toContain(c.marker);
      expect(router.requests[0].messages.at(-1)?.content).toBe(c.userText);
      expect(res.trace.selectedPackages).toEqual([c.expectedPkg]);
      expect(router.requests[0].messages).toEqual(main.requests[0].messages);
    }
  });

  it("R4-R6: superseded context wins, unrelated old task does not persist, self-sufficient Media ignores old Shopping", async () => {
    // R4: Superseded context
    const r4Session = makeRichSession(
      "Tôi muốn mua laptop, ngân sách mới nhất là 20 triệu.",
      "Đã ghi nhận ngân sách 20 triệu.",
      8,
      {
        7: {
          user: "Đính chính lại nhé: ngân sách mới nhất là 40 triệu cho workstation.",
          assistant: "Đã cập nhật ngân sách mới nhất lên 40 triệu.",
        },
      }
    );
    const r4Router = semanticMockRouter();
    const r4Main = makeAdapter(() => ({ text: "ok", model: PROFILE.model }));
    const r4 = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligibleHistory(r4Session.messages),
      historyContext: r4Session,
      userText: "Dựa theo đó chốt cấu hình cuối cùng giúp tôi.",
      routerAdapter: r4Router.adapter,
      mainAdapter: r4Main.adapter,
    });
    expect(r4.trace.portions?.[0].scope).toContain("40M");
    expect(r4.trace.selectedPackages).toEqual(["HUB-PKG-SHOPPING"]);

    // R5: Unrelated old specialized task -> simple current task routes []
    const r5Session = makeRichSession(
      "Tôi đang cân nhắc mua laptop workstation tầm 35 triệu.",
      "Đã ghi nhận.",
      8
    );
    const r5Router = semanticMockRouter();
    const r5 = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligibleHistory(r5Session.messages),
      historyContext: r5Session,
      userText: "Dịch câu sau sang tiếng Nhật: Xin cảm ơn.",
      routerAdapter: r5Router.adapter,
      mainAdapter: makeAdapter(() => ({ text: "ありがとうございます。", model: PROFILE.model })).adapter,
    });
    expect(r5Router.requests[0].messages).toHaveLength(19);
    expect(r5.trace.selectedPackages).toEqual([]);

    // R6: Old Shopping task -> current self-sufficient Media task routes HUB-PKG-MEDIA ONLY
    const r6Router = semanticMockRouter();
    const r6 = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligibleHistory(r5Session.messages),
      historyContext: r5Session,
      userText: "Phân tích nhịp dựng phim Oppenheimer ở hồi ba.",
      routerAdapter: r6Router.adapter,
      mainAdapter: makeAdapter(() => ({ text: "Media only.", model: PROFILE.model })).adapter,
    });
    expect(r6Router.requests[0].messages).toHaveLength(19);
    expect(r6.trace.selectedPackages).toEqual(["HUB-PKG-MEDIA"]);
  });

  it("Boundary tests: FULL -> BOUNDARY exclusion -> post-boundary visible -> RESTORE FULL + invalid fallback + Router/Main alignment", async () => {
    const base = makeRichSession(
      "Tôi đang cân nhắc mua laptop workstation tầm 35 triệu.",
      "Đã ghi nhận.",
      8,
      {
        7: {
          user: "Lưu ý bổ sung sau ranh giới: ưu tiên màn hình OLED 16 inch.",
          assistant: "Đã ghi nhận ưu tiên màn hình OLED 16 inch.",
        },
      }
    );
    const bounded = boundaryAfterTurn(base, 5); // excludes turns 1..5, keeps turns 6..9 (8 msgs)

    // 1. FULL
    const fullR = semanticMockRouter();
    const fullM = makeAdapter(() => ({ text: "full", model: PROFILE.model }));
    const fullRes = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligibleHistory(base.messages),
      historyContext: base,
      userText: "Vậy phương án đầu tiên có ổn không?",
      routerAdapter: fullR.adapter,
      mainAdapter: fullM.adapter,
    });
    expect(fullR.requests[0].messages).toHaveLength(19);
    expect(fullR.requests[0].messages[0].content).toContain("mua laptop workstation tầm 35 triệu");
    expect(fullR.requests[0].messages).toEqual(fullM.requests[0].messages);
    expect(fullRes.trace.selectedPackages).toEqual(["HUB-PKG-SHOPPING"]);

    // 2. BOUNDARY: pre-boundary excluded, post-boundary visible, storage untouched
    const bR = semanticMockRouter();
    const bM = makeAdapter(() => ({ text: "boundary", model: PROFILE.model }));
    const beforeLen = bounded.messages.length;
    const bRes = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligibleHistory(bounded.messages),
      historyContext: bounded,
      userText: "Vậy phương án đầu tiên có ổn không?",
      routerAdapter: bR.adapter,
      mainAdapter: bM.adapter,
    });
    expect(bounded.messages).toHaveLength(beforeLen);
    expect(bR.requests[0].messages).toHaveLength(9); // turns 6..9 (8) + current (1)
    const bRouterHist = bR.requests[0].messages.slice(0, -1).map((m) => m.content).join("\n");
    expect(bRouterHist).not.toContain("mua laptop workstation tầm 35 triệu");
    expect(bRouterHist).toContain("màn hình OLED 16 inch");
    expect(bR.requests[0].messages).toEqual(bM.requests[0].messages);
    expect(bRes.trace.selectedPackages).toEqual([]);
    expect(bRes.trace.historyContextMode).toBe("boundary");

    // 3. RESTORE FULL
    const restored = useFullHistory(bounded);
    const resR = semanticMockRouter();
    const resM = makeAdapter(() => ({ text: "restored", model: PROFILE.model }));
    const restoredRes = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligibleHistory(restored.messages),
      historyContext: restored,
      userText: "Vậy phương án đầu tiên có ổn không?",
      routerAdapter: resR.adapter,
      mainAdapter: resM.adapter,
    });
    expect(resR.requests[0].messages).toEqual(fullR.requests[0].messages);
    expect(resR.requests[0].messages).toEqual(resM.requests[0].messages);
    expect(restoredRes.trace.selectedPackages).toEqual(["HUB-PKG-SHOPPING"]);

    // 4. INVALID BOUNDARY -> Router and Main both fall back to FULL consistently + single warning
    const invalidSession: ChatSession = {
      ...base,
      historyContextMode: "boundary",
      contextBoundaryAfterMessageId: "non-existent-anchor",
    };
    const invR = semanticMockRouter();
    const invM = makeAdapter(() => ({ text: "invalid fallback", model: PROFILE.model }));
    const invRes = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligibleHistory(invalidSession.messages),
      historyContext: invalidSession,
      userText: "Vậy phương án đầu tiên có ổn không?",
      routerAdapter: invR.adapter,
      mainAdapter: invM.adapter,
    });
    expect(invR.requests[0].messages).toEqual(fullR.requests[0].messages);
    expect(invR.requests[0].messages).toEqual(invM.requests[0].messages);
    expect(invRes.trace.historyContextMode).toBe("full");
    expect(
      invRes.trace.warnings.filter((w) => w === INVALID_HISTORY_BOUNDARY_WARNING)
    ).toHaveLength(1);
    expect(resolveMainHistory).toBe(resolveActiveHistory);

    // 5. Error-message eligibility + single current user message + /AT isolation
    const withError: ChatSession = {
      ...base,
      messages: [
        ...base.messages,
        {
          id: "err1",
          role: "assistant",
          content: "FAILED_ERROR_MESSAGE_DO_NOT_SEND",
          error: "timeout",
          createdAt: "2026-12-04T00:15:00.000Z",
        },
      ],
    };
    const errR = semanticMockRouter();
    const errM = makeAdapter(() => ({ text: "ok", model: PROFILE.model }));
    await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligibleHistory(withError.messages),
      historyContext: withError,
      userText: "Current unique prompt #1",
      routerAdapter: errR.adapter,
      mainAdapter: errM.adapter,
    });
    expect(JSON.stringify(errR.requests[0].messages)).not.toContain("FAILED_ERROR_MESSAGE_DO_NOT_SEND");
    expect(
      errR.requests[0].messages.filter((m) => m.content === "Current unique prompt #1")
    ).toHaveLength(1);
    expect(errR.requests[0].messages).toEqual(errM.requests[0].messages);

    // /AT does not invoke Router at all
    const atRouterSpy = vi.fn(async () => ({
      text: "must not run",
      model: PROFILE.model,
    }));
    const atRouter: ModelAdapter = {
      profile: PROFILE,
      complete: atRouterSpy,
      stream: atRouterSpy,
      testConnection: async () => ({ ok: true, detail: "ok" }),
    };
    const atMain = makeAdapter(() => ({ text: "Authored", model: PROFILE.model }));
    await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligibleHistory(base.messages),
      historyContext: base,
      userText: "/AT\nBuild a prompt",
      routerAdapter: atRouter,
      mainAdapter: atMain.adapter,
    });
    expect(atRouterSpy).not.toHaveBeenCalled();
    expect(atMain.requests[0].messages).toEqual([{ role: "user", content: "/AT\nBuild a prompt" }]);
  });

  it("Payload measurement: compares old slice(-6), new FULL, and BOUNDARY on controlled R1 fixture", async () => {
    const r1 = makeRichSession(
      "Tôi đang cân nhắc mua laptop workstation tầm 35 triệu để render Blender.",
      "Đã ghi nhận tiêu chí mua laptop workstation 35 triệu.",
      8
    );
    const eligible = eligibleHistory(r1.messages);
    const oldSlice6 = eligible.slice(-6);
    const bounded = boundaryAfterTurn(r1, 5);

    const fullR = semanticMockRouter();
    const fullM = makeAdapter(() => ({ text: "ok", model: PROFILE.model }));
    await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligible,
      historyContext: r1,
      userText: "Vậy phương án đầu tiên có ổn không?",
      routerAdapter: fullR.adapter,
      mainAdapter: fullM.adapter,
    });

    const bR = semanticMockRouter();
    const bM = makeAdapter(() => ({ text: "ok", model: PROFILE.model }));
    await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: eligibleHistory(bounded.messages),
      historyContext: bounded,
      userText: "Vậy phương án đầu tiên có ổn không?",
      routerAdapter: bR.adapter,
      mainAdapter: bM.adapter,
    });

    const oldStats = { messages: oldSlice6.length, bytes: utf8Bytes(oldSlice6) };
    const fullHist = fullR.requests[0].messages.slice(0, -1);
    const fullStats = { messages: fullHist.length, bytes: utf8Bytes(fullHist) };
    const boundaryHist = bR.requests[0].messages.slice(0, -1);
    const boundaryStats = { messages: boundaryHist.length, bytes: utf8Bytes(boundaryHist) };

    expect(oldStats).toEqual({ messages: 6, bytes: utf8Bytes(oldSlice6) });
    expect(fullStats.messages).toBe(18);
    expect(fullStats.bytes).toBeGreaterThan(oldStats.bytes);
    expect(boundaryStats.messages).toBe(8);
    expect(boundaryStats.bytes).toBeLessThan(fullStats.bytes);

    console.log(
      `M63B7_ROUTER_PAYLOAD OLD_SLICE6=${oldStats.messages}msgs/${oldStats.bytes}B NEW_FULL=${fullStats.messages}msgs/${fullStats.bytes}B BOUNDARY=${boundaryStats.messages}msgs/${boundaryStats.bytes}B`
    );
  });
});
