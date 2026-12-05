import http from "node:http";
import { afterAll,beforeAll,describe,expect,it } from "vitest";
import { isClaimSupportEligible,validateEvidenceExtraction } from "../citationAndBoundary";
import type { EvidenceSource } from "../types";
import { extractReadableText } from "../htmlAndChunk";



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
  it("retains actual loopback extraction and HTTP failure distinction", async () => {
    const page = await fetch(`${baseUrl}/ok-page`);
    expect(page.status).toBe(200);
    expect(extractReadableText(await page.text())).toContain("80Wh");
    const denied = await fetch(`${baseUrl}/forbidden-page`);
    expect(denied.status).toBe(403);
  });
});
