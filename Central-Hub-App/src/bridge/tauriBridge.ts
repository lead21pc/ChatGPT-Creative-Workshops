import { invoke } from "@tauri-apps/api/core";
import { listen, type UnlistenFn } from "@tauri-apps/api/event";
import { open, save } from "@tauri-apps/plugin-dialog";
import {
  normalizeAppSettings,
  normalizeChatSessions,
  stripUtf8Bom,
  type PersistedLoadEnvelope,
} from "../hub/persistence";
import type { AppSettings, ChatSession } from "../hub/types";

export interface HttpBridgeRequest {
  profileId?: string;
  url: string;
  method: string;
  secretRef?: string;
  headers?: Record<string, string>;
  body?: string;
  timeoutSecs?: number;
}

export interface HttpBridgeResponse {
  status: number;
  body: string;
}

interface StreamLineEvent {
  streamId: string;
  line: string;
}

interface CliStreamDeltaEvent {
  streamId: string;
  delta: string;
}

export interface CliCheckResult {
  available: boolean;
  path: string;
  version: string;
  error?: string | null;
}

export interface CliProcessRequest {
  tool: "claude";
  args: string[];
  stdinText: string;
  stripApiKeys?: boolean;
  timeoutSecs?: number;
}

export interface CliProcessResult {
  exitCode: number;
  stderr: string;
}

export interface CodexTurnRequest {
  model?: string;
  instructions: string;
  userText: string;
  outputSchema?: Record<string, unknown>;
  enableWebSearch?: boolean;
  timeoutSecs?: number;
}

export interface CodexTurnResult {
  text: string;
  usage?: {
    inputTokens: number;
    outputTokens: number;
    totalTokens: number;
    cachedTokens?: number | null;
  } | null;
  webSearchQueries?: string[];
  observedSearchQueries?: string[];
  observedSearchUrls?: string[];
  observedReadUrls?: string[];
  /** @deprecated Legacy alias */
  observedUrls?: string[];
}

export interface SafeFetchResult {
  finalUrl: string;
  status: number;
  contentType: string;
  body: string;
  truncated: boolean;
}

export interface AisCacheReadResult {
  status: "hit" | "miss" | "expired" | "corrupt";
  data?: string | null;
  createdAtSecs?: number | null;
}

export async function readHubFile(hubDir: string, relPath: string): Promise<string> {
  return invoke<string>("read_hub_file", { hubDir, relPath });
}

export async function detectMonorepoHubDir(): Promise<string | null> {
  return invoke<string | null>("detect_monorepo_hub_dir");
}

export async function getAppDataDir(): Promise<string> {
  return invoke<string>("get_app_data_dir");
}

export async function pickHubDirectory(): Promise<string | null> {
  const selected = await open({
    directory: true,
    multiple: false,
    title: "Chọn thư mục Central Hub (chứa HUB_ROUTER_v2.1.yaml)",
  });
  return typeof selected === "string" ? selected : null;
}

export async function pickImportJsonFile(): Promise<string | null> {
  const selected = await open({
    directory: false,
    multiple: false,
    title: "Chọn tệp sao lưu lịch sử hội thoại (.json)",
    filters: [{ name: "JSON Backup", extensions: ["json"] }],
  });
  return typeof selected === "string" ? selected : null;
}

export async function pickExportFile(
  defaultFileName: string,
  format: "json" | "md"
): Promise<string | null> {
  const selected = await save({
    defaultPath: defaultFileName,
    title:
      format === "json"
        ? "Lưu tệp sao lưu lịch sử hội thoại (.json)"
        : "Xuất cuộc trò chuyện ra Markdown (.md)",
    filters:
      format === "json"
        ? [{ name: "JSON Backup", extensions: ["json"] }]
        : [{ name: "Markdown", extensions: ["md"] }],
  });
  return typeof selected === "string" ? selected : null;
}

export async function readImportFile(path: string): Promise<string> {
  return invoke<string>("read_import_file", { path });
}

export async function writeExportFile(path: string, content: string): Promise<void> {
  await invoke<void>("write_export_file", { path, content });
}

export async function loadSettingsEnvelope(): Promise<PersistedLoadEnvelope> {
  return invoke<PersistedLoadEnvelope>("load_settings");
}

export async function loadSessionsEnvelope(): Promise<PersistedLoadEnvelope> {
  return invoke<PersistedLoadEnvelope>("load_sessions");
}

export async function loadSettings(): Promise<AppSettings | null> {
  const env = await loadSettingsEnvelope();
  if (!env.raw) return null;
  return normalizeAppSettings(JSON.parse(stripUtf8Bom(env.raw)));
}

export async function saveSettings(settings: AppSettings): Promise<void> {
  await invoke<void>("save_settings", { settingsJson: JSON.stringify(settings, null, 2) });
}

export async function loadSessions(): Promise<ChatSession[]> {
  const env = await loadSessionsEnvelope();
  if (!env.raw) return [];
  const parsed = JSON.parse(stripUtf8Bom(env.raw)) as unknown;
  return normalizeChatSessions(parsed).sessions;
}

export async function saveSessions(sessions: ChatSession[]): Promise<void> {
  await invoke<void>("save_sessions", { sessionsJson: JSON.stringify(sessions) });
}

export async function setSecret(secretRef: string, secretValue: string): Promise<void> {
  await invoke<void>("set_secret", { secretRef, secretValue });
}

export async function hasSecret(secretRef: string): Promise<boolean> {
  if (!secretRef.trim()) return false;
  return invoke<boolean>("has_secret", { secretRef });
}

export async function deleteSecret(secretRef: string): Promise<void> {
  if (!secretRef.trim()) return;
  await invoke<void>("delete_secret", { secretRef });
}

export async function httpJsonRequest(payload: HttpBridgeRequest): Promise<HttpBridgeResponse> {
  return invoke<HttpBridgeResponse>("http_json_request", { payload });
}

export async function httpStreamRequest(
  payload: HttpBridgeRequest,
  onLine: (line: string) => void
): Promise<HttpBridgeResponse> {
  const streamId = `s_${Date.now()}_${Math.random().toString(36).slice(2, 10)}`;
  let unlisten: UnlistenFn | null = null;
  try {
    unlisten = await listen<StreamLineEvent>("http-stream-line", (event) => {
      if (event.payload.streamId === streamId) {
        onLine(event.payload.line);
      }
    });
    return await invoke<HttpBridgeResponse>("http_stream_request", { streamId, payload });
  } finally {
    if (unlisten) {
      unlisten();
    }
  }
}

export async function checkCliTool(tool: "codex" | "claude"): Promise<CliCheckResult> {
  return invoke<CliCheckResult>("check_cli_tool", { tool });
}

export async function cliRunProcess(
  req: CliProcessRequest,
  onLine: (line: string) => void
): Promise<CliProcessResult> {
  const streamId = `cli_${Date.now()}_${Math.random().toString(36).slice(2, 10)}`;
  let unlisten: UnlistenFn | null = null;
  try {
    unlisten = await listen<StreamLineEvent>("cli-stream-line", (event) => {
      if (event.payload.streamId === streamId) {
        onLine(event.payload.line);
      }
    });
    return await invoke<CliProcessResult>("cli_run_process", { streamId, req });
  } finally {
    if (unlisten) {
      unlisten();
    }
  }
}

export async function cliCodexTurn(
  req: CodexTurnRequest,
  onDelta?: (delta: string) => void
): Promise<CodexTurnResult> {
  const streamId = `codex_${Date.now()}_${Math.random().toString(36).slice(2, 10)}`;
  let unlisten: UnlistenFn | null = null;
  try {
    if (onDelta) {
      unlisten = await listen<CliStreamDeltaEvent>("cli-stream-delta", (event) => {
        if (event.payload.streamId === streamId) {
          onDelta(event.payload.delta);
        }
      });
    }
    return await invoke<CodexTurnResult>("cli_codex_turn", { streamId, req });
  } finally {
    if (unlisten) {
      unlisten();
    }
  }
}

export async function safeFetchWebPage(url: string, timeoutSecs?: number): Promise<SafeFetchResult> {
  return invoke<SafeFetchResult>("safe_fetch_web_page", { url, timeoutSecs });
}

export async function braveWebSearch(
  query: string,
  count?: number,
  secretRef?: string
): Promise<HttpBridgeResponse> {
  return invoke<HttpBridgeResponse>("brave_web_search", { query, count, secretRef });
}

export async function readAisCache(
  namespace: string,
  key: string,
  ttlSecs: number
): Promise<AisCacheReadResult> {
  return invoke<AisCacheReadResult>("read_ais_cache", { namespace, key, ttlSecs });
}

export async function writeAisCache(namespace: string, key: string, data: string): Promise<void> {
  await invoke<void>("write_ais_cache", { namespace, key, data });
}

export async function clearAisCache(): Promise<void> {
  await invoke<void>("clear_ais_cache");
}

export async function openExternalUrl(url: string): Promise<void> {
  await invoke<void>("open_external_url", { url });
}
