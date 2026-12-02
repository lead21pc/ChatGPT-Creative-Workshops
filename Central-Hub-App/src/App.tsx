import { useEffect, useMemo, useRef, useState } from "react";
import ReactMarkdown from "react-markdown";
import remarkGfm from "remark-gfm";
import { Plus, RefreshCw, Send, Settings, Trash2 } from "lucide-react";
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
  loadSessions,
  loadSettings,
  readHubFile,
  saveSessions,
  saveSettings,
} from "./bridge/tauriBridge";
import { loadHubSnapshot } from "./hub/loader";
import {
  DEFAULT_AIS_SETTINGS,
  DEFAULT_FALLBACK_SETTINGS,
  runCentralHubTurn,
} from "./hub/orchestrator";
import type { AppSettings, ChatMessage, ChatSession, HubSnapshot, TurnPhase } from "./hub/types";
import { SettingsModal } from "./ui/SettingsModal";
import { TracePanel } from "./ui/TracePanel";

const DEFAULT_SETTINGS: AppSettings = {
  hubDir: "",
  activeMainProfileId: "openai-default",
  activeRouterProfileId: null,
  profiles: [
    {
      id: "openai-default",
      name: "OpenAI-compatible",
      kind: "openai-compatible",
      baseUrl: "https://api.openai.com/v1",
      model: "gpt-4.1-mini",
      apiMode: "chat_completions",
      secretRef: "profile:openai-default",
      supportsTemperature: false,
      supportsJsonMode: true,
      streaming: true,
    },
    {
      id: "ollama-local",
      name: "Ollama cục bộ",
      kind: "openai-compatible",
      baseUrl: "http://127.0.0.1:11434/v1",
      model: "qwen2.5:14b",
      apiMode: "chat_completions",
      secretRef: "",
      supportsTemperature: true,
      supportsJsonMode: true,
      streaming: true,
    },
  ],
};

function createNewSession(): ChatSession {
  const now = new Date().toISOString();
  return {
    id: `chat_${Date.now()}_${Math.random().toString(36).slice(2, 7)}`,
    title: "Cuộc trò chuyện mới",
    createdAt: now,
    updatedAt: now,
    messages: [],
  };
}

export function App() {
  const [settings, setSettings] = useState<AppSettings>(DEFAULT_SETTINGS);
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

  const bottomRef = useRef<HTMLDivElement | null>(null);

  const activeSession = useMemo(
    () => sessions.find((s) => s.id === activeSessionId) ?? null,
    [sessions, activeSessionId]
  );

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
      try {
        const [loadedSettings, loadedSessions, detectedDir] = await Promise.all([
          loadSettings(),
          loadSessions(),
          detectMonorepoHubDir().catch(() => null),
        ]);
        if (!active) return;

        const rawSettings: AppSettings = loadedSettings ?? {
          ...DEFAULT_SETTINGS,
          hubDir: detectedDir ?? "",
        };
        const supportedKinds = new Set(["openai-compatible", "cli-codex", "cli-claude"]);
        const cleanProfiles = rawSettings.profiles.filter((p) => supportedKinds.has(p.kind));
        const finalProfiles = cleanProfiles.length > 0 ? cleanProfiles : DEFAULT_SETTINGS.profiles;
        const nextSettings: AppSettings = {
          ...rawSettings,
          hubDir: rawSettings.hubDir || detectedDir || "",
          profiles: finalProfiles,
          activeMainProfileId: finalProfiles.some((p) => p.id === rawSettings.activeMainProfileId)
            ? rawSettings.activeMainProfileId
            : finalProfiles[0].id,
          activeRouterProfileId:
            rawSettings.activeRouterProfileId &&
            finalProfiles.some((p) => p.id === rawSettings.activeRouterProfileId)
              ? rawSettings.activeRouterProfileId
              : null,
        };
        setSettings(nextSettings);

        const initialSessions = loadedSessions.length > 0 ? loadedSessions : [createNewSession()];
        setSessions(initialSessions);
        setActiveSessionId(initialSessions[0].id);

        if (nextSettings.hubDir) {
          await refreshHub(nextSettings.hubDir);
        } else {
          setHubError("Chưa chọn thư mục Central Hub v2.2. Bấm 'Cài đặt' để cấu hình.");
        }
      } catch (err) {
        setHubError(err instanceof Error ? err.message : String(err));
      }
    })();
    return () => {
      active = false;
    };
  }, []);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: "smooth" });
  }, [activeSession?.messages.length, streamingText, phaseText]);

  const persistSessions = async (next: ChatSession[]) => {
    setSessions(next);
    await saveSessions(next).catch(() => {});
  };

  const handleSaveSettings = async (next: AppSettings) => {
    await saveSettings(next);
    setSettings(next);
    await refreshHub(next.hubDir);
  };

  const handleQuickProfileChange = async (
    field: "activeMainProfileId" | "activeRouterProfileId",
    value: string
  ) => {
    const next: AppSettings = {
      ...settings,
      [field]: field === "activeRouterProfileId" && value === "" ? null : value,
    };
    setSettings(next);
    await saveSettings(next).catch(() => {});
  };

  const handleNewChat = () => {
    const existingEmpty = sessions.find((s) => s.messages.length === 0);
    if (existingEmpty) {
      setActiveSessionId(existingEmpty.id);
      return;
    }
    const fresh = createNewSession();
    const next = [fresh, ...sessions];
    setActiveSessionId(fresh.id);
    void persistSessions(next);
  };

  const handleDeleteChat = (id: string) => {
    const remaining = sessions.filter((s) => s.id !== id);
    if (remaining.length === 0) {
      const fresh = createNewSession();
      setActiveSessionId(fresh.id);
      void persistSessions([fresh]);
      return;
    }
    if (activeSessionId === id) {
      setActiveSessionId(remaining[0].id);
    }
    void persistSessions(remaining);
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

    const priorHistory: ModelMessage[] = activeSession.messages
      .filter((m) => !m.error)
      .map((m) => ({ role: m.role, content: m.content }));

    const userMsg: ChatMessage = {
      id: `m_${Date.now()}_u`,
      role: "user",
      content: input,
      createdAt: new Date().toISOString(),
    };

    const nextTitle =
      activeSession.messages.length === 0
        ? trimmed.slice(0, 42) + (trimmed.length > 42 ? "…" : "")
        : activeSession.title;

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

      const assistantMsg: ChatMessage = {
        id: `m_${Date.now()}_a`,
        role: "assistant",
        content: result.answer,
        createdAt: new Date().toISOString(),
        trace: result.trace,
      };

      const updatedSessions = sessions.map((s) =>
        s.id === activeSession.id
          ? {
              ...s,
              title: nextTitle,
              updatedAt: new Date().toISOString(),
              messages: [...s.messages, userMsg, assistantMsg],
            }
          : s
      );
      setInput("");
      setStreamingText("");
      setPhaseText("");
      await persistSessions(updatedSessions);
    } catch (err) {
      const errMsg = err instanceof Error ? err.message : String(err);
      const execState = classifyExecutionError(err);
      const stateNote =
        execState === "execution_unknown"
          ? "Trạng thái thực thi: UNKNOWN (yêu cầu có thể đã được gửi lên provider nhưng không quan sát được kết thúc hợp lệ)."
          : `Trạng thái thực thi: ${execState}.`;
      const failureNotice: ChatMessage = {
        id: `m_${Date.now()}_err`,
        role: "assistant",
        content: `Không thể hoàn tất lượt chạy (lịch sử hội thoại và nội dung nhập của bạn được giữ nguyên).\n\n${stateNote}\n\n${errMsg}`,
        createdAt: new Date().toISOString(),
        error: errMsg,
      };
      const updatedSessions = sessions.map((s) =>
        s.id === activeSession.id ? { ...s, messages: [...s.messages, failureNotice] } : s
      );
      setStreamingText("");
      setPhaseText("");
      await persistSessions(updatedSessions);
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
    <div className="layout">
      <aside className="sidebar">
        <div className="brand">
          <h1>Central Hub</h1>
          <span className="badge-ver">v2.2</span>
        </div>

        <button type="button" className="btn btn-primary" onClick={handleNewChat} disabled={busy}>
          <Plus size={15} /> Cuộc trò chuyện mới
        </button>

        <div className="session-list">
          {sessions.map((s) => (
            <div
              key={s.id}
              className={`session-item ${s.id === activeSessionId ? "active" : ""}`}
              onClick={() => !busy && setActiveSessionId(s.id)}
            >
              <span className="session-title">{s.title}</span>
              <button
                type="button"
                className="icon-btn"
                title="Xóa cuộc trò chuyện"
                onClick={(e) => {
                  e.stopPropagation();
                  if (!busy) handleDeleteChat(s.id);
                }}
              >
                <Trash2 size={13} />
              </button>
            </div>
          ))}
        </div>
      </aside>

      <main className="main">
        <header className="topbar">
          <div className="topbar-group">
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

          <div className="topbar-group">
            <span className="label-tiny">Main:</span>
            <select
              className="select-inline"
              value={settings.activeMainProfileId}
              disabled={busy}
              onChange={(e) => void handleQuickProfileChange("activeMainProfileId", e.target.value)}
            >
              {settings.profiles.map((p) => (
                <option key={p.id} value={p.id}>
                  [{providerKindBadge(p.kind)}] {p.name} ({p.model || "mặc định"})
                </option>
              ))}
            </select>

            <span className="label-tiny">Router:</span>
            <select
              className="select-inline"
              value={settings.activeRouterProfileId ?? ""}
              disabled={busy}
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

            <button
              type="button"
              className="btn btn-sm"
              onClick={() => setShowSettings(true)}
              disabled={busy}
            >
              <Settings size={14} /> Cài đặt
            </button>
          </div>
        </header>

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
