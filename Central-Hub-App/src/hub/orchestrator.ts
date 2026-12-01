import { isQuotaOrRateLimitError, runWithCliFallback } from "../adapters/fallback";
import type { ModelAdapter, ModelMessage, TokenUsage } from "../adapters/types";
import {
  formatEvidenceForHub,
  runCliNativeAis,
  runLocalPipelineAis,
  runLocalToolLoopAis,
} from "../ais/aisEngine";
import type {
  AisSettings,
  AisTransport,
  EvidencePacket,
  FallbackRecord,
  FallbackSettings,
} from "../ais/types";
import { parseUserDirectives } from "./directiveParser";
import { loadHubSnapshot } from "./loader";
import { buildCompactRouterPrompt, parseAndValidateRoute, ROUTE_JSON_SCHEMA } from "./router";
import type {
  FileReader,
  HubPackageSpec,
  HubSnapshot,
  ProviderProfile,
  RouteDecision,
  TurnPhase,
  TurnTrace,
} from "./types";

export const DEFAULT_AIS_SETTINGS: AisSettings = {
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
  readFile: FileReader;
  cachedSnapshot?: HubSnapshot | null;
  history: ModelMessage[];
  userText: string;
  routerAdapter: ModelAdapter;
  mainAdapter: ModelAdapter;
  fallbackApiAdapter?: ModelAdapter | null;
  aisCliProfile?: ProviderProfile | null;
  aisSettings?: AisSettings;
  fallbackSettings?: FallbackSettings;
  aisTransport?: AisTransport | null;
  onPhase?: (phase: TurnPhase, detail: string) => void;
  onDelta?: (delta: string) => void;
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
  requestedSpans: string[];
  semanticScope: string;
  bypassCache: boolean;
}): EvidencePacket {
  return {
    status: "NOT_EXECUTED",
    executor: "none",
    reason: params.reason,
    requestedSpans: params.requestedSpans,
    semanticScope: params.semanticScope,
    queries: [],
    cacheHits: 0,
    bypassCache: params.bypassCache,
    supportedFindings: [],
    sources: [],
    conflicts: [],
    decisiveGaps: [params.reason],
  };
}

function buildFinalInstructions(params: {
  snapshot: HubSnapshot;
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
  snapshot: HubSnapshot;
  question: string;
  requestedSpans: string[];
  semanticScope: string;
  bypassCache: boolean;
  aisSettings: AisSettings;
  fallbackSettings: FallbackSettings;
  aisCliProfile: ProviderProfile | null;
  localModelAdapter: ModelAdapter;
  fallbackApiAdapter: ModelAdapter | null;
  transport: AisTransport | null;
  fallbacks: FallbackRecord[];
  onPhase?: (phase: TurnPhase, detail: string) => void;
}): Promise<EvidencePacket> {
  if (!params.transport) {
    return makeNotExecutedPacket({
      reason: "Chưa kết nối tầng thực thi AIS trên môi trường chạy hiện tại.",
      requestedSpans: params.requestedSpans,
      semanticScope: params.semanticScope,
      bypassCache: params.bypassCache,
    });
  }

  if (!params.snapshot.aisContent) {
    return makeNotExecutedPacket({
      reason: `Không đọc được hợp đồng AIS_PIPELINE_v2.0.md (${params.snapshot.aisError ?? "thiếu tệp"}).`,
      requestedSpans: params.requestedSpans,
      semanticScope: params.semanticScope,
      bypassCache: params.bypassCache,
    });
  }

  const runLocalMode = async (
    localMode: "local_pipeline" | "local_tool_loop",
    modelAdapter: ModelAdapter
  ): Promise<EvidencePacket> => {
    const hasKey = await params.transport!.hasBraveKey(params.aisSettings.braveSecretRef);
    if (!hasKey) {
      return makeNotExecutedPacket({
        reason:
          "Chưa cấu hình Brave Search API key trong Cài đặt (không thể chạy Local AIS Engine).",
        requestedSpans: params.requestedSpans,
        semanticScope: params.semanticScope,
        bypassCache: params.bypassCache,
      });
    }

    if (localMode === "local_tool_loop") {
      return runLocalToolLoopAis({
        aisPipelineContract: params.snapshot.aisContent!,
        question: params.question,
        requestedSpans: params.requestedSpans,
        semanticScope: params.semanticScope,
        bypassCache: params.bypassCache,
        braveSecretRef: params.aisSettings.braveSecretRef,
        modelAdapter,
        transport: params.transport!,
        onStatus: (msg) => params.onPhase?.("ais_running", msg),
      });
    }

    return runLocalPipelineAis({
      question: params.question,
      requestedSpans: params.requestedSpans,
      semanticScope: params.semanticScope,
      bypassCache: params.bypassCache,
      braveSecretRef: params.aisSettings.braveSecretRef,
      modelAdapter,
      transport: params.transport!,
      onStatus: (msg) => params.onPhase?.("ais_running", msg),
    });
  };

  if (params.aisSettings.preferredMode === "cli_native") {
    const cli = params.aisCliProfile;
    if (cli && (cli.kind === "cli-codex" || cli.kind === "cli-claude")) {
      try {
        return await runCliNativeAis({
          cliKind: cli.kind,
          cliModel: cli.model,
          cliProfileName: cli.name,
          aisPipelineContract: params.snapshot.aisContent,
          question: params.question,
          requestedSpans: params.requestedSpans,
          semanticScope: params.semanticScope,
          bypassCache: params.bypassCache,
          transport: params.transport,
          onStatus: (msg) => params.onPhase?.("ais_running", msg),
        });
      } catch (err) {
        if (params.fallbackSettings.enabled && isQuotaOrRateLimitError(err)) {
          const reason = err instanceof Error ? err.message : String(err);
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
            return runLocalMode(params.aisSettings.fallbackLocalMode, localAdapter);
          }

          return makeNotExecutedPacket({
            reason: `CLI ${cli.name} đã hết hạn mức tìm kiếm và chưa có Brave Search API key dự phòng.`,
            requestedSpans: params.requestedSpans,
            semanticScope: params.semanticScope,
            bypassCache: params.bypassCache,
          });
        }
        throw err;
      }
    }

    // Preferred mode is cli_native, but no CLI profile is configured -> try Local AIS if Brave key exists
    const hasBrave = await params.transport.hasBraveKey(params.aisSettings.braveSecretRef);
    if (hasBrave) {
      const localAdapter = params.fallbackApiAdapter ?? params.localModelAdapter;
      params.fallbacks.push({
        phase: "ais",
        fromProfile: "CLI Native (chưa có profile CLI)",
        toProfile: `${params.aisSettings.fallbackLocalMode} (Brave + ${localAdapter.profile.name})`,
        reason: "Chưa cấu hình profile Codex/Claude CLI cho AIS.",
      });
      return runLocalMode(params.aisSettings.fallbackLocalMode, localAdapter);
    }

    return makeNotExecutedPacket({
      reason:
        "AIS đang chọn chế độ CLI Native nhưng chưa có profile Codex/Claude CLI và chưa nhập Brave Search API key dự phòng.",
      requestedSpans: params.requestedSpans,
      semanticScope: params.semanticScope,
      bypassCache: params.bypassCache,
    });
  }

  // User explicitly selected local_pipeline or local_tool_loop
  const localAttempt = await runWithCliFallback({
    phase: "ais",
    primaryAdapter: params.localModelAdapter,
    fallbackApiAdapter: params.fallbackApiAdapter,
    fallbackEnabled: params.fallbackSettings.enabled,
    onFallback: (rec) => {
      params.fallbacks.push(rec);
      params.onPhase?.("ais_running", `AIS Fallback: ${rec.fromProfile} → ${rec.toProfile}…`);
    },
    execute: (adapter) => runLocalMode(params.aisSettings.preferredMode as "local_pipeline" | "local_tool_loop", adapter),
  });
  return localAttempt.value;
}

export async function runCentralHubTurn(input: RunTurnInput): Promise<RunTurnResult> {
  const startedMs = Date.now();
  const startedAt = new Date(startedMs).toISOString();

  const aisSettings = input.aisSettings ?? DEFAULT_AIS_SETTINGS;
  const fallbackSettings = input.fallbackSettings ?? DEFAULT_FALLBACK_SETTINGS;
  const fallbackApiAdapter = input.fallbackApiAdapter ?? null;

  input.onPhase?.("loading_hub", "Đang đọc và kiểm chứng bộ quy tắc Central Hub v2.2…");
  const snapshot = await loadHubSnapshot(input.readFile);

  input.onPhase?.("parsing_directives", "Đang kiểm tra cú pháp lệnh (/AT, /SEARCH)…");
  const directives = parseUserDirectives(input.userText);
  const warnings: string[] = [...directives.searchWarnings];
  const blockers: string[] = [];
  const fallbacks: FallbackRecord[] = [];

  if (directives.authoringRejectedReason) {
    warnings.push(directives.authoringRejectedReason);
  }

  const pkgById = new Map(snapshot.packages.map((p) => [p.packageId, p]));
  const loadedFiles: string[] = [snapshot.ciPath];
  const selectedPackageSpecs: HubPackageSpec[] = [];
  const selectedLeafContents: Array<{ moduleId: string; content: string }> = [];
  const selectedLeafIds: string[] = [];

  let routerUsage: TokenUsage | undefined;
  let usedRouterAdapter: ModelAdapter = input.routerAdapter;
  let routeDecision: RouteDecision = {
    selectedPackages: [],
    selectedLeaves: {},
    needsAis: false,
    aisScope: "",
    reason: "",
  };

  if (directives.authoring) {
    const authPkg = pkgById.get("HUB-PKG-AUTHORING");
    if (!authPkg || authPkg.error || !authPkg.content) {
      throw new Error(
        `Không thể thực thi ${directives.authoring.form}: gói HUB-PKG-AUTHORING chưa sẵn sàng (${
          authPkg?.error ?? "thiếu trong Catalog"
        }).`
      );
    }
    selectedPackageSpecs.push(authPkg);
    loadedFiles.push(authPkg.source);
    routeDecision = {
      selectedPackages: ["HUB-PKG-AUTHORING"],
      selectedLeaves: {},
      needsAis: false,
      aisScope: "",
      reason: `Nhận diện trực tiếp lệnh ${directives.authoring.form} bằng parser tất định.`,
    };
  } else {
    input.onPhase?.("routing", "Đang phân loại gói chuyên biệt (Root Router)…");
    const routerPrompt = buildCompactRouterPrompt(snapshot);
    const routerMessages: ModelMessage[] = [
      ...input.history.slice(-6),
      { role: "user", content: input.userText },
    ];

    const routeAttempt = await runWithCliFallback({
      phase: "router",
      primaryAdapter: input.routerAdapter,
      fallbackApiAdapter,
      fallbackEnabled: fallbackSettings.enabled,
      onFallback: (rec) => {
        fallbacks.push(rec);
        input.onPhase?.("routing", `Router Fallback: ${rec.fromProfile} → ${rec.toProfile}…`);
      },
      execute: (adapter) =>
        adapter.complete({
          instructions: routerPrompt,
          messages: routerMessages,
          temperature: 0,
          jsonMode: true,
          jsonSchema: ROUTE_JSON_SCHEMA as unknown as Record<string, unknown>,
        }),
    });

    usedRouterAdapter = routeAttempt.usedAdapter;
    routerUsage = routeAttempt.value.usage;
    routeDecision = parseAndValidateRoute(routeAttempt.value.text, snapshot);

    for (const pid of routeDecision.selectedPackages) {
      const pkg = pkgById.get(pid);
      if (!pkg) {
        blockers.push(`Gói ${pid} không tồn tại.`);
        continue;
      }
      if (pkg.error || !pkg.content) {
        blockers.push(`Gói ${pid} bị chặn: ${pkg.error ?? "không đọc được nội dung"}.`);
        continue;
      }
      selectedPackageSpecs.push(pkg);
      loadedFiles.push(pkg.source);

      const requestedLeaves = routeDecision.selectedLeaves[pid] ?? [];
      for (const lid of requestedLeaves) {
        const leaf = pkg.leaves.find((l) => l.moduleId === lid);
        if (!leaf || leaf.error || !leaf.content) {
          blockers.push(`Lá ${lid} của gói ${pid} bị chặn: ${leaf?.error ?? "không đọc được"}.`);
          continue;
        }
        selectedLeafContents.push({ moduleId: leaf.moduleId, content: leaf.content });
        selectedLeafIds.push(leaf.moduleId);
        loadedFiles.push(leaf.source);
      }
    }
  }

  // AIS 2.0 Core Service dispatch (serves both API and CLI Main adapters)
  const hasExplicitSearch = !directives.authoring && directives.searchSpans.length > 0;
  const needsExternalEvidence =
    hasExplicitSearch || (!directives.authoring && routeDecision.needsAis);

  let aisPacket: EvidencePacket = makeNotNeededPacket();
  if (needsExternalEvidence) {
    const requestedSpans = directives.searchSpans.map((s) => s.instruction);
    const question =
      requestedSpans.length > 0
        ? requestedSpans.join(" ; ")
        : routeDecision.aisScope || input.userText;

    if (snapshot.aisContent) {
      loadedFiles.push(snapshot.aisPath);
    }

    try {
      aisPacket = await executeAisCoreService({
        snapshot,
        question,
        requestedSpans,
        semanticScope: routeDecision.aisScope,
        bypassCache: hasExplicitSearch,
        aisSettings,
        fallbackSettings,
        aisCliProfile: input.aisCliProfile ?? null,
        localModelAdapter: usedRouterAdapter,
        fallbackApiAdapter,
        transport: input.aisTransport ?? null,
        fallbacks,
        onPhase: input.onPhase,
      });
    } catch (err) {
      const msg = err instanceof Error ? err.message : String(err);
      warnings.push(`AIS gặp lỗi thực thi: ${msg}`);
      aisPacket = makeNotExecutedPacket({
        reason: `Lỗi khi thực thi AIS: ${msg}`,
        requestedSpans,
        semanticScope: routeDecision.aisScope,
        bypassCache: hasExplicitSearch,
      });
    }
  }

  // Enforce /AT source boundary physically in messages array
  const finalMessages: ModelMessage[] =
    directives.authoring?.form === "/AT"
      ? [{ role: "user", content: input.userText }]
      : [...input.history, { role: "user", content: input.userText }];

  const finalInstructions = buildFinalInstructions({
    snapshot,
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
  input.onPhase?.(
    "generating",
    `Đã nạp: ${activeLabels}${aisPacket.status === "EXECUTED" ? " + AIS" : ""}. Đang tổng hợp câu trả lời…`
  );

  const mainAttempt = await runWithCliFallback({
    phase: "main",
    primaryAdapter: input.mainAdapter,
    fallbackApiAdapter,
    fallbackEnabled: fallbackSettings.enabled,
    onFallback: (rec) => {
      fallbacks.push(rec);
      input.onPhase?.("generating", `Main Fallback: ${rec.fromProfile} → ${rec.toProfile}…`);
    },
    execute: (adapter) =>
      adapter.stream(
        {
          instructions: finalInstructions,
          messages: finalMessages,
        },
        (delta) => {
          input.onDelta?.(delta);
        }
      ),
  });

  const trace: TurnTrace = {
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
