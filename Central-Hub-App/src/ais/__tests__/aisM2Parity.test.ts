import http from "node:http";
import { afterAll, beforeAll, describe, expect, it } from "vitest";
import type { ModelAdapter, ModelRequest, ModelResponse } from "../../adapters/types";
import { createV22FixtureFiles, readerFromMap } from "../../hub/__tests__/fixtures";
import { runCentralHubTurn } from "../../hub/orchestrator";
import type { ProviderProfile } from "../../hub/types";
import {
  AisPartialFailureError,
  formatEvidenceForHub,
  runCliNativeAis,
  runLocalPipelineAis,
  runLocalToolLoopAis,
} from "../aisEngine";
import { isClaimSupportEligible, validateEvidenceExtraction } from "../citationAndBoundary";
import {
  buildAisSearchContract,
  createMinimalAisContract,
  validateAndNormalizeAisContract,
} from "../contract";
import { collectClaudeStreamTraceEvent, type ClaudeTraceAccumulator } from "../tauriAisTransport";
import type { AisSearchContract, AisTransport, EvidenceSource, PartialAisEvidence } from "../types";

const API_PROFILE: ProviderProfile = {
  id: "api-m2",
  name: "OpenAI API",
  kind: "openai-compatible",
  baseUrl: "https://example.invalid/v1",
  model: "gpt-4.1-mini",
  apiMode: "chat_completions",
  secretRef: "",
  supportsTemperature: false,
  supportsJsonMode: true,
  streaming: true,
};

const CODEX_PROFILE: ProviderProfile = {
  id: "codex-m2",
  name: "Codex CLI",
  kind: "cli-codex",
  baseUrl: "",
  model: "gpt-6.1-sol",
  apiMode: "responses",
  secretRef: "",
  supportsTemperature: false,
  supportsJsonMode: true,
  streaming: true,
};

function makeAdapter(profile: ProviderProfile, fn: (req: ModelRequest) => string): ModelAdapter {
  return {
    profile,
    async complete(req: ModelRequest): Promise<ModelResponse> {
      return { text: fn(req), model: profile.model, usage: { inputTokens: 80, outputTokens: 20, totalTokens: 100 } };
    },
    async stream(req: ModelRequest, onDelta: (d: string) => void): Promise<ModelResponse> {
      const text = fn(req);
      onDelta(text);
      return { text, model: profile.model, usage: { inputTokens: 100, outputTokens: 30, totalTokens: 130 } };
    },
    async testConnection() {
      return { ok: true, detail: "ok" };
    },
  };
}

function makeRichContractJson(overrides: Record<string, unknown> = {}): string {
  return JSON.stringify({
    delegated_operation: "VERIFY_RELEASE_DATE",
    delegated_stage: "EVIDENCE_COLLECTION",
    evidence_purpose: "Check official Python 3.13 release date",
    mode: "VERIFY",
    depth: "THOROUGH",
    question: {
      target: "Official Python 3.13.0 release date",
      time_version: "Python 3.13.0 / 2024+",
      conditions: ["stable final release only"],
      inclusions: ["python.org release page"],
      exclusions: ["beta or RC dates"],
    },
    known: {
      roles: ["user_claim"],
      facts: [],
      definitions: ["final release = non-prerelease"],
      assumptions: [],
      supplied_sources: [],
    },
    decisive_unknowns: ["exact final release date on python.org"],
    source_authority: {
      required_type: "official provider documentation (python.org)",
      evidentiary_scope: "matching Python 3.13.0 final release page",
    },
    update_scope: {
      allowed: ["release_date"],
      protected: ["target_version=3.13.0", "user_goal"],
    },
    stop_condition: "Official python.org final release page read and corroborated or limit reached",
    research_strategy: {
      quality_target: "Primary python.org release page + corroboration",
      coverage_expectations: "Verify exact final date and rule out beta/RC confusion",
    },
    fresh_execution_required: true,
    explicit_reuse_allowed: false,
    ...overrides,
  });
}

describe("M2 Acceptance A — Shared AisSearchContract across all 3 executors", () => {
  it("builds ONE contract with UNKNOWN preserved for unspecified fields and rejects DIRECT mode", async () => {
    const classifier = makeAdapter(API_PROFILE, () =>
      JSON.stringify({
        delegated_operation: "",
        delegated_stage: "",
        evidence_purpose: "Check release",
        mode: "VERIFY",
        depth: "NORMAL",
        question: {
          target: "Python 3.13 release date",
          time_version: "",
          conditions: [],
          inclusions: [],
          exclusions: [],
        },
        known: { roles: [], facts: [], definitions: [], assumptions: [], supplied_sources: [] },
        decisive_unknowns: ["release date"],
        source_authority: { required_type: "", evidentiary_scope: "" },
        update_scope: { allowed: [], protected: ["user_budget"] },
        stop_condition: "",
        research_strategy: { quality_target: "", coverage_expectations: "" },
        fresh_execution_required: false,
        explicit_reuse_allowed: false,
      })
    );

    const { contract } = await buildAisSearchContract({
      classifierAdapter: classifier,
      userText: "Kiểm chứng ngày phát hành Python 3.13",
      delegatedQuestion: "Python 3.13 release date",
      requestedSpans: [],
      semanticScope: "Python 3.13",
    });

    expect(contract.mode).toBe("VERIFY");
    expect(contract.depth).toBe("NORMAL");
    expect(contract.delegatedOperation).toBe("UNKNOWN");
    expect(contract.delegatedStage).toBe("UNKNOWN");
    expect(contract.question.timeVersion).toBe("UNKNOWN");
    expect(contract.sourceAuthority.requiredType).toBe("UNKNOWN");
    expect(contract.updateScope.protected).toEqual(["user_budget"]);

    // Reject DIRECT mode explicitly
    expect(() =>
      validateAndNormalizeAisContract(
        { mode: "DIRECT", depth: "NORMAL", question: { target: "x" } },
        "x",
        []
      )
    ).toThrow(/VERIFY\/RESEARCH\/EXPLORE/);
  });

  it("propagates the exact same contract fields into cli_native, local_pipeline, and local_tool_loop", async () => {
    const seenInstructions: Record<string, string> = {};
    const contract = validateAndNormalizeAisContract(
      JSON.parse(makeRichContractJson()) as Record<string, unknown>,
      "Official Python 3.13.0 release date",
      []
    );

    const transport: AisTransport = {
      async hasBraveKey() {
        return true;
      },
      async braveSearch() {
        return [
          {
            title: "Python 3.13.0",
            url: "https://www.python.org/downloads/release/python-3130/",
            description: "Released Oct 7, 2024",
          },
        ];
      },
      async fetchPage(url) {
        return {
          finalUrl: url,
          status: 200,
          contentType: "text/html",
          body: "<html><body><main><p>Python 3.13.0 final release date: October 7, 2024.</p></main></body></html>",
          truncated: false,
        };
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn(params) {
        seenInstructions.cli_native = params.instructions;
        return {
          text: JSON.stringify({
            supported_findings: ["Python 3.13.0 phát hành ngày 7/10/2024 [S1]."],
            material_inferences: [],
            sources: [
              {
                index: 1,
                title: "Python 3.13.0",
                url: "https://www.python.org/downloads/release/python-3130/",
                read_level: "extracted_page",
              },
            ],
            conflicts: [],
            decisive_gaps: [],
          }),
          observedSearchQueries: ["python 3.13.0 release date"],
          observedSearchUrls: ["https://www.python.org/downloads/release/python-3130/"],
          observedReadUrls: ["https://www.python.org/downloads/release/python-3130/"],
        };
      },
      async claudeSearchTurn() {
        throw new Error("unused");
      },
    };

    const cliPacket = await runCliNativeAis({
      cliKind: "cli-codex",
      cliModel: "gpt-6.1-sol",
      cliProfileName: "Codex CLI",
      aisPipelineContract: "AIS 2.0",
      contract,
      transport,
    });

    const pipelineAdapter = makeAdapter(API_PROFILE, (req) => {
      if (req.instructions.includes("AIS 2.0 Evidence Extractor")) {
        seenInstructions.local_pipeline = req.instructions;
        return JSON.stringify({
          supported_findings: ["Python 3.13.0 phát hành ngày 7/10/2024 [S1]."],
          material_inferences: [],
          conflicts: [],
          decisive_gaps: [],
          sufficient: true,
          follow_up_query: "",
        });
      }
      return '{"rewritten_query":"Python 3.13.0 release date python.org"}';
    });

    const pipelinePacket = await runLocalPipelineAis({
      contract,
      braveSecretRef: "ais:brave",
      modelAdapter: pipelineAdapter,
      transport,
    });

    let toolStep = 0;
    const toolAdapter = makeAdapter(API_PROFILE, (req) => {
      seenInstructions.local_tool_loop = req.instructions;
      toolStep++;
      if (toolStep === 1) return '{"action":"ais_search","query":"Python 3.13.0 release date"}';
      if (toolStep === 2)
        return '{"action":"ais_read_url","url":"https://www.python.org/downloads/release/python-3130/"}';
      return '{"action":"done","supported_findings":["Python 3.13.0 phát hành ngày 7/10/2024 [S1]."],"material_inferences":[],"conflicts":[],"decisive_gaps":[]}';
    });

    const toolPacket = await runLocalToolLoopAis({
      aisPipelineContract: "AIS 2.0",
      contract,
      braveSecretRef: "ais:brave",
      modelAdapter: toolAdapter,
      transport,
    });

    for (const key of ["cli_native", "local_pipeline", "local_tool_loop"]) {
      expect(seenInstructions[key]).toContain("Mode: VERIFY | Depth: THOROUGH");
      expect(seenInstructions[key]).toContain("Time / version: Python 3.13.0 / 2024+");
      expect(seenInstructions[key]).toContain("official provider documentation (python.org)");
      expect(seenInstructions[key]).toContain("target_version=3.13.0");
      expect(seenInstructions[key]).toContain("beta or RC dates");
      expect(seenInstructions[key]).toContain("Fresh external execution required: true");
    }

    expect(cliPacket.contract).toEqual(contract);
    expect(pipelinePacket.contract).toEqual(contract);
    expect(toolPacket.contract).toEqual(contract);
  });
});

describe("M2 Acceptance B — Mode & Depth semantics via paraphrase (not keyword regex)", () => {
  it("classifies paraphrased VERIFY / RESEARCH (NORMAL/THOROUGH/EXTENSIVE) / EXPLORE and scales collection rounds by depth", async () => {
    // Paraphrase with ZERO literal words "deep"/"thorough"/"extensive"
    const extensiveClassifier = makeAdapter(API_PROFILE, () =>
      makeRichContractJson({
        mode: "RESEARCH",
        depth: "EXTENSIVE",
        question: {
          target: "So sánh kiến trúc bộ nhớ và băng thông của 3 dòng chip ARM máy chủ thế hệ mới",
          time_version: "2025-2026",
          conditions: [],
          inclusions: [],
          exclusions: [],
        },
        decisive_unknowns: ["nhánh chip A", "nhánh chip B", "nhánh chip C"],
      })
    );
    const { contract: extContract } = await buildAisSearchContract({
      classifierAdapter: extensiveClassifier,
      userText: "Hãy tìm hiểu nhiều nhánh khác nhau, đối chứng nhiều nguồn độc lập về 3 dòng chip ARM máy chủ mới nhất.",
      delegatedQuestion: "3 dòng chip ARM máy chủ",
      requestedSpans: [],
      semanticScope: "ARM server chips",
    });
    expect(extContract.mode).toBe("RESEARCH");
    expect(extContract.depth).toBe("EXTENSIVE");

    // Verify EXTENSIVE actually performs repeated guided search/read rounds (>2 rounds)
    let searchCalls = 0;
    const transport: AisTransport = {
      async hasBraveKey() {
        return true;
      },
      async braveSearch(q) {
        searchCalls++;
        return [
          {
            title: `Source ${searchCalls}`,
            url: `https://chip.example/branch-${searchCalls}`,
            description: `Info for ${q}`,
          },
        ];
      },
      async fetchPage(url) {
        return {
          finalUrl: url,
          status: 200,
          contentType: "text/html",
          body: `<html><body><p>Thông số băng thông bộ nhớ cho ${url} đạt 512 GB/s.</p></body></html>`,
          truncated: false,
        };
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn() {
        throw new Error("unused");
      },
      async claudeSearchTurn() {
        throw new Error("unused");
      },
    };

    let extractRound = 0;
    const multiBranchAdapter = makeAdapter(API_PROFILE, (req) => {
      if (req.instructions.includes("rewritten_query")) {
        return '{"rewritten_query":"chip ARM máy chủ nhánh 1"}';
      }
      extractRound++;
      if (extractRound < 3) {
        return JSON.stringify({
          supported_findings: [`Nhánh ${extractRound} đạt 512 GB/s [S${extractRound}].`],
          conflicts: [],
          decisive_gaps: [`Còn thiếu dữ liệu nhánh ${extractRound + 1}.`],
          sufficient: false,
          follow_up_query: `chip ARM máy chủ nhánh ${extractRound + 1}`,
        });
      }
      return JSON.stringify({
        supported_findings: [
          "Nhánh 1 đạt 512 GB/s [S1].",
          "Nhánh 2 đạt 512 GB/s [S2].",
          "Nhánh 3 đạt 512 GB/s [S3].",
        ],
        conflicts: [],
        decisive_gaps: [],
        sufficient: true,
        follow_up_query: "",
      });
    });

    const packet = await runLocalPipelineAis({
      contract: extContract,
      braveSecretRef: "ais:brave",
      modelAdapter: multiBranchAdapter,
      transport,
    });

    expect(searchCalls).toBe(3); // Ran 3 guided rounds and stopped early before max=4 once sufficient!
    expect(packet.status).toBe("EXECUTED");
    expect(packet.actualReads?.length).toBe(3);
  });
});

describe("M2 Acceptance C — Strict SEARCH HIT != SOURCE READ != CLAIM SUPPORT boundary", () => {
  it("enforces claim-support eligibility and rejects snippets, unread sources, and unsupported claims", () => {
    const sources: EvidenceSource[] = [
      { index: 1, title: "Hit only", url: "https://a.example", readLevel: "search_snippet_only", snippet: "Price $100" },
      { index: 2, title: "CLI hit", url: "https://b.example", readLevel: "cli_search_hit" },
      { index: 3, title: "Failed", url: "https://c.example", readLevel: "fetch_failed", error: "403" },
      { index: 4, title: "Real read", url: "https://d.example", readLevel: "extracted_page", content: "Official price is $120." },
      { index: 5, title: "Self report", url: "https://e.example", readLevel: "model_self_reported" },
    ];

    expect(isClaimSupportEligible(sources[0])).toBe(false);
    expect(isClaimSupportEligible(sources[1])).toBe(false);
    expect(isClaimSupportEligible(sources[2])).toBe(false);
    expect(isClaimSupportEligible(sources[3])).toBe(true);
    expect(isClaimSupportEligible(sources[4])).toBe(false);

    // Search hit / snippet only -> reject
    expect(
      validateEvidenceExtraction(
        { supportedFindings: ["Giá là 100 USD [S1]."], conflicts: [], decisiveGaps: [] },
        sources
      ).ok
    ).toBe(false);

    // CLI search hit (unobserved read) -> reject
    expect(
      validateEvidenceExtraction(
        { supportedFindings: ["Claim from search hit [S2]."], conflicts: [], decisiveGaps: [] },
        sources
      ).ok
    ).toBe(false);

    // Failed fetch -> reject
    expect(
      validateEvidenceExtraction(
        { supportedFindings: ["Claim from failed fetch [S3]."], conflicts: [], decisiveGaps: [] },
        sources
      ).ok
    ).toBe(false);

    // Model self-reported URL -> reject
    expect(
      validateEvidenceExtraction(
        { supportedFindings: ["Claim from self-reported [S5]."], conflicts: [], decisiveGaps: [] },
        sources
      ).ok
    ).toBe(false);

    // Actual read + valid citation -> allowed
    expect(
      validateEvidenceExtraction(
        { supportedFindings: ["Official price is $120 [S4]."], conflicts: [], decisiveGaps: [] },
        sources
      ).ok
    ).toBe(true);

    // Source read but evidence does not support claim -> reject
    expect(
      validateEvidenceExtraction(
        {
          supportedFindings: ["Unsupported claim [S4]."],
          conflicts: [],
          decisiveGaps: [],
          claimChecks: [{ claim: "Unsupported claim", sourceIds: [4], supportedByEvidence: false }],
        },
        sources
      ).ok
    ).toBe(false);
  });
});

describe("M2 Acceptance D — CLI Native observability (host trace != model self-report)", () => {
  it("keeps SEARCH=UNKNOWN and READ=UNKNOWN (never NOT_EXECUTED) when attempt ran without host trace", async () => {
    const contract = createMinimalAisContract({ target: "Current GPU price" });
    const transport: AisTransport = {
      async hasBraveKey() {
        return false;
      },
      async braveSearch() {
        return [];
      },
      async fetchPage() {
        throw new Error("unused");
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn() {
        return {
          text: JSON.stringify({
            supported_findings: ["I searched and found GPU costs $999 [S1]."],
            material_inferences: [],
            sources: [{ index: 1, title: "Claimed", url: "https://claimed.example", read_level: "extracted_page" }],
            conflicts: [],
            decisive_gaps: [],
          }),
          observedSearchQueries: [],
          observedSearchUrls: [],
          observedReadUrls: [],
        };
      },
      async claudeSearchTurn() {
        throw new Error("unused");
      },
    };

    const packet = await runCliNativeAis({
      cliKind: "cli-codex",
      cliModel: "gpt-6.1-sol",
      cliProfileName: "Codex CLI",
      aisPipelineContract: "AIS 2.0",
      contract,
      transport,
    });

    // Absence of host trace after submission != proof of non-execution
    expect(packet.status).toBe("PARTIAL");
    expect(packet.observedExecutor).toBe("UNKNOWN");
    expect(packet.supportedFindings).toEqual([]);
    expect(packet.actualReads).toEqual([]);
    expect(packet.actionsPerformed?.some((a) => a.action === "SEARCH" && a.status === "UNKNOWN")).toBe(true);
    expect(packet.actionsPerformed?.some((a) => a.action === "READ" && a.status === "UNKNOWN")).toBe(true);
    expect(packet.decisiveGaps.length).toBeGreaterThan(0);
    expect(packet.toolAccessLimits?.length).toBeGreaterThan(0);
    expect(packet.sources[0].readLevel).toBe("model_self_reported");
  });

  it("marks SEARCH=NOT_EXECUTED when CLI executable/tool is unavailable before submission", async () => {
    const adapter = makeAdapter(API_PROFILE, (req) => {
      if (req.instructions.includes("Root Semantic Router")) {
        return '{"hub":{"evidence":{"needed":true,"requirements":[{"id":"E1","scope":"GPU price"}]}},"portions":[{"id":"P1","scope":"Current GPU price","selected_packages":[],"evidence_requirement_ids":["E1"],"reason":"check"}]}';
      }
      if (req.instructions.includes("Search Contract Classifier")) {
        return makeRichContractJson({ mode: "RESEARCH", depth: "NORMAL" });
      }
      return "Không thể tìm kiếm ngoài vì CLI không khả dụng trước khi gửi yêu cầu.";
    });

    const transport: AisTransport = {
      async hasBraveKey() {
        return false;
      },
      async braveSearch() {
        throw new Error("unused");
      },
      async fetchPage() {
        throw new Error("unused");
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn() {
        throw new Error("Không tìm thấy 'codex' trong PATH hệ thống.");
      },
      async claudeSearchTurn() {
        throw new Error("unused");
      },
    };

    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "/SEARCH giá GPU hiện tại #",
      routerAdapter: adapter,
      mainAdapter: adapter,
      fallbackApiAdapter: null,
      aisCliProfile: CODEX_PROFILE,
      aisSettings: {
        preferredMode: "cli_native",
        preferredCliProfileId: CODEX_PROFILE.id,
        fallbackLocalMode: "local_pipeline",
        braveSecretRef: "ais:brave",
      },
      fallbackSettings: { enabled: false, apiProfileId: null },
      aisTransport: transport,
    });

    expect(res.trace.ais.status).toBe("NOT_EXECUTED");
    expect(res.trace.ais.supportedFindings).toEqual([]);
    expect(
      res.trace.ais.actionsPerformed?.some((a) => a.action === "SEARCH" && a.status === "NOT_EXECUTED")
    ).toBe(true);
  });

  it("marks SEARCH=EXECUTED and READ=UNKNOWN with zero supported findings when host observes search only", async () => {
    const contract = createMinimalAisContract({ target: "Python 3.13 release date" });
    const transport: AisTransport = {
      async hasBraveKey() {
        return false;
      },
      async braveSearch() {
        return [];
      },
      async fetchPage() {
        throw new Error("unused");
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn() {
        return {
          text: JSON.stringify({
            supported_findings: ["Python 3.13 released Oct 7, 2024 [S1]."],
            material_inferences: [],
            sources: [
              {
                index: 1,
                title: "Python 3.13",
                url: "https://www.python.org/downloads/release/python-3130/",
                read_level: "extracted_page",
              },
            ],
            conflicts: [],
            decisive_gaps: [],
          }),
          observedSearchQueries: ["python 3.13 release date"],
          observedSearchUrls: ["https://www.python.org/downloads/release/python-3130/"],
          observedReadUrls: [], // Host did NOT observe an actual source read!
        };
      },
      async claudeSearchTurn() {
        throw new Error("unused");
      },
    };

    const packet = await runCliNativeAis({
      cliKind: "cli-codex",
      cliModel: "gpt-6.1-sol",
      cliProfileName: "Codex CLI",
      aisPipelineContract: "AIS 2.0",
      contract,
      transport,
    });

    expect(packet.status).toBe("PARTIAL");
    expect(packet.supportedFindings).toEqual([]);
    expect(packet.actualReads).toEqual([]);
    expect(packet.sources[0].readLevel).toBe("cli_search_hit");
    expect(packet.actionsPerformed?.some((a) => a.action === "SEARCH" && a.status === "EXECUTED")).toBe(true);
    expect(packet.actionsPerformed?.some((a) => a.action === "READ" && a.status === "UNKNOWN")).toBe(true);
    expect(packet.toolAccessLimits?.length).toBeGreaterThan(0);
  });

  it("separates Claude WebSearch and WebFetch traces accurately", async () => {
    const acc: ClaudeTraceAccumulator = {
      observedSearchQueries: [],
      observedSearchUrls: [],
      observedReadUrls: [],
    };
    collectClaudeStreamTraceEvent(
      {
        type: "assistant",
        message: {
          content: [
            { type: "tool_use", name: "WebSearch", input: { query: "rust 1.90 release notes" } },
            { type: "tool_use", name: "WebFetch", input: { url: "https://blog.rust-lang.org/rust-1.90/" } },
          ],
        },
      },
      acc
    );
    expect(acc.observedSearchQueries).toEqual(["rust 1.90 release notes"]);
    expect(acc.observedReadUrls).toEqual(["https://blog.rust-lang.org/rust-1.90/"]);

    const contract = createMinimalAisContract({ target: "Rust 1.90 release notes" });
    const transport: AisTransport = {
      async hasBraveKey() {
        return false;
      },
      async braveSearch() {
        return [];
      },
      async fetchPage() {
        throw new Error("unused");
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn() {
        throw new Error("unused");
      },
      async claudeSearchTurn() {
        return {
          text: JSON.stringify({
            supported_findings: [
              "Rust 1.90 verified finding [S1].",
              "Unverified model-only finding [S2].",
            ],
            material_inferences: [],
            sources: [
              { index: 1, title: "Rust Blog", url: "https://blog.rust-lang.org/rust-1.90/", read_level: "extracted_page" },
              { index: 2, title: "Unobserved", url: "https://unobserved.example", read_level: "extracted_page" },
            ],
            conflicts: [],
            decisive_gaps: [],
          }),
          observedSearchQueries: acc.observedSearchQueries,
          observedSearchUrls: [],
          observedReadUrls: acc.observedReadUrls,
        };
      },
    };

    const packet = await runCliNativeAis({
      cliKind: "cli-claude",
      cliModel: "sonnet",
      cliProfileName: "Claude CLI",
      aisPipelineContract: "AIS 2.0",
      contract,
      transport,
    });

    // Only [S1] (host-observed WebFetch) qualifies; [S2] is dropped to decisiveGaps!
    expect(packet.supportedFindings).toEqual(["Rust 1.90 verified finding [S1]."]);
    expect(packet.actualReads?.map((s) => s.url)).toEqual(["https://blog.rust-lang.org/rust-1.90/"]);
    expect(packet.sources.find((s) => s.index === 2)?.readLevel).toBe("model_self_reported");
    expect(packet.decisiveGaps.some((g) => g.includes("Unverified model-only finding"))).toBe(true);
  });
});

describe("M2 Acceptance E, F, G — Natural refresh, stopping/coverage, scope lock & fallback preservation", () => {
  it("enforces natural-language refresh (bypassing stale cache) vs explicit reuse (honest CACHE_READ)", async () => {
    let braveCalls = 0;
    let cacheReads = 0;
    const transport: AisTransport = {
      async hasBraveKey() {
        return true;
      },
      async braveSearch() {
        braveCalls++;
        return [{ title: "Fresh", url: "https://fresh.example/p", description: "Fresh" }];
      },
      async fetchPage(url) {
        return {
          finalUrl: url,
          status: 200,
          contentType: "text/html",
          body: "<html><body><p>Giá cập nhật mới nhất hôm nay là 25 triệu.</p></body></html>",
          truncated: false,
        };
      },
      async readCache(ns) {
        cacheReads++;
        if (ns === "search") {
          return {
            status: "hit",
            data: JSON.stringify([{ title: "Stale", url: "https://stale.example/p", description: "Old" }]),
          };
        }
        return { status: "hit", data: "Giá cũ từ cache là 20 triệu." };
      },
      async writeCache() {},
      async codexSearchTurn() {
        throw new Error("unused");
      },
      async claudeSearchTurn() {
        throw new Error("unused");
      },
    };

    const extractAdapter = makeAdapter(API_PROFILE, (req) => {
      if (req.instructions.includes("rewritten_query")) return '{"rewritten_query":"giá laptop X"}';
      return '{"supported_findings":["Giá ghi nhận từ nguồn [S1]."],"conflicts":[],"decisive_gaps":[],"sufficient":true,"follow_up_query":""}';
    });

    // 1. Natural-language refresh (no /SEARCH slash command, freshExecutionRequired=true)
    const refreshContract = createMinimalAisContract({
      target: "xem giá laptop X bây giờ",
      freshExecutionRequired: true,
      explicitReuseAllowed: false,
    });
    const refreshPacket = await runLocalPipelineAis({
      contract: refreshContract,
      braveSecretRef: "ais:brave",
      modelAdapter: extractAdapter,
      transport,
    });
    expect(braveCalls).toBe(1);
    expect(cacheReads).toBe(0);
    expect(refreshPacket.bypassCache).toBe(true);
    expect(refreshPacket.actionsPerformed?.some((a) => a.action === "SEARCH" && a.status === "EXECUTED")).toBe(true);

    // 2. Explicit reuse allowed (freshExecutionRequired=false, explicitReuseAllowed=true)
    braveCalls = 0;
    cacheReads = 0;
    const reuseContract = createMinimalAisContract({
      target: "giải thích lại giá laptop X từ kết quả cũ",
      freshExecutionRequired: false,
      explicitReuseAllowed: true,
    });
    const reusePacket = await runLocalPipelineAis({
      contract: reuseContract,
      braveSecretRef: "ais:brave",
      modelAdapter: extractAdapter,
      transport,
    });
    expect(braveCalls).toBe(0);
    expect(cacheReads).toBeGreaterThan(0);
    expect(reusePacket.cacheHits).toBeGreaterThan(0);
    expect(reusePacket.actionsPerformed?.some((a) => a.action === "CACHE_READ")).toBe(true);
    expect(reusePacket.actionsPerformed?.some((a) => a.action === "SEARCH")).toBe(false);
  });

  it("returns PARTIAL with open gap when budget exhausts and blocks unapproved target shift in tool loop", async () => {
    let step = 0;
    const loopAdapter = makeAdapter(API_PROFILE, () => {
      step++;
      if (step === 1) {
        // Attempt material target shift without contract_update -> must be blocked
        return '{"action":"ais_search","query":"ancient roman pottery recipes"}';
      }
      // Always try to search without ever reading -> hits NORMAL maxSteps=5
      return `{"action":"ais_search","query":"python 3.13 benchmark ${step}"}`;
    });

    const searched: string[] = [];
    const transport: AisTransport = {
      async hasBraveKey() {
        return true;
      },
      async braveSearch(q) {
        searched.push(q);
        return [{ title: "Hit", url: "https://bench.example", description: "snippet" }];
      },
      async fetchPage() {
        throw new Error("unused");
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn() {
        throw new Error("unused");
      },
      async claudeSearchTurn() {
        throw new Error("unused");
      },
    };

    const contract = createMinimalAisContract({
      target: "python 3.13 benchmark",
      depth: "NORMAL",
    });
    const packet = await runLocalToolLoopAis({
      aisPipelineContract: "AIS 2.0",
      contract,
      braveSecretRef: "ais:brave",
      modelAdapter: loopAdapter,
      transport,
    });

    expect(searched.some((q) => q.includes("roman pottery"))).toBe(false); // Scope lock blocked shift!
    expect(packet.status).toBe("PARTIAL");
    expect(packet.supportedFindings).toEqual([]);
    expect(packet.decisiveGaps.length).toBeGreaterThan(0);
    expect(packet.toolAccessLimits?.some((l) => l.includes("5 bước"))).toBe(true);
  });

  it("preserves contract and completed valid partial evidence on CLI -> Local fallback (TOOL DOWNGRADE != RESEARCH RESET)", async () => {
    const partialFromCli: PartialAisEvidence = {
      queries: ["python 3.13 official changelog"],
      sources: [
        {
          index: 1,
          title: "Python 3.13 Docs",
          url: "https://docs.python.org/3.13/whatsnew/3.13.html",
          readLevel: "verified_cli_read",
        },
      ],
      supportedFindings: ["Python 3.13 bổ sung free-threaded build thử nghiệm [S1]."],
      conflicts: [],
      decisiveGaps: ["Chưa xác minh ngày phát hành chính thức 3.13.0 trên python.org."],
      materialInferences: [],
      actionsPerformed: [
        {
          action: "READ",
          target: "https://docs.python.org/3.13/whatsnew/3.13.html",
          executor: "cli_native (Codex CLI)",
          status: "EXECUTED",
          evidenceBasis: "host cli-codex trace observed explicit page read before quota limit",
        },
      ],
      toolAccessLimits: [],
    };

    const apiAdapter = makeAdapter(API_PROFILE, (req) => {
      if (req.instructions.includes("Root Semantic Router")) {
        return '{"hub":{"evidence":{"needed":true,"requirements":[{"id":"E1","scope":"Python 3.13 release"}]}},"portions":[{"id":"P1","scope":"Python 3.13 features and release date","selected_packages":[],"evidence_requirement_ids":["E1"],"reason":"verify"}]}';
      }
      if (req.instructions.includes("Search Contract Classifier")) {
        return makeRichContractJson();
      }
      if (req.instructions.includes("rewritten_query")) {
        return '{"rewritten_query":"Python 3.13.0 final release date python.org"}';
      }
      if (req.instructions.includes("AIS 2.0 Evidence Extractor")) {
        return JSON.stringify({
          supported_findings: ["Python 3.13.0 phát hành chính thức ngày 7/10/2024 [S2]."],
          material_inferences: [],
          conflicts: [],
          decisive_gaps: [],
          sufficient: true,
          follow_up_query: "",
        });
      }
      return "Đã tổng hợp cả 2 bằng chứng [S1] và [S2].";
    });

    const transport: AisTransport = {
      async hasBraveKey() {
        return true;
      },
      async braveSearch() {
        return [
          {
            title: "Python 3.13.0 Release",
            url: "https://www.python.org/downloads/release/python-3130/",
            description: "Oct 7, 2024",
          },
        ];
      },
      async fetchPage(url) {
        return {
          finalUrl: url,
          status: 200,
          contentType: "text/html",
          body: "<html><body><main><p>Python 3.13.0 final release date: October 7, 2024.</p></main></body></html>",
          truncated: false,
        };
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn() {
        throw new AisPartialFailureError("Rate limit exceeded (429) for 5-hour window", partialFromCli);
      },
      async claudeSearchTurn() {
        throw new Error("unused");
      },
    };

    const res = await runCentralHubTurn({
      readFile: readerFromMap(createV22FixtureFiles()),
      history: [],
      userText: "Kiểm tra lại chi tiết tính năng và ngày phát hành chính thức Python 3.13.0.",
      routerAdapter: apiAdapter,
      mainAdapter: apiAdapter,
      fallbackApiAdapter: apiAdapter,
      aisCliProfile: CODEX_PROFILE,
      aisSettings: {
        preferredMode: "cli_native",
        preferredCliProfileId: CODEX_PROFILE.id,
        fallbackLocalMode: "local_pipeline",
        braveSecretRef: "ais:brave",
      },
      fallbackSettings: { enabled: true, apiProfileId: API_PROFILE.id },
      aisTransport: transport,
    });

    expect(res.trace.fallbacks.length).toBe(1);
    expect(res.trace.ais.status).toBe("EXECUTED");
    // Contract preserved identically across downgrade
    expect(res.trace.ais.contract?.mode).toBe("VERIFY");
    expect(res.trace.ais.contract?.depth).toBe("THOROUGH");
    expect(res.trace.ais.contract?.updateScope.protected).toEqual(["target_version=3.13.0", "user_goal"]);
    expect(res.trace.ais.qualityTarget).toBe("Primary python.org release page + corroboration");
    // Prior valid completed evidence [S1] retained AND new evidence [S2] merged!
    expect(res.trace.ais.supportedFindings).toContain(
      "Python 3.13 bổ sung free-threaded build thử nghiệm [S1]."
    );
    expect(res.trace.ais.supportedFindings).toContain(
      "Python 3.13.0 phát hành chính thức ngày 7/10/2024 [S2]."
    );
    expect(res.trace.ais.actualReads?.length).toBe(2);
    expect(res.trace.ais.actionsPerformed?.some((a) => a.executor.includes("Codex CLI"))).toBe(true);
    expect(res.trace.ais.actionsPerformed?.some((a) => a.executor.includes("local_pipeline"))).toBe(true);
  });
});

describe("M2 Local Integration (FIXTURE — real loopback HTTP page fetch)", () => {
  let server: http.Server;
  let baseUrl = "";

  beforeAll(async () => {
    server = http.createServer((req, res) => {
      if (req.url === "/ok-page") {
        res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
        res.end("<html><body><main><h1>Spec</h1><p>Pin laptop mẫu Z đạt dung lượng 80Wh.</p></main></body></html>");
        return;
      }
      if (req.url === "/forbidden-page") {
        res.writeHead(403, { "Content-Type": "text/plain" });
        res.end("Forbidden");
        return;
      }
      res.writeHead(404);
      res.end("Not found");
    });
    await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", () => resolve()));
    const addr = server.address();
    if (!addr || typeof addr === "string") throw new Error("bind failed");
    baseUrl = `http://127.0.0.1:${addr.port}`;
  });

  afterAll(async () => {
    await new Promise<void>((resolve) => server.close(() => resolve()));
  });

  it("handles real loopback HTML read vs HTTP 403 snippet-only and formats full AIS 2.0 EvidencePacket", async () => {
    const transport: AisTransport = {
      async hasBraveKey() {
        return true;
      },
      async braveSearch() {
        return [
          { title: "Blocked Page", url: `${baseUrl}/forbidden-page`, description: "Snippet says 99Wh" },
          { title: "Readable Page", url: `${baseUrl}/ok-page`, description: "Snippet says 80Wh" },
        ];
      },
      async fetchPage(url) {
        const r = await fetch(url);
        if (!r.ok) throw new Error(`HTTP ${r.status}`);
        return {
          finalUrl: r.url,
          status: r.status,
          contentType: r.headers.get("content-type") ?? "text/html",
          body: await r.text(),
          truncated: false,
        };
      },
      async readCache() {
        return { status: "miss" };
      },
      async writeCache() {},
      async codexSearchTurn() {
        throw new Error("unused");
      },
      async claudeSearchTurn() {
        throw new Error("unused");
      },
    };

    const adapter = makeAdapter(API_PROFILE, (req) => {
      if (req.instructions.includes("rewritten_query")) return '{"rewritten_query":"pin laptop Z"}';
      return JSON.stringify({
        supported_findings: ["Pin laptop mẫu Z đạt dung lượng 80Wh [S2]."],
        material_inferences: ["Nguồn [S1] bị chặn nên không thể đối chiếu con số 99Wh."],
        conflicts: [],
        decisive_gaps: [],
        sufficient: true,
        follow_up_query: "",
      });
    });

    const contract: AisSearchContract = createMinimalAisContract({
      target: "dung lượng pin laptop Z",
      mode: "VERIFY",
      depth: "NORMAL",
      freshExecutionRequired: true,
    });

    const packet = await runLocalPipelineAis({
      contract,
      braveSecretRef: "ais:brave",
      modelAdapter: adapter,
      transport,
    });

    expect(packet.status).toBe("EXECUTED");
    expect(packet.sources.find((s) => s.url.endsWith("/forbidden-page"))?.readLevel).toBe(
      "search_snippet_only"
    );
    expect(packet.actualReads?.map((s) => s.url)).toEqual([`${baseUrl}/ok-page`]);
    // The HTTP request was dispatched; 403 establishes no successful source read, not non-dispatch.
    expect(packet.actionsPerformed?.some((a) => a.action === "READ" && a.status === "UNKNOWN")).toBe(true);
    expect(packet.actionsPerformed?.some((a) => a.action === "READ" && a.status === "EXECUTED")).toBe(true);

    const formatted = formatEvidenceForHub(packet);
    expect(formatted).toContain("Mode / Depth: VERIFY / NORMAL");
    expect(formatted).toContain("Observed executor:");
    expect(formatted).toContain("Actual source reads (claim-support eligible):");
    expect(formatted).toContain("Discovery hits / unreadable sources (NOT eligible for claim support):");
    expect(formatted).toContain("Material inferences (separate from direct support):");
    expect(formatted).toContain("Actions performed (per-action status & evidence basis):");
  });
});
