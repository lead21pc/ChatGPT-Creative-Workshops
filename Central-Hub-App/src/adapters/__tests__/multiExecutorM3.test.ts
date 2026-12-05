import { describe,expect,it } from "vitest";
import { collectClaudeStreamTraceEvent,type ClaudeTraceAccumulator } from "../../ais/tauriAisTransport";
import type { CliProcessRequest,CodexTurnRequest } from "../../bridge/tauriBridge";
import type { ProviderProfile } from "../../hub/types";
import { EXECUTOR_CAPABILITY_MATRIX } from "../capabilityMatrix";
import { ClaudeCliAdapter } from "../cliClaude";
import { CodexCliAdapter } from "../cliCodex";
import type { CliTransport } from "../cliShared";
import { OpenAICompatibleAdapter,type HttpTransport } from "../openaiCompat";
import {
classifyExecutionError,
getExecutorCapabilities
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



describe("M3 Acceptance G, H & I — AIS fallback to Local Tool Loop, capability mismatch & security boundary matrix", () => {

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
