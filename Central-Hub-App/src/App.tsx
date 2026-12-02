import { useEffect, useMemo, useRef, useState } from "react";
import ReactMarkdown from "react-markdown";
import remarkGfm from "remark-gfm";
import { PanelLeftOpen, RefreshCw, Send, Settings } from "lucide-react";
import { createModelAdapter, isCliProfileKind, providerKindBadge } from "./adapters/factory";
import { classifyExecutionError, type ModelMessage } from "./adapters/types";
import { createTauriAisTransport } from "./ais/tauriAisTransport";
import {
  checkCliTool,
  cliCodexTurn,
  cliRunProcess,
  detectMonorepoHubDir,
  httpJsonRequest,
  httpStreamRequest,
  loadSessionsEnvelope,
  loadSettingsEnvelope,
  pickExportFile,
  pickImportJsonFile,
  readHubFile,
  readImportFile,
  saveSessions,
  saveSettings,
  writeExportFile,
} from "./bridge/tauriBridge";
import { loadHubSnapshot } from "./hub/loader";
import {
  DEFAULT_AIS_SETTINGS,
  DEFAULT_FALLBACK_SETTINGS,
  runCentralHubTurn,
} from "./hub/orchestrator";
import {
  computeSessionTitleOnFirstMessage,
  createNewSession,
  DEFAULT_APP_SETTINGS,
  deleteSessionFromList,
  exportSessionsToJson,
  exportSessionToMarkdown,
  filterSessionsByTitle,
  loadInitialAppState,
  parseAndMergeImportedSessions,
  PersistenceSaveTracker,
  renameSessionInList,
  sortSessionsByUpdatedAtDesc,
} from "./hub/persistence";
import type { AppSettings, ChatMessage, ChatSession, HubSnapshot, TurnPhase } from "./hub/types";
import { PersistenceBanner, type IoStatusNotice } from "./ui/PersistenceBanner";
import { SessionSidebar } from "./ui/SessionSidebar";
import { SettingsModal } from "./ui/SettingsModal";
import { TracePanel } from "./ui/TracePanel";

function toSafeFilenameSlug(raw: string): string {
  const cleaned = raw
    .trim()
    .replace(/[\\/:*?"<>|]+/g, "-")
    .replace(/\s+/g, "-")
    .slice(0, 48)
    .replace(/^-+|-+$/g, "");
  return cleaned || "cuoc-tro-chuyen";
}

export function App() {
  const [settings, setSettings] = useState<AppSettings>(DEFAULT_APP_SETTINGS);
  const [sessions, setSessions] = useState<ChatSession[]>([]);
  const [activeSessionId, setActiveSessionId] = useState<string>("");
  const [hubSnapshot, setHubSnapshot] = useState<HubSnapshot | null>(null);
  const [hubError, setHubError] = useState<string | null>(null);
  const [loadingHub, setLoadingHub] = useState(false);

  const [input, setInput] = useState("");
  const [busy, setBusy] = useState(false);
  const [phaseText, setPhaseText] = useState("");
  const [streamingText, setStreamingText] = useState("");
  const [showSettings, setShowSettings] = useState(false);

  const [sidebarFilter, setSidebarFilter] = useState("");
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false);
  const [renamingSessionId, setRenamingSessionId] = useState<string | null>(null);
  const [renameDraft, setRenameDraft] = useState("");
  const [renameError, setRenameError] = useState<string | null>(null);
  const [deleteConfirmId, setDeleteConfirmId] = useState<string | null>(null);

  const [saveError, setSaveError] = useState<string | null>(null);
  const [retryingSave, setRetryingSave] = useState(false);
  const [recoveryNotices, setRecoveryNotices] = useState<string[]>([]);
  const [ioStatus, setIoStatus] = useState<IoStatusNotice | null>(null);

  const bottomRef = useRef<HTMLDivElement | null>(null);
  const sessionsRef = useRef<ChatSession[]>([]);
  const settingsRef = useRef<AppSettings>(DEFAULT_APP_SETTINGS);
  const saveTrackerRef = useRef<PersistenceSaveTracker>(
    new PersistenceSaveTracker([], DEFAULT_APP_SETTINGS)
  );
  const manuallyRenamedIdsRef = useRef<Set<string>>(new Set());

  const activeSession = useMemo(
    () => sessions.find((s) => s.id === activeSessionId) ?? null,
    [sessions, activeSessionId]
  );

  const visibleSessions = useMemo(
    () => filterSessionsByTitle(sessions, sidebarFilter),
    [sessions, sidebarFilter]
  );

  const commitSessionsState = async (nextSorted: ChatSession[]) => {
    sessionsRef.current = nextSorted;
    setSessions(nextSorted);
    await saveTrackerRef.current.saveSessionsTracked(nextSorted, saveSessions);
    setSaveError(saveTrackerRef.current.state.errorMessage);
  };

  const mutateAndPersistSessions = async (
    updater: (prev: ChatSession[]) => ChatSession[]
  ) => {
    const nextSorted = sortSessionsByUpdatedAtDesc(updater(sessionsRef.current));
    await commitSessionsState(nextSorted);
  };

  const refreshHub = async (hubDir: string) => {
    if (!hubDir.trim()) {
      setHubSnapshot(null);
      setHubError("Chưa cấu hình đường dẫn thư mục Central Hub v2.2 (mở Cài đặt để chọn).");
      return;
    }
    setLoadingHub(true);
    setHubError(null);
    try {
      const snap = await loadHubSnapshot((rel) => readHubFile(hubDir, rel));
      setHubSnapshot(snap);
    } catch (err) {
      setHubSnapshot(null);
      setHubError(err instanceof Error ? err.message : String(err));
    } finally {
      setLoadingHub(false);
    }
  };

  useEffect(() => {
    let active = true;
    (async () => {
      const loaded = await loadInitialAppState({
        loadSettingsEnvelope,
        loadSessionsEnvelope,
        detectHubDir: () => detectMonorepoHubDir().catch(() => null),
      });
      if (!active) return;

      settingsRef.current = loaded.settings;
      sessionsRef.current = loaded.sessions;
      saveTrackerRef.current.syncLoaded(
        loaded.sessions,
        loaded.settings,
        loaded.unpersistedRestore
      );

      setSettings(loaded.settings);
      setSessions(loaded.sessions);
      setActiveSessionId(loaded.activeSessionId);
      setRecoveryNotices(loaded.recoveryNotices);
      setSaveError(saveTrackerRef.current.state.errorMessage);

      if (loaded.settings.hubDir) {
        await refreshHub(loaded.settings.hubDir);
      } else {
        setHubError("Chưa chọn thư mục Central Hub v2.2. Bấm 'Cài đặt' để cấu hình.");
      }
    })();
    return () => {
      active = false;
    };
  }, []);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: "smooth" });
  }, [activeSession?.messages.length, streamingText, phaseText]);

  const handleSaveSettings = async (next: AppSettings) => {
    await saveSettings(next);
    settingsRef.current = next;
    setSettings(next);
    saveTrackerRef.current.markSettingsSavedExternally(next);
    setSaveError(saveTrackerRef.current.state.errorMessage);
    await refreshHub(next.hubDir);
  };

  const handleQuickProfileChange = async (
    field: "activeMainProfileId" | "activeRouterProfileId",
    value: string
  ) => {
    const next: AppSettings = {
      ...settingsRef.current,
      [field]: field === "activeRouterProfileId" && value === "" ? null : value,
    };
    settingsRef.current = next;
    setSettings(next);
    await saveTrackerRef.current.saveSettingsTracked(next, saveSettings);
    setSaveError(saveTrackerRef.current.state.errorMessage);
  };

  const handleRetrySave = async () => {
    setRetryingSave(true);
    try {
      await saveTrackerRef.current.retryPending({
        saveSessions,
        saveSettings,
      });
      setSaveError(saveTrackerRef.current.state.errorMessage);
    } finally {
      setRetryingSave(false);
    }
  };

  const handleNewChat = () => {
    setRenamingSessionId(null);
    setRenameError(null);
    setDeleteConfirmId(null);

    const current = sessionsRef.current;
    const existingEmpty = current.find((s) => s.messages.length === 0);
    if (existingEmpty) {
      if (sidebarFilter && !existingEmpty.title.toLowerCase().includes(sidebarFilter.trim().toLowerCase())) {
        setSidebarFilter("");
      }
      setActiveSessionId(existingEmpty.id);
      return;
    }
    const fresh = createNewSession();
    if (sidebarFilter && !fresh.title.toLowerCase().includes(sidebarFilter.trim().toLowerCase())) {
      setSidebarFilter("");
    }
    setActiveSessionId(fresh.id);
    void mutateAndPersistSessions((prev) => [fresh, ...prev]);
  };

  const handleSelectSession = (id: string) => {
    setRenamingSessionId(null);
    setRenameError(null);
    setDeleteConfirmId(null);
    setActiveSessionId(id);
  };

  const handleStartRename = (session: ChatSession) => {
    setDeleteConfirmId(null);
    setRenamingSessionId(session.id);
    setRenameDraft(session.title);
    setRenameError(null);
  };

  const handleConfirmRename = () => {
    if (!renamingSessionId) return;
    const res = renameSessionInList(sessionsRef.current, renamingSessionId, renameDraft);
    if (!res.ok) {
      setRenameError(res.error);
      return;
    }
    manuallyRenamedIdsRef.current.add(renamingSessionId);
    setRenamingSessionId(null);
    setRenameDraft("");
    setRenameError(null);
    void commitSessionsState(res.sessions);
  };

  const handleCancelRename = () => {
    setRenamingSessionId(null);
    setRenameDraft("");
    setRenameError(null);
  };

  const handleRequestDelete = (id: string) => {
    setRenamingSessionId(null);
    setRenameError(null);
    setDeleteConfirmId(id);
  };

  const handleConfirmDelete = (id: string) => {
    setDeleteConfirmId(null);
    manuallyRenamedIdsRef.current.delete(id);
    const res = deleteSessionFromList(sessionsRef.current, id, activeSessionId);
    setActiveSessionId(res.activeSessionId);
    void commitSessionsState(res.sessions);
  };

  const handleExportActiveMarkdown = async () => {
    if (!activeSession) return;
    try {
      const fileName = `${toSafeFilenameSlug(activeSession.title)}.md`;
      const path = await pickExportFile(fileName, "md");
      if (!path) return;
      const md = exportSessionToMarkdown(activeSession);
      await writeExportFile(path, md);
      setIoStatus({
        ok: true,
        message: `Đã xuất cuộc trò chuyện ra Markdown: ${path}`,
      });
    } catch (err) {
      setIoStatus({
        ok: false,
        message: `Lỗi xuất Markdown: ${err instanceof Error ? err.message : String(err)}`,
      });
    }
  };

  const handleExportActiveJson = async () => {
    if (!activeSession) return;
    try {
      const fileName = `${toSafeFilenameSlug(activeSession.title)}.json`;
      const path = await pickExportFile(fileName, "json");
      if (!path) return;
      const jsonText = exportSessionsToJson([activeSession]);
      await writeExportFile(path, jsonText);
      setIoStatus({
        ok: true,
        message: `Đã xuất cuộc trò chuyện ra JSON: ${path}`,
      });
    } catch (err) {
      setIoStatus({
        ok: false,
        message: `Lỗi xuất JSON: ${err instanceof Error ? err.message : String(err)}`,
      });
    }
  };

  const handleExportAllJson = async () => {
    try {
      const dateTag = new Date().toISOString().slice(0, 10);
      const path = await pickExportFile(`central-hub-sessions-${dateTag}.json`, "json");
      if (!path) return;
      const jsonText = exportSessionsToJson(sessionsRef.current);
      await writeExportFile(path, jsonText);
      setIoStatus({
        ok: true,
        message: `Đã sao lưu ${sessionsRef.current.length} cuộc trò chuyện ra JSON: ${path}`,
      });
    } catch (err) {
      setIoStatus({
        ok: false,
        message: `Lỗi sao lưu JSON: ${err instanceof Error ? err.message : String(err)}`,
      });
    }
  };

  const handleImportJson = async () => {
    try {
      const path = await pickImportJsonFile();
      if (!path) return;
      const rawText = await readImportFile(path);
      const merged = parseAndMergeImportedSessions(sessionsRef.current, rawText);
      if (
        !activeSessionId ||
        !merged.sessions.some((s) => s.id === activeSessionId)
      ) {
        setActiveSessionId(merged.sessions[0]?.id ?? "");
      }
      await commitSessionsState(merged.sessions);
      const s = merged.summary;
      setIoStatus({
        ok: true,
        message: `Nhập JSON hoàn tất: đã thêm ${s.imported}, bỏ qua ${s.skipped} bản trùng, đổi ID ${s.renamedCollision} bản xung đột, bỏ qua ${s.invalid} mục không hợp lệ.`,
      });
    } catch (err) {
      setIoStatus({
        ok: false,
        message: `Không thể nhập tệp sao lưu JSON (dữ liệu hiện tại được giữ nguyên): ${err instanceof Error ? err.message : String(err)}`,
      });
    }
  };

  const handleSend = async () => {
    const trimmed = input.trim();
    if (!trimmed || busy || !activeSession) return;
    if (!settings.hubDir.trim()) {
      setShowSettings(true);
      return;
    }

    const mainProfile =
      settings.profiles.find((p) => p.id === settings.activeMainProfileId) ??
      settings.profiles[0];
    const routerProfile =
      (settings.activeRouterProfileId
        ? settings.profiles.find((p) => p.id === settings.activeRouterProfileId)
        : null) ?? mainProfile;

    if (!mainProfile) {
      setShowSettings(true);
      return;
    }

    const transports = {
      http: { json: httpJsonRequest, stream: httpStreamRequest },
      cli: { checkTool: checkCliTool, runProcess: cliRunProcess, codexTurn: cliCodexTurn },
    };
    const mainAdapter = createModelAdapter(mainProfile, transports);
    const routerAdapter = createModelAdapter(routerProfile, transports);

    const aisCfg = { ...DEFAULT_AIS_SETTINGS, ...(settings.ais ?? {}) };
    const fallbackCfg = { ...DEFAULT_FALLBACK_SETTINGS, ...(settings.fallback ?? {}) };

    const fallbackApiProfile =
      (fallbackCfg.apiProfileId
        ? settings.profiles.find(
            (p) => p.id === fallbackCfg.apiProfileId && p.kind === "openai-compatible"
          )
        : null) ??
      settings.profiles.find((p) => p.kind === "openai-compatible") ??
      null;
    const fallbackApiAdapter = fallbackApiProfile
      ? createModelAdapter(fallbackApiProfile, transports)
      : null;

    const aisCliProfile =
      (aisCfg.preferredCliProfileId
        ? settings.profiles.find(
            (p) => p.id === aisCfg.preferredCliProfileId && isCliProfileKind(p.kind)
          )
        : null) ??
      (isCliProfileKind(mainProfile.kind) ? mainProfile : null) ??
      settings.profiles.find((p) => isCliProfileKind(p.kind)) ??
      null;

    const targetSessionId = activeSession.id;
    const priorHistory: ModelMessage[] = activeSession.messages
      .filter((m) => !m.error)
      .map((m) => ({ role: m.role, content: m.content }));

    const userMsg: ChatMessage = {
      id: `m_${Date.now()}_u`,
      role: "user",
      content: input,
      createdAt: new Date().toISOString(),
    };

    setBusy(true);
    setStreamingText("");
    setPhaseText("Đang khởi chạy lượt Central Hub…");

    try {
      const result = await runCentralHubTurn({
        readFile: (rel) => readHubFile(settings.hubDir, rel),
        cachedSnapshot: hubSnapshot,
        history: priorHistory,
        userText: input,
        routerAdapter,
        mainAdapter,
        fallbackApiAdapter,
        aisCliProfile,
        aisSettings: aisCfg,
        fallbackSettings: fallbackCfg,
        aisTransport: createTauriAisTransport(),
        onPhase: (_phase: TurnPhase, detail: string) => setPhaseText(detail),
        onDelta: (delta: string) => setStreamingText((prev) => prev + delta),
      });

      setHubSnapshot(result.snapshot);
      setHubError(null);

      const nowIso = new Date().toISOString();
      const assistantMsg: ChatMessage = {
        id: `m_${Date.now()}_a`,
        role: "assistant",
        content: result.answer,
        createdAt: nowIso,
        trace: result.trace,
      };

      setInput("");
      setStreamingText("");
      setPhaseText("");

      await mutateAndPersistSessions((prev) =>
        prev.map((s) =>
          s.id === targetSessionId
            ? {
                ...s,
                title: computeSessionTitleOnFirstMessage({
                  session: s,
                  userText: userMsg.content,
                  wasManuallyRenamed: manuallyRenamedIdsRef.current.has(s.id),
                }),
                updatedAt: nowIso,
                messages: [...s.messages, userMsg, assistantMsg],
              }
            : s
        )
      );
    } catch (err) {
      const errMsg = err instanceof Error ? err.message : String(err);
      const execState = classifyExecutionError(err);
      const stateNote =
        execState === "execution_unknown"
          ? "Trạng thái thực thi: UNKNOWN (yêu cầu có thể đã được gửi lên provider nhưng không quan sát được kết thúc hợp lệ)."
          : `Trạng thái thực thi: ${execState}.`;
      const nowIso = new Date().toISOString();
      const failureNotice: ChatMessage = {
        id: `m_${Date.now()}_err`,
        role: "assistant",
        content: `Không thể hoàn tất lượt chạy (lịch sử hội thoại và nội dung nhập của bạn được giữ nguyên).\n\n${stateNote}\n\n${errMsg}`,
        createdAt: nowIso,
        error: errMsg,
      };
      setStreamingText("");
      setPhaseText("");
      await mutateAndPersistSessions((prev) =>
        prev.map((s) =>
          s.id === targetSessionId
            ? { ...s, updatedAt: nowIso, messages: [...s.messages, failureNotice] }
            : s
        )
      );
    } finally {
      setBusy(false);
    }
  };

  const hubDotClass = hubSnapshot
    ? hubSnapshot.errors.length === 0
      ? "dot-ok"
      : "dot-warn"
    : "dot-err";

  return (
    <div className={`layout ${sidebarCollapsed ? "layout-collapsed" : ""}`}>
      {!sidebarCollapsed && (
        <SessionSidebar
          sessions={visibleSessions}
          activeSessionId={activeSessionId}
          busy={busy}
          filter={sidebarFilter}
          renamingSessionId={renamingSessionId}
          renameDraft={renameDraft}
          renameError={renameError}
          deleteConfirmId={deleteConfirmId}
          onCollapse={() => setSidebarCollapsed(true)}
          onNewChat={handleNewChat}
          onFilterChange={setSidebarFilter}
          onSelectSession={handleSelectSession}
          onStartRename={handleStartRename}
          onRenameDraftChange={(val) => {
            setRenameDraft(val);
            if (renameError) setRenameError(null);
          }}
          onConfirmRename={handleConfirmRename}
          onCancelRename={handleCancelRename}
          onRequestDelete={handleRequestDelete}
          onConfirmDelete={handleConfirmDelete}
          onCancelDelete={() => setDeleteConfirmId(null)}
          onExportActiveMarkdown={() => void handleExportActiveMarkdown()}
          onExportActiveJson={() => void handleExportActiveJson()}
          onExportAllJson={() => void handleExportAllJson()}
          onImportJson={() => void handleImportJson()}
        />
      )}

      <main className="main">
        <header className="topbar">
          <div className="topbar-group">
            {sidebarCollapsed && (
              <button
                type="button"
                className="btn btn-sm"
                onClick={() => setSidebarCollapsed(false)}
                title="Mở thanh bên"
              >
                <PanelLeftOpen size={14} /> Phiên chat
              </button>
            )}
            <div className="hub-pill" title={hubError ?? settings.hubDir}>
              <span className={`dot ${hubDotClass}`} />
              {hubSnapshot
                ? `Hub v${hubSnapshot.catalogVersion}: ${hubSnapshot.verifiedFiles.length} lõi · ${hubSnapshot.packages.length} gói`
                : "Hub chưa nạp"}
            </div>
            <button
              type="button"
              className="btn btn-sm"
              onClick={() => void refreshHub(settings.hubDir)}
              disabled={loadingHub || busy}
              title="Đọc lại toàn bộ tệp quy tắc Central Hub từ ổ đĩa"
            >
              <RefreshCw size={13} /> Nạp lại Hub
            </button>
          </div>

          <div className="topbar-controls">
            <label className="topbar-field">
              <span className="label-tiny">Main:</span>
              <select
                className="select-inline"
                value={settings.activeMainProfileId}
                disabled={busy}
                title={
                  (() => {
                    const p = settings.profiles.find((x) => x.id === settings.activeMainProfileId);
                    return p
                      ? `[${providerKindBadge(p.kind)}] ${p.name} (${p.model || "mặc định"})`
                      : "";
                  })()
                }
                onChange={(e) =>
                  void handleQuickProfileChange("activeMainProfileId", e.target.value)
                }
              >
                {settings.profiles.map((p) => (
                  <option key={p.id} value={p.id}>
                    [{providerKindBadge(p.kind)}] {p.name} ({p.model || "mặc định"})
                  </option>
                ))}
              </select>
            </label>

            <label className="topbar-field">
              <span className="label-tiny">Router:</span>
              <select
                className="select-inline"
                value={settings.activeRouterProfileId ?? ""}
                disabled={busy}
                title={
                  (() => {
                    if (!settings.activeRouterProfileId) return "Dùng chung Main";
                    const p = settings.profiles.find((x) => x.id === settings.activeRouterProfileId);
                    return p
                      ? `[${providerKindBadge(p.kind)}] ${p.name} (${p.model || "mặc định"})`
                      : "Dùng chung Main";
                  })()
                }
                onChange={(e) =>
                  void handleQuickProfileChange("activeRouterProfileId", e.target.value)
                }
              >
                <option value="">Dùng chung Main</option>
                {settings.profiles.map((p) => (
                  <option key={p.id} value={p.id}>
                    [{providerKindBadge(p.kind)}] {p.name} ({p.model || "mặc định"})
                  </option>
                ))}
              </select>
            </label>

            <button
              type="button"
              className="btn btn-sm"
              style={{ flexShrink: 0 }}
              onClick={() => setShowSettings(true)}
              disabled={busy}
            >
              <Settings size={14} /> Cài đặt
            </button>
          </div>
        </header>

        <PersistenceBanner
          saveError={saveError}
          retryingSave={retryingSave}
          recoveryNotices={recoveryNotices}
          ioStatus={ioStatus}
          onRetrySave={() => void handleRetrySave()}
          onDismissRecovery={() => setRecoveryNotices([])}
          onDismissIoStatus={() => setIoStatus(null)}
        />

        <section className="messages">
          {hubError && (
            <div className="msg-wrap">
              <div className="msg-assistant msg-error">{hubError}</div>
            </div>
          )}

          {activeSession && activeSession.messages.length === 0 && !busy && (
            <div className="empty-state">
              <h2>Central Hub Desktop (v2.2)</h2>
              <p>
                Đọc động bộ quy tắc từ ổ đĩa, định tuyến gọn theo từng lượt và giữ hành vi trung
                tính trên mọi nhà cung cấp OpenAI-compatible.
              </p>
              <div className="hint-grid">
                <div className="hint-card">
                  <strong>Chat thường & chuyên miền</strong>
                  Hỏi tự nhiên — Router tự chọn Technical, Shopping, Food, Media hoặc Baseline.
                </div>
                <div className="hint-card">
                  <strong>Authoring (/AT)</strong>
                  Đặt <code>/AT</code>, <code>/AT P1</code> hoặc <code>/AT P2</code> ở dòng đầu để
                  viết prompt bàn giao (0 token định tuyến).
                </div>
                <div className="hint-card">
                  <strong>Tìm kiếm (/SEARCH & AIS 2.0)</strong>
                  Ưu tiên gói thuê bao CLI (0đ phí Brave), hỗ trợ Local AIS (Pipeline / Tool Loop)
                  và tự động fallback sang API khi CLI hết hạn mức 5h.
                </div>
                <div className="hint-card">
                  <strong>An toàn Monorepo</strong>
                  API key lưu trong Windows Credential Manager; lịch sử lưu ngoài thư mục Git.
                </div>
              </div>
            </div>
          )}

          {activeSession?.messages.map((m) => (
            <div key={m.id} className="msg-wrap">
              {m.role === "user" ? (
                <div className="msg-user">{m.content}</div>
              ) : (
                <div className={`msg-assistant ${m.error ? "msg-error" : ""}`}>
                  <div className="markdown">
                    <ReactMarkdown remarkPlugins={[remarkGfm]}>{m.content}</ReactMarkdown>
                  </div>
                  {m.trace && <TracePanel trace={m.trace} />}
                </div>
              )}
            </div>
          ))}

          {busy && phaseText && <div className="phase-banner">{phaseText}</div>}

          {busy && streamingText && (
            <div className="msg-wrap">
              <div className="msg-assistant">
                <div className="markdown">
                  <ReactMarkdown remarkPlugins={[remarkGfm]}>{streamingText}</ReactMarkdown>
                </div>
              </div>
            </div>
          )}

          <div ref={bottomRef} />
        </section>

        <footer className="composer">
          <div className="composer-inner">
            <textarea
              value={input}
              disabled={busy}
              onChange={(e) => setInput(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Enter" && !e.shiftKey) {
                  e.preventDefault();
                  void handleSend();
                }
              }}
              placeholder="Nhập yêu cầu của bạn… (Enter để gửi, Shift+Enter xuống dòng)"
              rows={2}
            />
            <button
              type="button"
              className="btn btn-primary"
              disabled={busy || !input.trim()}
              onClick={() => void handleSend()}
              style={{ height: 46 }}
            >
              <Send size={15} /> Gửi
            </button>
          </div>
        </footer>
      </main>

      {showSettings && (
        <SettingsModal
          settings={settings}
          hubSnapshot={hubSnapshot}
          hubError={hubError}
          onSave={handleSaveSettings}
          onClose={() => setShowSettings(false)}
        />
      )}
    </div>
  );
}
