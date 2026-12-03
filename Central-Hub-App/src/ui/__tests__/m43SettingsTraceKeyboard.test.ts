import { describe, expect, it, vi } from "vitest";
import { DEFAULT_APP_SETTINGS } from "../../hub/persistence";
import type { AppSettings, TurnTrace } from "../../hub/types";
import { resolveEscapeAction, resolveGlobalShortcut } from "../keyboardShortcuts";
import {
  commitSettingsWithStagedSecrets,
  computeCredentialDisplayState,
  validateProfileBaseUrl,
  validateSettingsDraft,
} from "../settingsValidation";
import { buildTraceSummary, getAisStatusDisplay, getExecutionStateDisplay } from "../traceSummary";

function makeBaseTrace(overrides: Partial<TurnTrace> = {}): TurnTrace {
  return {
    startedAt: "2026-12-03T08:00:00.000Z",
    elapsedMs: 1450,
    routerProfileName: "Codex Router",
    routerModel: "gpt-6.1-sol",
    mainProfileName: "OpenAI Main",
    mainModel: "gpt-4.1-mini",
    authoringForm: null,
    selectedPackages: ["HUB-PKG-TECHNICAL"],
    selectedLeaves: ["TECH-AUDIT"],
    loadedFiles: ["HUB_CI_v2.1.md", "HUB_ARCHITECTURE_v2.2.md"],
    executionState: "executed_success",
    ais: {
      status: "NOT_NEEDED",
      executor: "none",
      reason: "",
      requestedSpans: [],
      semanticScope: "",
      queries: [],
      cacheHits: 0,
      bypassCache: false,
      supportedFindings: [],
      sources: [],
      conflicts: [],
      decisiveGaps: [],
    },
    routeReason: "Technical audit requested",
    totalUsage: { inputTokens: 120, outputTokens: 80, totalTokens: 200 },
    fallbacks: [],
    warnings: [],
    blockers: [],
    ...overrides,
  };
}

describe("M4.3 Settings validation & staged credentials", () => {
  it("validates OpenAI-compatible Base URL safely without silently changing authority rules", () => {
    expect(validateProfileBaseUrl(" https://api.openai.com/v1/ ")).toEqual({
      ok: true,
      normalized: "https://api.openai.com/v1",
    });
    expect(validateProfileBaseUrl("http://127.0.0.1:11434/v1/")).toEqual({
      ok: true,
      normalized: "http://127.0.0.1:11434/v1",
    });
    expect(validateProfileBaseUrl("http://localhost:18424/v1")).toEqual({
      ok: true,
      normalized: "http://localhost:18424/v1",
    });

    // Reject remote plain HTTP, bad format, embedded creds, empty
    expect(validateProfileBaseUrl("http://api.example.com/v1").ok).toBe(false);
    expect(validateProfileBaseUrl("https://user:pass@api.example.com/v1").ok).toBe(false);
    expect(validateProfileBaseUrl("not-a-url").ok).toBe(false);
    expect(validateProfileBaseUrl("   ").ok).toBe(false);
  });

  it("catches invalid draft fields, dangling references, wrong kind bindings, and raw keys in secretRef", () => {
    const valid = validateSettingsDraft(structuredClone(DEFAULT_APP_SETTINGS));
    expect(valid.valid).toBe(true);
    expect(valid.errors).toHaveLength(0);

    const broken: AppSettings = {
      ...structuredClone(DEFAULT_APP_SETTINGS),
      activeMainProfileId: "missing-main",
      activeRouterProfileId: "missing-router",
      profiles: [
        {
          id: "api-1",
          name: "",
          kind: "openai-compatible",
          baseUrl: "http://remote.insecure.example/v1",
          model: "",
          apiMode: "chat_completions",
          secretRef: "sk-1234567890abcdef",
          supportsTemperature: true,
          supportsJsonMode: true,
          streaming: true,
        },
        {
          id: "cli-1",
          name: "Codex CLI",
          kind: "cli-codex",
          baseUrl: "",
          model: "",
          apiMode: "responses",
          secretRef: "",
          supportsTemperature: false,
          supportsJsonMode: true,
          streaming: true,
        },
      ],
      ais: {
        preferredMode: "cli_native",
        // Invalid: points to an API profile instead of CLI
        preferredCliProfileId: "api-1",
        fallbackLocalMode: "local_pipeline",
        braveSecretRef: "Bearer leaked-secret",
      },
      fallback: {
        enabled: true,
        // Invalid: points to a CLI profile instead of API
        apiProfileId: "cli-1",
      },
    };

    const res = validateSettingsDraft(broken);
    expect(res.valid).toBe(false);
    expect(res.fieldErrors["profile:api-1:name"]).toBeTruthy();
    expect(res.fieldErrors["profile:api-1:baseUrl"]).toBeTruthy();
    expect(res.fieldErrors["profile:api-1:model"]).toBeTruthy();
    expect(res.fieldErrors["profile:api-1:secretRef"]).toBeTruthy();
    expect(res.fieldErrors["activeMainProfileId"]).toBeTruthy();
    expect(res.fieldErrors["activeRouterProfileId"]).toBeTruthy();
    expect(res.fieldErrors["ais.preferredCliProfileId"]).toBeTruthy();
    expect(res.fieldErrors["ais.braveSecretRef"]).toBeTruthy();
    expect(res.fieldErrors["fallback.apiProfileId"]).toBeTruthy();
  });

  it("represents all credential states clearly and defers secret writes/deletes until Settings save succeeds", async () => {
    expect(computeCredentialDisplayState(true).state).toBe("stored");
    expect(computeCredentialDisplayState(false).state).toBe("missing");
    expect(
      computeCredentialDisplayState(true, { action: "set", value: "new-secret" }).state
    ).toBe("replacing");
    expect(
      computeCredentialDisplayState(false, { action: "set", value: "new-secret" }).state
    ).toBe("saving_new");
    expect(computeCredentialDisplayState(true, { action: "delete" }).state).toBe(
      "deleting_on_save"
    );

    const setSecretFn = vi.fn(async () => {});
    const deleteSecretFn = vi.fn(async () => {});

    // 1. If Settings save fails, credentials MUST NOT be written or deleted
    await expect(
      commitSettingsWithStagedSecrets({
        draft: structuredClone(DEFAULT_APP_SETTINGS),
        pendingDeletedSecretRefs: ["profile:removed"],
        stagedSecrets: { "profile:openai-default": { action: "set", value: "sk-real-secret" } },
        onSave: async () => {
          throw new Error("disk write denied");
        },
        setSecretFn,
        deleteSecretFn,
      })
    ).rejects.toThrow("disk write denied");
    expect(setSecretFn).toHaveBeenCalledTimes(0);
    expect(deleteSecretFn).toHaveBeenCalledTimes(0);

    // 2. If Settings save succeeds, staged secrets & deferred deletions run; secret error is surfaced (never swallowed)
    const failingDelete = vi.fn(async () => {
      throw new Error("keyring locked");
    });
    const okResult = await commitSettingsWithStagedSecrets({
      draft: structuredClone(DEFAULT_APP_SETTINGS),
      pendingDeletedSecretRefs: ["profile:removed"],
      stagedSecrets: {
        "profile:openai-default": { action: "set", value: "sk-real-secret" },
        "ais:brave": { action: "delete" },
      },
      onSave: async () => {},
      setSecretFn,
      deleteSecretFn: failingDelete,
    });
    expect(setSecretFn).toHaveBeenCalledWith("profile:openai-default", "sk-real-secret");
    expect(okResult.secretErrors.length).toBeGreaterThan(0);
    expect(okResult.secretErrors[0]).toContain("keyring locked");
  });
});

describe("M4.3 Trace summary derivation & provenance honesty", () => {
  it("maps execution_unknown and not_executed honestly without calling them failures", () => {
    const unknownDisplay = getExecutionStateDisplay("execution_unknown");
    expect(unknownDisplay.label).not.toMatch(/thất bại/i);
    expect(unknownDisplay.label).toContain("Không xác định");
    expect(unknownDisplay.tone).toBe("warn");

    const notExecDisplay = getExecutionStateDisplay("not_executed");
    expect(notExecDisplay.label).not.toMatch(/lỗi|thất bại/i);
    expect(notExecDisplay.tone).toBe("muted");

    const partialAis = getAisStatusDisplay("PARTIAL");
    expect(partialAis.label).not.toMatch(/thất bại|failed/i);
    expect(partialAis.tone).toBe("warn");
  });

  it("summarizes normal success cleanly and keeps AIS hidden when NOT_NEEDED", () => {
    const summary = buildTraceSummary(makeBaseTrace({ elapsedMs: 1460 }));
    expect(summary.executionState).toBe("executed_success");
    expect(summary.executionStateTone).toBe("ok");
    expect(summary.isCancelled).toBe(false);
    expect(summary.hasFallback).toBe(false);
    expect(summary.aisRelevant).toBe(false);
    expect(summary.aisStatusLabel).toBeNull();
    expect(summary.packageLabel).toBe("TECHNICAL [TECH-AUDIT]");
    expect(summary.usageLabel).toBe("200 tok");
    expect(summary.elapsedLabel).toBe("1.5s");
  });

  it("preserves cancellation provenance (user_cancelled + execution_unknown + fallbacks: []) accurately", () => {
    const cancelledTrace = makeBaseTrace({
      executionState: "execution_unknown",
      fallbacks: [],
      warnings: ["user_cancelled"],
      executionSteps: [
        {
          seq: 1,
          phase: "source_load",
          executorId: "hub-loader",
          executorKind: "deterministic",
          state: "executed_success",
        },
        {
          seq: 2,
          phase: "main",
          executorId: "codex-1",
          executorKind: "cli-codex",
          state: "execution_unknown",
          detail: "user_cancelled",
        },
      ],
    });
    const summary = buildTraceSummary(cancelledTrace);
    expect(summary.executionState).toBe("execution_unknown");
    expect(summary.executionStateTone).toBe("warn");
    expect(summary.isCancelled).toBe(true);
    expect(summary.cancellationLabel).toBe("Đã dừng theo yêu cầu");
    expect(summary.cancellationNote).toContain("có thể được gửi ra ngoài");
    expect(summary.hasFallback).toBe(false);
    expect(summary.warningCount).toBe(0);
  });

  it("surfaces CLI -> API fallback path and AIS PARTIAL state clearly", () => {
    const fbAisTrace = makeBaseTrace({
      fallbacks: [
        {
          phase: "main",
          fromProfile: "Codex CLI",
          toProfile: "OpenAI API",
          reason: "HTTP 429 rate limit",
          primaryExecutionState: "executed_failed",
        },
      ],
      ais: {
        status: "PARTIAL",
        executor: "local_pipeline (Brave + GPT)",
        reason: "Partial reads before gap",
        requestedSpans: ["release date"],
        semanticScope: "release date",
        queries: ["python release"],
        cacheHits: 0,
        bypassCache: true,
        supportedFindings: ["Fact 1 [S1]"],
        sources: [],
        conflicts: [],
        decisiveGaps: ["Missing official changelog"],
      },
      warnings: ["Cảnh báo 1"],
      totalUsage: undefined,
    });
    const summary = buildTraceSummary(fbAisTrace);
    expect(summary.hasFallback).toBe(true);
    expect(summary.fallbackLabel).toContain("CLI → API fallback");
    expect(summary.fallbackPaths).toEqual(["Codex CLI → OpenAI API"]);
    expect(summary.aisRelevant).toBe(true);
    expect(summary.aisTone).toBe("warn");
    expect(summary.aisStatusLabel).toBe("AIS: Bằng chứng một phần");
    expect(summary.warningCount).toBe(1);
    expect(summary.usageLabel).toBeNull();
  });
});

describe("M4.3 Keyboard shortcuts & deterministic Escape precedence", () => {
  it("enforces deterministic Escape precedence and NEVER stops a running turn", () => {
    expect(
      resolveEscapeAction({
        showSettings: true,
        renamingSessionId: "s1",
        deleteConfirmId: "s2",
      })
    ).toBe("close_settings");

    expect(
      resolveEscapeAction({
        showSettings: false,
        renamingSessionId: "s1",
        deleteConfirmId: "s2",
      })
    ).toBe("cancel_rename");

    expect(
      resolveEscapeAction({
        showSettings: false,
        renamingSessionId: null,
        deleteConfirmId: "s2",
      })
    ).toBe("cancel_delete_confirm");

    expect(
      resolveEscapeAction({
        showSettings: false,
        renamingSessionId: null,
        deleteConfirmId: null,
      })
    ).toBe("noop");

    // Running turn + Escape with no overlay -> still noop (never cancels M4.2B turn)
    expect(
      resolveGlobalShortcut(
        { key: "Escape", ctrlKey: false, metaKey: false, altKey: false, shiftKey: false },
        { busy: true, showSettings: false, renamingSessionId: null, deleteConfirmId: null }
      )
    ).toBe("noop");
  });

  it("routes Ctrl+N, Ctrl+K, Ctrl+, safely according to busy/modal/editing state", () => {
    const idleState = {
      busy: false,
      showSettings: false,
      renamingSessionId: null,
      deleteConfirmId: null,
    };

    expect(
      resolveGlobalShortcut(
        {
          key: "n",
          ctrlKey: true,
          metaKey: false,
          altKey: false,
          shiftKey: false,
          targetTagName: "TEXTAREA",
        },
        idleState
      )
    ).toBe("new_chat");

    // Suppressed in normal text INPUT (avoid conflict while typing search filter)
    expect(
      resolveGlobalShortcut(
        {
          key: "n",
          ctrlKey: true,
          metaKey: false,
          altKey: false,
          shiftKey: false,
          targetTagName: "INPUT",
        },
        idleState
      )
    ).toBe("noop");

    // Ignored while busy (no concurrent execution)
    expect(
      resolveGlobalShortcut(
        {
          key: "n",
          ctrlKey: true,
          metaKey: false,
          altKey: false,
          shiftKey: false,
          targetTagName: "BODY",
        },
        { ...idleState, busy: true }
      )
    ).toBe("noop");

    // Ctrl+K focuses session filter (even when busy, unless modal/rename active)
    expect(
      resolveGlobalShortcut(
        {
          key: "k",
          ctrlKey: true,
          metaKey: false,
          altKey: false,
          shiftKey: false,
          targetTagName: "TEXTAREA",
        },
        { ...idleState, busy: true }
      )
    ).toBe("focus_filter");

    // Ctrl+, opens Settings when idle, stays locked while busy
    expect(
      resolveGlobalShortcut(
        {
          key: ",",
          ctrlKey: true,
          metaKey: false,
          altKey: false,
          shiftKey: false,
          targetTagName: "TEXTAREA",
        },
        idleState
      )
    ).toBe("open_settings");

    expect(
      resolveGlobalShortcut(
        {
          key: ",",
          ctrlKey: true,
          metaKey: false,
          altKey: false,
          shiftKey: false,
          targetTagName: "BODY",
        },
        { ...idleState, busy: true }
      )
    ).toBe("noop");

    // IME composing ignores shortcuts
    expect(
      resolveGlobalShortcut(
        {
          key: "n",
          ctrlKey: true,
          metaKey: false,
          altKey: false,
          shiftKey: false,
          isComposing: true,
          targetTagName: "TEXTAREA",
        },
        idleState
      )
    ).toBe("noop");
  });
});
