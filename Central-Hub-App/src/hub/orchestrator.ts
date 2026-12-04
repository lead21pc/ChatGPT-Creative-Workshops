import { createAisBudgetScope, timeBudgetPacket } from "../ais/timeBudget";
import type { UsageRecord } from "./usageLedger";
import { isQuotaOrRateLimitError, runWithCliFallback } from "../adapters/fallback";
import {
  classifyExecutionError,
  ExecutionError,
  getExecutorCapabilities,
  isUserCancelledError,
  normalizeCancellationOrExecutionError,
  UserCancelledError,
  type ModelAdapter,
  type ModelMessage,
  type TokenUsage,
} from "../adapters/types";
import {
  AisPartialFailureError,
  formatEvidenceForHub,
  runCliNativeAis,
  runLocalPipelineAis,
  runLocalToolLoopAis,
} from "../ais/aisEngine";
import { buildAisSearchContract, createMinimalAisContract } from "../ais/contract";
import { isClaimSupportEligible } from "../ais/citationAndBoundary";
import type {
  AisSearchContract,
  AisSettings,
  AisTransport,
  EvidencePacket,
  FallbackRecord,
  FallbackSettings,
  PartialAisEvidence,
} from "../ais/types";
import { parseUserDirectives } from "./directiveParser";
import {
  closeHardDependencies,
  loadHubSnapshot,
  resolveAisContract,
  resolveSelectedLeaf,
  resolveSelectedPackageEntry,
} from "./loader";
import {
  buildCompactRouterPrompt,
  buildPackageLeafSelectionPrompt,
  PACKAGE_LEAF_JSON_SCHEMA,
  parseAndValidatePackageLeaves,
  parseAndValidateRoute,
  ROUTE_JSON_SCHEMA,
} from "./router";
import type {
  ExecutionState,
  ExecutionStepRecord,
  FileReader,
  HubLeafSpec,
  HubPackageSpec,
  HubSnapshot,
  PortionResolution,
  ProviderProfile,
  ReadEvidence,
  RouteDecision,
  TurnPhase,
  TurnTrace,
} from "./types";

import { TurnUsageCoverage } from "./usageCoverage";
import { resolveActiveHistory, type HistoryContextPolicy, type HistoryMessage } from "./historyContext";

export const DEFAULT_AIS_SETTINGS: AisSettings = {
  timeBudgetSecs: null,
  preferredMode: "cli_native",
  preferredCliProfileId: null,
  fallbackLocalMode: "local_pipeline",
  braveSecretRef: "ais:brave",
};

export const DEFAULT_FALLBACK_SETTINGS: FallbackSettings = {
  enabled: true,
  apiProfileId: null,
};

export interface RunTurnInput {
  turnId?: string;
  readFile: FileReader;
  cachedSnapshot?: HubSnapshot | null;
  history: HistoryMessage[];
  historyContext?: HistoryContextPolicy;
  userText: string;
  routerAdapter: ModelAdapter;
  mainAdapter: ModelAdapter;
  fallbackApiAdapter?: ModelAdapter | null;
  aisCliProfile?: ProviderProfile | null;
  aisSettings?: AisSettings;
  fallbackSettings?: FallbackSettings;
  aisTransport?: AisTransport | null;
  signal?: AbortSignal;
  onPhase?: (phase: TurnPhase, detail: string) => void;
  onDelta?: (delta: string) => void;
  onUsageRecords?: (records: UsageRecord[]) => void;
  beforeDispatch?: (profile: ProviderProfile, records: UsageRecord[]) => void;
  onAisActivity?: (startedAt: number | null) => void;
}

export interface RunTurnResult {
  answer: string;
  trace: TurnTrace;
  snapshot: HubSnapshot;
}

function combineUsages(...items: Array<TokenUsage | undefined>): TokenUsage | undefined {
  let any = false;
  let inputTokens = 0;
  let outputTokens = 0;
  let totalTokens = 0;
  let cachedTokens = 0;
  for (const u of items) {
    if (!u) continue;
    any = true;
    inputTokens += u.inputTokens;
    outputTokens += u.outputTokens;
    totalTokens += u.totalTokens;
    cachedTokens += u.cachedTokens ?? 0;
  }
  if (!any) return undefined;
  return {
    inputTokens,
    outputTokens,
    totalTokens,
    ...(cachedTokens > 0 ? { cachedTokens } : {}),
  };
}

function makeNotNeededPacket(): EvidencePacket {
  return {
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
  };
}

function makeNotExecutedPacket(params: {
  reason: string;
  contract?: AisSearchContract;
  requestedSpans: string[];
  semanticScope: string;
  bypassCache: boolean;
  priorEvidence?: PartialAisEvidence;
}): EvidencePacket {
  return {
    status: "NOT_EXECUTED",
    executor: "none",
    observedExecutor: "UNKNOWN",
    reason: params.reason,
    ...(params.contract ? { contract: params.contract } : {}),
    requestedSpans: params.requestedSpans,
    semanticScope: params.semanticScope,
    queries: [...(params.priorEvidence?.queries ?? [])],
    cacheHits: 0,
    bypassCache: params.bypassCache,
    supportedFindings: [...(params.priorEvidence?.supportedFindings ?? [])],
    sources: [...(params.priorEvidence?.sources ?? [])],
    actualReads: [],
    materialInferences: [...(params.priorEvidence?.materialInferences ?? [])],
    conflicts: [...(params.priorEvidence?.conflicts ?? [])],
    decisiveGaps: [...(params.priorEvidence?.decisiveGaps ?? []), params.reason],
    qualityTarget: params.contract?.researchStrategy.qualityTarget,
    achievedCoverage: "Chưa thực thi công cụ tìm kiếm/đọc ngoài.",
    toolAccessLimits: [...(params.priorEvidence?.toolAccessLimits ?? []), params.reason],
    actionsPerformed: [
      ...(params.priorEvidence?.actionsPerformed ?? []),
      {
        action: "SEARCH",
        target: params.contract?.question.target ?? params.semanticScope,
        executor: "none",
        status: "NOT_EXECUTED",
        evidenceBasis: params.reason,
      },
    ],
    usage: params.priorEvidence?.usage,
  };
}

function buildFinalInstructions(params: {
  snapshot: HubSnapshot;
  portions: PortionResolution[];
  selectedPackages: HubPackageSpec[];
  selectedLeafContents: Array<{ moduleId: string; content: string }>;
  authoringForm: string | null;
  aisPacket: EvidencePacket;
  blockers: string[];
}): string {
  const sections: string[] = [params.snapshot.ciContent];

  const runtimeNotes: string[] = [
    "[CENTRAL HUB LOCAL RUNTIME — v2.2]",
    "You are operating under the Central Hub v2.2 desktop runtime.",
    "Only the verified active controls included below are loaded for this turn. No tools are attached to this synthesis phase.",
  ];

  if (params.authoringForm) {
    runtimeNotes.push(
      `Authoring directive admitted for this turn: ${params.authoringForm}. Follow HUB-AUTH-ENTRY strictly, construct the prompt artifact and stop.`
    );
  }

  if (params.portions.length > 0) {
    runtimeNotes.push("SCOPED PORTIONS:");
    for (const p of params.portions) {
      const owners =
        p.resolvedPackages.length > 0 ? p.resolvedPackages.join(", ") : "Baseline (NONE)";
      const leaves = Object.values(p.selectedLeaves).flat();
      const leafPart = leaves.length > 0 ? ` | leaves: ${leaves.join(", ")}` : "";
      const blockerPart = p.blockers.length > 0 ? ` | BLOCKERS: ${p.blockers.join("; ")}` : "";
      const evidencePart =
        p.evidenceRequirementIds && p.evidenceRequirementIds.length > 0
          ? ` | evidence: ${p.evidenceRequirementIds.join(", ")} (${p.aisScope})`
          : "";
      runtimeNotes.push(
        `- [${p.id}] status=${p.status} | scope=${p.scope} | owners=${owners}${leafPart}${evidencePart}${blockerPart}`
      );
    }
    if (params.portions.some((p) => p.status !== "ready")) {
      runtimeNotes.push(
        "Continue independently valid portions without claiming equivalent execution of blocked controls."
      );
    }
  }

  const aisBlock = formatEvidenceForHub(params.aisPacket);
  if (aisBlock) {
    runtimeNotes.push(aisBlock);
  }

  if (params.blockers.length > 0) {
    runtimeNotes.push(`OBSERVED MODULE BLOCKERS: ${params.blockers.join(" | ")}`);
  }

  sections.push(runtimeNotes.join("\n"));

  for (const pkg of params.selectedPackages) {
    if (pkg.content) {
      sections.push(
        `--- ACTIVE PACKAGE ENTRY: ${pkg.entrypointModuleId} (${pkg.packageId}) ---\n${pkg.content}`
      );
    }
  }

  for (const leaf of params.selectedLeafContents) {
    sections.push(`--- ACTIVE PACKAGE LEAF: ${leaf.moduleId} ---\n${leaf.content}`);
  }

  return sections.join("\n\n");
}

async function executeAisCoreService(params: {
  aisContent: string | null;
  aisError?: string;
  contract: AisSearchContract;
  aisSettings: AisSettings;
  fallbackSettings: FallbackSettings;
  aisCliProfile: ProviderProfile | null;
  localModelAdapter: ModelAdapter;
  fallbackApiAdapter: ModelAdapter | null;
  transport: AisTransport | null;
  fallbacks: FallbackRecord[];
  signal?: AbortSignal;
  onPhase?: (phase: TurnPhase, detail: string) => void;
}): Promise<EvidencePacket> {
  const { contract } = params;
  const bypassCache = contract.freshExecutionRequired && !contract.explicitReuseAllowed;

  if (params.signal?.aborted) {
    throw new UserCancelledError("not_executed");
  }

  if (!params.transport) {
    return makeNotExecutedPacket({
      reason: "Chưa kết nối tầng thực thi AIS trên môi trường chạy hiện tại.",
      contract,
      requestedSpans: contract.requestedSpans,
      semanticScope: contract.evidencePurpose,
      bypassCache,
    });
  }

  if (!params.aisContent) {
    return makeNotExecutedPacket({
      reason: `Không đọc được hợp đồng AIS (${params.aisError ?? "thiếu tệp hoặc sai binding"}).`,
      contract,
      requestedSpans: contract.requestedSpans,
      semanticScope: contract.evidencePurpose,
      bypassCache,
    });
  }

  const runLocalMode = async (
    localMode: "local_pipeline" | "local_tool_loop",
    modelAdapter: ModelAdapter,
    priorEvidence?: PartialAisEvidence
  ): Promise<EvidencePacket> => {
    const hasKey = await params.transport!.hasBraveKey(params.aisSettings.braveSecretRef);
    if (!hasKey) {
      return makeNotExecutedPacket({
        reason:
          "Chưa cấu hình Brave Search API key trong Cài đặt (không thể chạy Local AIS Engine).",
        contract,
        requestedSpans: contract.requestedSpans,
        semanticScope: contract.evidencePurpose,
        bypassCache,
        priorEvidence,
      });
    }

    if (localMode === "local_tool_loop") {
      return runLocalToolLoopAis({
        aisPipelineContract: params.aisContent!,
        contract,
        priorEvidence,
        braveSecretRef: params.aisSettings.braveSecretRef,
        modelAdapter,
        transport: params.transport!,
        signal: params.signal,
        onStatus: (msg) => {
          if (!params.signal?.aborted) params.onPhase?.("ais_running", msg);
        },
      });
    }

    return runLocalPipelineAis({
      contract,
      priorEvidence,
      braveSecretRef: params.aisSettings.braveSecretRef,
      modelAdapter,
      transport: params.transport!,
      signal: params.signal,
      onStatus: (msg) => {
        if (!params.signal?.aborted) params.onPhase?.("ais_running", msg);
      },
    });
  };

  if (params.aisSettings.preferredMode === "cli_native") {
    const cli = params.aisCliProfile;
    const cliCaps = cli ? getExecutorCapabilities(cli) : null;
    if (
      cli &&
      cliCaps?.supportsNativeWebSearch &&
      (cli.kind === "cli-codex" || cli.kind === "cli-claude")
    ) {
      try {
        return await runCliNativeAis({
          cliKind: cli.kind,
          cliModel: cli.model,
          cliProfileName: cli.name,
          aisPipelineContract: params.aisContent,
          contract,
          transport: params.transport,
          signal: params.signal,
          onStatus: (msg) => {
            if (!params.signal?.aborted) params.onPhase?.("ais_running", msg);
          },
        });
      } catch (err) {
        if (isUserCancelledError(err) || params.signal?.aborted) {
          throw err;
        }
        if (params.fallbackSettings.enabled && isQuotaOrRateLimitError(err)) {
          const reason = err instanceof Error ? err.message : String(err);
          const priorEvidence =
            err instanceof AisPartialFailureError ? err.partialEvidence : undefined;
          const localAdapter = params.fallbackApiAdapter ?? params.localModelAdapter;
          const hasBrave = await params.transport.hasBraveKey(params.aisSettings.braveSecretRef);

          if (hasBrave) {
            const rec: FallbackRecord = {
              phase: "ais",
              fromProfile: `CLI Native (${cli.name})`,
              toProfile: `${params.aisSettings.fallbackLocalMode} (Brave + ${localAdapter.profile.name})`,
              reason: `CLI hết hạn mức phiên (${reason.slice(0, 120)})`,
            };
            params.fallbacks.push(rec);
            params.onPhase?.(
              "ais_running",
              `AIS Fallback: ${rec.fromProfile} → ${rec.toProfile}…`
            );
            // Preserve the EXACT SAME AisSearchContract and any completed valid partialEvidence
            return runLocalMode(params.aisSettings.fallbackLocalMode, localAdapter, priorEvidence);
          }

          return makeNotExecutedPacket({
            reason: `CLI ${cli.name} đã hết hạn mức tìm kiếm và chưa có Brave Search API key dự phòng.`,
            contract,
            requestedSpans: contract.requestedSpans,
            semanticScope: contract.evidencePurpose,
            bypassCache,
            priorEvidence,
          });
        }
        throw err;
      }
    }

    const hasBrave = await params.transport.hasBraveKey(params.aisSettings.braveSecretRef);
    if (hasBrave) {
      const localAdapter = params.fallbackApiAdapter ?? params.localModelAdapter;
      params.fallbacks.push({
        phase: "ais",
        fromProfile: "CLI Native (chưa có profile CLI hỗ trợ web search)",
        toProfile: `${params.aisSettings.fallbackLocalMode} (Brave + ${localAdapter.profile.name})`,
        reason: "Chưa cấu hình profile Codex/Claude CLI cho AIS.",
      });
      return runLocalMode(params.aisSettings.fallbackLocalMode, localAdapter);
    }

    return makeNotExecutedPacket({
      reason:
        "AIS đang chọn chế độ CLI Native nhưng chưa có profile Codex/Claude CLI và chưa nhập Brave Search API key dự phòng.",
      contract,
      requestedSpans: contract.requestedSpans,
      semanticScope: contract.evidencePurpose,
      bypassCache,
    });
  }

  let priorLocalEvidence: PartialAisEvidence | undefined;
  const localAttempt = await runWithCliFallback({
    phase: "ais",
    primaryAdapter: params.localModelAdapter,
    fallbackApiAdapter: params.fallbackApiAdapter,
    fallbackEnabled: params.fallbackSettings.enabled,
    signal: params.signal,
    onFallback: (rec) => {
      params.fallbacks.push(rec);
      params.onPhase?.("ais_running", `AIS Fallback: ${rec.fromProfile} → ${rec.toProfile}…`);
    },
    execute: async (adapter) => {
      try {
        return await runLocalMode(
          params.aisSettings.preferredMode as "local_pipeline" | "local_tool_loop",
          adapter,
          priorLocalEvidence
        );
      } catch (err) {
        if (err instanceof AisPartialFailureError) priorLocalEvidence = err.partialEvidence;
        throw err;
      }
    },
  });
  return localAttempt.value;
}

export async function runCentralHubTurn(input: RunTurnInput): Promise<RunTurnResult> {
  const turnId = input.turnId ?? crypto.randomUUID();
  const coverage = new TurnUsageCoverage({ turnId, timestamp: new Date().toISOString(),
    onRecords: input.onUsageRecords, beforeDispatch: input.beforeDispatch });
  let aisStartedAt: number | undefined;
  let aisElapsedMs: number | undefined;
  const aisDuration = () => aisStartedAt === undefined ? undefined
    : aisElapsedMs ?? Math.max(0, performance.now() - aisStartedAt);
  const startedMs = Date.now();
  const startedAt = new Date(startedMs).toISOString();

  const aisSettings = input.aisSettings ?? DEFAULT_AIS_SETTINGS;
  const fallbackSettings = input.fallbackSettings ?? DEFAULT_FALLBACK_SETTINGS;
  const fallbackApiAdapter = input.fallbackApiAdapter ?? null;

  const executionSteps: ExecutionStepRecord[] = [];
  const pushStep = (
    phase: ExecutionStepRecord["phase"],
    executorId: string,
    executorKind: ExecutionStepRecord["executorKind"],
    state: ExecutionState,
    detail?: string,
    portionId?: string
  ): ExecutionStepRecord => {
    const rec: ExecutionStepRecord = {
      seq: executionSteps.length + 1,
      phase,
      ...(portionId ? { portionId } : {}),
      executorId,
      executorKind,
      state,
      ...(detail ? { detail } : {}),
    };
    executionSteps.push(rec);
    return rec;
  };

  const emitPhase = (phase: TurnPhase, detail: string) => {
    if (!input.signal?.aborted) {
      input.onPhase?.(phase, detail);
    }
  };

  if (input.signal?.aborted) {
    pushStep(
      "source_load",
      "hub-loader",
      "deterministic",
      "not_executed",
      "user_cancelled (not dispatched)"
    );
    throw new UserCancelledError("not_executed", undefined, { executionSteps });
  }

  emitPhase("loading_hub", "Đang đọc và xác minh 4 nguồn lõi Central Hub v2.2…");
  const loadStep = pushStep("source_load", "hub-loader", "deterministic", "execution_started");
  let snapshot: HubSnapshot;
  try {
    snapshot = await loadHubSnapshot(input.readFile);
    loadStep.state = "executed_success";
    loadStep.detail = `${snapshot.verifiedFiles.length} tệp lõi đã xác minh`;
  } catch (err) {
    loadStep.state = "executed_failed";
    loadStep.detail = err instanceof Error ? err.message : String(err);
    throw err;
  }

  emitPhase("parsing_directives", "Đang kiểm tra cú pháp lệnh (/AT, /SEARCH)…");
  const directives = parseUserDirectives(input.userText);
  const warnings: string[] = [...directives.searchWarnings];
  const blockers: string[] = [];
  const fallbacks: FallbackRecord[] = [];

  if (directives.authoringRejectedReason) {
    warnings.push(directives.authoringRejectedReason);
  }

  const pkgById = new Map(snapshot.packages.map((p) => [p.packageId, p]));
  const turnPkgCache = new Map<string, HubPackageSpec>();
  const turnLeafCache = new Map<string, HubLeafSpec>();
  const readEvidence: ReadEvidence[] = [...snapshot.readEvidence];
  const loadedFiles: string[] = [snapshot.ciPath, snapshot.architecturePath];
  const selectedPackageSpecs: HubPackageSpec[] = [];
  const selectedPackageSet = new Set<string>();
  const selectedLeafContents: Array<{ moduleId: string; content: string }> = [];
  const selectedLeafIds: string[] = [];
  const portionResolutions: PortionResolution[] = [];

  let routerUsage: TokenUsage | undefined;
  let usedRouterAdapter: ModelAdapter = input.routerAdapter;
  let routeDecision: RouteDecision = {
    hubEvidence: { needed: false, requirements: [] },
    portions: [],
    selectedPackages: [],
    needsAis: false,
    aisScope: "",
    reason: "",
  };

  const addLoadedFile = (relPath: string) => {
    if (!loadedFiles.includes(relPath)) loadedFiles.push(relPath);
  };
  const addReadEvidence = (ev: ReadEvidence) => {
    if (!readEvidence.some((e) => e.relPath === ev.relPath && e.moduleId === ev.moduleId)) {
      readEvidence.push(ev);
    }
  };

  let aisPacket: EvidencePacket = makeNotNeededPacket();
  let usedMainAdapter = input.mainAdapter;
  let mainHistoryTrace: Pick<TurnTrace, "historyContextMode" | "historyMessageCount" | "historyPayloadBytes"> = {};

  const buildPartialTrace = (
    execState: ExecutionState,
    aisOverride?: EvidencePacket,
    cancelled = false
  ): TurnTrace => {
    const effectiveAis = aisOverride ?? aisPacket;
    const mainCapabilities =
      usedMainAdapter.capabilities ?? getExecutorCapabilities(usedMainAdapter.profile);
    return {
      turnId, usageCompleteness: coverage.value,
      ...(coverage.records.some((r) => r.phase === "main") ? mainHistoryTrace : {}),
      ...(aisDuration() !== undefined ? { aisElapsedMs: aisDuration() } : {}),
      startedAt,
      elapsedMs: Date.now() - startedMs,
      routerProfileName: usedRouterAdapter.profile.name,
      routerModel: usedRouterAdapter.profile.model || "mặc định",
      mainProfileName: usedMainAdapter.profile.name,
      mainModel: usedMainAdapter.profile.model || "mặc định",
      authoringForm: directives.authoring?.form ?? null,
      selectedPackages: selectedPackageSpecs.map((p) => p.packageId),
      selectedLeaves: selectedLeafIds,
      loadedFiles,
      portions: portionResolutions,
      readEvidence,
      executionState: execState,
      executionSteps: [...executionSteps],
      mainCapabilities,
      hubEvidence: routeDecision.hubEvidence,
      ais: effectiveAis,
      routeReason: routeDecision.reason,
      routerUsage: coverage.knownUsage("router") ?? routerUsage,
      aisUsage: effectiveAis.usage ?? coverage.knownUsage("ais"),
      ...(coverage.knownUsage("main") ? { mainUsage: coverage.knownUsage("main") } : {}),
      totalUsage: combineUsages(coverage.knownUsage("router") ?? routerUsage,
        effectiveAis.usage ?? coverage.knownUsage("ais"), coverage.knownUsage("main")),
      fallbacks,
      warnings: cancelled && !warnings.includes("user_cancelled") ? [...warnings, "user_cancelled"] : [...warnings],
      blockers,
    };
  };

  const throwTurnCancelled = (
    execState: "not_executed" | "execution_unknown",
    message?: string,
    aisOverride?: EvidencePacket
  ): never => {
    const trace = buildPartialTrace(execState, aisOverride, true);
    throw new UserCancelledError(execState, message, {
      executionSteps: [...executionSteps],
      partialAis: aisOverride ?? aisPacket,
      partialTrace: trace,
    });
  };

  if (input.signal?.aborted) {
    pushStep(
      "router",
      input.routerAdapter.profile.id,
      input.routerAdapter.profile.kind,
      "not_executed",
      "user_cancelled (not dispatched)"
    );
    throwTurnCancelled("not_executed");
  }

  const activeHistory = directives.authoring
    ? { history: directives.authoring.form === "/AT" ? [] : input.history, mode: undefined, warning: undefined }
    : resolveActiveHistory(input.history, input.historyContext);
  if (activeHistory.warning) warnings.push(activeHistory.warning);

  if (directives.authoring) {
    const authPkg = pkgById.get("HUB-PKG-AUTHORING");
    if (!authPkg) {
      throw new Error(
        `Không thể thực thi ${directives.authoring.form}: gói HUB-PKG-AUTHORING thiếu trong Catalog.`
      );
    }
    const closure = closeHardDependencies(["HUB-PKG-AUTHORING"], snapshot.packages);
    if (closure.blockers.length > 0) {
      throw new Error(
        `Không thể thực thi ${directives.authoring.form}: ${closure.blockers.join(" | ")}`
      );
    }
    const resolvedPkgs: HubPackageSpec[] = [];
    for (const depPkgId of closure.orderedPackageIds) {
      const depSpec = pkgById.get(depPkgId)!;
      const res = await resolveSelectedPackageEntry(depSpec, input.readFile, turnPkgCache);
      if (!res.ok) {
        throw new Error(`Không thể thực thi ${directives.authoring.form}: ${res.error}`);
      }
      resolvedPkgs.push(res.spec);
      if (!selectedPackageSet.has(res.spec.packageId)) {
        selectedPackageSet.add(res.spec.packageId);
        selectedPackageSpecs.push(res.spec);
      }
      addLoadedFile(res.spec.source);
      if (res.spec.readEvidence) addReadEvidence(res.spec.readEvidence);
    }

    routeDecision = {
      hubEvidence: { needed: false, requirements: [] },
      portions: [
        {
          id: "P1",
          scope: `Authoring ${directives.authoring.form}`,
          selectedPackages: ["HUB-PKG-AUTHORING"],
          evidenceRequirementIds: [],
          needsAis: false,
          aisScope: "",
          reason: `Nhận diện trực tiếp lệnh ${directives.authoring.form} bằng parser tất định.`,
        },
      ],
      selectedPackages: ["HUB-PKG-AUTHORING"],
      needsAis: false,
      aisScope: "",
      reason: `Nhận diện trực tiếp lệnh ${directives.authoring.form} bằng parser tất định.`,
    };
    portionResolutions.push({
      id: "P1",
      scope: `Authoring ${directives.authoring.form}`,
      reason: routeDecision.reason,
      requestedPackages: ["HUB-PKG-AUTHORING"],
      resolvedPackages: resolvedPkgs.map((p) => p.packageId),
      directDependencyEdges: closure.directEdges,
      selectedLeaves: {},
      evidenceRequirementIds: [],
      needsAis: false,
      aisScope: "",
      status: "ready",
      blockers: [],
    });
    pushStep(
      "router",
      "deterministic-directive-parser",
      "deterministic",
      "executed_success",
      directives.authoring.form,
      "P1"
    );
  } else {
    emitPhase("routing", "Đang phân tách portion và phân loại gói (Root Router)…");
    const routerPrompt = buildCompactRouterPrompt(snapshot);
    const routerMessages: ModelMessage[] = [
      ...activeHistory.history,
      { role: "user", content: input.userText },
    ];

    if (input.signal?.aborted) {
      pushStep(
        "router",
        input.routerAdapter.profile.id,
        input.routerAdapter.profile.kind,
        "not_executed",
        "user_cancelled (not dispatched)"
      );
      throwTurnCancelled("not_executed");
    }

    let routeStep = pushStep(
      "router",
      input.routerAdapter.profile.id,
      input.routerAdapter.profile.kind,
      "execution_started"
    );
    try {
      const routeAttempt = await runWithCliFallback({
        phase: "router",
        primaryAdapter: input.routerAdapter,
        fallbackApiAdapter,
        fallbackEnabled: fallbackSettings.enabled,
        signal: input.signal,
        onFallback: (rec, primaryState) => {
          fallbacks.push(rec);
          // Preserve original failed/unknown CLI attempt instead of overwriting it
          routeStep.state = primaryState;
          routeStep.detail = rec.reason;
          routeStep = pushStep(
            "router",
            fallbackApiAdapter!.profile.id,
            fallbackApiAdapter!.profile.kind,
            "execution_started",
            `fallback from ${rec.fromProfile}`
          );
          emitPhase("routing", `Router Fallback: ${rec.fromProfile} → ${rec.toProfile}…`);
        },
        execute: (adapter) =>
          coverage.adapter(adapter, "router", turnId).complete({
            instructions: routerPrompt,
            messages: routerMessages,
            temperature: 0,
            jsonMode: true,
            jsonSchema: ROUTE_JSON_SCHEMA as unknown as Record<string, unknown>,
            signal: input.signal,
          }),
      });

      if (input.signal?.aborted) {
        routeStep.state = "execution_unknown";
        routeStep.detail = "user_cancelled: cancellation observed before router result acceptance";
        throwTurnCancelled("execution_unknown");
      }

      usedRouterAdapter = routeAttempt.usedAdapter;
      routerUsage = routeAttempt.value.usage;
      const routerCaps =
        usedRouterAdapter.capabilities ?? getExecutorCapabilities(usedRouterAdapter.profile);
      const structuredPath = routerCaps.supportsJsonSchema
        ? "strict_schema"
        : routerCaps.supportsJsonMode
          ? "json_object+post_validation"
          : "prompt_json+post_validation";
      routeDecision = parseAndValidateRoute(routeAttempt.value.text, snapshot);
      routeStep.state = "executed_success";
      routeStep.detail = `${routeDecision.portions.length} portion (${structuredPath})`;
    } catch (err) {
      if (isUserCancelledError(err) || input.signal?.aborted) {
        const normalized = normalizeCancellationOrExecutionError(err, undefined, {
          signal: input.signal,
          dispatched: true,
        });
        const cancelState: "not_executed" | "execution_unknown" =
          normalized.executionState === "not_executed" ? "not_executed" : "execution_unknown";
        routeStep.state = cancelState;
        routeStep.detail = `user_cancelled: ${normalized.message}`;
        throwTurnCancelled(cancelState, normalized.message);
      }
      routeStep.state = classifyExecutionError(err);
      routeStep.detail = err instanceof Error ? err.message : String(err);
      throw new ExecutionError(routeStep.state, routeStep.detail, buildPartialTrace(routeStep.state));
    }

    if (routeDecision.evidenceBlockers && routeDecision.evidenceBlockers.length > 0) {
      blockers.push(...routeDecision.evidenceBlockers);
    }

    // Resolve each independent portion separately: REQUIRES closure -> entry SOURCE_RESOLUTION -> package-owned leaf selection
    for (const portion of routeDecision.portions) {
      const pBlockers: string[] = [...(portion.evidenceBlockers ?? [])];
      if (portion.evidenceBlockers && portion.evidenceBlockers.length > 0) {
        blockers.push(...portion.evidenceBlockers.map((b) => `[${portion.id}] ${b}`));
      }
      const pResolvedPkgIds: string[] = [];
      const pSelectedLeaves: Record<string, string[]> = {};

      const closure = closeHardDependencies(portion.selectedPackages, snapshot.packages);
      if (closure.blockers.length > 0) {
        pBlockers.push(...closure.blockers);
        blockers.push(...closure.blockers.map((b) => `[${portion.id}] ${b}`));
      }

      for (const pid of closure.orderedPackageIds) {
        const pkgSpec = pkgById.get(pid);
        if (!pkgSpec) {
          const msg = `Gói ${pid} không tồn tại.`;
          pBlockers.push(msg);
          blockers.push(`[${portion.id}] ${msg}`);
          continue;
        }
        const entryRes = await resolveSelectedPackageEntry(pkgSpec, input.readFile, turnPkgCache);
        if (!entryRes.ok) {
          const msg = `Gói ${pid} bị chặn: ${entryRes.error}`;
          pBlockers.push(msg);
          blockers.push(`[${portion.id}] ${msg}`);
          continue;
        }

        const resolvedPkg = entryRes.spec;
        pResolvedPkgIds.push(resolvedPkg.packageId);
        if (!selectedPackageSet.has(resolvedPkg.packageId)) {
          selectedPackageSet.add(resolvedPkg.packageId);
          selectedPackageSpecs.push(resolvedPkg);
        }
        addLoadedFile(resolvedPkg.source);
        if (resolvedPkg.readEvidence) addReadEvidence(resolvedPkg.readEvidence);

        // Package-owned optional leaf selection (ONLY for growing packages declaring leaves)
        if (resolvedPkg.leaves.length > 0) {
          if (input.signal?.aborted) {
            pushStep(
              "package_leaf_select",
              usedRouterAdapter.profile.id,
              usedRouterAdapter.profile.kind,
              "not_executed",
              `${resolvedPkg.packageId}: user_cancelled (not dispatched)`,
              portion.id
            );
            throwTurnCancelled("not_executed");
          }
          let leafStep = pushStep(
            "package_leaf_select",
            usedRouterAdapter.profile.id,
            usedRouterAdapter.profile.kind,
            "execution_started",
            resolvedPkg.packageId,
            portion.id
          );
          try {
            const leafPrompt = buildPackageLeafSelectionPrompt(resolvedPkg, portion.scope);
            const leafAttempt = await runWithCliFallback({
              phase: "router",
              primaryAdapter: usedRouterAdapter,
              fallbackApiAdapter,
              fallbackEnabled: fallbackSettings.enabled,
              signal: input.signal,
              onFallback: (rec, primaryState) => {
                fallbacks.push(rec);
                leafStep.state = primaryState;
                leafStep.detail = `${resolvedPkg.packageId}: ${rec.reason}`;
                leafStep = pushStep(
                  "package_leaf_select",
                  fallbackApiAdapter!.profile.id,
                  fallbackApiAdapter!.profile.kind,
                  "execution_started",
                  `${resolvedPkg.packageId} (fallback from ${rec.fromProfile})`,
                  portion.id
                );
              },
              execute: (adapter) =>
                coverage.adapter(adapter, "router", turnId).complete({
                  instructions: leafPrompt,
                  messages: [{ role: "user", content: input.userText }],
                  temperature: 0,
                  jsonMode: true,
                  jsonSchema: PACKAGE_LEAF_JSON_SCHEMA as unknown as Record<string, unknown>,
                  signal: input.signal,
                }),
            });
            routerUsage = combineUsages(routerUsage, leafAttempt.value.usage);
            const leafDecision = parseAndValidatePackageLeaves(
              leafAttempt.value.text,
              resolvedPkg
            );
            leafStep.state = "executed_success";
            leafStep.detail = `${resolvedPkg.packageId} -> [${leafDecision.selectedLeafIds.join(", ")}]`;

            for (const lid of leafDecision.selectedLeafIds) {
              const leafMeta = resolvedPkg.leaves.find((l) => l.moduleId === lid);
              if (!leafMeta) continue;
              const leafRes = await resolveSelectedLeaf(
                resolvedPkg,
                leafMeta,
                input.readFile,
                turnLeafCache
              );
              if (!leafRes.ok) {
                const msg = `Lá ${lid} của gói ${resolvedPkg.packageId} bị chặn: ${leafRes.error}`;
                pBlockers.push(msg);
                blockers.push(`[${portion.id}] ${msg}`);
                continue;
              }
              if (!pSelectedLeaves[resolvedPkg.packageId]) {
                pSelectedLeaves[resolvedPkg.packageId] = [];
              }
              if (!pSelectedLeaves[resolvedPkg.packageId].includes(leafRes.leaf.moduleId)) {
                pSelectedLeaves[resolvedPkg.packageId].push(leafRes.leaf.moduleId);
              }
              if (!selectedLeafIds.includes(leafRes.leaf.moduleId)) {
                selectedLeafIds.push(leafRes.leaf.moduleId);
                selectedLeafContents.push({
                  moduleId: leafRes.leaf.moduleId,
                  content: leafRes.leaf.content!,
                });
              }
              addLoadedFile(leafRes.leaf.source);
              if (leafRes.leaf.readEvidence) addReadEvidence(leafRes.leaf.readEvidence);
            }
          } catch (leafErr) {
            if (isUserCancelledError(leafErr) || input.signal?.aborted) {
              const normalized = normalizeCancellationOrExecutionError(leafErr, undefined, {
                signal: input.signal,
                dispatched: true,
              });
              const cancelState: "not_executed" | "execution_unknown" =
                normalized.executionState === "not_executed" ? "not_executed" : "execution_unknown";
              leafStep.state = cancelState;
              leafStep.detail = `user_cancelled: ${normalized.message}`;
              throwTurnCancelled(cancelState, normalized.message);
            }
            const state = classifyExecutionError(leafErr);
            leafStep.state = state;
            const errMsg = leafErr instanceof Error ? leafErr.message : String(leafErr);
            leafStep.detail = errMsg;
            const msg = `Chọn leaf cục bộ cho ${resolvedPkg.packageId} thất bại (${state}): ${errMsg}`;
            pBlockers.push(msg);
            blockers.push(`[${portion.id}] ${msg}`);
          }
        }
      }

      const hasPackageBlockers = pBlockers.some(
        (b) => !(portion.evidenceBlockers ?? []).includes(b)
      );
      const status: PortionResolution["status"] =
        pBlockers.length === 0
          ? "ready"
          : portion.selectedPackages.length > 0 && pResolvedPkgIds.length === 0 && hasPackageBlockers
          ? "blocked"
          : "partial_blocked";

      portionResolutions.push({
        id: portion.id,
        scope: portion.scope,
        reason: portion.reason,
        requestedPackages: portion.selectedPackages,
        resolvedPackages: pResolvedPkgIds,
        directDependencyEdges: closure.directEdges,
        selectedLeaves: pSelectedLeaves,
        evidenceRequirementIds: portion.evidenceRequirementIds,
        needsAis: portion.needsAis,
        aisScope: portion.aisScope,
        status,
        blockers: pBlockers,
      });
    }
  }

  // AIS 2.0 Core Service dispatch (resolves AIS contract on demand via Architecture binding)
  const hasExplicitSearch = !directives.authoring && directives.searchSpans.length > 0;
  const activeAisPortions = portionResolutions.filter(
    (p) => p.needsAis && p.status !== "blocked"
  );
  const needsExternalEvidence =
    hasExplicitSearch || (!directives.authoring && activeAisPortions.length > 0);

  if (needsExternalEvidence) {
    if (input.signal?.aborted) {
      pushStep(
        "ais",
        aisSettings.preferredMode,
        "ais_service",
        "not_executed",
        "user_cancelled (not dispatched)"
      );
      pushStep(
        "main",
        input.mainAdapter.profile.id,
        input.mainAdapter.profile.kind,
        "not_executed",
        "user_cancelled (not dispatched)"
      );
      throwTurnCancelled("not_executed");
    }

    const requestedSpans = directives.searchSpans.map((s) => s.instruction);
    const hubEvidenceRequirements = activeAisPortions.flatMap((p) =>
      (p.evidenceRequirementIds ?? []).map((reqId) => {
        const req = routeDecision.hubEvidence.requirements.find((r) => r.id === reqId);
        return {
          portionId: p.id,
          requirementId: reqId,
          scope: req?.scope ?? p.aisScope,
        };
      })
    );
    const semanticScope = activeAisPortions
      .map((p) => p.aisScope)
      .filter(Boolean)
      .join(" ; ");
    const question =
      requestedSpans.length > 0
        ? requestedSpans.join(" ; ")
        : hubEvidenceRequirements.length > 1
          ? hubEvidenceRequirements
              .map((r) => `[${r.portionId}/${r.requirementId}] ${r.scope}`)
              .join(" ; ")
          : semanticScope || input.userText;

    const aisContractRes = await resolveAisContract(snapshot, input.readFile);
    aisStartedAt = performance.now();
    input.onAisActivity?.(aisStartedAt);
    const scope = createAisBudgetScope(input.signal, aisSettings.timeBudgetSecs);
    const receiptsBeforeAis = coverage.records.filter((r) => r.phase === "ais").length;
    const aisStep = pushStep("ais", aisSettings.preferredMode, "ais_service", "execution_started");
    if (aisContractRes.ok) {
      addLoadedFile(aisContractRes.evidence.relPath);
      addReadEvidence(aisContractRes.evidence);
    }

    // Build ONE shared AisSearchContract BEFORE choosing any AIS executor
    let searchContract: AisSearchContract = createMinimalAisContract({ target: question, requestedSpans, semanticScope,
      freshExecutionRequired: hasExplicitSearch });
    let contractUsage: TokenUsage | undefined;
    try {
      try {
        if (input.aisTransport && aisContractRes.ok) {
          emitPhase("ais_running", "AIS 2.0: đang khóa hợp đồng tìm kiếm (search_contract)…");
          const built = await buildAisSearchContract({
            classifierAdapter: coverage.adapter(usedRouterAdapter, "ais", turnId),
            userText: input.userText,
            delegatedQuestion: question,
            requestedSpans,
            semanticScope,
            portionScopes: activeAisPortions.map((p) => p.scope),
            hubEvidenceRequirements,
            signal: scope.signal,
          });
          searchContract = built.contract;
          contractUsage = built.usage;
        } else {
          searchContract = createMinimalAisContract({
            target: question,
            requestedSpans,
            semanticScope,
            freshExecutionRequired: hasExplicitSearch,
          });
        }
      } catch (contractErr) {
        if (input.signal?.aborted || (isUserCancelledError(contractErr) && !scope.expired)) {
          const normalized = normalizeCancellationOrExecutionError(contractErr, undefined, {
            signal: scope.signal,
            dispatched: true,
          });
          const cancelState: "not_executed" | "execution_unknown" =
            normalized.executionState === "not_executed" ? "not_executed" : "execution_unknown";
          aisStep.state = cancelState;
          aisStep.detail = `user_cancelled (search_contract): ${normalized.message}`;
          pushStep(
            "main",
            input.mainAdapter.profile.id,
            input.mainAdapter.profile.kind,
            "not_executed",
            "user_cancelled (not dispatched)"
          );
          throwTurnCancelled(cancelState, normalized.message);
        }
        throw contractErr;
      }

      try {
        aisPacket = await executeAisCoreService({
          aisContent: aisContractRes.ok ? aisContractRes.content : null,
          aisError: aisContractRes.ok ? undefined : aisContractRes.error,
          contract: searchContract,
          aisSettings,
          fallbackSettings,
          aisCliProfile: input.aisCliProfile ?? null,
          localModelAdapter: coverage.adapter(usedRouterAdapter, "ais", turnId),
          fallbackApiAdapter: fallbackApiAdapter ? coverage.adapter(fallbackApiAdapter, "ais", turnId) : null,
          transport: input.aisTransport ? {
            ...input.aisTransport,
            codexSearchTurn: (params) => coverage.observe("ais", () => input.aisTransport!.codexSearchTurn({ ...params, turnId }), true, input.aisCliProfile ?? undefined),
            claudeSearchTurn: (params) => coverage.observe("ais", () => input.aisTransport!.claudeSearchTurn({ ...params, turnId }), false, input.aisCliProfile ?? undefined),
          } : null,
          fallbacks,
          signal: scope.signal,
          onPhase: emitPhase,
        });
        if (scope.signal.aborted) throw new UserCancelledError("execution_unknown", undefined, { partialAis: aisPacket });
        if (contractUsage) {
          aisPacket = {
            ...aisPacket,
            usage: combineUsages(contractUsage, aisPacket.usage),
          };
        }
        const hasExecutedAction =
          aisPacket.actionsPerformed?.some((a) => a.status === "EXECUTED") ?? false;
        const hasUnknownAction =
          aisPacket.actionsPerformed?.some((a) => a.status === "UNKNOWN") ?? false;
        aisStep.state =
          aisPacket.status === "NOT_EXECUTED"
            ? "not_executed"
            : aisPacket.status === "PARTIAL" && !hasExecutedAction && hasUnknownAction
            ? "execution_unknown"
            : aisPacket.status === "EXECUTED" || aisPacket.status === "PARTIAL"
            ? "executed_success"
            : "not_executed";
        aisStep.detail = `${aisPacket.executor} (${aisPacket.status} · ${searchContract.mode}/${searchContract.depth})`;
      } catch (err) {
        if (scope.expired && !input.signal?.aborted) throw err;
        if (isUserCancelledError(err) || input.signal?.aborted) {
          const normalized = normalizeCancellationOrExecutionError(err, undefined, {
            signal: scope.signal,
            dispatched: true,
          });
          const cancelState: "not_executed" | "execution_unknown" =
            normalized.executionState === "not_executed" ? "not_executed" : "execution_unknown";
          const preservedAis: EvidencePacket =
            err instanceof UserCancelledError && err.partialAis
              ? {
                  ...err.partialAis,
                  usage: combineUsages(contractUsage, err.partialAis.usage),
                }
              : makeNotExecutedPacket({
                  reason: `AIS đã dừng theo yêu cầu (${cancelState}): ${normalized.message}`,
                  contract: searchContract,
                  requestedSpans,
                  semanticScope,
                  bypassCache: searchContract.freshExecutionRequired && !searchContract.explicitReuseAllowed,
                });
          aisPacket = preservedAis;
          aisStep.state = cancelState;
          aisStep.detail = `user_cancelled: ${preservedAis.status} (${preservedAis.actualReads?.length ?? 0} reads)`;
          pushStep(
            "main",
            input.mainAdapter.profile.id,
            input.mainAdapter.profile.kind,
            "not_executed",
            "user_cancelled (not dispatched)"
          );
          throwTurnCancelled(cancelState, normalized.message, preservedAis);
        }
        const msg = err instanceof Error ? err.message : String(err);
        const errState = classifyExecutionError(err);
        aisStep.state = errState;
        aisStep.detail = msg;
        warnings.push(`AIS gặp lỗi thực thi (${errState}): ${msg}`);
        const bypass = searchContract.freshExecutionRequired && !searchContract.explicitReuseAllowed;
        if (err instanceof AisPartialFailureError && err.partialEvidence) {
          const prior = err.partialEvidence;
          const sources = prior.sources.map(({ content: _content, ...source }) => source);
          const actualReads = sources.filter(isClaimSupportEligible);
          const observed = prior.actionsPerformed.some((action) => action.status === "EXECUTED");
          aisPacket = {
            status: "PARTIAL",
            executor: aisSettings.preferredMode,
            observedExecutor: observed ? aisSettings.preferredMode : "UNKNOWN",
            reason: `AIS chưa hoàn tất (${errState}): ${msg}`,
            contract: searchContract, requestedSpans, semanticScope,
            queries: [...prior.queries],
            cacheHits: prior.actionsPerformed.filter((action) => action.action === "CACHE_READ" && action.status === "EXECUTED").length,
            bypassCache: bypass,
            supportedFindings: [...prior.supportedFindings], sources, actualReads,
            materialInferences: [...prior.materialInferences], conflicts: [...prior.conflicts],
            decisiveGaps: [...prior.decisiveGaps],
            qualityTarget: searchContract.researchStrategy.qualityTarget,
            achievedCoverage: `Giữ lại ${actualReads.length} nguồn đã đọc trước khi lỗi.`,
            toolAccessLimits: [...prior.toolAccessLimits, msg],
            actionsPerformed: [...prior.actionsPerformed], usage: prior.usage,
          };
        } else if (errState === "not_executed") {
          aisPacket = makeNotExecutedPacket({
            reason: `AIS chưa thực thi (pre-submission/unavailable): ${msg}`,
            contract: searchContract,
            requestedSpans,
            semanticScope,
            bypassCache: bypass,
          });
        } else {
          aisPacket = {
            status: "PARTIAL",
            executor: aisSettings.preferredMode,
            observedExecutor: "UNKNOWN",
            reason: `Lỗi sau khi khởi tạo thực thi AIS (${errState}): ${msg}`,
            contract: searchContract,
            requestedSpans,
            semanticScope,
            queries: [],
            cacheHits: 0,
            bypassCache: bypass,
            supportedFindings: [],
            sources: [],
            actualReads: [],
            materialInferences: [],
            conflicts: [],
            decisiveGaps: [`Không xác nhận được kết quả thực thi AIS (${errState}): ${msg}`],
            qualityTarget: searchContract.researchStrategy.qualityTarget,
            achievedCoverage: `Không xác định được bao phủ do lỗi thực thi (${errState}).`,
            toolAccessLimits: [`Lỗi trong quá trình thực thi AIS (${errState}): ${msg}`],
            actionsPerformed: [
              {
                action: "SEARCH",
                target: searchContract.question.target,
                executor: aisSettings.preferredMode,
                status: "UNKNOWN",
                evidenceBasis: `attempt interrupted with ${errState}: ${msg}`,
              },
              {
                action: "READ",
                target: searchContract.question.target,
                executor: aisSettings.preferredMode,
                status: "UNKNOWN",
                evidenceBasis: `attempt interrupted with ${errState}; no host read trace observed`,
              },
            ],
          };
        }
        aisPacket = { ...aisPacket, usage: combineUsages(contractUsage, aisPacket.usage) };
      }
    } catch (err) {
      if (input.signal?.aborted) {
        if (err instanceof UserCancelledError && err.partialTrace) throw err;
        const state = err instanceof ExecutionError && err.executionState === "not_executed" ? "not_executed" : "execution_unknown";
        aisStep.state = state;
        pushStep("main", input.mainAdapter.profile.id, input.mainAdapter.profile.kind, "not_executed", "user_cancelled (not dispatched)");
        throwTurnCancelled(state, err instanceof Error ? err.message : undefined, err instanceof UserCancelledError ? err.partialAis : undefined);
      }
      if (!scope.expired) throw err;
      const retained = err instanceof UserCancelledError && err.partialAis ? err.partialAis
        : makeNotExecutedPacket({ reason: "ais_time_budget", contract: searchContract, requestedSpans, semanticScope,
          bypassCache: searchContract.freshExecutionRequired && !searchContract.explicitReuseAllowed });
      const dispatched = coverage.records.filter((r) => r.phase === "ais").length > receiptsBeforeAis;
      aisPacket = timeBudgetPacket(retained, dispatched);
      aisPacket.usage = coverage.knownUsage("ais") ?? combineUsages(contractUsage, retained.usage);
      aisStep.state = aisPacket.status === "NOT_EXECUTED" ? "not_executed" : "execution_unknown";
      aisStep.detail = "ais_time_budget";
      warnings.push("ais_time_budget");
    } finally {
      scope.dispose();
      aisElapsedMs = aisDuration();
      input.onAisActivity?.(null);
    }
  }

  mainHistoryTrace = {
    ...(activeHistory.mode ? { historyContextMode: activeHistory.mode } : {}),
    historyMessageCount: activeHistory.history.length,
    historyPayloadBytes: new TextEncoder().encode(activeHistory.history.map((m) => m.content).join("")).byteLength,
  };
  // Enforce /AT and ordinary Main history boundaries physically in messages.
  const finalMessages: ModelMessage[] =
    directives.authoring?.form === "/AT"
      ? [{ role: "user", content: input.userText }]
      : [...activeHistory.history, { role: "user", content: input.userText }];

  const finalInstructions = buildFinalInstructions({
    snapshot,
    portions: portionResolutions,
    selectedPackages: selectedPackageSpecs,
    selectedLeafContents,
    authoringForm: directives.authoring?.form ?? null,
    aisPacket,
    blockers,
  });

  const activeLabels =
    selectedPackageSpecs.length > 0
      ? selectedPackageSpecs.map((p) => p.packageId.replace("HUB-PKG-", "")).join(" + ")
      : "Baseline (NONE)";
  if (input.signal?.aborted) {
    pushStep(
      "main",
      input.mainAdapter.profile.id,
      input.mainAdapter.profile.kind,
      "not_executed",
      "user_cancelled (not dispatched)"
    );
    throwTurnCancelled("not_executed");
  }

  emitPhase(
    "generating",
    `Đã nạp: ${activeLabels}${aisPacket.status === "EXECUTED" ? " + AIS" : ""}. Đang tổng hợp câu trả lời…`
  );

  let mainStep = pushStep(
    "main",
    input.mainAdapter.profile.id,
    input.mainAdapter.profile.kind,
    "execution_started"
  );
  let mainAttempt: { value: { text: string; model: string; usage?: TokenUsage }; usedAdapter: ModelAdapter };
  try {
    mainAttempt = await runWithCliFallback({
      phase: "main",
      primaryAdapter: input.mainAdapter,
      fallbackApiAdapter,
      fallbackEnabled: fallbackSettings.enabled,
      signal: input.signal,
      onFallback: (rec, primaryState) => {
        fallbacks.push(rec);
        // Preserve original failed/unknown CLI attempt in executionSteps
        mainStep.state = primaryState;
        mainStep.detail = rec.reason;
        mainStep = pushStep(
          "main",
          fallbackApiAdapter!.profile.id,
          fallbackApiAdapter!.profile.kind,
          "execution_started",
          `fallback from ${rec.fromProfile}`
        );
        emitPhase("generating", `Main Fallback: ${rec.fromProfile} → ${rec.toProfile}…`);
      },
      execute: (adapter) => {
        usedMainAdapter = adapter;
        return coverage.adapter(adapter, "main", turnId).stream(
          {
            instructions: finalInstructions,
            messages: finalMessages,
            signal: input.signal,
          },
          (delta) => {
            if (!input.signal?.aborted) {
              input.onDelta?.(delta);
            }
          }
        );
      },
    });
    if (input.signal?.aborted) {
      mainStep.state = "execution_unknown";
      mainStep.detail = "user_cancelled: cancellation observed before terminal result acceptance";
      throwTurnCancelled("execution_unknown");
    }
    mainStep.state = "executed_success";
  } catch (err) {
    if (isUserCancelledError(err) || input.signal?.aborted) {
      const normalized = normalizeCancellationOrExecutionError(err, undefined, {
        signal: input.signal,
        dispatched: true,
      });
      const cancelState: "not_executed" | "execution_unknown" =
        normalized.executionState === "not_executed" ? "not_executed" : "execution_unknown";
      mainStep.state = cancelState;
      mainStep.detail = `user_cancelled: ${normalized.message}`;
      throwTurnCancelled(cancelState, normalized.message);
    }
    mainStep.state = classifyExecutionError(err);
    mainStep.detail = err instanceof Error ? err.message : String(err);
    throw new ExecutionError(mainStep.state, mainStep.detail, buildPartialTrace(mainStep.state));
  }

  const mainCapabilities =
    mainAttempt.usedAdapter.capabilities ??
    getExecutorCapabilities(mainAttempt.usedAdapter.profile);

  const trace: TurnTrace = {
    turnId, usageCompleteness: coverage.value,
    ...mainHistoryTrace,
    ...(aisDuration() !== undefined ? { aisElapsedMs: aisDuration() } : {}),
    startedAt,
    elapsedMs: Date.now() - startedMs,
    routerProfileName: directives.authoring
      ? "Parser tất định (0 token)"
      : usedRouterAdapter.profile.name,
    routerModel: directives.authoring ? "deterministic" : usedRouterAdapter.profile.model,
    mainProfileName: mainAttempt.usedAdapter.profile.name,
    mainModel: mainAttempt.usedAdapter.profile.model,
    authoringForm: directives.authoring?.form ?? null,
    selectedPackages: selectedPackageSpecs.map((p) => p.packageId),
    selectedLeaves: selectedLeafIds,
    loadedFiles,
    portions: portionResolutions,
    readEvidence,
    executionState: mainStep.state,
    executionSteps,
    mainCapabilities,
    hubEvidence: routeDecision.hubEvidence,
    ais: aisPacket,
    routeReason: routeDecision.reason,
    routerUsage,
    aisUsage: aisPacket.usage,
    mainUsage: mainAttempt.value.usage,
    totalUsage: combineUsages(routerUsage, aisPacket.usage, mainAttempt.value.usage),
    fallbacks,
    warnings,
    blockers,
  };

  input.onPhase?.("done", "Hoàn tất.");

  return {
    answer: mainAttempt.value.text,
    trace,
    snapshot,
  };
}
