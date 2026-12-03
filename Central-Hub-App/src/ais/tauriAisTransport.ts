import type { TokenUsage, UsageCompleteness } from "../adapters/types";
import {
  braveWebSearch,
  cliCodexTurn,
  cliRunProcess,
  hasSecret,
  readAisCache,
  safeFetchWebPage,
  writeAisCache,
} from "../bridge/tauriBridge";
import type { AisTransport, BraveSearchHit } from "./types";

function parseBraveJson(body: string): BraveSearchHit[] {
  const data = JSON.parse(body) as {
    web?: { results?: Array<{ title?: string; url?: string; description?: string }> };
  };
  const raw = data?.web?.results;
  if (!Array.isArray(raw)) return [];
  return raw
    .filter((item) => typeof item?.url === "string" && item.url.startsWith("http"))
    .map((item) => ({
      title: typeof item.title === "string" ? item.title.trim() : item.url!,
      url: item.url!.trim(),
      description: typeof item.description === "string" ? item.description.trim() : "",
    }));
}

export interface ClaudeTraceAccumulator {
  observedSearchQueries: string[];
  observedSearchUrls: string[];
  observedReadUrls: string[];
}

function pushUnique(arr: string[], val: string) {
  const trimmed = val.trim();
  if (trimmed && !arr.includes(trimmed)) {
    arr.push(trimmed);
  }
}

/**
 * Strictly separate Claude CLI WebSearch (search query / discovery hits) from
 * WebFetch (actual source read). Unclassified tool inputs never promote to observedReadUrls.
 */
export function collectClaudeStreamTraceEvent(
  evt: Record<string, unknown>,
  trace: ClaudeTraceAccumulator
): void {
  if (evt.type === "assistant" && evt.message && typeof evt.message === "object") {
    const msg = evt.message as Record<string, unknown>;
    if (Array.isArray(msg.content)) {
      for (const b of msg.content) {
        if (!b || typeof b !== "object") continue;
        const block = b as Record<string, unknown>;
        if (block.type !== "tool_use" || !block.input || typeof block.input !== "object") continue;
        const name = typeof block.name === "string" ? block.name.trim() : "";
        const inp = block.input as Record<string, unknown>;

        if (name === "WebSearch" || (!name && typeof inp.query === "string")) {
          if (typeof inp.query === "string") {
            pushUnique(trace.observedSearchQueries, inp.query);
          }
        } else if (name === "WebFetch") {
          if (typeof inp.url === "string" && inp.url.startsWith("http")) {
            pushUnique(trace.observedReadUrls, inp.url);
          }
        } else if (typeof inp.url === "string" && inp.url.startsWith("http")) {
          // Unknown tool with URL: record only as discovery URL, never promote to read
          pushUnique(trace.observedSearchUrls, inp.url);
        }
      }
    }
  }

  // Extract discovered search result URLs from tool_result payloads if present (discovery only)
  if (evt.type === "user" && evt.message && typeof evt.message === "object") {
    const msg = evt.message as Record<string, unknown>;
    if (Array.isArray(msg.content)) {
      for (const b of msg.content) {
        if (!b || typeof b !== "object") continue;
        const block = b as Record<string, unknown>;
        if (block.type === "tool_result" && typeof block.content === "string") {
          const urls = block.content.match(/https?:\/\/[^\s"'<>)\]]+/g) ?? [];
          for (const u of urls) {
            if (!trace.observedReadUrls.includes(u)) {
              pushUnique(trace.observedSearchUrls, u);
            }
          }
        }
      }
    }
  }
}

export function createTauriAisTransport(turnId?: string): AisTransport {
  return {
    async hasBraveKey(secretRef: string): Promise<boolean> {
      return hasSecret(secretRef);
    },

    async braveSearch(
      query: string,
      count: number,
      secretRef: string,
      signal?: AbortSignal
    ): Promise<BraveSearchHit[]> {
      const resp = await braveWebSearch(query, count, secretRef, signal, turnId);
      if (resp.status >= 400) {
        throw new Error(`Brave Search API lỗi HTTP ${resp.status}: ${resp.body.slice(0, 200)}`);
      }
      return parseBraveJson(resp.body);
    },

    async fetchPage(url: string, timeoutSecs?: number, signal?: AbortSignal) {
      return safeFetchWebPage(url, timeoutSecs, signal, turnId);
    },

    async readCache(namespace: string, key: string, ttlSecs: number) {
      return readAisCache(namespace, key, ttlSecs);
    },

    async writeCache(namespace: string, key: string, data: string) {
      return writeAisCache(namespace, key, data);
    },

    async codexSearchTurn(params) {
      return cliCodexTurn(
        {
          turnId: params.turnId ?? turnId,
          model: params.model,
          instructions: params.instructions,
          userText: params.userText,
          outputSchema: params.outputSchema,
          enableWebSearch: true,
          timeoutSecs: 240,
        },
        undefined,
        params.signal
      );
    },

    async claudeSearchTurn(params) {
      const args: string[] = [
        "-p",
        "--output-format",
        "stream-json",
        "--verbose",
        "--tools",
        "WebSearch,WebFetch",
        "--disable-slash-commands",
        "--strict-mcp-config",
        "--no-session-persistence",
        "--system-prompt",
        params.instructions,
      ];
      if (params.model?.trim()) {
        args.push("--model", params.model.trim());
      }
      if (params.jsonSchema) {
        args.push("--json-schema", JSON.stringify(params.jsonSchema));
      }

      let resultText = "";
      let structuredText = "";
      let errorFromResult = "";
      let usage: TokenUsage | undefined;
      let usageCompleteness: UsageCompleteness = "unknown";
      const trace: ClaudeTraceAccumulator = {
        observedSearchQueries: [],
        observedSearchUrls: [],
        observedReadUrls: [],
      };

      const proc = await cliRunProcess(
        {
          turnId: params.turnId ?? turnId,
          tool: "claude",
          args,
          stdinText: params.userText,
          stripApiKeys: true,
          timeoutSecs: 240,
        },
        (rawLine) => {
          if (params.signal?.aborted) return;
          const line = rawLine.trim();
          if (!line) return;
          let evt: Record<string, unknown>;
          try {
            evt = JSON.parse(line) as Record<string, unknown>;
          } catch {
            return;
          }

          collectClaudeStreamTraceEvent(evt, trace);

          if (evt.type === "result") {
            if (evt.is_error === true && typeof evt.result === "string") {
              errorFromResult = evt.result;
            }
            if (typeof evt.result === "string" && evt.result.trim()) {
              resultText = evt.result;
            }
            if (evt.structured_output && typeof evt.structured_output === "object") {
              structuredText = JSON.stringify(evt.structured_output);
            }
            if (evt.usage && typeof evt.usage === "object") {
              const u = evt.usage as Record<string, unknown>;
              const input =
                (typeof u.input_tokens === "number" ? u.input_tokens : 0) +
                (typeof u.cache_creation_input_tokens === "number"
                  ? u.cache_creation_input_tokens
                  : 0) +
                (typeof u.cache_read_input_tokens === "number" ? u.cache_read_input_tokens : 0);
              const output = typeof u.output_tokens === "number" ? u.output_tokens : 0;
              const cached =
                typeof u.cache_read_input_tokens === "number" ? u.cache_read_input_tokens : 0;
              if (input > 0 || output > 0) {
                usageCompleteness = typeof u.input_tokens === "number" && typeof u.output_tokens === "number"
                  ? "complete" : "partial";
                usage = {
                  inputTokens: input,
                  outputTokens: output,
                  totalTokens: input + output,
                  ...(cached > 0 ? { cachedTokens: cached } : {}),
                };
              }
            }
          }
        },
        params.signal
      );

      if (errorFromResult) {
        throw new Error(`Claude CLI AIS báo lỗi: ${errorFromResult}`);
      }
      if (proc.exitCode !== 0) {
        throw new Error(
          `Claude CLI AIS thoát mã ${proc.exitCode}${proc.stderr.trim() ? `: ${proc.stderr.trim().slice(0, 260)}` : ""}`
        );
      }
      const text = (structuredText || resultText).trim();
      if (!text) {
        throw new Error("Claude CLI AIS không trả về EvidencePacket.");
      }
      return {
        text,
        usage,
        usageCompleteness,
        observedSearchQueries: trace.observedSearchQueries,
        observedSearchUrls: trace.observedSearchUrls,
        observedReadUrls: trace.observedReadUrls,
      };
    },
  };
}
