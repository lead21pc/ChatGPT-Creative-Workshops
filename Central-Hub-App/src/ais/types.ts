import type { TokenUsage } from "../adapters/types";
import type { AisCacheReadResult, CodexTurnResult, SafeFetchResult } from "../bridge/tauriBridge";

export type AisMode = "cli_native" | "local_pipeline" | "local_tool_loop";
export type LocalAisMode = "local_pipeline" | "local_tool_loop";
export type AisReadLevel =
  | "extracted_page"
  | "search_snippet_only"
  | "fetch_failed"
  | "cli_observed";

export interface AisSettings {
  preferredMode: AisMode;
  preferredCliProfileId: string | null;
  fallbackLocalMode: LocalAisMode;
  braveSecretRef: string;
}

export interface FallbackSettings {
  enabled: boolean;
  apiProfileId: string | null;
}

export interface FallbackRecord {
  phase: "router" | "ais" | "main";
  fromProfile: string;
  toProfile: string;
  reason: string;
}

export interface BraveSearchHit {
  title: string;
  url: string;
  description: string;
}

export interface EvidenceSource {
  index: number;
  title: string;
  url: string;
  readLevel: AisReadLevel;
  snippet?: string;
  content?: string;
  error?: string;
}

export interface EvidencePacket {
  status: "NOT_NEEDED" | "EXECUTED" | "PARTIAL" | "NOT_EXECUTED";
  executor: string;
  reason: string;
  requestedSpans: string[];
  semanticScope: string;
  queries: string[];
  cacheHits: number;
  bypassCache: boolean;
  supportedFindings: string[];
  sources: EvidenceSource[];
  conflicts: string[];
  decisiveGaps: string[];
  usage?: TokenUsage;
}

export interface AisTransport {
  hasBraveKey(secretRef: string): Promise<boolean>;
  braveSearch(query: string, count: number, secretRef: string): Promise<BraveSearchHit[]>;
  fetchPage(url: string, timeoutSecs?: number): Promise<SafeFetchResult>;
  readCache(namespace: string, key: string, ttlSecs: number): Promise<AisCacheReadResult>;
  writeCache(namespace: string, key: string, data: string): Promise<void>;
  codexSearchTurn(params: {
    model?: string;
    instructions: string;
    userText: string;
    outputSchema?: Record<string, unknown>;
  }): Promise<CodexTurnResult>;
  claudeSearchTurn(params: {
    model?: string;
    instructions: string;
    userText: string;
    jsonSchema?: Record<string, unknown>;
  }): Promise<{
    text: string;
    usage?: TokenUsage;
    observedQueries: string[];
    observedUrls: string[];
  }>;
}
