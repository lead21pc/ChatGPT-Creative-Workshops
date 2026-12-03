import { isCliProfileKind } from "../adapters/factory";
import { DEFAULT_AIS_SETTINGS, DEFAULT_FALLBACK_SETTINGS } from "../hub/orchestrator";
import { commitSettingsSaveWithDeferredSecrets } from "../hub/persistence";
import type { AppSettings, ProviderProfile } from "../hub/types";

export type SettingsSectionId = "hub" | "models" | "ais" | "fallback" | "credentials";

export type StagedSecretChange =
  | { action: "set"; value: string }
  | { action: "delete" };

export type CredentialStoredStatus = "stored" | "missing" | "unknown";

export interface CredentialStatusEntry {
  status: CredentialStoredStatus;
  error?: string;
}

export type CredentialDisplayState =
  | "stored"
  | "missing"
  | "unknown"
  | "replacing"
  | "saving_new"
  | "deleting_on_save";

export interface SettingsFieldError {
  section: SettingsSectionId;
  fieldKey: string;
  profileId?: string;
  message: string;
}

export interface SettingsValidationResult {
  valid: boolean;
  errors: SettingsFieldError[];
  fieldErrors: Record<string, string>;
  firstErrorSection: SettingsSectionId | null;
  firstErrorFieldKey: string | null;
  normalizedDraft: AppSettings;
}

function isLoopbackHost(hostname: string): boolean {
  const lower = hostname.trim().replace(/^\[|\]$/g, "").toLowerCase();
  return lower === "localhost" || lower === "127.0.0.1" || lower === "::1";
}

function looksLikeRawSecret(value: string): boolean {
  const trimmed = value.trim();
  return /^sk-[A-Za-z0-9_-]{8,}$/i.test(trimmed) || /^bearer\s+\S+/i.test(trimmed);
}

/**
 * Convenience frontend URL validation matching Central Hub's native HTTP security rules.
 * Native Rust boundary (`validate_endpoint_url` & credential binding) remains final authority.
 */
export function validateProfileBaseUrl(
  rawUrl: string
): { ok: true; normalized: string } | { ok: false; error: string } {
  const trimmed = rawUrl.trim();
  if (!trimmed) {
    return { ok: false, error: "Base URL không được để trống đối với profile OpenAI-compatible." };
  }
  if (/[\u0000-\u001F\u007F]/.test(trimmed)) {
    return { ok: false, error: "Base URL chứa ký tự điều khiển không hợp lệ." };
  }
  let parsed: URL;
  try {
    parsed = new URL(trimmed);
  } catch {
    return {
      ok: false,
      error: "Base URL không đúng định dạng URL (ví dụ https://api.openai.com/v1).",
    };
  }
  if (parsed.username || parsed.password) {
    return {
      ok: false,
      error: "Không nhúng thông tin xác thực vào Base URL; hãy lưu API key trong Credentials.",
    };
  }
  if (parsed.protocol === "http:") {
    if (!isLoopbackHost(parsed.hostname)) {
      return {
        ok: false,
        error:
          "Chỉ cho phép HTTP không mã hóa cho loopback (localhost / 127.0.0.1 / [::1]); endpoint từ xa bắt buộc dùng HTTPS.",
      };
    }
  } else if (parsed.protocol !== "https:") {
    return { ok: false, error: "Base URL chỉ hỗ trợ giao thức https:// (hoặc http:// loopback)." };
  }
  if (!parsed.hostname.trim()) {
    return { ok: false, error: "Base URL thiếu tên miền hợp lệ." };
  }

  // Safe normalization only: trim whitespace and strip trailing slashes on path
  const normalized = trimmed.replace(/\/+$/, "");
  return { ok: true, normalized };
}

export async function loadCredentialStatuses(
  refs: readonly string[],
  hasSecretFn: (secretRef: string) => Promise<boolean>
): Promise<Record<string, CredentialStatusEntry>> {
  const uniqueRefs = Array.from(
    new Set(refs.map((r) => r.trim()).filter((r) => r.length > 0))
  );
  const settled = await Promise.allSettled(
    uniqueRefs.map(async (ref) => ({ ref, stored: await hasSecretFn(ref) }))
  );

  const result: Record<string, CredentialStatusEntry> = {};
  settled.forEach((outcome, index) => {
    const ref = uniqueRefs[index];
    if (outcome.status === "fulfilled") {
      result[ref] = { status: outcome.value.stored ? "stored" : "missing" };
    } else {
      const errMsg =
        outcome.reason instanceof Error ? outcome.reason.message : String(outcome.reason);
      result[ref] = { status: "unknown", error: errMsg };
    }
  });
  return result;
}

export function computeCredentialDisplayState(
  storedStatus: CredentialStoredStatus,
  staged?: StagedSecretChange
): { state: CredentialDisplayState; label: string } {
  if (staged?.action === "delete") {
    return { state: "deleting_on_save", label: "Xóa khóa khi Lưu" };
  }
  if (staged?.action === "set") {
    if (storedStatus === "stored") {
      return { state: "replacing", label: "Đang thay khóa (áp dụng khi Lưu)" };
    }
    if (storedStatus === "unknown") {
      return { state: "replacing", label: "Sẽ ghi khóa khi Lưu" };
    }
    return { state: "saving_new", label: "Sẽ lưu khóa mới khi Lưu" };
  }
  switch (storedStatus) {
    case "stored":
      return { state: "stored", label: "Đã lưu khóa" };
    case "missing":
      return { state: "missing", label: "Chưa lưu khóa" };
    case "unknown":
      return { state: "unknown", label: "Không đọc được trạng thái khóa" };
  }
}

export function validateSettingsDraft(draft: AppSettings): SettingsValidationResult {
  const errors: SettingsFieldError[] = [];
  const fieldErrors: Record<string, string> = {};

  const pushError = (
    section: SettingsSectionId,
    fieldKey: string,
    message: string,
    profileId?: string
  ) => {
    errors.push({ section, fieldKey, message, ...(profileId ? { profileId } : {}) });
    if (!fieldErrors[fieldKey]) {
      fieldErrors[fieldKey] = message;
    }
  };

  if (draft.profiles.length === 0) {
    pushError("models", "profiles", "Cần ít nhất 1 provider profile để chạy Central Hub.");
  }

  const seenIds = new Set<string>();
  const normalizedProfiles: ProviderProfile[] = draft.profiles.map((p) => {
    const id = p.id.trim();
    const name = p.name.trim();
    const model = p.model.trim();
    const secretRef = p.secretRef.trim();
    let baseUrl = p.baseUrl.trim();

    if (!id) {
      pushError("models", `profile:${p.id}:id`, "Profile ID không được để trống.", p.id);
    } else if (seenIds.has(id)) {
      pushError("models", `profile:${p.id}:id`, `Profile ID '${id}' bị trùng lặp.`, p.id);
    } else {
      seenIds.add(id);
    }

    if (!name) {
      pushError(
        "models",
        `profile:${p.id}:name`,
        "Tên hiển thị của profile không được để trống.",
        p.id
      );
    }

    if (!isCliProfileKind(p.kind)) {
      const urlCheck = validateProfileBaseUrl(p.baseUrl);
      if (!urlCheck.ok) {
        pushError("models", `profile:${p.id}:baseUrl`, urlCheck.error, p.id);
      } else {
        baseUrl = urlCheck.normalized;
      }

      if (!model) {
        pushError(
          "models",
          `profile:${p.id}:model`,
          "Model ID không được để trống đối với OpenAI-compatible API.",
          p.id
        );
      }

      if (secretRef) {
        if (/\s|[\u0000-\u001F\u007F]/.test(secretRef)) {
          pushError(
            "credentials",
            `profile:${p.id}:secretRef`,
            "secretRef không được chứa khoảng trắng hoặc ký tự điều khiển.",
            p.id
          );
        } else if (looksLikeRawSecret(secretRef)) {
          pushError(
            "credentials",
            `profile:${p.id}:secretRef`,
            "secretRef chỉ là mã tham chiếu (ví dụ profile:openai), tuyệt đối không dán API key trực tiếp.",
            p.id
          );
        }
      }
    }

    if (p.localBudget?.enabled && (!Number.isFinite(p.localBudget.tokenBudget) || (p.localBudget.tokenBudget ?? 0) <= 0)) {
      pushError("models", `profile:${p.id}:localBudget`, "Token budget must be a positive number.", p.id);
    }

    return {
      ...p,
      id: id || p.id,
      name: name || p.name,
      model,
      baseUrl: isCliProfileKind(p.kind) ? "" : baseUrl,
      secretRef: isCliProfileKind(p.kind) ? "" : secretRef,
    };
  });

  const profileById = new Map(normalizedProfiles.map((p) => [p.id, p]));

  if (normalizedProfiles.length > 0 && !profileById.has(draft.activeMainProfileId)) {
    pushError(
      "models",
      "activeMainProfileId",
      "Main profile đang chọn không tồn tại trong danh sách profile."
    );
  }

  if (draft.activeRouterProfileId && !profileById.has(draft.activeRouterProfileId)) {
    pushError(
      "models",
      "activeRouterProfileId",
      "Router profile đang chọn không tồn tại trong danh sách profile."
    );
  }

  const ais = { ...DEFAULT_AIS_SETTINGS, ...(draft.ais ?? {}) };
  if (ais.timeBudgetSecs != null && (!Number.isFinite(ais.timeBudgetSecs) || ais.timeBudgetSecs < 1 || ais.timeBudgetSecs > 2_147_483)) {
    pushError("ais", "ais.timeBudgetSecs", "AIS time budget must be between 1 and 2147483 seconds.");
  }
  if (ais.preferredCliProfileId) {
    const cliTarget = profileById.get(ais.preferredCliProfileId);
    if (!cliTarget) {
      pushError(
        "ais",
        "ais.preferredCliProfileId",
        "Profile CLI cho AIS Native không tồn tại trong danh sách profile."
      );
    } else if (!isCliProfileKind(cliTarget.kind)) {
      pushError(
        "ais",
        "ais.preferredCliProfileId",
        "Profile cho AIS Native phải là Codex CLI hoặc Claude CLI."
      );
    }
  }

  const braveRef = ais.braveSecretRef.trim();
  if (!braveRef) {
    pushError(
      "credentials",
      "ais.braveSecretRef",
      "Mã tham chiếu Brave secretRef không được rỗng."
    );
  } else if (/\s|[\u0000-\u001F\u007F]/.test(braveRef) || looksLikeRawSecret(braveRef)) {
    pushError(
      "credentials",
      "ais.braveSecretRef",
      "Brave secretRef không hợp lệ (chỉ dùng mã tham chiếu như 'ais:brave')."
    );
  }

  const fallback = { ...DEFAULT_FALLBACK_SETTINGS, ...(draft.fallback ?? {}) };
  if (fallback.apiProfileId) {
    const fbTarget = profileById.get(fallback.apiProfileId);
    if (!fbTarget) {
      pushError(
        "fallback",
        "fallback.apiProfileId",
        "Profile API dự phòng không tồn tại trong danh sách profile."
      );
    } else if (fbTarget.kind !== "openai-compatible") {
      pushError(
        "fallback",
        "fallback.apiProfileId",
        "Profile API dự phòng phải thuộc loại OpenAI-compatible API."
      );
    }
  }

  const normalizedDraft: AppSettings = {
    ...draft,
    hubDir: draft.hubDir.trim(),
    profiles: normalizedProfiles,
    ais: {
      ...ais,
      braveSecretRef: braveRef || DEFAULT_AIS_SETTINGS.braveSecretRef,
    },
    fallback,
  };

  return {
    valid: errors.length === 0,
    errors,
    fieldErrors,
    firstErrorSection: errors[0]?.section ?? null,
    firstErrorFieldKey: errors[0]?.fieldKey ?? null,
    normalizedDraft,
  };
}

/**
 * Commit Settings draft first (preserving M4.1 persistence safety), and ONLY after durable
 * settings save succeeds, apply staged secret updates and deferred secret deletions.
 * Surfaces secret-store errors cleanly instead of silently swallowing them.
 */
export async function commitSettingsWithStagedSecrets(params: {
  draft: AppSettings;
  pendingDeletedSecretRefs: readonly string[];
  stagedSecrets: Readonly<Record<string, StagedSecretChange>>;
  onSave: (next: AppSettings) => Promise<void>;
  setSecretFn: (secretRef: string, value: string) => Promise<void>;
  deleteSecretFn: (secretRef: string) => Promise<void>;
}): Promise<{ savedDraft: AppSettings; secretErrors: string[] }> {
  const validation = validateSettingsDraft(params.draft);
  if (!validation.valid) {
    throw new Error(validation.errors[0]?.message ?? "Cấu hình không hợp lệ.");
  }

  const savedDraft = validation.normalizedDraft;
  const secretErrors: string[] = [];

  // Persist settings FIRST and apply removed-profile deferred deletions via M4.1 path.
  await commitSettingsSaveWithDeferredSecrets({
    draft: savedDraft,
    pendingDeletedSecretRefs: params.pendingDeletedSecretRefs,
    onSave: params.onSave,
    deleteSecretFn: async (ref) => {
      try {
        await params.deleteSecretFn(ref);
      } catch (err) {
        secretErrors.push(
          `Không thể xóa khóa '${ref}': ${err instanceof Error ? err.message : String(err)}`
        );
      }
    },
  });

  // Apply explicit staged credential edits/deletions ONLY after Settings save succeeded.
  for (const [secretRef, change] of Object.entries(params.stagedSecrets)) {
    const ref = secretRef.trim();
    if (!ref) continue;
    if (change.action === "set") {
      try {
        await params.setSecretFn(ref, change.value);
      } catch (err) {
        secretErrors.push(
          `Không thể lưu khóa '${ref}': ${err instanceof Error ? err.message : String(err)}`
        );
      }
    } else if (change.action === "delete") {
      try {
        await params.deleteSecretFn(ref);
      } catch (err) {
        secretErrors.push(
          `Không thể xóa khóa '${ref}': ${err instanceof Error ? err.message : String(err)}`
        );
      }
    }
  }

  return { savedDraft, secretErrors };
}
