import type { EvidencePacket } from "./types";

// Native transports already cancel their individual request on AbortSignal. This
// controller composes the user signal without ever aborting its owner.
export function createAisBudgetScope(userSignal?: AbortSignal, seconds?: number | null) {
  const controller = new AbortController();
  let expired = false;
  const onUserStop = () => controller.abort(userSignal?.reason);
  userSignal?.addEventListener("abort", onUserStop, { once: true });
  if (userSignal?.aborted) onUserStop();
  const timer = seconds && Number.isFinite(seconds) && seconds > 0 ? setTimeout(() => {
    if (userSignal?.aborted) { onUserStop(); return; }
    expired = true;
    controller.abort("ais_time_budget");
  }, Math.min(seconds * 1000, 2_147_483_647)) : undefined;
  return {
    signal: controller.signal,
    get expired() { return expired && !userSignal?.aborted; },
    dispose() { clearTimeout(timer); userSignal?.removeEventListener("abort", onUserStop); },
  };
}

export function timeBudgetPacket(prior: EvidencePacket, dispatched: boolean): EvidencePacket {
  const gap = "ais_time_budget: AIS time limit reached; research is incomplete. Main may continue with these gaps.";
  return {
    ...prior,
    status: dispatched || prior.actionsPerformed?.some((a) => a.status !== "NOT_EXECUTED") ? "PARTIAL" : "NOT_EXECUTED",
    reason: gap,
    achievedCoverage: `AIS time limit reached; ${(prior.actualReads ?? []).length} confirmed reads retained.`,
    decisiveGaps: [...prior.decisiveGaps.filter((g) => !g.startsWith("Người dùng đã dừng")), gap],
    toolAccessLimits: [...(prior.toolAccessLimits ?? []).filter((g) => g !== "user_cancelled"), "ais_time_budget"],
    // Only cancellation metadata is relabelled. Source text, findings, citations,
    // action statuses and confirmed read levels are retained byte-for-byte.
    actionsPerformed: prior.actionsPerformed?.map((a) => ({ ...a,
      evidenceBasis: a.evidenceBasis.replace(/user_cancelled/g, "ais_time_budget") })),
  };
}
