import type { TokenUsage, UsageCompleteness } from "../adapters/types";
import type { AisCacheReadResult, CodexTurnResult, SafeFetchResult } from "../bridge/tauriBridge";

export type AisMode = "cli_native" | "local_pipeline" | "local_tool_loop";
export type LocalAisMode = "local_pipeline" | "local_tool_loop";

export type AisResearchMode = "VERIFY" | "RESEARCH" | "EXPLORE";
export type AisResearchDepth = "NORMAL" | "THOROUGH" | "EXTENSIVE";

/**
 * Per-action AIS 2.0 execution status (distinct from generic M1 ExecutionState).
 */
export type AisActionStatus = "EXECUTED" | "NOT_EXECUTED" | "UNKNOWN" | "CONFLICTED";
export type AisActionType = "SEARCH" | "READ" | "EXTRACT" | "CACHE_READ";

export type AisReadLevel =
  | "extracted_page"
  | "verified_cli_read"
  | "search_snippet_only"
  | "cli_search_hit"
  | "fetch_failed"
  | "model_self_reported"
  | "cli_observed";

/** Historical trace payload only. The information core never builds this contract. */
export interface AisSearchContract {
  delegatedOperation: string;
  delegatedStage: string;
  evidencePurpose: string;
  mode: AisResearchMode;
  depth: AisResearchDepth;
  question: {
    target: string;
    timeVersion: string;
    conditions: string[];
    inclusions: string[];
    exclusions: string[];
  };
  known: {
    roles: string[];
    facts: string[];
    definitions: string[];
    assumptions: string[];
    suppliedSources: string[];
  };
  decisiveUnknowns: string[];
  sourceAuthority: {
    requiredType: string;
    evidentiaryScope: string;
  };
  updateScope: {
    allowed: string[];
    protected: string[];
  };
  stopCondition: string;
  researchStrategy: {
    qualityTarget: string;
    coverageExpectations: string;
  };
  freshExecutionRequired: boolean;
  explicitReuseAllowed: boolean;
  requestedSpans: string[];
}

export interface AisActionRecord {
  action: AisActionType;
  target: string;
  executor: string;
  status: AisActionStatus;
  evidenceBasis: string;
}

export interface AisSettings {
  timeBudgetSecs?: number | null;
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
  primaryExecutionState?: "not_executed" | "execution_started" | "executed_failed" | "execution_unknown";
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

/**
 * Partial valid evidence retained across executor downgrade (TOOL DOWNGRADE != RESEARCH RESET).
 */
export interface PartialAisEvidence {
  queries: string[];
  sources: EvidenceSource[];
  supportedFindings: string[];
  conflicts: string[];
  decisiveGaps: string[];
  materialInferences: string[];
  actionsPerformed: AisActionRecord[];
  toolAccessLimits: string[];
  usage?: TokenUsage;
}

export interface EvidencePacket {
  status: "NOT_NEEDED" | "EXECUTED" | "PARTIAL" | "NOT_EXECUTED";
  executor: string;
  observedExecutor?: string;
  reason: string;
  contract?: AisSearchContract;
  requestedSpans: string[];
  semanticScope: string;
  queries: string[];
  cacheHits: number;
  bypassCache: boolean;
  supportedFindings: string[];
  sources: EvidenceSource[];
  actualReads?: EvidenceSource[];
  applicability?: string;
  materialInferences?: string[];
  conflicts: string[];
  decisiveGaps: string[];
  qualityTarget?: string;
  achievedCoverage?: string;
  toolAccessLimits?: string[];
  actionsPerformed?: AisActionRecord[];
  usage?: TokenUsage;
}

export interface ClaudeSearchTurnResult {
  text: string;
  usage?: TokenUsage;
  usageCompleteness?: UsageCompleteness;
  observedSearchQueries: string[];
  observedSearchUrls: string[];
  observedReadUrls: string[];
  /** @deprecated Legacy alias kept only for test/caller migration; never implies source read. */
  observedQueries?: string[];
  /** @deprecated Legacy alias kept only for test/caller migration; never implies source read. */
  observedUrls?: string[];
}

export interface AisTransport {
  hasBraveKey(secretRef: string): Promise<boolean>;
  braveSearch(
    query: string,
    count: number,
    secretRef: string,
    signal?: AbortSignal
  ): Promise<BraveSearchHit[]>;
  fetchPage(url: string, timeoutSecs?: number, signal?: AbortSignal): Promise<SafeFetchResult>;
  readCache(namespace: string, key: string, ttlSecs: number): Promise<AisCacheReadResult>;
  writeCache(namespace: string, key: string, data: string): Promise<void>;
  codexSearchTurn(params: {
    turnId?: string;
    model?: string;
    instructions: string;
    userText: string;
    outputSchema?: Record<string, unknown>;
    signal?: AbortSignal;
  }): Promise<CodexTurnResult>;
  claudeSearchTurn(params: {
    turnId?: string;
    model?: string;
    instructions: string;
    userText: string;
    jsonSchema?: Record<string, unknown>;
    signal?: AbortSignal;
  }): Promise<ClaudeSearchTurnResult>;
}
