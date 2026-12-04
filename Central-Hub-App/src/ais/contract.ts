import {
  isUserCancelledError,
  normalizeCancellationOrExecutionError,
  UserCancelledError,
  type ModelAdapter,
  type TokenUsage,
} from "../adapters/types";
import type { AisResearchDepth, AisResearchMode, AisSearchContract } from "./types";

const VALID_MODES = new Set<AisResearchMode>(["VERIFY", "RESEARCH", "EXPLORE"]);
const VALID_DEPTHS = new Set<AisResearchDepth>(["NORMAL", "THOROUGH", "EXTENSIVE"]);

/**
 * Strict JSON schema for one-shot semantic classification into the shared AisSearchContract.
 * Classification != external research; no tool calls happen in this step.
 */
export const AIS_CONTRACT_JSON_SCHEMA = {
  type: "object",
  additionalProperties: false,
  required: [
    "delegated_operation",
    "delegated_stage",
    "evidence_purpose",
    "mode",
    "depth",
    "question",
    "known",
    "decisive_unknowns",
    "source_authority",
    "update_scope",
    "stop_condition",
    "research_strategy",
    "fresh_execution_required",
    "explicit_reuse_allowed",
  ],
  properties: {
    delegated_operation: { type: "string" },
    delegated_stage: { type: "string" },
    evidence_purpose: { type: "string" },
    mode: { type: "string", enum: ["VERIFY", "RESEARCH", "EXPLORE"] },
    depth: { type: "string", enum: ["NORMAL", "THOROUGH", "EXTENSIVE"] },
    question: {
      type: "object",
      additionalProperties: false,
      required: ["target", "time_version", "conditions", "inclusions", "exclusions"],
      properties: {
        target: { type: "string" },
        time_version: { type: "string" },
        conditions: { type: "array", items: { type: "string" } },
        inclusions: { type: "array", items: { type: "string" } },
        exclusions: { type: "array", items: { type: "string" } },
      },
    },
    known: {
      type: "object",
      additionalProperties: false,
      required: ["roles", "facts", "definitions", "assumptions", "supplied_sources"],
      properties: {
        roles: { type: "array", items: { type: "string" } },
        facts: { type: "array", items: { type: "string" } },
        definitions: { type: "array", items: { type: "string" } },
        assumptions: { type: "array", items: { type: "string" } },
        supplied_sources: { type: "array", items: { type: "string" } },
      },
    },
    decisive_unknowns: { type: "array", items: { type: "string" } },
    source_authority: {
      type: "object",
      additionalProperties: false,
      required: ["required_type", "evidentiary_scope"],
      properties: {
        required_type: { type: "string" },
        evidentiary_scope: { type: "string" },
      },
    },
    update_scope: {
      type: "object",
      additionalProperties: false,
      required: ["allowed", "protected"],
      properties: {
        allowed: { type: "array", items: { type: "string" } },
        protected: { type: "array", items: { type: "string" } },
      },
    },
    stop_condition: { type: "string" },
    research_strategy: {
      type: "object",
      additionalProperties: false,
      required: ["quality_target", "coverage_expectations"],
      properties: {
        quality_target: { type: "string" },
        coverage_expectations: { type: "string" },
      },
    },
    fresh_execution_required: { type: "boolean" },
    explicit_reuse_allowed: { type: "boolean" },
  },
} as const;

function cleanString(v: unknown, fallback: string): string {
  return typeof v === "string" && v.trim().length > 0 ? v.trim() : fallback;
}

function cleanStringArray(v: unknown): string[] {
  if (!Array.isArray(v)) return [];
  return v
    .filter((item): item is string => typeof item === "string" && item.trim().length > 0)
    .map((item) => item.trim());
}

function extractJsonObject(raw: string): Record<string, unknown> {
  const trimmed = raw.trim();
  const fenced = trimmed.match(/^```(?:json)?\s*([\s\S]*?)\s*```$/i);
  const candidate = fenced ? fenced[1].trim() : trimmed;
  const start = candidate.indexOf("{");
  const end = candidate.lastIndexOf("}");
  const slice = start !== -1 && end > start ? candidate.slice(start, end + 1) : candidate;
  const parsed = JSON.parse(slice);
  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new Error("AIS search contract classifier output must be a JSON object.");
  }
  return parsed as Record<string, unknown>;
}

export function createMinimalAisContract(params: {
  target: string;
  requestedSpans?: string[];
  semanticScope?: string;
  mode?: AisResearchMode;
  depth?: AisResearchDepth;
  freshExecutionRequired?: boolean;
  explicitReuseAllowed?: boolean;
  delegatedOperation?: string;
  delegatedStage?: string;
}): AisSearchContract {
  const spans = params.requestedSpans ?? [];
  const hasExplicitSearch = spans.length > 0;
  const fresh = hasExplicitSearch ? true : Boolean(params.freshExecutionRequired);
  const reuse = hasExplicitSearch ? false : Boolean(params.explicitReuseAllowed);
  const mode: AisResearchMode = params.mode && VALID_MODES.has(params.mode) ? params.mode : "RESEARCH";
  const depth: AisResearchDepth = params.depth && VALID_DEPTHS.has(params.depth) ? params.depth : "NORMAL";

  return {
    delegatedOperation: params.delegatedOperation?.trim() || "UNKNOWN",
    delegatedStage: params.delegatedStage?.trim() || "UNKNOWN",
    evidencePurpose: params.semanticScope?.trim() || params.target.trim() || "UNKNOWN",
    mode,
    depth,
    question: {
      target: params.target.trim(),
      timeVersion: "UNKNOWN",
      conditions: [],
      inclusions: [],
      exclusions: [],
    },
    known: {
      roles: [],
      facts: [],
      definitions: [],
      assumptions: [],
      suppliedSources: [],
    },
    decisiveUnknowns: [],
    sourceAuthority: {
      requiredType: "UNKNOWN",
      evidentiaryScope: "UNKNOWN",
    },
    updateScope: {
      allowed: [],
      protected: [],
    },
    stopCondition: fresh
      ? "Require at least one fresh external check/read; stop when delegated question is supported or locked limit is reached."
      : "Stop when delegated question is supported or locked limit is reached.",
    researchStrategy: {
      qualityTarget:
        depth === "EXTENSIVE"
          ? "Multi-branch decisive reads with corroboration/counterevidence within delegated target."
          : depth === "THOROUGH"
            ? "Decisive primary reads with comparison and corroboration/counterevidence where material."
            : "Bounded decisive reads sufficient for the delegated question.",
      coverageExpectations:
        depth === "EXTENSIVE"
          ? "Cover all material branches/unknowns within the delegated target or report exact gaps."
          : depth === "THOROUGH"
            ? "Cover key competing claims/sources and preserve unresolved gaps."
            : "Cover the core delegated question and preserve unresolved gaps.",
    },
    freshExecutionRequired: fresh,
    explicitReuseAllowed: reuse,
    requestedSpans: spans,
  };
}

export function validateAndNormalizeAisContract(
  raw: Record<string, unknown>,
  fallbackTarget: string,
  requestedSpans: string[]
): AisSearchContract {
  const hasExplicitSearch = requestedSpans.length > 0;

  const rawMode = typeof raw.mode === "string" ? raw.mode.trim().toUpperCase() : "";
  if (!VALID_MODES.has(rawMode as AisResearchMode)) {
    throw new Error(`AIS contract mode không hợp lệ: '${String(raw.mode)}' (chỉ chấp nhận VERIFY/RESEARCH/EXPLORE).`);
  }
  const mode = rawMode as AisResearchMode;

  const rawDepth = typeof raw.depth === "string" ? raw.depth.trim().toUpperCase() : "";
  if (!VALID_DEPTHS.has(rawDepth as AisResearchDepth)) {
    throw new Error(`AIS contract depth không hợp lệ: '${String(raw.depth)}' (chỉ chấp nhận NORMAL/THOROUGH/EXTENSIVE).`);
  }
  const depth = rawDepth as AisResearchDepth;

  const qObj =
    raw.question && typeof raw.question === "object" && !Array.isArray(raw.question)
      ? (raw.question as Record<string, unknown>)
      : {};
  const kObj =
    raw.known && typeof raw.known === "object" && !Array.isArray(raw.known)
      ? (raw.known as Record<string, unknown>)
      : {};
  const saObj =
    raw.source_authority && typeof raw.source_authority === "object" && !Array.isArray(raw.source_authority)
      ? (raw.source_authority as Record<string, unknown>)
      : {};
  const usObj =
    raw.update_scope && typeof raw.update_scope === "object" && !Array.isArray(raw.update_scope)
      ? (raw.update_scope as Record<string, unknown>)
      : {};
  const rsObj =
    raw.research_strategy && typeof raw.research_strategy === "object" && !Array.isArray(raw.research_strategy)
      ? (raw.research_strategy as Record<string, unknown>)
      : {};

  // Explicit /SEARCH always mandates fresh execution and forbids stale reuse alone.
  const freshExecutionRequired = hasExplicitSearch
    ? true
    : raw.fresh_execution_required === true;
  const explicitReuseAllowed = hasExplicitSearch
    ? false
    : raw.explicit_reuse_allowed === true && !freshExecutionRequired;

  const target = cleanString(qObj.target, fallbackTarget);
  if (!target) {
    throw new Error("AIS contract thiếu question.target.");
  }

  return {
    delegatedOperation: cleanString(raw.delegated_operation, "UNKNOWN"),
    delegatedStage: cleanString(raw.delegated_stage, "UNKNOWN"),
    evidencePurpose: cleanString(raw.evidence_purpose, target),
    mode,
    depth,
    question: {
      target,
      timeVersion: cleanString(qObj.time_version, "UNKNOWN"),
      conditions: cleanStringArray(qObj.conditions),
      inclusions: cleanStringArray(qObj.inclusions),
      exclusions: cleanStringArray(qObj.exclusions),
    },
    known: {
      roles: cleanStringArray(kObj.roles),
      facts: cleanStringArray(kObj.facts),
      definitions: cleanStringArray(kObj.definitions),
      assumptions: cleanStringArray(kObj.assumptions),
      suppliedSources: cleanStringArray(kObj.supplied_sources),
    },
    decisiveUnknowns: cleanStringArray(raw.decisive_unknowns),
    sourceAuthority: {
      requiredType: cleanString(saObj.required_type, "UNKNOWN"),
      evidentiaryScope: cleanString(saObj.evidentiary_scope, "UNKNOWN"),
    },
    updateScope: {
      allowed: cleanStringArray(usObj.allowed),
      protected: cleanStringArray(usObj.protected),
    },
    stopCondition: cleanString(
      raw.stop_condition,
      freshExecutionRequired
        ? "Require a fresh external action; stop upon evidence sufficiency or locked limit."
        : "Stop upon evidence sufficiency or locked limit."
    ),
    researchStrategy: {
      qualityTarget: cleanString(rsObj.quality_target, "UNKNOWN"),
      coverageExpectations: cleanString(rsObj.coverage_expectations, "UNKNOWN"),
    },
    freshExecutionRequired,
    explicitReuseAllowed,
    requestedSpans,
  };
}

/**
 * Build and validate ONE shared AisSearchContract before executor selection.
 * Uses a single structured classification call (no external tools).
 */
export async function buildAisSearchContract(params: {
  classifierAdapter: ModelAdapter;
  userText: string;
  delegatedQuestion: string;
  requestedSpans: string[];
  semanticScope: string;
  portionScopes?: string[];
  hubEvidenceRequirements?: Array<{ portionId: string; requirementId: string; scope: string }>;
  signal?: AbortSignal;
}): Promise<{ contract: AisSearchContract; usage?: TokenUsage }> {
  if (params.signal?.aborted) {
    throw new UserCancelledError("not_executed");
  }
  const instructions = [
    "You are the Central Hub AIS 2.0 Search Contract Classifier (NO external tools, classification only).",
    "Translate the delegated Hub evidence task into ONE strict AisSearchContract JSON object.",
    "Rules:",
    "- Choose mode strictly from VERIFY (check defined claims), RESEARCH (scoped collection/comparison/synthesis), EXPLORE (discover provisional external options). NEVER output DIRECT.",
    "- Choose depth strictly from NORMAL (bounded), THOROUGH (multiple decisive reads, comparison, corroboration/counterevidence, or semantic thorough/deep intent in any language), EXTENSIVE (materially broad or multi-branch within the delegated target).",
    "- Recognize semantic intent in any language without relying on literal keywords.",
    "- Set fresh_execution_required=true if explicit /SEARCH spans exist OR the user expresses clear natural-language refresh intent (e.g. re-check current state, latest update, current price now, refresh this info).",
    "- Set explicit_reuse_allowed=true ONLY if the user explicitly asks to reuse/not refresh/only explain prior results (and no /SEARCH span exists).",
    "- Do NOT invent facts, operation, stage, authority, or protected state not grounded in the input; use 'UNKNOWN' for unknown strings and [] for unknown arrays.",
    "- Do NOT widen the delegated target scope.",
    "Return ONLY valid JSON matching the schema.",
  ].join("\n");

  const contextLines = [
    `Current user message:\n${params.userText}`,
    `Delegated question / target:\n${params.delegatedQuestion}`,
    params.requestedSpans.length > 0
      ? `Explicit /SEARCH spans:\n${params.requestedSpans.map((s) => `- ${s}`).join("\n")}`
      : "Explicit /SEARCH spans: (none)",
    params.hubEvidenceRequirements && params.hubEvidenceRequirements.length > 0
      ? `Hub CI bounded evidence requirements (dispatched by Router):\n${params.hubEvidenceRequirements
          .map((r) => `- [${r.portionId}/${r.requirementId}] ${r.scope}`)
          .join("\n")}`
      : params.semanticScope
        ? `Hub CI bounded evidence requirement: ${params.semanticScope}`
        : "",
    params.portionScopes && params.portionScopes.length > 0
      ? `Active portion scopes: ${params.portionScopes.join(" | ")}`
      : "",
  ]
    .filter(Boolean)
    .join("\n\n");

  let observedUsage: TokenUsage | undefined;
  try {
    const resp = await params.classifierAdapter.complete({
      instructions,
      messages: [{ role: "user", content: contextLines }],
      temperature: 0,
      jsonMode: true,
      jsonSchema: AIS_CONTRACT_JSON_SCHEMA as unknown as Record<string, unknown>,
      signal: params.signal,
    });
    observedUsage = resp.usage;
    const obj = extractJsonObject(resp.text);
    const contract = validateAndNormalizeAisContract(
      obj,
      params.delegatedQuestion,
      params.requestedSpans
    );
    return { contract, usage: resp.usage };
  } catch (err) {
    if (isUserCancelledError(err) || params.signal?.aborted) {
      throw normalizeCancellationOrExecutionError(err, undefined, {
        signal: params.signal,
        dispatched: true,
      });
    }
    // Fail safely to minimal honest contract with UNKNOWN fields rather than inventing semantics
    const fallback = createMinimalAisContract({
      target: params.delegatedQuestion,
      requestedSpans: params.requestedSpans,
      semanticScope: params.semanticScope,
    });
    return { contract: fallback, usage: observedUsage };
  }
}

/**
 * Update affected contract fields explicitly before executing a materially shifted target.
 * Preserves protected state, source authority, and freshness unless explicitly tightened.
 */
export function updateContractForScopeChange(
  contract: AisSearchContract,
  patch: {
    target?: string;
    timeVersion?: string;
    decisiveUnknowns?: string[];
    evidencePurpose?: string;
  }
): AisSearchContract {
  return {
    ...contract,
    evidencePurpose: patch.evidencePurpose?.trim() || contract.evidencePurpose,
    question: {
      ...contract.question,
      target: patch.target?.trim() || contract.question.target,
      timeVersion: patch.timeVersion?.trim() || contract.question.timeVersion,
    },
    decisiveUnknowns: patch.decisiveUnknowns
      ? [...patch.decisiveUnknowns]
      : [...contract.decisiveUnknowns],
  };
}

/**
 * Checks whether a proposed query represents a material target shift vs same-target refinement.
 * Uses token overlap against locked target + unknowns + inclusions.
 */
export function isMaterialTargetShift(contract: AisSearchContract, proposedQuery: string): boolean {
  const tokenize = (text: string): Set<string> => {
    const tokens = text
      .toLowerCase()
      .normalize("NFKC")
      .replace(/[^\p{L}\p{N}\s.-]/gu, " ")
      .split(/\s+/)
      .filter((t) => t.length >= 2);
    return new Set(tokens);
  };

  const lockedBasis = [
    contract.question.target,
    contract.evidencePurpose,
    ...contract.decisiveUnknowns,
    ...contract.question.inclusions,
    ...contract.requestedSpans,
  ].join(" ");
  const lockedTokens = tokenize(lockedBasis);
  const queryTokens = tokenize(proposedQuery);
  if (lockedTokens.size === 0 || queryTokens.size === 0) return false;

  let overlap = 0;
  for (const t of queryTokens) {
    if (lockedTokens.has(t)) overlap++;
  }
  return overlap === 0;
}

/**
 * Translate the locked AisSearchContract into a shared tool-facing instruction block
 * consumed consistently by cli_native, local_pipeline, and local_tool_loop.
 */
export function renderContractForToolInstruction(contract: AisSearchContract): string {
  const fmtList = (arr: string[]) => (arr.length > 0 ? arr.join("; ") : "(unspecified)");
  return [
    "[AIS 2.0 LOCKED SEARCH CONTRACT]",
    `Delegated operation / stage: ${contract.delegatedOperation} / ${contract.delegatedStage}`,
    `Evidence purpose: ${contract.evidencePurpose}`,
    `Mode: ${contract.mode} | Depth: ${contract.depth}`,
    `Target question: ${contract.question.target}`,
    `Time / version: ${contract.question.timeVersion}`,
    `Conditions: ${fmtList(contract.question.conditions)}`,
    `Inclusions: ${fmtList(contract.question.inclusions)}`,
    `Exclusions: ${fmtList(contract.question.exclusions)}`,
    `Known facts/definitions/assumptions: facts=${fmtList(contract.known.facts)} | definitions=${fmtList(contract.known.definitions)} | assumptions=${fmtList(contract.known.assumptions)} | supplied_sources=${fmtList(contract.known.suppliedSources)}`,
    `Decisive unknowns: ${fmtList(contract.decisiveUnknowns)}`,
    `Source authority required: type=${contract.sourceAuthority.requiredType} | evidentiary_scope=${contract.sourceAuthority.evidentiaryScope}`,
    `Allowed update scope: ${fmtList(contract.updateScope.allowed)}`,
    `Protected state (MUST NOT silently alter): ${fmtList(contract.updateScope.protected)}`,
    `Quality target: ${contract.researchStrategy.qualityTarget}`,
    `Coverage expectations: ${contract.researchStrategy.coverageExpectations}`,
    `Stop condition: ${contract.stopCondition}`,
    `Fresh external execution required: ${contract.freshExecutionRequired ? "true" : "false"} (explicit reuse allowed: ${contract.explicitReuseAllowed ? "true" : "false"})`,
    "Enforcement:",
    "- Do NOT lower source authority standards; if only lower-authority sources are found, leave claims unsupported and record decisive_gaps.",
    "- For changing product/runtime behavior, require provider/direct observed evidence matching time, version, and surface.",
    "- Preserve SEARCH HIT != SOURCE READ; SOURCE READ != CLAIM SUPPORT; TOOL OUTPUT != EVIDENCE SUFFICIENCY.",
  ].join("\n");
}
