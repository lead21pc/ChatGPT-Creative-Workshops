import { useState } from "react";
import { ChevronDown, ChevronRight } from "lucide-react";
import type { TokenUsage } from "../adapters/types";
import type { AisReadLevel } from "../ais/types";
import type { TurnTrace } from "../hub/types";
import { buildTraceSummary, type SummaryTone } from "./traceSummary";

interface Props {
  trace: TurnTrace;
}

function formatUsage(u?: TokenUsage): string {
  if (!u) return "không có dữ liệu";
  const cached = u.cachedTokens ? `, cached ${u.cachedTokens.toLocaleString("en-US")}` : "";
  return `in ${u.inputTokens.toLocaleString("en-US")} · out ${u.outputTokens.toLocaleString("en-US")} · tổng ${u.totalTokens.toLocaleString("en-US")}${cached}`;
}

function toneClass(tone: SummaryTone): string {
  switch (tone) {
    case "ok":
      return "chip-ok";
    case "warn":
      return "chip-warn";
    case "err":
      return "chip-err";
    case "info":
      return "chip-info";
    case "muted":
    default:
      return "chip-muted";
  }
}

function readLevelLabel(level: AisReadLevel): string {
  switch (level) {
    case "extracted_page":
      return "Đã đọc trang";
    case "verified_cli_read":
      return "Đã đọc (CLI)";
    case "search_snippet_only":
      return "Chỉ snippet";
    case "cli_search_hit":
      return "Hit tìm kiếm (chưa đọc)";
    case "fetch_failed":
      return "Lỗi tải";
    case "model_self_reported":
      return "Model tự nêu (chưa xác minh)";
    case "cli_observed":
      return "Nguồn CLI";
  }
}

export function TracePanel({ trace }: Props) {
  const [open, setOpen] = useState(false);
  const summary = buildTraceSummary(trace);

  return (
    <div className="trace-box">
      <button
        type="button"
        className="trace-toggle"
        aria-expanded={open}
        onClick={() => setOpen((v) => !v)}
      >
        {open ? <ChevronDown size={14} /> : <ChevronRight size={14} />}
        <div className="trace-summary-bar">
          <span className={`chip ${toneClass(summary.executionStateTone)}`}>
            {summary.executionStateLabel}
          </span>
          {summary.isCancelled && summary.cancellationLabel && (
            <span className="chip chip-warn">{summary.cancellationLabel}</span>
          )}
          <span className="trace-summary-text">
            <strong>{summary.mainExecutorLabel}</strong>
            {" · "}
            {summary.packageLabel}
            {summary.usageLabel ? ` · ${summary.usageLabel}` : ""}
            {` · ${summary.elapsedLabel}`}
          </span>
          {summary.hasFallback && summary.fallbackLabel && (
            <span className="chip chip-warn">{summary.fallbackLabel}</span>
          )}
          {summary.aisRelevant && summary.aisStatusLabel && (
            <span className={`chip ${toneClass(summary.aisTone)}`}>{summary.aisStatusLabel}</span>
          )}
          {summary.warningCount > 0 && (
            <span className="chip chip-warn">{summary.warningCount} cảnh báo</span>
          )}
          {summary.blockerCount > 0 && (
            <span className="chip chip-err">{summary.blockerCount} blocker</span>
          )}
        </div>
      </button>

      {summary.cancellationNote && (
        <div className="trace-cancel-note">{summary.cancellationNote}</div>
      )}

      {open && (
        <div className="trace-details">
          <details className="trace-section" open>
            <summary>Chi tiết thực thi</summary>
            <div className="trace-section-body">
              <div>
                <strong>Trạng thái thực thi:</strong>{" "}
                <span className={`chip ${toneClass(summary.executionStateTone)}`}>
                  {summary.executionState}
                </span>
                {trace.mainCapabilities && (
                  <span className="chip">{trace.mainCapabilities.networkBoundary}</span>
                )}
              </div>
              <div>
                <strong>Router:</strong> {trace.routerProfileName} ({trace.routerModel})
                {trace.routerUsage ? ` — ${formatUsage(trace.routerUsage)}` : ""}
              </div>
              {trace.ais.status !== "NOT_NEEDED" && (
                <div>
                  <strong>AIS:</strong> {trace.ais.executor} ({trace.ais.status})
                  {trace.aisUsage ? ` — ${formatUsage(trace.aisUsage)}` : ""}
                </div>
              )}
              <div>
                <strong>Main:</strong> {trace.mainProfileName} ({trace.mainModel})
                {trace.mainUsage ? ` — ${formatUsage(trace.mainUsage)}` : ""}
              </div>
              {trace.totalUsage && (
                <div>
                  <strong>Tổng token lượt này:</strong> {formatUsage(trace.totalUsage)}
                </div>
              )}

              {trace.executionSteps && trace.executionSteps.length > 0 && (
                <div>
                  <strong>Các bước thực thi ({trace.executionSteps.length}):</strong>
                  {trace.executionSteps.map((st) => (
                    <div key={`${st.seq}-${st.phase}-${st.executorId}`}>
                      <span
                        className={`chip ${
                          st.state === "executed_success"
                            ? "chip-ok"
                            : st.state === "executed_failed"
                              ? "chip-err"
                              : st.state === "not_executed"
                                ? "chip-muted"
                                : "chip-warn"
                        }`}
                      >
                        #{st.seq} {st.phase}: {st.state}
                      </span>
                      {st.portionId ? `[${st.portionId}] ` : ""}
                      <code>{st.executorId}</code> ({st.executorKind})
                      {st.detail ? ` — ${st.detail}` : ""}
                    </div>
                  ))}
                </div>
              )}

              {trace.fallbacks && trace.fallbacks.length > 0 && (
                <div style={{ color: "#fde68a" }}>
                  <strong>Tự động Fallback CLI → API ({trace.fallbacks.length}):</strong>
                  {trace.fallbacks.map((fb, i) => (
                    <div key={i}>
                      <span className="chip chip-warn">Fallback:{fb.phase}</span>
                      {fb.fromProfile} → {fb.toProfile}
                      {fb.primaryExecutionState ? ` [primary=${fb.primaryExecutionState}]` : ""} (
                      {fb.reason})
                    </div>
                  ))}
                </div>
              )}

              {trace.warnings.length > 0 && (
                <div style={{ color: "#fde68a" }}>
                  <strong>Cảnh báo:</strong> {trace.warnings.join(" | ")}
                </div>
              )}
              {trace.blockers.length > 0 && (
                <div style={{ color: "#fca5a5" }}>
                  <strong>Chặn (Blocker):</strong> {trace.blockers.join(" | ")}
                </div>
              )}
            </div>
          </details>

          <details className="trace-section">
            <summary>
              Nguồn &amp; định tuyến ({trace.loadedFiles.length} tệp
              {trace.portions ? ` · ${trace.portions.length} portion` : ""})
            </summary>
            <div className="trace-section-body">
              {trace.authoringForm && (
                <div>
                  <strong>Authoring directive:</strong>{" "}
                  <span className="chip">{trace.authoringForm}</span>
                </div>
              )}
              {trace.routeReason && (
                <div>
                  <strong>Lý do chọn gói:</strong> {trace.routeReason}
                </div>
              )}
              <div>
                <strong>Gói đã nạp:</strong> {summary.packageLabel}
              </div>
              {trace.portions && trace.portions.length > 0 && (
                <div>
                  <strong>Portions ({trace.portions.length}):</strong>
                  {trace.portions.map((p) => (
                    <div key={p.id}>
                      <span className={`chip ${p.status === "ready" ? "chip-ok" : "chip-warn"}`}>
                        {p.id}: {p.status}
                      </span>
                      {p.scope} —{" "}
                      {p.resolvedPackages.length > 0 ? p.resolvedPackages.join(", ") : "Baseline"}
                      {p.blockers.length > 0 ? ` | Blocker: ${p.blockers.join("; ")}` : ""}
                    </div>
                  ))}
                </div>
              )}
              <div>
                <strong>Tệp quy tắc đã nạp ({trace.loadedFiles.length}):</strong>{" "}
                {trace.loadedFiles.map((f) => (
                  <span key={f} className="chip">
                    {f}
                  </span>
                ))}
              </div>
              {trace.readEvidence && trace.readEvidence.length > 0 && (
                <div>
                  <strong>Bằng chứng đọc tệp lõi ({trace.readEvidence.length}):</strong>
                  {trace.readEvidence.map((ev) => (
                    <div key={`${ev.moduleId}-${ev.relPath}`}>
                      <span className="chip">{ev.moduleId}</span>
                      <code>{ev.relPath}</code> (v{ev.version} · {ev.runtimeRole} ·{" "}
                      {ev.byteLength.toLocaleString("en-US")} bytes)
                    </div>
                  ))}
                </div>
              )}
            </div>
          </details>

          {trace.ais.status !== "NOT_NEEDED" && (
            <details className="trace-section">
              <summary>
                AIS evidence &amp; hành động ({trace.ais.status}
                {trace.ais.actionsPerformed ? ` · ${trace.ais.actionsPerformed.length} hành động` : ""})
              </summary>
              <div className="trace-section-body">
                <div>
                  <span className={`chip ${toneClass(summary.aisTone)}`}>
                    AIS: {trace.ais.status}
                  </span>
                  {trace.ais.contract && (
                    <span className="chip">
                      {trace.ais.contract.mode} / {trace.ais.contract.depth}
                    </span>
                  )}
                  {trace.ais.observedExecutor && (
                    <span className="chip">Observed: {trace.ais.observedExecutor}</span>
                  )}
                  {trace.ais.reason}
                </div>
                {trace.ais.achievedCoverage && (
                  <div>
                    <strong>Bao phủ đạt được:</strong> {trace.ais.achievedCoverage}
                  </div>
                )}
                {trace.ais.queries.length > 0 && (
                  <div>
                    <strong>Truy vấn:</strong> {trace.ais.queries.join(" | ")}
                    {` (bypass_cache=${trace.ais.bypassCache ? "true" : "false"}, cache_hits=${trace.ais.cacheHits})`}
                  </div>
                )}
                {trace.ais.actionsPerformed && trace.ais.actionsPerformed.length > 0 && (
                  <div>
                    <strong>Hành động quan sát được ({trace.ais.actionsPerformed.length}):</strong>
                    {trace.ais.actionsPerformed.map((a, idx) => (
                      <div key={`${a.action}-${idx}`}>
                        <span
                          className={`chip ${a.status === "EXECUTED" ? "chip-ok" : "chip-warn"}`}
                        >
                          {a.action}: {a.status}
                        </span>{" "}
                        <code>{a.target}</code> — {a.evidenceBasis}
                      </div>
                    ))}
                  </div>
                )}
                {trace.ais.supportedFindings.length > 0 && (
                  <div>
                    <strong>Phát hiện có nguồn đọc ({trace.ais.supportedFindings.length}):</strong>
                    {trace.ais.supportedFindings.map((f, idx) => (
                      <div key={idx}>• {f}</div>
                    ))}
                  </div>
                )}
                {trace.ais.materialInferences && trace.ais.materialInferences.length > 0 && (
                  <div>
                    <strong>Suy luận tách biệt ({trace.ais.materialInferences.length}):</strong>
                    {trace.ais.materialInferences.map((inf, idx) => (
                      <div key={idx}>• {inf}</div>
                    ))}
                  </div>
                )}
                {trace.ais.conflicts.length > 0 && (
                  <div style={{ color: "#fde68a" }}>
                    <strong>Mâu thuẫn nguồn:</strong> {trace.ais.conflicts.join(" | ")}
                  </div>
                )}
                {trace.ais.toolAccessLimits && trace.ais.toolAccessLimits.length > 0 && (
                  <div style={{ color: "#fde68a" }}>
                    <strong>Giới hạn công cụ/truy cập:</strong>{" "}
                    {trace.ais.toolAccessLimits.join(" | ")}
                  </div>
                )}
                {trace.ais.sources.length > 0 && (
                  <div>
                    <strong>Nguồn quan sát được ({trace.ais.sources.length}):</strong>
                    {trace.ais.sources.map((s) => (
                      <div key={`${s.index}-${s.url}`}>
                        [S{s.index}] <span className="chip">{readLevelLabel(s.readLevel)}</span>{" "}
                        {s.title} — <code>{s.url}</code>
                      </div>
                    ))}
                  </div>
                )}
                {trace.ais.decisiveGaps.length > 0 && (
                  <div style={{ color: "#fde68a" }}>
                    <strong>Khoảng trống bằng chứng:</strong> {trace.ais.decisiveGaps.join(" | ")}
                  </div>
                )}
              </div>
            </details>
          )}
        </div>
      )}
    </div>
  );
}
