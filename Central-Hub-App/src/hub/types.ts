import type { TokenUsage, UsageCoverage } from "../adapters/types";
import type {
  AisSettings,
  EvidencePacket,
  FallbackRecord,
  FallbackSettings,
} from "../ais/types";

export type FileReader = (relPath: string) => Promise<string>;

export type ExecutionState =
  | "not_executed"
  | "execution_started"
  | "executed_success"
  | "executed_failed"
  | "execution_unknown";

export interface ReadEvidence {
  relPath: string;
  moduleId: string;
  packageId?: string;
  runtimeRole: string;
  status: string;
  version: string;
  byteLength: number;
}

export interface CoreContractBinding {
  file: string;
  moduleId: string;
  runtimeRole: string;
  status: string;
  version: string;
}

export interface LoadedControlFile {
  relPath: string;
  moduleId: string;
  packageId?: string;
  runtimeRole: string;
  status: string;
  version: string;
  content: string;
}

export interface HubLeafSpec {
  moduleId: string;
  role: string;
  status: string;
  version: string;
  source: string;
  content?: string;
  readEvidence?: ReadEvidence;
  error?: string;
}

export interface HubPackageSpec {
  packageId: string;
  entrypointModuleId: string;
  runtimeRole: string;
  status: string;
  version: string;
  applicability: string;
  source: string;
  requires: string[];
  content?: string;
  readEvidence?: ReadEvidence;
  leaves: HubLeafSpec[];
  error?: string;
}

export interface HubSnapshot {
  loadedAt: string;
  routerVersion: string;
  architectureVersion: string;
  catalogVersion: string;
  ciPath: string;
  ciContent: string;
  architecturePath: string;
  architectureContent: string;
  aisBinding: CoreContractBinding | null;
  aisPath: string;
  aisContent?: string;
  aisReadEvidence?: ReadEvidence;
  aisError?: string;
  packages: HubPackageSpec[];
  verifiedFiles: string[];
  readEvidence: ReadEvidence[];
  errors: string[];
}

export type AuthoringForm = "/AT" | "/AT P1" | "/AT P2";

export interface AuthoringDirective {
  form: AuthoringForm;
  body: string;
}

export interface SearchDirectiveSpan {
  instruction: string;
}

export interface ParsedDirectives {
  authoring: AuthoringDirective | null;
  authoringRejectedReason: string | null;
  searchSpans: SearchDirectiveSpan[];
  searchWarnings: string[];
}

export interface HubEvidenceRequirement {
  id: string;
  scope: string;
}

export interface HubEvidenceDecision {
  needed: boolean;
  requirements: HubEvidenceRequirement[];
}

export interface PortionRoute {
  id: string;
  scope: string;
  selectedPackages: string[];
  evidenceRequirementIds: string[];
  needsAis: boolean;
  aisScope: string;
  evidenceBlockers?: string[];
  reason: string;
}

export interface RouteDecision {
  hubEvidence: HubEvidenceDecision;
  portions: PortionRoute[];
  selectedPackages: string[];
  needsAis: boolean;
  aisScope: string;
  evidenceBlockers?: string[];
  reason: string;
}

export interface DependencyEdge {
  from: string;
  to: string;
}

export interface PortionResolution {
  id: string;
  scope: string;
  reason: string;
  requestedPackages: string[];
  resolvedPackages: string[];
  directDependencyEdges: DependencyEdge[];
  selectedLeaves: Record<string, string[]>;
  evidenceRequirementIds?: string[];
  needsAis: boolean;
  aisScope: string;
  status: "ready" | "partial_blocked" | "blocked";
  blockers: string[];
}

export interface ExecutionStepRecord {
  seq: number;
  phase: "source_load" | "router" | "package_leaf_select" | "ais" | "main";
  portionId?: string;
  executorId: string;
  executorKind: ProviderKind | "deterministic" | "ais_service";
  state: ExecutionState;
  detail?: string;
}

export interface ExecutorCapabilities {
  supportsStreaming: boolean;
  supportsTemperature: boolean;
  supportsJsonMode: boolean;
  supportsJsonSchema: boolean;
  supportsNativeWebSearch: boolean;
  networkBoundary: "native_bound_http" | "external_cli_subprocess";
}

export type AisExecutionNotice = EvidencePacket;

export type TurnPhase =
  | "loading_hub"
  | "parsing_directives"
  | "routing"
  | "ais_running"
  | "generating"
  | "done"
  | "error";

export interface TurnTrace {
  turnId?: string;
  historyContextMode?: HistoryContextMode;
  historyMessageCount?: number;
  historyPayloadBytes?: number;
  usageCompleteness?: UsageCoverage;
  aisElapsedMs?: number;
  startedAt: string;
  elapsedMs: number;
  routerProfileName: string;
  routerModel: string;
  mainProfileName: string;
  mainModel: string;
  authoringForm: AuthoringForm | null;
  selectedPackages: string[];
  selectedLeaves: string[];
  loadedFiles: string[];
  portions?: PortionResolution[];
  readEvidence?: ReadEvidence[];
  executionState?: ExecutionState;
  executionSteps?: ExecutionStepRecord[];
  mainCapabilities?: ExecutorCapabilities;
  hubEvidence?: HubEvidenceDecision;
  ais: EvidencePacket;
  routeReason: string;
  routerUsage?: TokenUsage;
  aisUsage?: TokenUsage;
  mainUsage?: TokenUsage;
  totalUsage?: TokenUsage;
  fallbacks: FallbackRecord[];
  warnings: string[];
  blockers: string[];
}

export interface ChatMessage {
  id: string;
  role: "user" | "assistant";
  content: string;
  createdAt: string;
  trace?: TurnTrace;
  error?: string;
  retryText?: string;
  executionState?: ExecutionState;
}

export type HistoryContextMode = "full" | "boundary";

export interface ChatSession {
  id: string;
  title: string;
  createdAt: string;
  updatedAt: string;
  messages: ChatMessage[];
  historyContextMode?: HistoryContextMode;
  contextBoundaryAfterMessageId?: string;
}

export type ApiMode = "chat_completions" | "responses";

export type ProviderKind = "openai-compatible" | "cli-codex" | "cli-claude";

export interface ProviderProfile {
  id: string;
  name: string;
  kind: ProviderKind;
  baseUrl: string;
  model: string;
  apiMode: ApiMode;
  secretRef: string;
  supportsTemperature: boolean;
  supportsJsonMode: boolean;
  streaming: boolean;
  localBudget?: LocalTokenBudget;
}

export type UiLanguage = "en" | "vi";

export interface LocalTokenBudget {
  enabled: boolean;
  tokenBudget: number | null;
  cycle: "daily" | "monthly" | "manual";
  warnRemainingPercent: number;
  hardBlockEnabled: boolean;
  blockRemainingPercent: number;
  manualResetAt?: string;
}

export interface AppSettings {
  uiLanguage?: UiLanguage;
  hubDir: string;
  activeMainProfileId: string;
  activeRouterProfileId: string | null;
  profiles: ProviderProfile[];
  ais?: AisSettings;
  fallback?: FallbackSettings;
}
