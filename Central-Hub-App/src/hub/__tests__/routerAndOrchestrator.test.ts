import { describe, expect, it } from "vitest";
import { OpenAICompatibleAdapter, type HttpTransport } from "../../adapters/openaiCompat";
import {
  ExecutionError,
  getExecutorCapabilities,
  type ModelAdapter,
  type ModelRequest,
  type ModelResponse,
} from "../../adapters/types";
import { loadHubSnapshot } from "../loader";
import { runCentralHubTurn } from "../orchestrator";
import { buildCompactRouterPrompt, parseAndValidateRoute } from "../router";
import type { FileReader, ProviderProfile } from "../types";
import { createV22FixtureFiles, readerFromMap } from "./fixtures";

const MOCK_PROFILE: ProviderProfile = {
  id: "mock",
  name: "Mock Provider",
  kind: "openai-compatible",
  baseUrl: "https://example.invalid/v1",
  model: "mock-model",
  apiMode: "chat_completions",
  secretRef: "",
  supportsTemperature: true,
  supportsJsonMode: true,
  streaming: true,
};

function makeMockAdapter(responder: (req: ModelRequest, callIndex: number) => string): {
  adapter: ModelAdapter;
  calls: ModelRequest[];
} {
  const calls: ModelRequest[] = [];
  const adapter: ModelAdapter = {
    profile: MOCK_PROFILE,
    capabilities: getExecutorCapabilities(MOCK_PROFILE),
    async complete(req: ModelRequest): Promise<ModelResponse> {
      const idx = calls.length;
      calls.push(req);
      return { text: responder(req, idx), model: MOCK_PROFILE.model };
    },
    async stream(req: ModelRequest, onDelta: (d: string) => void): Promise<ModelResponse> {
      const idx = calls.length;
      calls.push(req);
      const text = responder(req, idx);
      onDelta(text);
      return { text, model: MOCK_PROFILE.model };
    },
    async testConnection() {
      return { ok: true, detail: "ok" };
    },
  };
  return { adapter, calls };
}

describe("Root Router ownership & independent portion validation", () => {
  it("builds a compact prompt with entrypoints ONLY (no global leaf inventory, no Authoring)", async () => {
    const snap = await loadHubSnapshot(readerFromMap(createV22FixtureFiles()));
    const prompt = buildCompactRouterPrompt(snap);
    expect(prompt.length).toBeLessThan(4000);
    expect(prompt).toContain("HUB-PKG-TECHNICAL");
    expect(prompt).toContain("HUB-PKG-MEDIA");
    expect(prompt).not.toContain("HUB-MEDIA-MOVIE");
    expect(prompt).not.toContain("HUB-MEDIA-MUSIC");
    expect(prompt).not.toContain("HUB-SHOP-SEARCH");
    expect(prompt).not.toContain("- HUB-PKG-AUTHORING");
  });

  it("parses multi-portion decisions and rejects Root Router leaf selection or unknown packages", async () => {
    const snap = await loadHubSnapshot(readerFromMap(createV22FixtureFiles()));
    const multi = parseAndValidateRoute(
      JSON.stringify({
        hub: {
          evidence: {
            needed: false,
            requirements: [],
          },
        },
        portions: [
          {
            id: "P1",
            scope: "CPU throttling diagnosis",
            selected_packages: ["HUB-PKG-TECHNICAL"],
            evidence_requirement_ids: [],
            reason: "technical diagnosis",
          },
          {
            id: "P2",
            scope: "Film comparison",
            selected_packages: ["HUB-PKG-MEDIA"],
            evidence_requirement_ids: [],
            reason: "film analysis",
          },
        ],
      }),
      snap
    );
    expect(multi.hubEvidence).toEqual({ needed: false, requirements: [] });
    expect(multi.portions.length).toBe(2);
    expect(multi.selectedPackages).toEqual(["HUB-PKG-TECHNICAL", "HUB-PKG-MEDIA"]);

    // Reject Root Router returning selected_leaves (ownership violation)
    expect(() =>
      parseAndValidateRoute(
        '{"hub":{"evidence":{"needed":false,"requirements":[]}},"portions":[{"id":"P1","scope":"film","selected_packages":["HUB-PKG-MEDIA"],"evidence_requirement_ids":[],"reason":"film"}],"selected_leaves":[{"package_id":"HUB-PKG-MEDIA","leaf_ids":["HUB-MEDIA-MOVIE"]}]}',
        snap
      )
    ).toThrow(/quyền chọn leaf thuộc về từng package/);

    // Reject obsolete Router-owned needs_ais / ais_scope
    expect(() =>
      parseAndValidateRoute(
        '{"hub":{"evidence":{"needed":false,"requirements":[]}},"portions":[{"id":"P1","scope":"x","selected_packages":[],"needs_ais":false,"ais_scope":"","reason":""}]}',
        snap
      )
    ).toThrow(/needs_ais/);

    expect(() =>
      parseAndValidateRoute(
        '{"hub":{"evidence":{"needed":false,"requirements":[]}},"portions":[{"id":"P1","scope":"x","selected_packages":["HUB-PKG-FAKE"],"evidence_requirement_ids":[],"reason":""}]}',
        snap
      )
    ).toThrow(/không tồn tại/);
  });
});

describe("runCentralHubTurn orchestrator (M1 integrity)", () => {
  it("runs bare /AT with 0 router calls and physically isolates prior chat history", async () => {
    const routerMock = makeMockAdapter(() => {
      throw new Error("Router must NOT be called for /AT");
    });
    const mainMock = makeMockAdapter(() => "Authored prompt output.");

    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [{ role: "user", content: "Old unrelated topic" }],
      userText: "/AT\nWrite a clean prompt.",
      routerAdapter: routerMock.adapter,
      mainAdapter: mainMock.adapter,
    });

    expect(routerMock.calls.length).toBe(0);
    expect(mainMock.calls.length).toBe(1);
    expect(mainMock.calls[0].messages).toEqual([
      { role: "user", content: "/AT\nWrite a clean prompt." },
    ]);
    expect(res.trace.selectedPackages).toEqual(["HUB-PKG-AUTHORING"]);
    expect(res.trace.authoringForm).toBe("/AT");
    expect(res.trace.executionState).toBe("executed_success");
  });

  it("keeps conversation history for /AT P1", async () => {
    const routerMock = makeMockAdapter(() => "");
    const mainMock = makeMockAdapter(() => "Prompt with context.");

    await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [{ role: "user", content: "Prior context" }],
      userText: "/AT P1\nBuild prompt from context.",
      routerAdapter: routerMock.adapter,
      mainAdapter: mainMock.adapter,
    });

    expect(routerMock.calls.length).toBe(0);
    expect(mainMock.calls[0].messages.length).toBe(2);
  });

  it("delegates leaf selection to owning package and reads ONLY selected leaves", async () => {
    const readFiles: string[] = [];
    const baseReader = readerFromMap(createV22FixtureFiles());
    const trackedReader: FileReader = async (rel) => {
      readFiles.push(rel);
      return baseReader(rel);
    };

    const routerMock = makeMockAdapter((req, callIdx) => {
      if (callIdx === 0) {
        // Root Router: admits HUB-PKG-SHOPPING only and dispatches Hub-owned E1, NO leaves
        return JSON.stringify({
          hub: {
            evidence: {
              needed: true,
              requirements: [{ id: "E1", scope: "current laptop prices" }],
            },
          },
          portions: [
            {
              id: "P1",
              scope: "compare current laptop prices",
              selected_packages: ["HUB-PKG-SHOPPING"],
              evidence_requirement_ids: ["E1"],
              reason: "shopping price lookup",
            },
          ],
        });
      }
      // Call 1: package-local leaf selection for HUB-PKG-SHOPPING
      expect(req.instructions).toContain("package-local leaf selection for HUB-PKG-SHOPPING");
      return JSON.stringify({
        selected_leaf_ids: ["HUB-SHOP-SEARCH"],
        reason: "external shopping research prep needed",
      });
    });
    const mainMock = makeMockAdapter(() => "Bounded shopping response noting AIS gap.");

    const res = await runCentralHubTurn({
      readFile: trackedReader,
      history: [],
      userText: "/SEARCH giá laptop XYZ hiện tại # so sánh giúp tôi",
      routerAdapter: routerMock.adapter,
      mainAdapter: mainMock.adapter,
    });

    expect(routerMock.calls.length).toBe(2);
    expect(res.trace.selectedPackages).toEqual(["HUB-PKG-SHOPPING"]);
    expect(res.trace.selectedLeaves).toEqual(["HUB-SHOP-SEARCH"]);
    expect(res.trace.ais.status).toBe("NOT_EXECUTED");
    expect(mainMock.calls[0].instructions).toContain("HUB-SHOP-SEARCH");
    // Unselected packages/leaves were NEVER read
    expect(readFiles).not.toContain("library_modules/Media/HUB-MEDIA-ENTRY_v1.2.md");
    expect(readFiles).not.toContain("library_modules/Media/HUB-MEDIA-MOVIE_v1.1.md");
    expect(readFiles).not.toContain("library_modules/Food/HUB-FOOD-ENTRY_v0.4.md");
  });

  it("blocks only the dependent portion on missing REQUIRES/source error while continuing independent valid portion", async () => {
    const files = createV22FixtureFiles();
    files["HUB_PACKAGE_CATALOG_v2.2.yaml"] = files["HUB_PACKAGE_CATALOG_v2.2.yaml"].replace(
      "source: library_modules/Food/HUB-FOOD-ENTRY_v0.4.md\n  requires: []",
      "source: library_modules/Food/HUB-FOOD-ENTRY_v0.4.md\n  requires: [HUB-PKG-MISSING]"
    );

    const routerMock = makeMockAdapter(() =>
      JSON.stringify({
        hub: { evidence: { needed: false, requirements: [] } },
        portions: [
          {
            id: "P1",
            scope: "cooking question",
            selected_packages: ["HUB-PKG-FOOD"],
            evidence_requirement_ids: [],
            reason: "food",
          },
          {
            id: "P2",
            scope: "thermal throttling",
            selected_packages: ["HUB-PKG-TECHNICAL"],
            evidence_requirement_ids: [],
            reason: "technical",
          },
        ],
      })
    );
    const mainMock = makeMockAdapter(() => "Answered P2 technical; noted P1 food blocker.");

    const res = await runCentralHubTurn({
      readFile: readerFromMap(files),
      history: [],
      userText: "Giúp tôi hai việc: nấu phở và chẩn đoán tụt xung CPU.",
      routerAdapter: routerMock.adapter,
      mainAdapter: mainMock.adapter,
    });

    expect(res.trace.portions?.length).toBe(2);
    const p1 = res.trace.portions?.find((p) => p.id === "P1");
    const p2 = res.trace.portions?.find((p) => p.id === "P2");
    expect(p1?.status).toBe("blocked");
    expect(p1?.blockers.some((b) => b.includes("HUB-PKG-MISSING"))).toBe(true);
    expect(p2?.status).toBe("ready");
    expect(p2?.resolvedPackages).toEqual(["HUB-PKG-TECHNICAL"]);
    expect(res.trace.selectedPackages).toEqual(["HUB-PKG-TECHNICAL"]);
    expect(mainMock.calls[0].instructions).toContain("HUB-TECH-ENTRY");
    expect(mainMock.calls[0].instructions).toContain("[P1] status=blocked");
    expect(mainMock.calls[0].instructions).toContain("[P2] status=ready");
  });
});

describe("OpenAICompatibleAdapter stream terminal & capabilities", () => {
  it("respects capabilities flags, parses complete SSE stream, and captures token usage", async () => {
    const sentPayloads: Record<string, unknown>[] = [];
    const transport: HttpTransport = {
      async json(req) {
        expect(req.profileId).toBe("mock");
        sentPayloads.push(JSON.parse(req.body ?? "{}"));
        return {
          status: 200,
          body: JSON.stringify({
            choices: [{ message: { content: "ok" } }],
            usage: {
              prompt_tokens: 720,
              completion_tokens: 45,
              total_tokens: 765,
              prompt_tokens_details: { cached_tokens: 256 },
            },
          }),
        };
      },
      async stream(req, onLine) {
        expect(req.profileId).toBe("mock");
        sentPayloads.push(JSON.parse(req.body ?? "{}"));
        onLine('data: {"choices":[{"delta":{"content":"Xin "}}]}');
        onLine('data: {"choices":[{"delta":{"content":"chào"},"finish_reason":"stop"}]}');
        onLine(
          'data: {"choices":[],"usage":{"prompt_tokens":1500,"completion_tokens":20,"total_tokens":1520}}'
        );
        onLine("data: [DONE]");
        return { status: 200, body: "" };
      },
    };

    const adapter = new OpenAICompatibleAdapter(
      { ...MOCK_PROFILE, supportsTemperature: false, supportsJsonMode: false },
      transport
    );
    expect(adapter.capabilities.networkBoundary).toBe("native_bound_http");
    expect(adapter.capabilities.supportsNativeWebSearch).toBe(false);

    const completed = await adapter.complete({
      instructions: "sys",
      messages: [{ role: "user", content: "hi" }],
      temperature: 0,
      jsonMode: true,
    });
    expect(sentPayloads[0]).not.toHaveProperty("temperature");
    expect(sentPayloads[0]).not.toHaveProperty("response_format");
    expect(completed.usage?.totalTokens).toBe(765);

    const chunks: string[] = [];
    const streamed = await adapter.stream(
      { instructions: "sys", messages: [{ role: "user", content: "hi" }] },
      (d) => chunks.push(d)
    );
    expect(streamed.text).toBe("Xin chào");
    expect(chunks).toEqual(["Xin ", "chào"]);
  });

  it("rejects truncated chat_completions SSE missing [DONE] and finish_reason as execution_unknown", async () => {
    const transport: HttpTransport = {
      async json() {
        return { status: 200, body: "{}" };
      },
      async stream(_req, onLine) {
        onLine('data: {"choices":[{"delta":{"content":"Partial answer..."}}]}');
        // No finish_reason and no [DONE]
        return { status: 200, body: "" };
      },
    };
    const adapter = new OpenAICompatibleAdapter(MOCK_PROFILE, transport);
    try {
      await adapter.stream(
        { instructions: "sys", messages: [{ role: "user", content: "hi" }] },
        () => {}
      );
      expect.fail("Truncated SSE stream must not succeed");
    } catch (err) {
      expect(err).toBeInstanceOf(ExecutionError);
      expect((err as ExecutionError).executionState).toBe("execution_unknown");
    }
  });

  it("rejects truncated responses SSE missing response.completed as execution_unknown", async () => {
    const transport: HttpTransport = {
      async json() {
        return { status: 200, body: "{}" };
      },
      async stream(_req, onLine) {
        onLine('data: {"type":"response.output_text.delta","delta":"Halfway..."}');
        return { status: 200, body: "" };
      },
    };
    const adapter = new OpenAICompatibleAdapter(
      { ...MOCK_PROFILE, apiMode: "responses" },
      transport
    );
    expect(adapter.capabilities.supportsJsonSchema).toBe(true);
    try {
      await adapter.stream(
        { instructions: "sys", messages: [{ role: "user", content: "hi" }] },
        () => {}
      );
      expect.fail("Truncated Responses SSE stream must not succeed");
    } catch (err) {
      expect(err).toBeInstanceOf(ExecutionError);
      expect((err as ExecutionError).executionState).toBe("execution_unknown");
    }
  });

  it("redacts leaked bearer/sk tokens in HTTP error summaries", async () => {
    const transport: HttpTransport = {
      async json() {
        return {
          status: 401,
          body: JSON.stringify({
            error: { message: "Invalid key Bearer sk-secret-abcdef123456" },
          }),
        };
      },
      async stream() {
        return { status: 200, body: "" };
      },
    };
    const adapter = new OpenAICompatibleAdapter(MOCK_PROFILE, transport);
    try {
      await adapter.complete({ instructions: "sys", messages: [{ role: "user", content: "hi" }] });
      expect.fail("Expected HTTP 401 failure");
    } catch (err) {
      expect(err).toBeInstanceOf(ExecutionError);
      expect((err as ExecutionError).executionState).toBe("executed_failed");
      expect((err as Error).message).not.toContain("sk-secret-abcdef123456");
      expect((err as Error).message).toContain("[REDACTED]");
    }
  });
});
