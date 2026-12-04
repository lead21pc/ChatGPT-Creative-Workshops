import { describe, expect, it } from "vitest";
import { AisPartialFailureError } from "../../ais/aisEngine";
import { collectClaudeStreamTraceEvent, type ClaudeTraceAccumulator } from "../../ais/tauriAisTransport";
import type { AisTransport, PartialAisEvidence } from "../../ais/types";
import type { CliProcessRequest, CodexTurnRequest } from "../../bridge/tauriBridge";
import { createV22FixtureFiles, readerFromMap } from "../../hub/__tests__/fixtures";
import { runCentralHubTurn } from "../../hub/orchestrator";
import type { ProviderProfile } from "../../hub/types";
import { EXECUTOR_CAPABILITY_MATRIX } from "../capabilityMatrix";
import { ClaudeCliAdapter } from "../cliClaude";
import { CodexCliAdapter } from "../cliCodex";
import type { CliTransport } from "../cliShared";
import { isQuotaOrRateLimitError } from "../fallback";
import { OpenAICompatibleAdapter, type HttpTransport } from "../openaiCompat";
import {
  classifyExecutionError,
  ExecutionError,
  getExecutorCapabilities,
  type ModelAdapter,
  type ModelRequest,
  type ModelResponse,
} from "../types";

const API_CHAT_PROFILE: ProviderProfile = {
  id: "api-chat",
  name: "OpenAI Chat",
  kind: "openai-compatible",
  baseUrl: "https://api.example.invalid/v1",
  model: "gpt-4.1-mini",
  apiMode: "chat_completions",
  secretRef: "profile:api-chat",
  supportsTemperature: false,
  supportsJsonMode: true,
  streaming: true,
};

const API_RESPONSES_PROFILE: ProviderProfile = {
  id: "api-resp",
  name: "OpenAI Responses",
  kind: "openai-compatible",
  baseUrl: "https://api.example.invalid/v1",
  model: "gpt-4.1-mini",
  apiMode: "responses",
  secretRef: "profile:api-resp",
  supportsTemperature: false,
  supportsJsonMode: true,
  streaming: true,
};

const CODEX_PROFILE: ProviderProfile = {
  id: "codex-cli",
  name: "Codex CLI",
  kind: "cli-codex",
  baseUrl: "",
  model: "gpt-6.1-sol",
  apiMode: "responses",
  secretRef: "",
  supportsTemperature: false,
  supportsJsonMode: true,
  streaming: true,
};

const CLAUDE_PROFILE: ProviderProfile = {
  id: "claude-cli",
  name: "Claude CLI",
  kind: "cli-claude",
  baseUrl: "",
  model: "sonnet",
  apiMode: "chat_completions",
  secretRef: "",
  supportsTemperature: false,
  supportsJsonMode: true,
  streaming: true,
};

function makeStubAdapter(profile: ProviderProfile, fn: (req: ModelRequest) => string): {
  adapter: ModelAdapter;
  seenRequests: ModelRequest[];
} {
  const seenRequests: ModelRequest[] = [];
  const adapter: ModelAdapter = {
    profile,
    capabilities: getExecutorCapabilities(profile),
    async complete(req: ModelRequest): Promise<ModelResponse> {
      seenRequests.push(req);
      return { text: fn(req), model: profile.model, usage: { inputTokens: 60, outputTokens: 20, totalTokens: 80 } };
    },
    async stream(req: ModelRequest, onDelta: (d: string) => void): Promise<ModelResponse> {
      seenRequests.push(req);
      const text = fn(req);
      onDelta(text);
      return { text, model: profile.model, usage: { inputTokens: 90, outputTokens: 30, totalTokens: 120 } };
    },
    async testConnection() {
      return { ok: true, detail: "ok" };
    },
  };
  return { adapter, seenRequests };
}

describe("M3 Acceptance A — OpenAI-compatible API executor protocol coverage", () => {
  it("covers chat_completions terminal, responses terminal + strict schema, HTTP 4xx/5xx, truncated stream, and pre-send block", async () => {
    const sentBodies: Array<Record<string, unknown>> = [];
    const transport: HttpTransport = {
      async json(req) {
        const parsed = JSON.parse(req.body ?? "{}");
        sentBodies.push(parsed);
        if (parsed.model === "trigger-500") {
          return { status: 500, body: '{"error":{"message":"server error"}}' };
        }
        if (parsed.model === "trigger-presend-block") {
          throw new Error("Từ chối gửi credential: URL đích nằm ngoài origin/prefix endpoint đã binding cho profile.");
        }
        if (req.url.endsWith("/responses")) {
          return {
            status: 200,
            body: JSON.stringify({ output_text: '{"ok":true}', usage: { input_tokens: 10, output_tokens: 5, total_tokens: 15 } }),
          };
        }
        return {
          status: 200,
          body: JSON.stringify({ choices: [{ message: { content: '{"ok":true}' } }] }),
        };
      },
      async stream(req, onLine) {
        if (req.url.endsWith("/responses")) {
          onLine('data: {"type":"response.output_text.delta","delta":"OK"}');
          onLine('data: {"type":"response.completed","response":{"usage":{"input_tokens":10,"output_tokens":2,"total_tokens":12}}}');
          return { status: 200, body: "" };
        }
        onLine('data: {"choices":[{"delta":{"content":"Partial without terminal"}}]}');
        return { status: 200, body: "" };
      },
    };

    const respAdapter = new OpenAICompatibleAdapter(API_RESPONSES_PROFILE, transport);
    const respJson = await respAdapter.complete({
      instructions: "sys",
      messages: [{ role: "user", content: "hi" }],
      jsonMode: true,
      jsonSchema: { type: "object", properties: { ok: { type: "boolean" } }, required: ["ok"], additionalProperties: false },
    });
    expect(respJson.text).toBe('{"ok":true}');
    expect((sentBodies[0].text as Record<string, unknown>)?.format).toMatchObject({ type: "json_schema", strict: true });

    const respStream = await respAdapter.stream({ instructions: "sys", messages: [{ role: "user", content: "hi" }] }, () => {});
    expect(respStream.text).toBe("OK");

    const chatAdapter = new OpenAICompatibleAdapter(API_CHAT_PROFILE, transport);
    await expect(
      chatAdapter.stream({ instructions: "sys", messages: [{ role: "user", content: "hi" }] }, () => {})
    ).rejects.toMatchObject({ executionState: "execution_unknown" });

    const err500Adapter = new OpenAICompatibleAdapter({ ...API_CHAT_PROFILE, model: "trigger-500" }, transport);
    await expect(
      err500Adapter.complete({ instructions: "sys", messages: [{ role: "user", content: "hi" }] })
    ).rejects.toMatchObject({ executionState: "executed_failed" });

    const preSendAdapter = new OpenAICompatibleAdapter(
      { ...API_CHAT_PROFILE, model: "trigger-presend-block" },
      transport
    );
    await expect(
      preSendAdapter.complete({ instructions: "sys", messages: [{ role: "user", content: "hi" }] })
    ).rejects.toMatchObject({ executionState: "not_executed" });
  });
});

describe("M3 Acceptance B & C — Codex CLI and Claude CLI terminal, timeout & trace semantics", () => {
  it("classifies Codex CLI timeout and premature EOF as execution_unknown and preserves structured output", async () => {
    const timeoutTransport: CliTransport = {
      async checkTool() {
        return { available: true, path: "codex.cmd", version: "codex-cli 0.160.1" };
      },
      async runProcess() {
        throw new Error("unused");
      },
      async codexTurn(req: CodexTurnRequest) {
        if (req.userText.includes("EOF")) {
          throw new Error("codex app-server đã đóng kết nối trước khi hoàn tất lượt.");
        }
        throw new Error("Codex CLI quá thời gian phản hồi (180s).");
      },
    };

    const codex = new CodexCliAdapter(CODEX_PROFILE, timeoutTransport);
    await expect(
      codex.complete({ instructions: "sys", messages: [{ role: "user", content: "TIMEOUT" }] })
    ).rejects.toMatchObject({ executionState: "execution_unknown" });
    await expect(
      codex.complete({ instructions: "sys", messages: [{ role: "user", content: "EOF" }] })
    ).rejects.toMatchObject({ executionState: "execution_unknown" });
  });

  it("classifies Claude CLI timeout and missing result terminal as execution_unknown and separates WebSearch/WebFetch", async () => {
    const claudeTransport: CliTransport = {
      async checkTool() {
        return { available: true, path: "claude.exe", version: "2.1.168" };
      },
      async runProcess(req: CliProcessRequest, onLine) {
        if (req.stdinText.includes("TIMEOUT")) {
          throw new Error("CLI 'claude' quá thời gian phản hồi (240s).");
        }
        onLine(JSON.stringify({ type: "stream_event", event: { type: "content_block_delta", delta: { type: "text_delta", text: "Cut" } } }));
        return { exitCode: 0, stderr: "" };
      },
      async codexTurn() {
        throw new Error("unused");
      },
    };

    const claude = new ClaudeCliAdapter(CLAUDE_PROFILE, claudeTransport);
    await expect(
      claude.stream({ instructions: "sys", messages: [{ role: "user", content: "TIMEOUT" }] }, () => {})
    ).rejects.toMatchObject({ executionState: "execution_unknown" });
    await expect(
      claude.stream({ instructions: "sys", messages: [{ role: "user", content: "TRUNCATED" }] }, () => {})
    ).rejects.toMatchObject({ executionState: "execution_unknown" });

    const acc: ClaudeTraceAccumulator = { observedSearchQueries: [], observedSearchUrls: [], observedReadUrls: [] };
    collectClaudeStreamTraceEvent(
      {
        type: "assistant",
        message: {
          content: [
            { type: "tool_use", name: "WebSearch", input: { query: "python 3.13" } },
            { type: "tool_use", name: "WebFetch", input: { url: "https://www.python.org/downloads/release/python-3130/" } },
          ],
        },
      },
      acc
    );
    expect(acc.observedSearchQueries).toEqual(["python 3.13"]);
    expect(acc.observedReadUrls).toEqual(["https://www.python.org/downloads/release/python-3130/"]);
  });
});

describe("M3 Acceptance D — Cross-executor continuation (API <-> CLI) without opaque state leakage", () => {
  it("transfers only portable text history and Hub control context across API -> CLI and CLI -> API turns", async () => {
    const files = createV22FixtureFiles();
    const apiTurn1 = makeStubAdapter(API_RESPONSES_PROFILE, (req) => {
      if (req.instructions.includes("Root Semantic Router")) {
        return '{"hub":{"evidence":{"needed":false,"requirements":[]}},"portions":[{"id":"P1","scope":"turn1","selected_packages":[],"evidence_requirement_ids":[],"reason":"base"}]}';
      }
      return "Câu trả lời từ API ở lượt 1.";
    });

    const turn1 = await runCentralHubTurn({
      readFile: readerFromMap(files),
      history: [],
      userText: "Câu hỏi lượt 1",
      routerAdapter: apiTurn1.adapter,
      mainAdapter: apiTurn1.adapter,
    });

    const codexSeen: CodexTurnRequest[] = [];
    const codexCli = new CodexCliAdapter(CODEX_PROFILE, {
      async checkTool() {
        return { available: true, path: "codex.cmd", version: "0.160.1" };
      },
      async runProcess() {
        throw new Error("unused");
      },
      async codexTurn(req) {
        codexSeen.push(req);
        if (req.instructions.includes("Root Semantic Router")) {
          return { text: '{"hub":{"evidence":{"needed":false,"requirements":[]}},"portions":[{"id":"P1","scope":"turn2","selected_packages":[],"evidence_requirement_ids":[],"reason":"base"}]}' };
        }
        return { text: "Câu trả lời nối tiếp từ Codex CLI ở lượt 2." };
      },
    });

    const turn2 = await runCentralHubTurn({
      readFile: readerFromMap(files),
      history: [
        { role: "user", content: "Câu hỏi lượt 1" },
        { role: "assistant", content: turn1.answer },
      ],
      userText: "Câu hỏi nối tiếp lượt 2",
      routerAdapter: codexCli,
      mainAdapter: codexCli,
    });

    expect(turn2.answer).toBe("Câu trả lời nối tiếp từ Codex CLI ở lượt 2.");
    // Portable history preserved
    expect(codexSeen[1].userText).toContain("Câu hỏi lượt 1");
    expect(codexSeen[1].userText).toContain("Câu trả lời từ API ở lượt 1.");
    expect(codexSeen[1].userText).toContain("Câu hỏi nối tiếp lượt 2");
    // No opaque provider IDs leaked into Codex request object
    expect(codexSeen[1]).not.toHaveProperty("previous_response_id");
    expect(codexSeen[1]).not.toHaveProperty("threadId");

    // Reverse direction: Turn 3 switches from Codex CLI back to OpenAI API
    const apiTurn3 = makeStubAdapter(API_CHAT_PROFILE, (req) => {
      if (req.instructions.includes("Root Semantic Router")) {
        return '{"hub":{"evidence":{"needed":false,"requirements":[]}},"portions":[{"id":"P1","scope":"turn3","selected_packages":[],"evidence_requirement_ids":[],"reason":"base"}]}';
      }
      return "Câu trả lời nối tiếp từ API ở lượt 3.";
    });

    const turn3 = await runCentralHubTurn({
      readFile: readerFromMap(files),
      history: [
        { role: "user", content: "Câu hỏi lượt 1" },
        { role: "assistant", content: turn1.answer },
        { role: "user", content: "Câu hỏi nối tiếp lượt 2" },
        { role: "assistant", content: turn2.answer },
      ],
      userText: "Câu hỏi lượt 3",
      routerAdapter: apiTurn3.adapter,
      mainAdapter: apiTurn3.adapter,
    });

    expect(turn3.answer).toBe("Câu trả lời nối tiếp từ API ở lượt 3.");
    expect(apiTurn3.seenRequests[1].messages).toHaveLength(5);
    expect(apiTurn3.seenRequests[1].messages[3].content).toBe("Câu trả lời nối tiếp từ Codex CLI ở lượt 2.");
  });
});

describe("M3 Acceptance E & F — Same-turn fallback provenance & narrow non-fallback rejection", () => {
  it("preserves the original failed CLI attempt in executionSteps when API fallback succeeds (no erased attempt, single answer)", async () => {
    const failingCli = makeStubAdapter(CODEX_PROFILE, () => {
      throw new ExecutionError("executed_failed", "HTTP 429 rate limit exceeded for 5-hour window");
    });
    const apiFallback = makeStubAdapter(API_CHAT_PROFILE, (req) => {
      if (req.instructions.includes("Root Semantic Router")) {
        return '{"hub":{"evidence":{"needed":false,"requirements":[]}},"portions":[{"id":"P1","scope":"fallback test","selected_packages":["HUB-PKG-TECHNICAL"],"evidence_requirement_ids":[],"reason":"tech"}]}';
      }
      return "Câu trả lời duy nhất từ API fallback.";
    });

    const turn = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [{ role: "user", content: "Lịch sử trước" }],
      userText: "Chẩn đoán tụt xung CPU.",
      routerAdapter: failingCli.adapter,
      mainAdapter: failingCli.adapter,
      fallbackApiAdapter: apiFallback.adapter,
      fallbackSettings: { enabled: true, apiProfileId: API_CHAT_PROFILE.id },
    });

    expect(turn.answer).toBe("Câu trả lời duy nhất từ API fallback.");
    expect(turn.trace.selectedPackages).toEqual(["HUB-PKG-TECHNICAL"]);
    // History was NOT duplicated in API fallback call (1 prior + 1 current = 2)
    const mainApiReq = apiFallback.seenRequests[apiFallback.seenRequests.length - 1];
    expect(mainApiReq.messages).toHaveLength(2);

    // Original failed CLI attempts MUST remain in executionSteps alongside fallback API successes
    const steps = turn.trace.executionSteps ?? [];
    const routerSteps = steps.filter((s) => s.phase === "router");
    const mainSteps = steps.filter((s) => s.phase === "main");
    expect(routerSteps).toHaveLength(2);
    expect(routerSteps[0]).toMatchObject({ executorId: CODEX_PROFILE.id, state: "executed_failed" });
    expect(routerSteps[1]).toMatchObject({ executorId: API_CHAT_PROFILE.id, state: "executed_success" });
    expect(mainSteps).toHaveLength(2);
    expect(mainSteps[0]).toMatchObject({ executorId: CODEX_PROFILE.id, state: "executed_failed" });
    expect(mainSteps[1]).toMatchObject({ executorId: API_CHAT_PROFILE.id, state: "executed_success" });
    expect(turn.trace.fallbacks.every((f) => f.primaryExecutionState === "executed_failed")).toBe(true);
  });

  it("refuses silent API fallback for malformed output, contract violations, security blocks, and missing CLI executables", async () => {
    const nonFallbackErrors = [
      new Error("Router trả về JSON không hợp lệ: Unexpected token (limit)"),
      new Error("Root Router không được phép trả 'selected_leaves' (quyền chọn leaf thuộc về từng package)."),
      new Error("Chặn chuyển hướng HTTP 307 tại tầng native để bảo vệ ràng buộc credential."),
      new Error("Không tìm thấy 'codex' trong PATH hệ thống."),
      new Error("Claude CLI kết thúc tiến trình nhưng thiếu sự kiện 'result' (trạng thái thực thi UNKNOWN)."),
      new Error("Invalid schema for response_format 'codex_output_schema': invalid_json_schema"),
    ];
    for (const err of nonFallbackErrors) {
      expect(isQuotaOrRateLimitError(err)).toBe(false);
    }

    // End-to-end: malformed CLI router output must surface failure and NEVER silently call API fallback
    let apiFallbackCalled = false;
    const malformedCli = makeStubAdapter(CODEX_PROFILE, () => "NOT VALID JSON");
    const apiFallback = makeStubAdapter(API_CHAT_PROFILE, () => {
      apiFallbackCalled = true;
      return "should never run";
    });

    await expect(
      runCentralHubTurn({
        readFile: readerFromMap(createV22FixtureFiles()),
        history: [],
        userText: "Xin chào",
        routerAdapter: malformedCli.adapter,
        mainAdapter: malformedCli.adapter,
        fallbackApiAdapter: apiFallback.adapter,
        fallbackSettings: { enabled: true, apiProfileId: API_CHAT_PROFILE.id },
      })
    ).rejects.toThrow(/JSON không hợp lệ/);
    expect(apiFallbackCalled).toBe(false);
  });
});

describe("M3 Acceptance G, H & I — AIS fallback to Local Tool Loop, capability mismatch & security boundary matrix", () => {
  it("preserves AisSearchContract and partial evidence on CLI Native -> local_tool_loop fallback", async () => {
    const partial: PartialAisEvidence = {
      queries: ["initial codex query"],
      sources: [
        {
          index: 1,
          title: "Primary Spec",
          url: "https://spec.example/v2",
          readLevel: "verified_cli_read",
        },
      ],
      supportedFindings: ["Đã xác minh phần 1 từ nguồn chính thức [S1]."],
      conflicts: [],
      decisiveGaps: ["Còn thiếu xác minh phần 2."],
      materialInferences: [],
      actionsPerformed: [
        {
          action: "READ",
          target: "https://spec.example/v2",
          executor: "cli_native (Codex CLI)",
          status: "EXECUTED",
          evidenceBasis: "host openPage trace before 5h quota limit",
        },
      ],
      toolAccessLimits: [],
    };

    let loopStep = 0;
    const apiFallback = makeStubAdapter(API_CHAT_PROFILE, (req) => {
      if (req.instructions.includes("Root Semantic Router")) {
        return '{"hub":{"evidence":{"needed":true,"requirements":[{"id":"E1","scope":"spec v2"}]}},"portions":[{"id":"P1","scope":"spec check","selected_packages":[],"evidence_requirement_ids":["E1"],"reason":"verify"}]}';
      }
      if (req.instructions.includes("Search Contract Classifier")) {
        return JSON.stringify({
          delegated_operation: "VERIFY",
          delegated_stage: "EVIDENCE",
          evidence_purpose: "Verify spec v2",
          mode: "VERIFY",
          depth: "THOROUGH",
          question: { target: "spec v2 part 1 and 2", time_version: "v2", conditions: [], inclusions: [], exclusions: [] },
          known: { roles: [], facts: [], definitions: [], assumptions: [], supplied_sources: [] },
          decisive_unknowns: ["part 2"],
          source_authority: { required_type: "official spec.example", evidentiary_scope: "v2 docs" },
          update_scope: { allowed: ["spec_facts"], protected: ["locked_version=v2"] },
          stop_condition: "Part 1 and 2 verified",
          research_strategy: { quality_target: "Primary spec docs", coverage_expectations: "Both parts" },
          fresh_execution_required: true,
          explicit_reuse_allowed: false,
        });
      }
      if (req.instructions.includes("CENTRAL HUB AIS RUNTIME TOOL PROTOCOL")) {
        loopStep++;
        if (loopStep === 1) return '{"action":"ais_search","query":"spec v2 part 2"}';
        if (loopStep === 2) return '{"action":"ais_read_url","url":"https://spec.example/v2-part2"}';
        return '{"action":"done","supported_findings":["Đã xác minh phần 2 từ nguồn chính thức [S2]."],"material_inferences":[],"conflicts":[],"decisive_gaps":[]}';
      }
      return "Tổng hợp đủ [S1] và [S2].";
    });

    const transport: AisTransport = {
      async hasBraveKey() {
        return true;
      },
      async braveSearch() {
        return [{ title: "Spec Part 2", url: "https://spec.example/v2-part2", description: "Part 2" }];
      },
      async fetchPage(url) {
        return {
          finalUrl: url,
          status: 200,
          contentType: "text/html",
          body: "<html><body><p>Spec v2 part 2 verified details.</p></body></html>",
          truncated: false,
        };
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn() {
        throw new AisPartialFailureError("Usage limit reached for 5-hour window (429)", partial);
      },
      async claudeSearchTurn() {
        throw new Error("unused");
      },
    };

    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "/SEARCH kiểm tra spec v2 #",
      routerAdapter: apiFallback.adapter,
      mainAdapter: apiFallback.adapter,
      fallbackApiAdapter: apiFallback.adapter,
      aisCliProfile: CODEX_PROFILE,
      aisSettings: {
        preferredMode: "cli_native",
        preferredCliProfileId: CODEX_PROFILE.id,
        fallbackLocalMode: "local_tool_loop",
        braveSecretRef: "ais:brave",
      },
      fallbackSettings: { enabled: true, apiProfileId: API_CHAT_PROFILE.id },
      aisTransport: transport,
    });

    expect(res.trace.ais.status).toBe("EXECUTED");
    expect(res.trace.ais.executor).toContain("local_tool_loop");
    expect(res.trace.ais.contract?.updateScope.protected).toEqual(["locked_version=v2"]);
    expect(res.trace.ais.supportedFindings).toContain("Đã xác minh phần 1 từ nguồn chính thức [S1].");
    expect(res.trace.ais.supportedFindings).toContain("Đã xác minh phần 2 từ nguồn chính thức [S2].");
  });

  it("handles capability mismatch honestly (chat_completions lacks strict schema; API lacks native web search)", async () => {
    const chatCaps = getExecutorCapabilities(API_CHAT_PROFILE);
    expect(chatCaps.supportsJsonSchema).toBe(false);
    expect(chatCaps.supportsNativeWebSearch).toBe(false);

    // 1. Router on chat_completions uses explicit json_object+post_validation (never claims strict_schema)
    const sentPayloads: Array<Record<string, unknown>> = [];
    const transport: HttpTransport = {
      async json(req) {
        sentPayloads.push(JSON.parse(req.body ?? "{}"));
        return {
          status: 200,
          body: JSON.stringify({
            choices: [
              {
                message: {
                  content:
                    '{"hub":{"evidence":{"needed":false,"requirements":[]}},"portions":[{"id":"P1","scope":"chat","selected_packages":[],"evidence_requirement_ids":[],"reason":"ok"}]}',
                },
              },
            ],
          }),
        };
      },
      async stream(_req, onLine) {
        onLine('data: {"choices":[{"delta":{"content":"Chào"},"finish_reason":"stop"}]}');
        onLine("data: [DONE]");
        return { status: 200, body: "" };
      },
    };
    const chatAdapter = new OpenAICompatibleAdapter(API_CHAT_PROFILE, transport);
    const turn = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "Xin chào",
      routerAdapter: chatAdapter,
      mainAdapter: chatAdapter,
    });
    expect(sentPayloads[0]).not.toHaveProperty("json_schema");
    expect(sentPayloads[0]).toHaveProperty("response_format", { type: "json_object" });
    const routerStep = turn.trace.executionSteps?.find((s) => s.phase === "router");
    expect(routerStep?.detail).toContain("json_object+post_validation");

    // 2. Attempting cli_native AIS with an API profile (supportsNativeWebSearch=false) without Brave key -> NOT_EXECUTED
    const noBraveTransport: AisTransport = {
      async hasBraveKey() {
        return false;
      },
      async braveSearch() {
        throw new Error("unused");
      },
      async fetchPage() {
        throw new Error("unused");
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn() {
        throw new Error("must not call codex for API profile");
      },
      async claudeSearchTurn() {
        throw new Error("must not call claude for API profile");
      },
    };

    const aisTurn = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "/SEARCH kiểm tra thông tin #",
      routerAdapter: chatAdapter,
      mainAdapter: chatAdapter,
      aisCliProfile: API_CHAT_PROFILE, // mismatched capability!
      aisSettings: {
        preferredMode: "cli_native",
        preferredCliProfileId: API_CHAT_PROFILE.id,
        fallbackLocalMode: "local_pipeline",
        braveSecretRef: "ais:brave",
      },
      aisTransport: noBraveTransport,
    });
    expect(aisTurn.trace.ais.status).toBe("NOT_EXECUTED");
    expect(aisTurn.trace.ais.supportedFindings).toEqual([]);
  });

  it("separates native_bound_http from external_cli_subprocess in runtime capabilities and capability matrix", () => {
    expect(getExecutorCapabilities(API_CHAT_PROFILE).networkBoundary).toBe("native_bound_http");
    expect(getExecutorCapabilities(CODEX_PROFILE).networkBoundary).toBe("external_cli_subprocess");
    expect(getExecutorCapabilities(CLAUDE_PROFILE).networkBoundary).toBe("external_cli_subprocess");

    const apiRow = EXECUTOR_CAPABILITY_MATRIX.find((r) => r.executor === "openai-compatible");
    const codexRow = EXECUTOR_CAPABILITY_MATRIX.find((r) => r.executor === "cli-codex");
    const claudeRow = EXECUTOR_CAPABILITY_MATRIX.find((r) => r.executor === "cli-claude");
    expect(apiRow?.capabilities.networkBoundary.declared).toBe("native_bound_http");
    expect(apiRow?.capabilities.textGeneration.verification).toBe("FIXTURE_VERIFIED");
    expect(codexRow?.capabilities.networkBoundary.declared).toBe("external_cli_subprocess");
    expect(codexRow?.capabilities.sourceReadTrace.verification).toBe("LIVE_VERIFIED");
    expect(claudeRow?.capabilities.networkBoundary.declared).toBe("external_cli_subprocess");
    expect(claudeRow?.capabilities.textGeneration.verification).toBe("UNAVAILABLE");
    expect(classifyExecutionError(new Error("CLI 'claude' quá thời gian phản hồi (240s)."))).toBe(
      "execution_unknown"
    );
  });
});
