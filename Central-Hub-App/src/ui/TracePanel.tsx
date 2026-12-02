import { useState } from "react";
import { ChevronDown, ChevronRight } from "lucide-react";
import type { TokenUsage } from "../adapters/types";
import type { AisReadLevel } from "../ais/types";
import type { TurnTrace } from "../hub/types";

interface Props {
  trace: TurnTrace;
}

function formatUsage(u?: TokenUsage): string {
  if (!u) return "không có dữ liệu";
  const cached = u.cachedTokens ? `, cached ${u.cachedTokens.toLocaleString("en-US")}` : "";
  return `in ${u.inputTokens.toLocaleString("en-US")} · out ${u.outputTokens.toLocaleString("en-US")} · tổng ${u.totalTokens.toLocaleString("en-US")}${cached}`;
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

  const pkgSummary =
    trace.selectedPackages.length > 0
      ? trace.selectedPackages.map((p) => p.replace("HUB-PKG-", "")).join(", ")
      : "Baseline (NONE)";

  const aisBadge =
    trace.ais.status !== "NOT_NEEDED" ? ` · AIS: ${trace.ais.status}` : "";

  const fallbackBadge =
    trace.fallbacks && trace.fallbacks.length > 0
      ? ` · Fallback (${trace.fallbacks.length})`
      : "";

  const apiTokens =
    (!/CLI/i.test(trace.routerProfileName) ? (trace.routerUsage?.totalTokens ?? 0) : 0) +
    (!trace.ais.executor.startsWith("cli_native") ? (trace.aisUsage?.totalTokens ?? 0) : 0) +
    (!/CLI/i.test(trace.mainProfileName) ? (trace.mainUsage?.totalTokens ?? 0) : 0);
  const cliTokens = (trace.totalUsage?.totalTokens ?? 0) - apiTokens;

  const tokenSummary = trace.totalUsage
    ? apiTokens > 0 && cliTokens > 0
      ? ` · API ${apiTokens.toLocaleString("en-US")} tok + CLI ${cliTokens.toLocaleString("en-US")} tok`
      : ` · ${trace.totalUsage.totalTokens.toLocaleString("en-US")} tok`
    : "";

  return (
    <div className="trace-box">
      <button type="button" className="trace-toggle" onClick={() => setOpen((v) => !v)}>
        {open ? <ChevronDown size={14} /> : <ChevronRight size={14} />}
        <span>
          Trace: <strong>{pkgSummary}</strong>
          {trace.selectedLeaves.length > 0 ? ` [${trace.selectedLeaves.join(", ")}]` : ""}
          {aisBadge}
          {fallbackBadge}
          {tokenSummary}
          {` · ${(trace.elapsedMs / 1000).toFixed(1)}s`}
        </span>
      </button>

      {open && (
        <div className="trace-details">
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
          {trace.executionState && (
            <div>
              <strong>Trạng thái thực thi:</strong>{" "}
              <span className="chip">{trace.executionState}</span>
              {trace.mainCapabilities && (
                <span className="chip">{trace.mainCapabilities.networkBoundary}</span>
              )}
            </div>
          )}
          {trace.portions && trace.portions.length > 0 && (
            <div>
              <strong>Portions ({trace.portions.length}):</strong>
              {trace.portions.map((p) => (
                <div key={p.id}>
                  <span className={`chip ${p.status === "ready" ? "" : "chip-warn"}`}>
                    {p.id}: {p.status}
                  </span>
                  {p.scope} —{" "}
                  {p.resolvedPackages.length > 0 ? p.resolvedPackages.join(", ") : "Baseline"}
                  {p.blockers.length > 0 ? ` | Blocker: ${p.blockers.join("; ")}` : ""}
                </div>
              ))}
            </div>
          )}
          {trace.routeReason && (
            <div>
              <strong>Lý do chọn gói:</strong> {trace.routeReason}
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

          {trace.fallbacks && trace.fallbacks.length > 0 && (
            <div style={{ color: "#fde68a" }}>
              <strong>Tự động Fallback CLI → API:</strong>
              {trace.fallbacks.map((fb, i) => (
                <div key={i}>
                  <span className="chip chip-warn">Fallback:{fb.phase}</span>
                  {fb.fromProfile} → {fb.toProfile} ({fb.reason})
                </div>
              ))}
            </div>
          )}

          {trace.ais.status !== "NOT_NEEDED" && (
            <div>
              <span
                className={`chip ${trace.ais.status === "EXECUTED" ? "" : "chip-warn"}`}
              >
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
                      <span className={`chip ${a.status === "EXECUTED" ? "" : "chip-warn"}`}>
                        {a.action}: {a.status}
                      </span>{" "}
                      <code>{a.target}</code> — {a.evidenceBasis}
                    </div>
                  ))}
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
      )}
    </div>
  );
}
