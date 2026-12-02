import { useEffect, useState } from "react";
import {
  Check,
  Copy,
  FolderOpen,
  Globe,
  KeyRound,
  Plus,
  RefreshCcw,
  ShieldCheck,
  Terminal,
  Trash2,
  Wifi,
  X,
} from "lucide-react";
import {
  createModelAdapter,
  isCliProfileKind,
  providerKindBadge,
} from "../adapters/factory";
import type { AisMode, LocalAisMode } from "../ais/types";
import {
  checkCliTool,
  clearAisCache,
  cliCodexTurn,
  cliRunProcess,
  deleteSecret,
  getAppDataDir,
  hasSecret,
  httpJsonRequest,
  httpStreamRequest,
  pickHubDirectory,
  setSecret,
} from "../bridge/tauriBridge";
import { DEFAULT_AIS_SETTINGS, DEFAULT_FALLBACK_SETTINGS } from "../hub/orchestrator";
import {
  commitSettingsSaveWithDeferredSecrets,
  stageProfileRemovalInDraft,
} from "../hub/persistence";
import type { AppSettings, HubSnapshot, ProviderProfile } from "../hub/types";

interface Props {
  settings: AppSettings;
  hubSnapshot: HubSnapshot | null;
  hubError: string | null;
  onSave: (next: AppSettings) => Promise<void>;
  onClose: () => void;
}

type PresetDef = Omit<ProviderProfile, "id" | "secretRef"> & { needsKey: boolean };

const PRESETS: Record<string, PresetDef> = {
  openai: {
    name: "OpenAI",
    kind: "openai-compatible",
    baseUrl: "https://api.openai.com/v1",
    model: "gpt-4.1-mini",
    apiMode: "chat_completions",
    supportsTemperature: false,
    supportsJsonMode: true,
    streaming: true,
    needsKey: true,
  },
  openrouter: {
    name: "OpenRouter",
    kind: "openai-compatible",
    baseUrl: "https://openrouter.ai/api/v1",
    model: "openai/gpt-4.1-mini",
    apiMode: "chat_completions",
    supportsTemperature: true,
    supportsJsonMode: true,
    streaming: true,
    needsKey: true,
  },
  deepseek: {
    name: "DeepSeek",
    kind: "openai-compatible",
    baseUrl: "https://api.deepseek.com/v1",
    model: "deepseek-chat",
    apiMode: "chat_completions",
    supportsTemperature: true,
    supportsJsonMode: true,
    streaming: true,
    needsKey: true,
  },
  ollama: {
    name: "Ollama (Cục bộ)",
    kind: "openai-compatible",
    baseUrl: "http://127.0.0.1:11434/v1",
    model: "qwen2.5:14b",
    apiMode: "chat_completions",
    supportsTemperature: true,
    supportsJsonMode: true,
    streaming: true,
    needsKey: false,
  },
  codex: {
    name: "Codex CLI (Gói thuê bao)",
    kind: "cli-codex",
    baseUrl: "",
    model: "",
    apiMode: "responses",
    supportsTemperature: false,
    supportsJsonMode: true,
    streaming: true,
    needsKey: false,
  },
  claude: {
    name: "Claude CLI (Gói thuê bao)",
    kind: "cli-claude",
    baseUrl: "",
    model: "sonnet",
    apiMode: "chat_completions",
    supportsTemperature: false,
    supportsJsonMode: true,
    streaming: true,
    needsKey: false,
  },
};

export function SettingsModal({ settings, hubSnapshot, hubError, onSave, onClose }: Props) {
  const [draft, setDraft] = useState<AppSettings>(() => ({
    ...structuredClone(settings),
    ais: { ...DEFAULT_AIS_SETTINGS, ...(settings.ais ?? {}) },
    fallback: { ...DEFAULT_FALLBACK_SETTINGS, ...(settings.fallback ?? {}) },
  }));
  const [selectedProfileId, setSelectedProfileId] = useState<string>(
    settings.profiles[0]?.id ?? ""
  );
  const [appDataDir, setAppDataDir] = useState<string>("");
  const [secretStatus, setSecretStatus] = useState<Record<string, boolean>>({});
  const [hasBraveKey, setHasBraveKey] = useState(false);
  const [newBraveKey, setNewBraveKey] = useState("");
  const [braveMessage, setBraveMessage] = useState("");
  const [newApiKey, setNewApiKey] = useState<string>("");
  const [keyMessage, setKeyMessage] = useState<string>("");
  const [testResult, setTestResult] = useState<{ ok: boolean; detail: string } | null>(null);
  const [testing, setTesting] = useState(false);
  const [saving, setSaving] = useState(false);
  const [pendingDeletedSecretRefs, setPendingDeletedSecretRefs] = useState<string[]>([]);
  const [saveModalError, setSaveModalError] = useState<string | null>(null);

  const selectedProfile = draft.profiles.find((p) => p.id === selectedProfileId) ?? null;
  const selectedIsCli = selectedProfile ? isCliProfileKind(selectedProfile.kind) : false;
  const apiProfiles = draft.profiles.filter((p) => p.kind === "openai-compatible");
  const cliProfiles = draft.profiles.filter((p) => isCliProfileKind(p.kind));
  const aisCfg = draft.ais ?? DEFAULT_AIS_SETTINGS;
  const fallbackCfg = draft.fallback ?? DEFAULT_FALLBACK_SETTINGS;

  useEffect(() => {
    getAppDataDir().then(setAppDataDir).catch(() => {});
    hasSecret(aisCfg.braveSecretRef).then(setHasBraveKey).catch(() => {});
  }, [aisCfg.braveSecretRef]);

  useEffect(() => {
    let active = true;
    Promise.all(
      draft.profiles.map(async (p) => [p.id, await hasSecret(p.secretRef)] as const)
    )
      .then((entries) => {
        if (active) setSecretStatus(Object.fromEntries(entries));
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [draft.profiles]);

  const updateSelectedProfile = (patch: Partial<ProviderProfile>) => {
    if (!selectedProfile) return;
    setDraft((prev) => ({
      ...prev,
      profiles: prev.profiles.map((p) => (p.id === selectedProfile.id ? { ...p, ...patch } : p)),
    }));
  };

  const findExistingPreset = (presetKey: keyof typeof PRESETS): ProviderProfile | undefined => {
    const preset = PRESETS[presetKey];
    if (isCliProfileKind(preset.kind)) {
      return draft.profiles.find((p) => p.kind === preset.kind);
    }
    const targetUrl = preset.baseUrl.trim().replace(/\/+$/, "").toLowerCase();
    return draft.profiles.find(
      (p) =>
        p.kind === "openai-compatible" &&
        p.baseUrl.trim().replace(/\/+$/, "").toLowerCase() === targetUrl
    );
  };

  const addOrSelectPreset = (presetKey: keyof typeof PRESETS) => {
    const existing = findExistingPreset(presetKey);
    if (existing) {
      setSelectedProfileId(existing.id);
      setNewApiKey("");
      setKeyMessage("");
      setTestResult(null);
      return;
    }

    const { needsKey, ...preset } = PRESETS[presetKey];
    const id = `${presetKey}-${Date.now().toString(36)}`;
    const nextProfile: ProviderProfile = {
      id,
      secretRef: needsKey ? `profile:${id}` : "",
      ...preset,
    };
    setDraft((prev) => ({
      ...prev,
      activeMainProfileId: prev.activeMainProfileId || id,
      profiles: [...prev.profiles, nextProfile],
    }));
    setSelectedProfileId(id);
    setNewApiKey("");
    setKeyMessage("");
    setTestResult(null);
  };

  const duplicateSelectedProfile = () => {
    if (!selectedProfile) return;
    const id = `${selectedProfile.kind}-${Date.now().toString(36)}`;
    const needsKey = !isCliProfileKind(selectedProfile.kind) && Boolean(selectedProfile.secretRef);
    const copy: ProviderProfile = {
      ...selectedProfile,
      id,
      name: `${selectedProfile.name} (2)`,
      secretRef: needsKey ? `profile:${id}` : "",
    };
    setDraft((prev) => ({
      ...prev,
      profiles: [...prev.profiles, copy],
    }));
    setSelectedProfileId(id);
    setNewApiKey("");
    setKeyMessage(
      needsKey ? "Đã tạo bản sao profile. Hãy nhập API key riêng nếu cần." : "Đã tạo bản sao profile."
    );
    setTestResult(null);
  };

  const removeProfile = (profile: ProviderProfile) => {
    const staged = stageProfileRemovalInDraft({
      draft,
      pendingDeletedSecretRefs,
      targetProfile: profile,
    });
    setDraft(staged.draft);
    setSelectedProfileId(staged.selectedProfileId);
    setPendingDeletedSecretRefs(staged.pendingDeletedSecretRefs);
    setTestResult(null);
  };

  const handleSaveKey = async () => {
    if (!selectedProfile) return;
    const ref = selectedProfile.secretRef || `profile:${selectedProfile.id}`;
    if (!selectedProfile.secretRef) {
      updateSelectedProfile({ secretRef: ref });
    }
    try {
      await setSecret(ref, newApiKey);
      const exists = await hasSecret(ref);
      setSecretStatus((prev) => ({ ...prev, [selectedProfile.id]: exists }));
      setNewApiKey("");
      setKeyMessage(
        exists
          ? "Đã lưu API key an toàn vào Windows Credential Manager."
          : "Đã xóa API key khỏi Windows Credential Manager."
      );
    } catch (err) {
      setKeyMessage(`Lỗi lưu key: ${err instanceof Error ? err.message : String(err)}`);
    }
  };

  const handleDeleteKey = async () => {
    if (!selectedProfile?.secretRef) return;
    try {
      await deleteSecret(selectedProfile.secretRef);
      setSecretStatus((prev) => ({ ...prev, [selectedProfile.id]: false }));
      setKeyMessage("Đã xóa API key khỏi Windows Credential Manager.");
    } catch (err) {
      setKeyMessage(`Lỗi xóa key: ${err instanceof Error ? err.message : String(err)}`);
    }
  };

  const handleTestConnection = async () => {
    if (!selectedProfile) return;
    if (selectedProfile.kind === "openai-compatible" && selectedProfile.secretRef) {
      const saved = settings.profiles.find((p) => p.id === selectedProfile.id);
      const savedBase = saved?.baseUrl.trim().replace(/\/+$/, "").toLowerCase() ?? "";
      const draftBase = selectedProfile.baseUrl.trim().replace(/\/+$/, "").toLowerCase();
      if (!saved || saved.secretRef !== selectedProfile.secretRef || savedBase !== draftBase) {
        setTestResult({
          ok: false,
          detail:
            "Hãy bấm 'Lưu cài đặt' trước khi kiểm tra kết nối với endpoint/secretRef vừa chỉnh sửa (ràng buộc bảo mật credential ở tầng native).",
        });
        return;
      }
    }
    setTesting(true);
    setTestResult(null);
    try {
      const adapter = createModelAdapter(selectedProfile, {
        http: { json: httpJsonRequest, stream: httpStreamRequest },
        cli: { checkTool: checkCliTool, runProcess: cliRunProcess, codexTurn: cliCodexTurn },
      });
      const res = await adapter.testConnection();
      setTestResult(res);
    } catch (err) {
      setTestResult({ ok: false, detail: err instanceof Error ? err.message : String(err) });
    } finally {
      setTesting(false);
    }
  };

  const handleBrowseHub = async () => {
    const picked = await pickHubDirectory();
    if (picked) {
      setDraft((prev) => ({ ...prev, hubDir: picked }));
    }
  };

  const handleSaveBraveKey = async () => {
    try {
      await setSecret(aisCfg.braveSecretRef, newBraveKey);
      const exists = await hasSecret(aisCfg.braveSecretRef);
      setHasBraveKey(exists);
      setNewBraveKey("");
      setBraveMessage(
        exists
          ? "Đã lưu Brave Search API key vào Windows Credential Manager."
          : "Đã xóa Brave Search API key."
      );
    } catch (err) {
      setBraveMessage(`Lỗi lưu Brave key: ${err instanceof Error ? err.message : String(err)}`);
    }
  };

  const handleDeleteBraveKey = async () => {
    try {
      await deleteSecret(aisCfg.braveSecretRef);
      setHasBraveKey(false);
      setBraveMessage("Đã xóa Brave Search API key khỏi Windows Credential Manager.");
    } catch (err) {
      setBraveMessage(`Lỗi xóa Brave key: ${err instanceof Error ? err.message : String(err)}`);
    }
  };

  const handleClearAisCache = async () => {
    try {
      await clearAisCache();
      setBraveMessage("Đã xóa toàn bộ cache tìm kiếm & trang web của AIS.");
    } catch (err) {
      setBraveMessage(`Lỗi xóa cache AIS: ${err instanceof Error ? err.message : String(err)}`);
    }
  };

  const handleSaveAll = async () => {
    setSaving(true);
    setSaveModalError(null);
    try {
      await commitSettingsSaveWithDeferredSecrets({
        draft,
        pendingDeletedSecretRefs,
        onSave,
        deleteSecretFn: deleteSecret,
      });
      onClose();
    } catch (err) {
      setSaveModalError(err instanceof Error ? err.message : String(err));
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div className="modal" onClick={(e) => e.stopPropagation()}>
        <div className="modal-header">
          <h2>Cài đặt Central Hub & Provider</h2>
          <button type="button" className="icon-btn" onClick={onClose}>
            <X size={18} />
          </button>
        </div>

        <div className="modal-body">
          <div className="section-card">
            <h3>1. Thư mục quy tắc Central Hub v2.2 (đọc động, ngoài app)</h3>
            <div className="field-row">
              <input
                style={{
                  flex: 1,
                  background: "var(--panel)",
                  border: "1px solid var(--border)",
                  borderRadius: 8,
                  padding: "7px 10px",
                }}
                value={draft.hubDir}
                onChange={(e) => setDraft((prev) => ({ ...prev, hubDir: e.target.value }))}
                placeholder="Chọn thư mục chứa HUB_ROUTER_v2.1.yaml..."
              />
              <button type="button" className="btn" onClick={handleBrowseHub}>
                <FolderOpen size={15} /> Chọn thư mục
              </button>
            </div>
            {hubSnapshot && (
              <div className="note-box">
                Trạng thái hiện tại: đã xác minh <strong>{hubSnapshot.verifiedFiles.length}</strong>{" "}
                tệp (Router {hubSnapshot.routerVersion} · Catalog {hubSnapshot.catalogVersion}).
                {hubSnapshot.errors.length > 0 && (
                  <div style={{ color: "#fde68a", marginTop: 4 }}>
                    Lỗi từng phần: {hubSnapshot.errors.join(" | ")}
                  </div>
                )}
              </div>
            )}
            {hubError && (
              <div className="note-box" style={{ color: "#fca5a5" }}>
                {hubError}
              </div>
            )}
          </div>

          <div className="section-card">
            <h3>2. Cấu hình Provider (API & CLI Subscription)</h3>
            <div className="field-row" style={{ flexWrap: "wrap" }}>
              <span className="label-tiny">API:</span>
              {(["openai", "openrouter", "deepseek", "ollama"] as const).map((key) => {
                const exists = Boolean(findExistingPreset(key));
                const label =
                  key === "openai"
                    ? "OpenAI"
                    : key === "openrouter"
                      ? "OpenRouter"
                      : key === "deepseek"
                        ? "DeepSeek"
                        : "Ollama";
                return (
                  <button
                    key={key}
                    type="button"
                    className="btn btn-sm"
                    onClick={() => addOrSelectPreset(key)}
                    title={exists ? "Đã có profile — bấm để chuyển tới" : "Thêm mới profile"}
                  >
                    {exists ? <Check size={13} style={{ color: "var(--ok)" }} /> : <Plus size={13} />}{" "}
                    {label}
                  </button>
                );
              })}
            </div>
            <div className="field-row" style={{ flexWrap: "wrap" }}>
              <span className="label-tiny">CLI gói thuê bao:</span>
              {(["codex", "claude"] as const).map((key) => {
                const exists = Boolean(findExistingPreset(key));
                const label = key === "codex" ? "Codex CLI" : "Claude CLI";
                return (
                  <button
                    key={key}
                    type="button"
                    className="btn btn-sm"
                    onClick={() => addOrSelectPreset(key)}
                    title={exists ? "Đã có profile — bấm để chuyển tới" : "Thêm mới CLI profile"}
                  >
                    {exists ? (
                      <Check size={13} style={{ color: "var(--ok)" }} />
                    ) : (
                      <Terminal size={13} />
                    )}{" "}
                    {label}
                  </button>
                );
              })}
            </div>

            <div className="field-row" style={{ flexWrap: "wrap", paddingTop: 4 }}>
              {draft.profiles.map((p) => (
                <button
                  key={p.id}
                  type="button"
                  className={`btn btn-sm ${p.id === selectedProfileId ? "btn-primary" : ""}`}
                  onClick={() => {
                    setSelectedProfileId(p.id);
                    setNewApiKey("");
                    setKeyMessage("");
                    setTestResult(null);
                  }}
                >
                  [{providerKindBadge(p.kind)}] {p.name}
                </button>
              ))}
            </div>

            {selectedProfile && (
              <>
                <div className="field-grid">
                  <div className="field">
                    <label>Tên hiển thị</label>
                    <input
                      value={selectedProfile.name}
                      onChange={(e) => updateSelectedProfile({ name: e.target.value })}
                    />
                  </div>
                  <div className="field">
                    <label>
                      {selectedIsCli ? "Model ID (để trống = mặc định của CLI)" : "Model ID"}
                    </label>
                    <input
                      value={selectedProfile.model}
                      onChange={(e) => updateSelectedProfile({ model: e.target.value })}
                      placeholder={
                        selectedProfile.kind === "cli-claude"
                          ? "sonnet / opus / haiku (hoặc để trống)"
                          : selectedProfile.kind === "cli-codex"
                            ? "gpt-6.1-sol / o4-mini (hoặc để trống)"
                            : "gpt-4.1-mini / deepseek-chat / qwen2.5:14b"
                      }
                    />
                  </div>

                  {!selectedIsCli && (
                    <>
                      <div className="field">
                        <label>Base URL (OpenAI-compatible)</label>
                        <input
                          value={selectedProfile.baseUrl}
                          onChange={(e) => updateSelectedProfile({ baseUrl: e.target.value })}
                          placeholder="https://api.openai.com/v1"
                        />
                      </div>
                      <div className="field">
                        <label>Chuẩn gọi API</label>
                        <select
                          value={selectedProfile.apiMode}
                          onChange={(e) =>
                            updateSelectedProfile({
                              apiMode: e.target.value as ProviderProfile["apiMode"],
                            })
                          }
                        >
                          <option value="chat_completions">
                            Chat Completions (/v1/chat/completions — phổ quát)
                          </option>
                          <option value="responses">OpenAI Responses (/v1/responses)</option>
                        </select>
                      </div>
                    </>
                  )}
                </div>

                {selectedIsCli ? (
                  <>
                    <div className="note-box">
                      <strong>Chế độ gói thuê bao CLI ({providerKindBadge(selectedProfile.kind)}):</strong>{" "}
                      Không cần API key. Ứng dụng tự gỡ các biến môi trường API key, chạy CLI trong
                      thư mục tạm rỗng cô lập và khóa công cụ cục bộ để giữ đúng hành vi trung tính
                      của Central Hub.
                    </div>
                    <div className="checkbox-row">
                      <label>
                        <input
                          type="checkbox"
                          checked={selectedProfile.streaming}
                          onChange={(e) => updateSelectedProfile({ streaming: e.target.checked })}
                        />
                        Streaming chữ trực tiếp
                      </label>
                      <label>
                        <input
                          type="checkbox"
                          checked={selectedProfile.supportsJsonMode}
                          onChange={(e) =>
                            updateSelectedProfile({ supportsJsonMode: e.target.checked })
                          }
                        />
                        Dùng JSON Schema cứng cho bước Router
                      </label>
                    </div>
                  </>
                ) : (
                  <>
                    <div className="checkbox-row">
                      <label>
                        <input
                          type="checkbox"
                          checked={selectedProfile.streaming}
                          onChange={(e) => updateSelectedProfile({ streaming: e.target.checked })}
                        />
                        Streaming chữ trực tiếp
                      </label>
                      <label>
                        <input
                          type="checkbox"
                          checked={selectedProfile.supportsTemperature}
                          onChange={(e) =>
                            updateSelectedProfile({ supportsTemperature: e.target.checked })
                          }
                        />
                        Hỗ trợ temperature
                      </label>
                      <label>
                        <input
                          type="checkbox"
                          checked={selectedProfile.supportsJsonMode}
                          onChange={(e) =>
                            updateSelectedProfile({ supportsJsonMode: e.target.checked })
                          }
                        />
                        Hỗ trợ JSON mode
                      </label>
                    </div>

                    <div className="field">
                      <label style={{ display: "flex", alignItems: "center", gap: 6 }}>
                        <KeyRound size={13} />
                        API Key (lưu trong Windows Credential Manager — không lưu vào tệp cấu hình)
                      </label>
                      <div className="field-row">
                        <input
                          type="password"
                          style={{ flex: 1 }}
                          value={newApiKey}
                          onChange={(e) => setNewApiKey(e.target.value)}
                          placeholder={
                            secretStatus[selectedProfile.id]
                              ? "Đã lưu key trong Credential Manager (nhập mới để thay thế)"
                              : "Nhập API key (để trống nếu dùng Ollama cục bộ)"
                          }
                        />
                        <button
                          type="button"
                          className="btn"
                          disabled={!newApiKey.trim()}
                          onClick={handleSaveKey}
                        >
                          Lưu key
                        </button>
                        {secretStatus[selectedProfile.id] && (
                          <button type="button" className="btn btn-danger" onClick={handleDeleteKey}>
                            Xóa key
                          </button>
                        )}
                      </div>
                      {keyMessage && <div className="label-tiny">{keyMessage}</div>}
                    </div>
                  </>
                )}

                <div className="field-row" style={{ justifyContent: "space-between" }}>
                  <button
                    type="button"
                    className="btn"
                    disabled={testing}
                    onClick={handleTestConnection}
                  >
                    {selectedIsCli ? <Terminal size={14} /> : <Wifi size={14} />}{" "}
                    {testing
                      ? "Đang kiểm tra…"
                      : selectedIsCli
                        ? "Kiểm tra CLI trên máy (0 token)"
                        : "Kiểm tra kết nối"}
                  </button>
                  <div className="field-row">
                    <button
                      type="button"
                      className="btn btn-sm"
                      onClick={duplicateSelectedProfile}
                      title="Tạo thêm 1 profile khác model dựa trên profile hiện tại"
                    >
                      <Copy size={13} /> Nhân bản
                    </button>
                    <button
                      type="button"
                      className="btn btn-danger btn-sm"
                      disabled={draft.profiles.length <= 1}
                      onClick={() => removeProfile(selectedProfile)}
                    >
                      <Trash2 size={13} /> Xóa profile này
                    </button>
                  </div>
                </div>

                {testResult && (
                  <div
                    className="note-box"
                    style={{ color: testResult.ok ? "#86efac" : "#fca5a5" }}
                  >
                    {testResult.detail}
                  </div>
                )}
              </>
            )}
          </div>

          <div className="section-card">
            <h3 style={{ display: "flex", alignItems: "center", gap: 6 }}>
              <Globe size={15} /> 3. AIS 2.0 Core Service & Tự động Fallback CLI → API (phiên 5h)
            </h3>

            <div className="field-grid">
              <div className="field">
                <label>Chế độ tìm kiếm AIS mặc định</label>
                <select
                  value={aisCfg.preferredMode}
                  onChange={(e) =>
                    setDraft((prev) => ({
                      ...prev,
                      ais: { ...aisCfg, preferredMode: e.target.value as AisMode },
                    }))
                  }
                >
                  <option value="cli_native">
                    CLI Native Search (Ưu tiên gói thuê bao — 0đ phí Brave)
                  </option>
                  <option value="local_pipeline">
                    Local AIS — Pipeline cố định (Brave + Rust Fetcher)
                  </option>
                  <option value="local_tool_loop">
                    Local AIS — Runtime Tool Loop (ais_search + ais_read_url)
                  </option>
                </select>
              </div>

              <div className="field">
                <label>Profile CLI cho AIS Native Search</label>
                <select
                  value={aisCfg.preferredCliProfileId ?? ""}
                  onChange={(e) =>
                    setDraft((prev) => ({
                      ...prev,
                      ais: { ...aisCfg, preferredCliProfileId: e.target.value || null },
                    }))
                  }
                >
                  <option value="">Tự động chọn CLI đầu tiên (Codex / Claude)</option>
                  {cliProfiles.map((p) => (
                    <option key={p.id} value={p.id}>
                      [{providerKindBadge(p.kind)}] {p.name}
                    </option>
                  ))}
                </select>
              </div>
            </div>

            <div className="checkbox-row">
              <label>
                <input
                  type="checkbox"
                  checked={fallbackCfg.enabled}
                  onChange={(e) =>
                    setDraft((prev) => ({
                      ...prev,
                      fallback: { ...fallbackCfg, enabled: e.target.checked },
                    }))
                  }
                />
                Tự động chuyển sang API dự phòng khi CLI hết hạn mức phiên 5 giờ (luôn ghi rõ trong Trace)
              </label>
            </div>

            <div className="field-grid">
              <div className="field">
                <label>Profile API dự phòng (khi CLI hết hạn mức)</label>
                <select
                  value={fallbackCfg.apiProfileId ?? ""}
                  onChange={(e) =>
                    setDraft((prev) => ({
                      ...prev,
                      fallback: { ...fallbackCfg, apiProfileId: e.target.value || null },
                    }))
                  }
                >
                  <option value="">Tự động chọn API profile đầu tiên</option>
                  {apiProfiles.map((p) => (
                    <option key={p.id} value={p.id}>
                      {p.name} ({p.model})
                    </option>
                  ))}
                </select>
              </div>

              <div className="field">
                <label>Chế độ Local AIS dự phòng (nếu có Brave key)</label>
                <select
                  value={aisCfg.fallbackLocalMode}
                  onChange={(e) =>
                    setDraft((prev) => ({
                      ...prev,
                      ais: { ...aisCfg, fallbackLocalMode: e.target.value as LocalAisMode },
                    }))
                  }
                >
                  <option value="local_pipeline">Local AIS — Pipeline cố định (ít lượt gọi)</option>
                  <option value="local_tool_loop">
                    Local AIS — Runtime Tool Loop (sát ChatGPT Project)
                  </option>
                </select>
              </div>
            </div>

            <div className="field">
              <label style={{ display: "flex", alignItems: "center", gap: 6 }}>
                <KeyRound size={13} />
                Brave Search API Key (tùy chọn — dùng cho Local AIS hoặc làm dự phòng khi CLI hết hạn mức)
              </label>
              <div className="field-row">
                <input
                  type="password"
                  style={{ flex: 1 }}
                  value={newBraveKey}
                  onChange={(e) => setNewBraveKey(e.target.value)}
                  placeholder={
                    hasBraveKey
                      ? "Đã lưu Brave API key trong Credential Manager (nhập mới để thay thế)"
                      : "Bỏ trống nếu chỉ dùng CLI Native Search"
                  }
                />
                <button
                  type="button"
                  className="btn"
                  disabled={!newBraveKey.trim()}
                  onClick={handleSaveBraveKey}
                >
                  Lưu key
                </button>
                {hasBraveKey && (
                  <button type="button" className="btn btn-danger" onClick={handleDeleteBraveKey}>
                    Xóa key
                  </button>
                )}
                <button
                  type="button"
                  className="btn btn-sm"
                  onClick={handleClearAisCache}
                  title="Xóa cache tìm kiếm và trang web cục bộ của AIS"
                >
                  <RefreshCcw size={13} /> Xóa cache AIS
                </button>
              </div>
              {braveMessage && <div className="label-tiny">{braveMessage}</div>}
            </div>
          </div>

          <div className="note-box" style={{ display: "flex", alignItems: "flex-start", gap: 8 }}>
            <ShieldCheck size={16} style={{ flexShrink: 0, marginTop: 2, color: "var(--ok)" }} />
            <div>
              <strong>Bảo vệ chống lọt bí mật monorepo:</strong> Cài đặt và lịch sử chat được lưu
              tại <code>{appDataDir || "%APPDATA%\\com.centralhub.app"}</code> (nằm ngoài thư mục
              Git). API key lưu trực tiếp trong <strong>Windows Credential Manager</strong> và chỉ
              được nạp bên trong Rust khi gửi yêu cầu HTTP.
            </div>
          </div>
        </div>

        {saveModalError && (
          <div
            className="note-box"
            style={{ margin: "0 18px 10px", color: "#fecaca", borderColor: "rgba(239,68,68,0.5)" }}
          >
            Không thể lưu cài đặt: {saveModalError}
          </div>
        )}

        <div className="modal-footer">
          <button type="button" className="btn" onClick={onClose}>
            Hủy
          </button>
          <button
            type="button"
            className="btn btn-primary"
            disabled={saving}
            onClick={handleSaveAll}
          >
            {saving ? "Đang lưu…" : "Lưu cài đặt"}
          </button>
        </div>
      </div>
    </div>
  );
}
