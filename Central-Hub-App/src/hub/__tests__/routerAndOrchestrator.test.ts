import { describe, expect, it } from "vitest";
import { OpenAICompatibleAdapter, type HttpTransport } from "../../adapters/openaiCompat";
import type { ModelAdapter, ModelRequest, ModelResponse } from "../../adapters/types";
import { loadHubSnapshot } from "../loader";
import { runCentralHubTurn } from "../orchestrator";
import { buildCompactRouterPrompt, parseAndValidateRoute } from "../router";
import type { ProviderProfile } from "../types";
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

function makeMockAdapter(responder: (req: ModelRequest) => string): {
  adapter: ModelAdapter;
  calls: ModelRequest[];
} {
  const calls: ModelRequest[] = [];
  const adapter: ModelAdapter = {
    profile: MOCK_PROFILE,
    async complete(req: ModelRequest): Promise<ModelResponse> {
      calls.push(req);
      return { text: responder(req), model: MOCK_PROFILE.model };
    },
    async stream(req: ModelRequest, onDelta: (d: string) => void): Promise<ModelResponse> {
      calls.push(req);
      const text = responder(req);
      onDelta(text);
      return { text, model: MOCK_PROFILE.model };
    },
    async testConnection() {
      return { ok: true, detail: "ok" };
    },
  };
  return { adapter, calls };
}

describe("Compact Router & Validation", () => {
  it("builds a compact prompt (<4000 chars) and excludes HUB-PKG-AUTHORING", async () => {
    const snap = await loadHubSnapshot(readerFromMap(createV22FixtureFiles()));
    const prompt = buildCompactRouterPrompt(snap);
    expect(prompt.length).toBeLessThan(4000);
    expect(prompt).toContain("HUB-PKG-TECHNICAL");
    expect(prompt).toContain("HUB-MEDIA-MOVIE");
    expect(prompt).not.toContain("- HUB-PKG-AUTHORING");
  });

  it("parses strict array selected_leaves, fenced JSON, and rejects unknown package or leaf IDs", async () => {
    const snap = await loadHubSnapshot(readerFromMap(createV22FixtureFiles()));
    const strictArray = parseAndValidateRoute(
      '{"selected_packages":["HUB-PKG-MEDIA"],"selected_leaves":[{"package_id":"HUB-PKG-MEDIA","leaf_ids":["HUB-MEDIA-MOVIE"]}],"needs_ais":false,"ais_scope":"","reason":"film"}',
      snap
    );
    expect(strictArray.selectedPackages).toEqual(["HUB-PKG-MEDIA"]);
    expect(strictArray.selectedLeaves).toEqual({ "HUB-PKG-MEDIA": ["HUB-MEDIA-MOVIE"] });

    const valid = parseAndValidateRoute(
      '```json\n{"selected_packages":["HUB-PKG-MEDIA"],"selected_leaves":{"HUB-PKG-MEDIA":["HUB-MEDIA-MOVIE"]},"needs_ais":false,"ais_scope":"","reason":"film"}\n```',
      snap
    );
    expect(valid.selectedPackages).toEqual(["HUB-PKG-MEDIA"]);
    expect(valid.selectedLeaves).toEqual({ "HUB-PKG-MEDIA": ["HUB-MEDIA-MOVIE"] });

    expect(() =>
      parseAndValidateRoute(
        '{"selected_packages":["HUB-PKG-FAKE"],"selected_leaves":{},"needs_ais":false,"ais_scope":"","reason":""}',
        snap
      )
    ).toThrow(/không tồn tại/);

    expect(() =>
      parseAndValidateRoute(
        '{"selected_packages":["HUB-PKG-MEDIA"],"selected_leaves":{"HUB-PKG-MEDIA":["HUB-FAKE-LEAF"]},"needs_ais":false,"ais_scope":"","reason":""}',
        snap
      )
    ).toThrow(/leaf không hợp lệ/);
  });
});

describe("runCentralHubTurn orchestrator", () => {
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
    expect(mainMock.calls[0].messages).toEqual([{ role: "user", content: "/AT\nWrite a clean prompt." }]);
    expect(res.trace.selectedPackages).toEqual(["HUB-PKG-AUTHORING"]);
    expect(res.trace.authoringForm).toBe("/AT");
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

  it("loads Shopping + leaf and marks AIS as NOT_EXECUTED on /SEARCH or needs_ais in M1", async () => {
    const routerMock = makeMockAdapter(() =>
      JSON.stringify({
        selected_packages: ["HUB-PKG-SHOPPING"],
        selected_leaves: { "HUB-PKG-SHOPPING": ["HUB-SHOP-SEARCH"] },
        needs_ais: true,
        ais_scope: "current laptop prices",
        reason: "shopping price lookup",
      })
    );
    const mainMock = makeMockAdapter(() => "Bounded shopping response noting AIS gap.");

    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "/SEARCH giá laptop XYZ hiện tại # so sánh giúp tôi",
      routerAdapter: routerMock.adapter,
      mainAdapter: mainMock.adapter,
    });

    expect(res.trace.selectedPackages).toEqual(["HUB-PKG-SHOPPING"]);
    expect(res.trace.selectedLeaves).toEqual(["HUB-SHOP-SEARCH"]);
    expect(res.trace.ais.status).toBe("NOT_EXECUTED");
    expect(res.trace.ais.requestedSpans).toEqual(["giá laptop XYZ hiện tại"]);
    expect(mainMock.calls[0].instructions).toContain("AIS = NOT_EXECUTED");
    expect(mainMock.calls[0].instructions).toContain("HUB-SHOP-SEARCH");
  });
});

describe("OpenAICompatibleAdapter", () => {
  it("respects capabilities flags, parses SSE stream deltas, and captures token usage", async () => {
    const sentPayloads: Record<string, unknown>[] = [];
    const transport: HttpTransport = {
      async json(req) {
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
        sentPayloads.push(JSON.parse(req.body ?? "{}"));
        onLine('data: {"choices":[{"delta":{"content":"Xin "}}]}');
        onLine('data: {"choices":[{"delta":{"content":"chào"}}]}');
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

    const completed = await adapter.complete({
      instructions: "sys",
      messages: [{ role: "user", content: "hi" }],
      temperature: 0,
      jsonMode: true,
    });
    expect(sentPayloads[0]).not.toHaveProperty("temperature");
    expect(sentPayloads[0]).not.toHaveProperty("response_format");
    expect(completed.usage).toEqual({
      inputTokens: 720,
      outputTokens: 45,
      totalTokens: 765,
      cachedTokens: 256,
    });

    const chunks: string[] = [];
    const streamed = await adapter.stream(
      { instructions: "sys", messages: [{ role: "user", content: "hi" }] },
      (d) => chunks.push(d)
    );
    expect(streamed.text).toBe("Xin chào");
    expect(chunks).toEqual(["Xin ", "chào"]);
    expect(streamed.usage).toEqual({
      inputTokens: 1500,
      outputTokens: 20,
      totalTokens: 1520,
    });
  });

  it("captures usage from OpenAI Responses API stream response.completed event", async () => {
    const transport: HttpTransport = {
      async json() {
        return { status: 200, body: "{}" };
      },
      async stream(_req, onLine) {
        onLine('data: {"type":"response.output_text.delta","delta":"Chào bạn."}');
        onLine(
          'data: {"type":"response.completed","response":{"usage":{"input_tokens":1200,"output_tokens":15,"total_tokens":1215,"input_tokens_details":{"cached_tokens":512}}}}'
        );
        return { status: 200, body: "" };
      },
    };

    const adapter = new OpenAICompatibleAdapter(
      { ...MOCK_PROFILE, apiMode: "responses", supportsTemperature: false },
      transport
    );
    const res = await adapter.stream(
      { instructions: "sys", messages: [{ role: "user", content: "hi" }] },
      () => {}
    );
    expect(res.text).toBe("Chào bạn.");
    expect(res.usage).toEqual({
      inputTokens: 1200,
      outputTokens: 15,
      totalTokens: 1215,
      cachedTokens: 512,
    });
  });
});
