import type { TokenUsage } from "../adapters/types";
import type {
  AisSettings,
  EvidencePacket,
  FallbackRecord,
  FallbackSettings,
} from "../ais/types";

export type FileReader = (relPath: string) => Promise<string>;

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
  leaves: HubLeafSpec[];
  error?: string;
}

export interface HubSnapshot {
  loadedAt: string;
  routerVersion: string;
  catalogVersion: string;
  ciPath: string;
  ciContent: string;
  aisPath: string;
  aisContent?: string;
  aisError?: string;
  packages: HubPackageSpec[];
  verifiedFiles: string[];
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

export interface RouteDecision {
  selectedPackages: string[];
  selectedLeaves: Record<string, string[]>;
  needsAis: boolean;
  aisScope: string;
  reason: string;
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
}

export interface ChatSession {
  id: string;
  title: string;
  createdAt: string;
  updatedAt: string;
  messages: ChatMessage[];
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
}

export interface AppSettings {
  hubDir: string;
  activeMainProfileId: string;
  activeRouterProfileId: string | null;
  profiles: ProviderProfile[];
  ais?: AisSettings;
  fallback?: FallbackSettings;
}
