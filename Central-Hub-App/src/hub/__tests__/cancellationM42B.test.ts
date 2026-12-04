import http from "node:http";
import type { AddressInfo } from "node:net";
import { describe, expect, it, vi } from "vitest";
import { ClaudeCliAdapter } from "../../adapters/cliClaude";
import { CodexCliAdapter } from "../../adapters/cliCodex";
import { isQuotaOrRateLimitError, runWithCliFallback } from "../../adapters/fallback";
import { OpenAICompatibleAdapter, type HttpTransport } from "../../adapters/openaiCompat";
import {
  classifyExecutionError,
  isUserCancelledError,
  NATIVE_CANCEL_POST_DISPATCH_PREFIX,
  NATIVE_CANCEL_PRE_DISPATCH_PREFIX,
  normalizeCancellationOrExecutionError,
  UserCancelledError,
  type ModelAdapter,
  type ModelRequest,
  type ModelResponse,
} from "../../adapters/types";
import { runLocalToolLoopAis } from "../../ais/aisEngine";
import { createMinimalAisContract } from "../../ais/contract";
import type { AisTransport, BraveSearchHit } from "../../ais/types";
import { runWithNativeCancel } from "../../bridge/tauriBridge";
import {
  applyTurnCancelledToSessions,
  finalizeResolvedTurnOutcome,
  restoreDraftIfEmpty,
  setSessionDraft,
} from "../chatInteraction";
import { runCentralHubTurn } from "../orchestrator";
import { createNewSession, DEFAULT_APP_SETTINGS, PersistenceSaveTracker } from "../persistence";
import type { ProviderProfile } from "../types";
import { createV22FixtureFiles, readerFromMap } from "./fixtures";

const mockReadFile = readerFromMap(createV22FixtureFiles());

function makeApiProfile(id: string, baseUrl: string): ProviderProfile {
  return {
    id,
    name: `API ${id}`,
    kind: "openai-compatible",
    baseUrl,
    model: "test-model",
    apiMode: "chat_completions",
    secretRef: "",
    supportsTemperature: true,
    supportsJsonMode: true,
    streaming: true,
  };
}

function makeCliProfile(id: string, kind: "cli-codex" | "cli-claude"): ProviderProfile {
  return {
    id,
    name: kind === "cli-codex" ? "Codex CLI" : "Claude CLI",
    kind,
    baseUrl: "",
    model: "test-cli-model",
    apiMode: "chat_completions",
    secretRef: "",
    supportsTemperature: false,
    supportsJsonMode: true,
    streaming: true,
  };
}

/**
 * Node fetch-based HttpTransport honoring AbortSignal for real loopback HTTP fixture tests.
 */
function createAbortableNodeHttpTransport(): HttpTransport {
  return {
    async json(payload, signal) {
      if (signal?.aborted) {
        throw new UserCancelledError("not_executed");
      }
      try {
        const res = await fetch(payload.url, {
          method: payload.method,
          headers: { "Content-Type": "application/json", ...(payload.headers ?? {}) },
          body: payload.body,
          signal,
        });
        const body = await res.text();
        return { status: res.status, body };
      } catch (err) {
        if (signal?.aborted) {
          throw new UserCancelledError("execution_unknown", "Aborted HTTP JSON after dispatch");
        }
        throw err;
      }
    },
    async stream(payload, onLine, signal) {
      if (signal?.aborted) {
        throw new UserCancelledError("not_executed");
      }
      try {
        const res = await fetch(payload.url, {
          method: payload.method,
          headers: { "Content-Type": "application/json", ...(payload.headers ?? {}) },
          body: payload.body,
          signal,
        });
        if (res.status >= 400 || !res.body) {
          return { status: res.status, body: await res.text() };
        }
        const reader = res.body.getReader();
        const decoder = new TextDecoder();
        let buf = "";
        while (true) {
          if (signal?.aborted) {
            await reader.cancel().catch(() => {});
            throw new UserCancelledError("execution_unknown", "Aborted HTTP stream after dispatch");
          }
          const { done, value } = await reader.read();
          if (done) break;
          buf += decoder.decode(value, { stream: true });
          let idx: number;
          while ((idx = buf.indexOf("\n")) !== -1) {
            const line = buf.slice(0, idx).replace(/\r$/, "");
            buf = buf.slice(idx + 1);
            if (!signal?.aborted) {
              onLine(line);
            }
          }
        }
        return { status: res.status, body: "" };
      } catch (err) {
        if (signal?.aborted) {
          throw new UserCancelledError("execution_unknown", "Aborted HTTP stream after dispatch");
        }
        throw err;
      }
    },
  };
}

async function withLoopbackServer<T>(
  handler: http.RequestListener,
  fn: (baseUrl: string) => Promise<T>
): Promise<T> {
  const server = http.createServer(handler);
  await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", () => resolve()));
  const { port } = server.address() as AddressInfo;
  try {
    return await fn(`http://127.0.0.1:${port}/v1`);
  } finally {
    await new Promise<void>((resolve) => server.close(() => resolve()));
  }
}

describe("M4.2B Safe Stop / Cancellation", () => {
  it("classifies pre-dispatch cancel as not_executed, post-dispatch cancel as execution_unknown, and keeps timeout distinct", () => {
    const pre = normalizeCancellationOrExecutionError(
      new Error(`${NATIVE_CANCEL_PRE_DISPATCH_PREFIX} cancelled before network`)
    );
    expect(isUserCancelledError(pre)).toBe(true);
    expect(pre.executionState).toBe("not_executed");

    const post = normalizeCancellationOrExecutionError(
      new Error(`${NATIVE_CANCEL_POST_DISPATCH_PREFIX} cancelled mid-stream`)
    );
    expect(isUserCancelledError(post)).toBe(true);
    expect(post.executionState).toBe("execution_unknown");

    const timeoutErr = new Error("Codex CLI quá thời gian phản hồi (180s).");
    expect(isUserCancelledError(timeoutErr)).toBe(false);
    expect(classifyExecutionError(timeoutErr)).toBe("execution_unknown");
  });

  it("cancels an active loopback HTTP streaming request promptly and blocks later chunks", async () => {
    const serverTimers: NodeJS.Timeout[] = [];
    try {
      await withLoopbackServer(
        (_req, res) => {
          res.writeHead(200, { "Content-Type": "text/event-stream", Connection: "close" });
          res.write(
            `data: ${JSON.stringify({ choices: [{ delta: { content: "Chunk1 " }, finish_reason: null }] })}\n\n`
          );
          const t = setTimeout(() => {
            if (!res.writableEnded) {
              res.write(
                `data: ${JSON.stringify({ choices: [{ delta: { content: "LateChunk2" }, finish_reason: null }] })}\n\n`
              );
              res.end();
            }
          }, 500);
          serverTimers.push(t);
        },
        async (baseUrl) => {
          const adapter = new OpenAICompatibleAdapter(
            makeApiProfile("api-stream", baseUrl),
            createAbortableNodeHttpTransport()
          );
          const controller = new AbortController();
          const received: string[] = [];
          const started = Date.now();

          let caught: unknown = null;
          try {
            await adapter.stream(
              {
                instructions: "test",
                messages: [{ role: "user", content: "hi" }],
                signal: controller.signal,
              },
              (delta) => {
                received.push(delta);
                controller.abort();
              }
            );
          } catch (err) {
            caught = err;
          }

          expect(Date.now() - started).toBeLessThan(1000);
          expect(isUserCancelledError(caught)).toBe(true);
          expect((caught as UserCancelledError).executionState).toBe("execution_unknown");
          expect(received).toEqual(["Chunk1 "]);
        }
      );
    } finally {
      serverTimers.forEach(clearTimeout);
    }
  });

  it("cancels an active delayed loopback HTTP JSON request after server hit as execution_unknown", async () => {
    let serverHit = false;
    const serverTimers: NodeJS.Timeout[] = [];
    let notifyHit: (() => void) | null = null;
    const hitPromise = new Promise<void>((resolve) => {
      notifyHit = resolve;
    });

    try {
      await withLoopbackServer(
        (_req, res) => {
          serverHit = true;
          notifyHit?.();
          const t = setTimeout(() => {
            if (!res.writableEnded) {
              res.writeHead(200, { "Content-Type": "application/json" });
              res.end(JSON.stringify({ choices: [{ message: { content: "too late" } }] }));
            }
          }, 5000);
          serverTimers.push(t);
        },
        async (baseUrl) => {
          const adapter = new OpenAICompatibleAdapter(
            makeApiProfile("api-json", baseUrl),
            createAbortableNodeHttpTransport()
          );
          const controller = new AbortController();
          const started = Date.now();

          void hitPromise.then(() => controller.abort());

          let caught: unknown = null;
          try {
            await adapter.complete({
              instructions: "test",
              messages: [{ role: "user", content: "hi" }],
              signal: controller.signal,
            });
          } catch (err) {
            caught = err;
          }

          expect(serverHit).toBe(true);
          expect(Date.now() - started).toBeLessThan(1500);
          expect(isUserCancelledError(caught)).toBe(true);
          expect((caught as UserCancelledError).executionState).toBe("execution_unknown");
        }
      );
    } finally {
      serverTimers.forEach(clearTimeout);
    }
  });

  it("never triggers CLI -> API fallback on user cancellation across Codex, Claude, and AIS cli_native", async () => {
    // Even if an error message contains rate-limit keywords, typed cancellation must NEVER classify as quota
    const trickyCancel = new UserCancelledError(
      "execution_unknown",
      "429 rate limit cancelled by user"
    );
    expect(isQuotaOrRateLimitError(trickyCancel)).toBe(false);

    const fallbackComplete = vi.fn(async (): Promise<ModelResponse> => ({
      text: "should never run",
      model: "fallback-api",
    }));
    const fallbackAdapter: ModelAdapter = {
      profile: makeApiProfile("fallback-api", "http://127.0.0.1:1/v1"),
      complete: fallbackComplete,
      stream: vi.fn(async () => ({ text: "never", model: "fallback-api" })),
      testConnection: async () => ({ ok: true, detail: "ok" }),
    };

    const codexAdapter = new CodexCliAdapter(makeCliProfile("codex", "cli-codex"), {
      checkTool: async () => ({ available: true, path: "codex", version: "1.0" }),
      runProcess: async () => ({ exitCode: 0, stderr: "" }),
      codexTurn: async () => {
        throw new Error(`${NATIVE_CANCEL_POST_DISPATCH_PREFIX} codex stopped`);
      },
    });

    const claudeAdapter = new ClaudeCliAdapter(makeCliProfile("claude", "cli-claude"), {
      checkTool: async () => ({ available: true, path: "claude", version: "1.0" }),
      runProcess: async () => {
        throw new Error(`${NATIVE_CANCEL_POST_DISPATCH_PREFIX} claude stopped`);
      },
      codexTurn: async () => ({ text: "" }),
    });

    for (const cliAdapter of [codexAdapter, claudeAdapter]) {
      let caught: unknown = null;
      try {
        await runWithCliFallback({
          phase: "main",
          primaryAdapter: cliAdapter,
          fallbackApiAdapter: fallbackAdapter,
          fallbackEnabled: true,
          execute: (a) =>
            a.complete({
              instructions: "test",
              messages: [{ role: "user", content: "hello" }],
            }),
        });
      } catch (err) {
        caught = err;
      }
      expect(isUserCancelledError(caught)).toBe(true);
      expect((caught as UserCancelledError).executionState).toBe("execution_unknown");
    }

    // Also test AIS cli_native cancellation inside runCentralHubTurn
    const mainStreamSpy = vi.fn(async (): Promise<ModelResponse> => ({
      text: "main should not run",
      model: "main",
    }));
    const braveSearchSpy = vi.fn(async (): Promise<BraveSearchHit[]> => []);

    const routerAdapter: ModelAdapter = {
      profile: makeApiProfile("router", "http://127.0.0.1:1/v1"),
      complete: async (req: ModelRequest): Promise<ModelResponse> => {
        if (req.instructions.includes("AIS 2.0 Search Contract")) {
          return {
            text: JSON.stringify({
              delegated_operation: "verify",
              delegated_stage: "search",
              evidence_purpose: "verify price",
              mode: "VERIFY",
              depth: "NORMAL",
              question: { target: "test price", time_version: "2026", conditions: [], inclusions: [], exclusions: [] },
              known: { roles: [], facts: [], definitions: [], assumptions: [], supplied_sources: [] },
              decisive_unknowns: ["price"],
              source_authority: { required_type: "official", evidentiary_scope: "current" },
              update_scope: { allowed: [], protected: [] },
              stop_condition: "verified",
              research_strategy: { quality_target: "official", coverage_expectations: "core" },
              fresh_execution_required: true,
              explicit_reuse_allowed: false,
            }),
            model: "router",
          };
        }
        return {
          text: JSON.stringify({
            hub: { evidence: { needed: true, requirements: [{ id: "E1", scope: "check price" }] } },
            portions: [
              {
                id: "P1",
                scope: "check price",
                selected_packages: [],
                evidence_requirement_ids: ["E1"],
                reason: "needs web",
              },
            ],
          }),
          model: "router",
        };
      },
      stream: mainStreamSpy,
      testConnection: async () => ({ ok: true, detail: "ok" }),
    };

    const aisTransport: AisTransport = {
      hasBraveKey: async () => true,
      braveSearch: braveSearchSpy,
      fetchPage: async () => ({
        finalUrl: "https://example.org",
        status: 200,
        contentType: "text/html",
        body: "<p>unused</p>",
        truncated: false,
      }),
      readCache: async () => ({ status: "miss" }),
      writeCache: async () => {},
      codexSearchTurn: async () => {
        throw new UserCancelledError(
          "execution_unknown",
          "429 rate limit — stopped by user"
        );
      },
      claudeSearchTurn: async () => ({
        text: "{}",
        observedSearchQueries: [],
        observedSearchUrls: [],
        observedReadUrls: [],
      }),
    };

    let aisCancelErr: unknown = null;
    try {
      await runCentralHubTurn({
        readFile: mockReadFile,
        history: [],
        userText: "/SEARCH check price",
        routerAdapter,
        mainAdapter: routerAdapter,
        fallbackApiAdapter: fallbackAdapter,
        aisCliProfile: makeCliProfile("codex-ais", "cli-codex"),
        aisSettings: {
          preferredMode: "cli_native",
          preferredCliProfileId: "codex-ais",
          fallbackLocalMode: "local_pipeline",
          braveSecretRef: "ais:brave",
        },
        fallbackSettings: { enabled: true, apiProfileId: "fallback-api" },
        aisTransport,
      });
    } catch (err) {
      aisCancelErr = err;
    }

    expect(isUserCancelledError(aisCancelErr)).toBe(true);
    expect((aisCancelErr as UserCancelledError).executionState).toBe("execution_unknown");
    expect(fallbackComplete).toHaveBeenCalledTimes(0);
    expect(braveSearchSpy).toHaveBeenCalledTimes(0);
    expect(mainStreamSpy).toHaveBeenCalledTimes(0);
  });

  it("stops AIS local pipeline mid-step, preserves completed READ 1, marks active READ 2 UNKNOWN, leaves READ 3 NOT_EXECUTED, and never starts Main", async () => {
    const controller = new AbortController();
    const fetchedUrls: string[] = [];
    const mainStreamSpy = vi.fn(async (): Promise<ModelResponse> => ({
      text: "should never generate",
      model: "main",
    }));

    const routerAdapter: ModelAdapter = {
      profile: makeApiProfile("router", "http://127.0.0.1:1/v1"),
      complete: async (req: ModelRequest): Promise<ModelResponse> => {
        if (req.instructions.includes("Rewrite the locked target")) {
          return { text: JSON.stringify({ rewritten_query: "test query" }), model: "router" };
        }
        if (req.instructions.includes("AIS 2.0 Search Contract")) {
          return {
            text: JSON.stringify({
              delegated_operation: "research",
              delegated_stage: "search",
              evidence_purpose: "check docs",
              mode: "RESEARCH",
              depth: "NORMAL",
              question: { target: "test docs", time_version: "2026", conditions: [], inclusions: [], exclusions: [] },
              known: { roles: [], facts: [], definitions: [], assumptions: [], supplied_sources: [] },
              decisive_unknowns: ["spec"],
              source_authority: { required_type: "official", evidentiary_scope: "current" },
              update_scope: { allowed: [], protected: [] },
              stop_condition: "supported",
              research_strategy: { quality_target: "primary", coverage_expectations: "core" },
              fresh_execution_required: true,
              explicit_reuse_allowed: false,
            }),
            model: "router",
          };
        }
        return {
          text: JSON.stringify({
            hub: { evidence: { needed: true, requirements: [{ id: "E1", scope: "check docs" }] } },
            portions: [
              {
                id: "P1",
                scope: "check docs",
                selected_packages: [],
                evidence_requirement_ids: ["E1"],
                reason: "needs web",
              },
            ],
          }),
          model: "router",
        };
      },
      stream: mainStreamSpy,
      testConnection: async () => ({ ok: true, detail: "ok" }),
    };

    const aisTransport: AisTransport = {
      hasBraveKey: async () => true,
      braveSearch: async () => [
        { title: "Doc 1", url: "https://example.org/doc1", description: "test docs one" },
        { title: "Doc 2", url: "https://example.org/doc2", description: "test docs two" },
        { title: "Doc 3", url: "https://example.org/doc3", description: "test docs three" },
      ],
      fetchPage: async (url, _timeout, signal) => {
        fetchedUrls.push(url);
        if (url.endsWith("/doc1")) {
          return {
            finalUrl: url,
            status: 200,
            contentType: "text/html",
            body: "<html><body><main>Readable documentation content from doc 1 with details.</main></body></html>",
            truncated: false,
          };
        }
        if (url.endsWith("/doc2")) {
          // Trigger Stop while READ 2 is active
          controller.abort();
          if (signal?.aborted) {
            throw new UserCancelledError("execution_unknown", "Aborted during READ 2");
          }
        }
        throw new Error("READ 3 must never be fetched");
      },
      readCache: async () => ({ status: "miss" }),
      writeCache: async () => {},
      codexSearchTurn: async () => ({ text: "" }),
      claudeSearchTurn: async () => ({
        text: "",
        observedSearchQueries: [],
        observedSearchUrls: [],
        observedReadUrls: [],
      }),
    };

    let caught: unknown = null;
    try {
      await runCentralHubTurn({
        readFile: mockReadFile,
        history: [],
        userText: "/SEARCH test docs",
        routerAdapter,
        mainAdapter: routerAdapter,
        aisSettings: {
          preferredMode: "local_pipeline",
          preferredCliProfileId: null,
          fallbackLocalMode: "local_pipeline",
          braveSecretRef: "ais:brave",
        },
        aisTransport,
        signal: controller.signal,
      });
    } catch (err) {
      caught = err;
    }

    expect(isUserCancelledError(caught)).toBe(true);
    const cancelErr = caught as UserCancelledError;
    expect(cancelErr.executionState).toBe("execution_unknown");
    expect(mainStreamSpy).toHaveBeenCalledTimes(0);

    // READ 3 was NEVER dispatched
    expect(fetchedUrls).toEqual(["https://example.org/doc1", "https://example.org/doc2"]);

    // Verify preserved partial AIS evidence & per-action truth
    const partialAis = cancelErr.partialAis!;
    expect(partialAis).toBeDefined();
    expect(partialAis.status).toBe("PARTIAL");
    expect(partialAis.actualReads?.length).toBe(1);
    expect(partialAis.actualReads?.[0].url).toBe("https://example.org/doc1");

    const actions = partialAis.actionsPerformed ?? [];
    expect(actions.find((a) => a.action === "SEARCH")?.status).toBe("EXECUTED");
    expect(actions.find((a) => a.target === "https://example.org/doc1")?.status).toBe("EXECUTED");
    expect(actions.find((a) => a.target === "https://example.org/doc2")?.status).toBe("UNKNOWN");
    expect(actions.find((a) => a.target === "https://example.org/doc3")?.status).toBe(
      "NOT_EXECUTED"
    );

    // Trace provenance records AIS unknown + Main not_executed
    const steps = cancelErr.partialTrace?.executionSteps ?? [];
    expect(steps.find((s) => s.phase === "ais")?.state).toBe("execution_unknown");
    expect(steps.find((s) => s.phase === "main")?.state).toBe("not_executed");
  });

  it("stops AIS local tool loop between iterations and suppresses future steps", async () => {
    const controller = new AbortController();
    let stepCalls = 0;
    const fetchPageSpy = vi.fn(async () => ({
      finalUrl: "https://example.org/page",
      status: 200,
      contentType: "text/html",
      body: "<p>unused</p>",
      truncated: false,
    }));

    const adapter: ModelAdapter = {
      profile: makeApiProfile("loop", "http://127.0.0.1:1/v1"),
      complete: async (): Promise<ModelResponse> => {
        stepCalls += 1;
        if (stepCalls === 1) {
          return {
            text: JSON.stringify({ action: "ais_search", query: "rust job object" }),
            model: "loop",
          };
        }
        throw new Error("Step 2 must not run after abort");
      },
      stream: async () => ({ text: "", model: "loop" }),
      testConnection: async () => ({ ok: true, detail: "ok" }),
    };

    const transport: AisTransport = {
      hasBraveKey: async () => true,
      braveSearch: async () => {
        // Abort right after step 1 search completes
        controller.abort();
        return [{ title: "Result", url: "https://example.org/page", description: "desc" }];
      },
      fetchPage: fetchPageSpy,
      readCache: async () => ({ status: "miss" }),
      writeCache: async () => {},
      codexSearchTurn: async () => ({ text: "" }),
      claudeSearchTurn: async () => ({
        text: "",
        observedSearchQueries: [],
        observedSearchUrls: [],
        observedReadUrls: [],
      }),
    };

    let caught: unknown = null;
    try {
      await runLocalToolLoopAis({
        aisPipelineContract: "# AIS",
        contract: createMinimalAisContract({ target: "rust job object", freshExecutionRequired: true }),
        braveSecretRef: "ais:brave",
        modelAdapter: adapter,
        transport,
        signal: controller.signal,
      });
    } catch (err) {
      caught = err;
    }

    expect(isUserCancelledError(caught)).toBe(true);
    expect(stepCalls).toBe(1);
    expect(fetchPageSpy).toHaveBeenCalledTimes(0);
    const partial = (caught as UserCancelledError).partialAis!;
    expect(partial.status).toBe("PARTIAL");
    expect(partial.actionsPerformed?.find((a) => a.action === "SEARCH")?.status).toBe("EXECUTED");
  });

  it("suppresses late stream deltas after AbortSignal fires", async () => {
    const controller = new AbortController();
    const uiDeltas: string[] = [];

    const transport: HttpTransport = {
      json: async () => ({ status: 200, body: "{}" }),
      stream: async (_payload, onLine, signal) => {
        onLine(
          `data: ${JSON.stringify({ choices: [{ delta: { content: "BeforeStop" }, finish_reason: null }] })}`
        );
        controller.abort();
        // Simulate a late race event arriving right after abort
        onLine(
          `data: ${JSON.stringify({ choices: [{ delta: { content: "LateDeltaMustBeDropped" }, finish_reason: null }] })}`
        );
        if (signal?.aborted) {
          throw new UserCancelledError("execution_unknown");
        }
        return { status: 200, body: "" };
      },
    };

    const adapter = new OpenAICompatibleAdapter(
      makeApiProfile("late-test", "http://127.0.0.1:1/v1"),
      transport
    );

    let caught: unknown = null;
    try {
      await adapter.stream(
        {
          instructions: "test",
          messages: [{ role: "user", content: "hi" }],
          signal: controller.signal,
        },
        (d) => uiDeltas.push(d)
      );
    } catch (err) {
      caught = err;
    }

    expect(isUserCancelledError(caught)).toBe(true);
    expect(uiDeltas).toEqual(["BeforeStop"]);
  });

  it("builds honest cancellation notices, preserves prompt recovery without overwriting newer drafts, and respects M4.1 PersistenceSaveTracker", async () => {
    const baseSession = createNewSession("2026-12-03T06:00:00.000Z");

    // 1. Post-dispatch cancellation notice
    const afterPostCancel = applyTurnCancelledToSessions({
      sessions: [baseSession],
      targetSessionId: baseSession.id,
      sentPrompt: "Prompt bị dừng giữa chừng",
      executionState: "execution_unknown",
      nowIso: "2026-12-03T06:00:05.000Z",
    });
    const postMsg = afterPostCancel[0].messages[0];
    expect(afterPostCancel[0].messages).toHaveLength(1);
    expect(postMsg.role).toBe("assistant");
    expect(postMsg.error).toContain("user_cancelled");
    expect(postMsg.executionState).toBe("execution_unknown");
    expect(postMsg.retryText).toBe("Prompt bị dừng giữa chừng");
    expect(postMsg.content).toContain("Đã dừng theo yêu cầu.");
    expect(postMsg.content).toContain("phía provider có thể vẫn tiếp tục xử lý");
    expect(postMsg.content).not.toContain("Đã hủy hoàn toàn");

    // 2. Pre-dispatch cancellation notice
    const afterPreCancel = applyTurnCancelledToSessions({
      sessions: [baseSession],
      targetSessionId: baseSession.id,
      sentPrompt: "Prompt dừng sớm",
      executionState: "not_executed",
      nowIso: "2026-12-03T06:00:06.000Z",
    });
    const preMsg = afterPreCancel[0].messages[0];
    expect(preMsg.executionState).toBe("not_executed");
    expect(preMsg.content).toContain("trước khi gửi ra bên ngoài");

    // 3. Draft recovery does not overwrite a newer draft
    const emptyDrafts: Record<string, string> = {};
    const restored = restoreDraftIfEmpty(emptyDrafts, baseSession.id, "Prompt cũ");
    expect(restored[baseSession.id]).toBe("Prompt cũ");

    const newerDrafts = setSessionDraft({}, baseSession.id, "Người dùng đã gõ câu mới");
    const keptNewer = restoreDraftIfEmpty(newerDrafts, baseSession.id, "Prompt cũ");
    expect(keptNewer[baseSession.id]).toBe("Người dùng đã gõ câu mới");

    // 4. Persistence failure after cancellation keeps RAM state and surfaces M4.1 save error
    const tracker = new PersistenceSaveTracker([baseSession], DEFAULT_APP_SETTINGS);
    await tracker.saveSessionsTracked(afterPostCancel, async () => {
      throw new Error("disk full simulated");
    });
    expect(tracker.state.errorMessage).toContain("disk full simulated");
    expect(tracker.state.hasUnpersistedChanges).toBe(true);
    expect(tracker.state.sessions).toEqual(afterPostCancel);
  });

  it("handles pre-dispatch turn cancellation as not_executed without invoking Router or Main, and respects deterministic terminal-success-wins race", async () => {
    const routerSpy = vi.fn(async (): Promise<ModelResponse> => ({
      text: "{}",
      model: "router",
    }));
    const mainSpy = vi.fn(async (): Promise<ModelResponse> => ({
      text: "answer",
      model: "main",
    }));
    const adapter: ModelAdapter = {
      profile: makeApiProfile("pre-check", "http://127.0.0.1:1/v1"),
      complete: routerSpy,
      stream: mainSpy,
      testConnection: async () => ({ ok: true, detail: "ok" }),
    };

    // 1. Pre-dispatch cancellation -> not_executed, zero external calls
    const aborted = new AbortController();
    aborted.abort();
    let preErr: unknown = null;
    try {
      await runCentralHubTurn({
        readFile: mockReadFile,
        history: [],
        userText: "xin chào",
        routerAdapter: adapter,
        mainAdapter: adapter,
        signal: aborted.signal,
      });
    } catch (err) {
      preErr = err;
    }
    expect(isUserCancelledError(preErr)).toBe(true);
    expect((preErr as UserCancelledError).executionState).toBe("not_executed");
    expect(routerSpy).toHaveBeenCalledTimes(0);
    expect(mainSpy).toHaveBeenCalledTimes(0);

    // 2. Deterministic terminal race on Codex CLI: trusted terminal result returned right as abort fires wins
    const raceController = new AbortController();
    const codexRace = new CodexCliAdapter(makeCliProfile("codex-race", "cli-codex"), {
      checkTool: async () => ({ available: true, path: "codex", version: "1.0" }),
      runProcess: async () => ({ exitCode: 0, stderr: "" }),
      codexTurn: async (_req, onDelta) => {
        onDelta?.("Trusted final answer");
        // Terminal result already observed, then abort fires right on return boundary
        raceController.abort();
        return { text: "Trusted final answer" };
      },
    });
    const raceRes = await codexRace.stream(
      {
        instructions: "test",
        messages: [{ role: "user", content: "hi" }],
        signal: raceController.signal,
      },
      () => {}
    );
    expect(raceRes.text).toBe("Trusted final answer");
  });

  it("rejects late native success as UserCancelledError(execution_unknown) with diagnostic when cancel_request IPC fails", async () => {
    const controller = new AbortController();
    let resolveNativeRun!: (val: { status: number; body: string }) => void;
    const nativePromise = new Promise<{ status: number; body: string }>((resolve) => {
      resolveNativeRun = resolve;
    });

    const failingCancelIpc = vi.fn(async () => {
      throw new Error("IPC cancel_request unavailable");
    });

    const pending = runWithNativeCancel(
      "http_cancel_ipc_fail",
      controller.signal,
      () => nativePromise,
      failingCancelIpc
    );

    // User clicks Stop while native run is in flight -> cancel IPC fails -> native run resolves late
    controller.abort();
    await Promise.resolve();
    resolveNativeRun({ status: 200, body: '{"choices":[{"message":{"content":"late success"}}]}' });

    let caught: unknown = null;
    try {
      await pending;
    } catch (err) {
      caught = err;
    }

    expect(failingCancelIpc).toHaveBeenCalledWith("http_cancel_ipc_fail");
    expect(isUserCancelledError(caught)).toBe(true);
    const cancelErr = caught as UserCancelledError;
    expect(cancelErr.executionState).toBe("execution_unknown");
    expect(cancelErr.message).toContain("Stop was requested but native cancellation signalling failed");
    expect(cancelErr.message).toContain("IPC cancel_request unavailable");

    // Race rule check: trusted terminal result resolving BEFORE cancellation still succeeds
    const okController = new AbortController();
    const okVal = await runWithNativeCancel(
      "http_terminal_before_cancel",
      okController.signal,
      async () => ({ status: 200, body: "trusted" }),
      failingCancelIpc
    );
    expect(okVal).toEqual({ status: 200, body: "trusted" });
  });

  it("never triggers API fallback when CLI cancel signalling fails and underlying CLI resolves or errors late", async () => {
    const fallbackComplete = vi.fn(async (): Promise<ModelResponse> => ({
      text: "fallback must never run",
      model: "fallback-api",
    }));
    const fallbackAdapter: ModelAdapter = {
      profile: makeApiProfile("fallback-api", "http://127.0.0.1:1/v1"),
      complete: fallbackComplete,
      stream: vi.fn(async () => ({ text: "never", model: "fallback-api" })),
      testConnection: async () => ({ ok: true, detail: "ok" }),
    };

    const failingCancelIpc = vi.fn(async () => {
      throw new Error("IPC channel closed");
    });

    // Case A: CLI resolves late after abort + cancel IPC failure
    const controllerA = new AbortController();
    const cliLateSuccess = new CodexCliAdapter(makeCliProfile("codex-a", "cli-codex"), {
      checkTool: async () => ({ available: true, path: "codex", version: "1.0" }),
      runProcess: async () => ({ exitCode: 0, stderr: "" }),
      codexTurn: (_req, _onDelta, signal) =>
        runWithNativeCancel(
          "codex_late_ok",
          signal,
          () =>
            new Promise((resolve) => {
              setTimeout(() => resolve({ text: "late codex answer" }), 20);
            }),
          failingCancelIpc
        ),
    });

    let errA: unknown = null;
    try {
      const p = runWithCliFallback({
        phase: "main",
        primaryAdapter: cliLateSuccess,
        fallbackApiAdapter: fallbackAdapter,
        fallbackEnabled: true,
        signal: controllerA.signal,
        execute: (a) =>
          a.complete({
            instructions: "test",
            messages: [{ role: "user", content: "hi" }],
            signal: controllerA.signal,
          }),
      });
      controllerA.abort();
      await p;
    } catch (err) {
      errA = err;
    }

    expect(isUserCancelledError(errA)).toBe(true);
    expect((errA as UserCancelledError).executionState).toBe("execution_unknown");
    expect((errA as UserCancelledError).message).toContain(
      "Stop was requested but native cancellation signalling failed"
    );
    expect(fallbackComplete).toHaveBeenCalledTimes(0);

    // Case B: CLI rejects late with rate-limit wording after abort + cancel IPC failure
    const controllerB = new AbortController();
    const cliLateRateLimitErr = new CodexCliAdapter(makeCliProfile("codex-b", "cli-codex"), {
      checkTool: async () => ({ available: true, path: "codex", version: "1.0" }),
      runProcess: async () => ({ exitCode: 0, stderr: "" }),
      codexTurn: (_req, _onDelta, signal) =>
        runWithNativeCancel(
          "codex_late_err",
          signal,
          () =>
            new Promise((_resolve, reject) => {
              setTimeout(() => reject(new Error("HTTP 429 rate limit exceeded")), 20);
            }),
          failingCancelIpc
        ),
    });

    let errB: unknown = null;
    try {
      const p = runWithCliFallback({
        phase: "main",
        primaryAdapter: cliLateRateLimitErr,
        fallbackApiAdapter: fallbackAdapter,
        fallbackEnabled: true,
        signal: controllerB.signal,
        execute: (a) =>
          a.complete({
            instructions: "test",
            messages: [{ role: "user", content: "hi" }],
            signal: controllerB.signal,
          }),
      });
      controllerB.abort();
      await p;
    } catch (err) {
      errB = err;
    }

    expect(isUserCancelledError(errB)).toBe(true);
    expect((errB as UserCancelledError).executionState).toBe("execution_unknown");
    expect(fallbackComplete).toHaveBeenCalledTimes(0);
  });

  it("prevents App finalization from committing a successful assistant message when Stop occurred before terminal acceptance", () => {
    const baseSession = createNewSession("2026-12-03T08:00:00.000Z");
    const userMsg = {
      id: "m_u_1",
      role: "user" as const,
      content: "Prompt cần dừng trước khi commit",
      createdAt: "2026-12-03T08:00:01.000Z",
    };
    const fakeTrace = {
      startedAt: "2026-12-03T08:00:01.000Z",
      elapsedMs: 120,
      routerProfileName: "Test Router",
      routerModel: "m",
      mainProfileName: "Test Main",
      mainModel: "m",
      authoringForm: null,
      selectedPackages: [],
      selectedLeaves: [],
      loadedFiles: [],
      executionState: "executed_success" as const,
      ais: {
        status: "NOT_NEEDED" as const,
        executor: "none",
        reason: "",
        requestedSpans: [],
        semanticScope: "",
        queries: [],
        cacheHits: 0,
        bypassCache: false,
        supportedFindings: [],
        sources: [],
        conflicts: [],
        decisiveGaps: [],
      },
      routeReason: "baseline",
      fallbacks: [],
      warnings: [],
      blockers: [],
    };

    // Stop occurred before terminal success acceptance -> cancellation wins, no success committed, prompt recovered
    const cancelledOutcome = finalizeResolvedTurnOutcome({
      signalAborted: true,
      sessions: [baseSession],
      drafts: {},
      targetSessionId: baseSession.id,
      userMsg,
      assistantAnswer: "Late answer that must NOT be committed",
      trace: fakeTrace,
      wasManuallyRenamed: false,
      nowIso: "2026-12-03T08:00:02.000Z",
    });

    expect(cancelledOutcome.outcome).toBe("cancelled");
    const msgs = cancelledOutcome.sessions[0].messages;
    expect(msgs).toHaveLength(1);
    expect(msgs.filter((m) => !m.error)).toHaveLength(0);
    expect(msgs[0].error).toContain("user_cancelled");
    expect(msgs[0].executionState).toBe("execution_unknown");
    expect(msgs[0].retryText).toBe("Prompt cần dừng trước khi commit");
    expect(msgs[0].content).not.toContain("Late answer that must NOT be committed");
    expect(cancelledOutcome.drafts[baseSession.id]).toBe("Prompt cần dừng trước khi commit");

    // Control check: terminal result accepted BEFORE any cancellation commits normally
    const successOutcome = finalizeResolvedTurnOutcome({
      signalAborted: false,
      sessions: [baseSession],
      drafts: {},
      targetSessionId: baseSession.id,
      userMsg,
      assistantAnswer: "Trusted terminal answer",
      trace: fakeTrace,
      wasManuallyRenamed: false,
      nowIso: "2026-12-03T08:00:03.000Z",
    });

    expect(successOutcome.outcome).toBe("committed_success");
    expect(successOutcome.sessions[0].messages).toHaveLength(2);
    expect(successOutcome.sessions[0].messages[1].content).toBe("Trusted terminal answer");
    expect(successOutcome.sessions[0].messages[1].error).toBeUndefined();
  });
});
