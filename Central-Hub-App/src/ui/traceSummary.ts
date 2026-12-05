import type { EvidenceSource, FallbackRecord } from "../ais/types";
import type { ExecutionState, TurnTrace } from "../hub/types";

export type SummaryTone = "ok" | "warn" | "err" | "muted" | "info";

export interface TraceSummaryModel {
  executionState: ExecutionState;
  executionStateLabel: string;
  executionStateTone: SummaryTone;
  isCancelled: boolean;
  cancellationLabel: string | null;
  cancellationNote: string | null;
  mainExecutorLabel: string;
  packageLabel: string;
  elapsedLabel: string;
  hasFallback: boolean;
  fallbackLabel: string | null;
  fallbackPaths: string[];
  fallbackEntries: string[];
  aisRelevant: boolean;
  aisStatusLabel: string | null;
  aisTone: SummaryTone;
  aisExecutorLabel: string | null;
  usageLabel: string | null;
  warningCount: number;
  nonCancelWarnings: string[];
  blockerCount: number;
}

export interface TraceDetailModel {
  selectedPackages: string[];
  selectedLeaves: string[];
  ais: {
    requestedSpans: string[];
    semanticScope: string | null;
    applicability: string | null;
    qualityTarget: string | null;
    observedSources: EvidenceSource[];
    actualReads: EvidenceSource[] | null;
    observedSourceCount: number;
    actualReadCount: number | null;
  };
}

export function formatFallbackPhase(phase: FallbackRecord["phase"]): string {
  switch (phase) {
    case "ais":
      return "AIS";
    case "main":
      return "Main";
    case "router":
      return "Router";
  }
}

export function formatFallbackEntry(fb: FallbackRecord): string {
  return `Fallback ${formatFallbackPhase(fb.phase)}: ${fb.fromProfile} → ${fb.toProfile}`;
}

export function getExecutionStateDisplay(state: ExecutionState): {
  label: string;
  tone: SummaryTone;
} {
  switch (state) {
    case "executed_success":
      return { label: "Hoàn tất", tone: "ok" };
    case "execution_unknown":
      return { label: "Không xác định trạng thái thực thi", tone: "warn" };
    case "not_executed":
      return { label: "Chưa thực thi", tone: "muted" };
    case "executed_failed":
      return { label: "Thực thi thất bại", tone: "err" };
    case "execution_started":
      return { label: "Đang thực thi", tone: "info" };
  }
}

export function getAisStatusDisplay(status: string): {
  label: string;
  tone: SummaryTone;
} {
  switch (status) {
    case "EXECUTED":
      return { label: "AIS: Đã tìm & đọc", tone: "ok" };
    case "PARTIAL":
      return { label: "AIS: Bằng chứng một phần", tone: "warn" };
    case "NOT_EXECUTED":
      return { label: "AIS: Chưa thực thi", tone: "muted" };
    case "UNKNOWN":
      return { label: "AIS: Không xác định", tone: "warn" };
    case "NOT_NEEDED":
    default:
      return { label: "AIS: Không cần", tone: "muted" };
  }
}

/**
 * Pure deterministic summary derivation from raw `TurnTrace`.
 * Never deletes provenance and never mislabels `execution_unknown`, `not_executed`, or `PARTIAL`.
 */
export function buildTraceSummary(trace: TurnTrace): TraceSummaryModel {
  const warnings = trace.warnings ?? [];
  const blockers = trace.blockers ?? [];
  const fallbacks = trace.fallbacks ?? [];

  const isCancelled = warnings.includes("user_cancelled");
  const nonCancelWarnings = warnings.filter((w) => w !== "user_cancelled");

  const executionState: ExecutionState =
    trace.executionState ?? (blockers.length > 0 ? "executed_failed" : "executed_success");
  const stateDisplay = getExecutionStateDisplay(executionState);

  let cancellationLabel: string | null = null;
  let cancellationNote: string | null = null;
  if (isCancelled) {
    cancellationLabel = "Đã dừng theo yêu cầu";
    if (executionState === "execution_unknown") {
      cancellationNote = "Yêu cầu đã có thể được gửi ra ngoài trước khi dừng.";
    } else if (executionState === "not_executed") {
      cancellationNote = "Đã dừng trước khi gửi yêu cầu ra bên ngoài.";
    }
  }

  const pkgBase =
    trace.selectedPackages.length > 0
      ? trace.selectedPackages.map((p) => p.replace("HUB-PKG-", "")).join(", ")
      : "Baseline";
  const packageLabel = trace.tasks
    ? `${trace.tasks.length} task · ${trace.tasks.filter((t) => t.status === "complete").length} complete`
    : trace.selectedLeaves.length > 0
      ? `${pkgBase} [${trace.selectedLeaves.join(", ")}]`
      : pkgBase;

  const mainExecutorLabel = trace.mainModel
    ? `${trace.mainProfileName} (${trace.mainModel})`
    : trace.mainProfileName;

  const elapsedLabel = `${(Math.max(0, trace.elapsedMs) / 1000).toFixed(1)}s`;

  const hasFallback = fallbacks.length > 0;
  const fallbackPaths = fallbacks.map((fb) => `${fb.fromProfile} → ${fb.toProfile}`);
  const fallbackEntries = fallbacks.map(formatFallbackEntry);
  const fallbackLabel = hasFallback
    ? fallbacks.length === 1
      ? fallbackEntries[0]
      : `${fallbacks.length} lần chuyển dự phòng`
    : null;

  const aisRelevant = Boolean(trace.ais && trace.ais.status !== "NOT_NEEDED");
  const aisDisplay = getAisStatusDisplay(trace.ais?.status ?? "NOT_NEEDED");
  const aisModeTag = trace.ais?.contract
    ? `${trace.ais.contract.mode}/${trace.ais.contract.depth}`
    : null;
  const aisExecutorLabel = aisRelevant
    ? [trace.ais.executor, aisModeTag].filter(Boolean).join(" · ")
    : null;

  // Report ONLY actual accounted token totals (never heuristic/estimated splits by profile name)
  const usageLabel =
    trace.totalUsage && Number.isFinite(trace.totalUsage.totalTokens)
      ? `${trace.totalUsage.totalTokens.toLocaleString("en-US")} tok`
      : null;

  return {
    executionState,
    executionStateLabel: stateDisplay.label,
    executionStateTone: stateDisplay.tone,
    isCancelled,
    cancellationLabel,
    cancellationNote,
    mainExecutorLabel,
    packageLabel,
    elapsedLabel,
    hasFallback,
    fallbackLabel,
    fallbackPaths,
    fallbackEntries,
    aisRelevant,
    aisStatusLabel: aisRelevant ? aisDisplay.label : null,
    aisTone: aisDisplay.tone,
    aisExecutorLabel,
    usageLabel,
    warningCount: nonCancelWarnings.length,
    nonCancelWarnings,
    blockerCount: blockers.length,
  };
}

/**
 * Pure provenance derivation for the expandable Trace detail sections.
 * Preserves full package/leaf identifiers and keeps `sources` strictly distinct from `actualReads`.
 */
export function buildTraceDetailModel(trace: TurnTrace): TraceDetailModel {
  const observedSources = trace.ais.sources ?? [];
  const actualReads = Array.isArray(trace.ais.actualReads) ? trace.ais.actualReads : null;

  return {
    selectedPackages: [...trace.selectedPackages],
    selectedLeaves: [...trace.selectedLeaves],
    ais: {
      requestedSpans: trace.ais.requestedSpans ?? [],
      semanticScope: trace.ais.semanticScope?.trim() || null,
      applicability: trace.ais.applicability?.trim() || null,
      qualityTarget: trace.ais.qualityTarget?.trim() || null,
      observedSources,
      actualReads,
      observedSourceCount: observedSources.length,
      actualReadCount: actualReads ? actualReads.length : null,
    },
  };
}
