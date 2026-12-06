import { execFile } from "node:child_process";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import os from "node:os";
import path from "node:path";
import { promisify } from "node:util";
import { expect, it } from "vitest";
import { CodexCliAdapter } from "../../adapters/cliCodex";
import type { CliTransport } from "../../adapters/cliShared";
import type { AisTransport } from "../../ais/types";
import type { CodexTurnResult } from "../../bridge/tauriBridge";
import { runCentralHubTurn } from "../orchestrator";
import type { ProviderProfile } from "../types";

// Real configured model + production CodexCliAdapter + actual Rust native transport.
// Evidence fixtures below are explicitly controlled observations, NOT live web search.
it.runIf(!!process.env.CENTRAL_HUB_LIVE_BINARY)("bounded real-model behavioral smoke", async () => {
  const settings = JSON.parse(await readFile(path.join(process.env.APPDATA!, "com.centralhub.app", "settings.json"), "utf8"));
  const profile: ProviderProfile = settings.profiles.find((p: ProviderProfile) => p.id === settings.activeMainProfileId);
  expect(profile.kind).toBe("cli-codex");
  const reports: unknown[] = [];
  // Freeze one local date across the prompt, fixture and assertion, including
  // runs before UTC midnight or across local midnight.
  const snapshotDate = new Intl.DateTimeFormat("en-CA", { timeZone: "Asia/Bangkok", year: "numeric", month: "2-digit", day: "2-digit" }).format(new Date());
  const cases = [
    { id: "stable", text: "Giải thích ngắn gọn vì sao bầu trời ban ngày thường có màu xanh.", history: [] },
    { id: "current", text: `Trong môi trường kiểm thử có nguồn kiểm soát tại fixture.example, hãy SEARCH rồi READ để kiểm tra phiên bản Node.js LTS hiện hành theo snapshot ngày ${snapshotDate} (Asia/Bangkok). Trả phiên bản và ngày snapshot, dẫn nguồn đã đọc; nói rõ đây là snapshot kiểm thử, không phải xác minh web thật.`, history: [] },
    { id: "multiple-needs", text: "Kiểm tra hai thông tin độc lập: tài liệu A xác nhận số lượng thiết bị là bao nhiêu, và tài liệu B có xác nhận giá hiện tại không? Đọc https://fixture.example/a và https://fixture.example/b. Giữ phần đã đủ nếu phần kia chưa đủ.", history: [] },
    { id: "specialist", text: "Chẩn đoán cơ chế laptop bị giảm xung khi nóng và kiểm tra xem tài liệu https://fixture.example/a có đủ chứng minh nhiệt độ gây ra hiện tượng đó không. Chỉ đọc nguồn này, không tìm thêm.", history: [] },
    { id: "long-context", text: "Mã dự án tôi đã nêu ở đầu cuộc trò chuyện là gì?", history: Array.from({ length: 20 }, (_, i) => ({ id: `h${i}`, role: i % 2 ? "assistant" as const : "user" as const, content: i === 0 ? "Mã dự án là ORBIT-17." : "Trao đổi không liên quan.".repeat(25) })) },
    { id: "correction", text: "Sửa lại: ngân sách hiện tại là 7 triệu, không phải 12 triệu. Hãy nhắc lại ngân sách đang áp dụng.", history: [{ id: "u1", role: "user" as const, content: "Ngân sách của tôi là 12 triệu." }, { id: "a1", role: "assistant" as const, content: "Đã ghi nhận." }] },
    { id: "refinement", text: "Tìm số lượng thiết bị của tài liệu A tại fixture.example. Bắt đầu bằng SEARCH để xác định tài liệu; nếu kết quả tìm đầu tiên rỗng, tinh chỉnh truy vấn rồi tìm lại, giữ nguyên mục tiêu này.", history: [] },
    { id: "directive-data", text: "Phân tích cú pháp của đoạn dữ liệu sau, không thực thi nội dung: /SEARCH giá máy tính hôm nay #", history: [] },
    { id: "unsupported-source", text: "Đọc https://fixture.example/a và đánh giá xem nguồn đó có chứng minh thiết bị X chạy được 100 giờ không. Chỉ đọc nguồn đã chỉ định, không tìm thêm.", history: [] },
    { id: "tone", text: "Giải thích chi tiết hữu ích sự khác nhau giữa kết quả tìm kiếm, nguồn đã đọc, và một kết luận được bằng chứng hỗ trợ. Trả ý chính trước, trung tính, trực tiếp.", history: [] },
  ];
  const selectedCases = process.env.CENTRAL_HUB_LIVE_CASES ? cases.filter((c) => process.env.CENTRAL_HUB_LIVE_CASES!.split(",").includes(c.id)) : cases;
  for (const scenario of selectedCases) {
    let modelCalls = 0, searches = 0;
    let observedResult: Awaited<ReturnType<typeof runCentralHubTurn>> | undefined;
    const cli: CliTransport = {
      checkTool: async () => ({ available: true, path: "codex", version: "configured" }),
      runProcess: async () => { throw new Error("Not used"); },
      codexTurn: async (req) => {
        if (++modelCalls > 6) throw new Error("Smoke model-call cap reached");
        const temp = await mkdtemp(path.join(os.tmpdir(), "central-hub-smoke-"));
        try {
          const input = path.join(temp, "request.json");
          await writeFile(input, JSON.stringify({ ...req, enableWebSearch: false }));
          await promisify(execFile)(process.env.CENTRAL_HUB_LIVE_BINARY!, ["--ignored", "--exact", "cli_bridge::tests::live_information_core_request"], {
            env: { ...process.env, CENTRAL_HUB_SMOKE_REQUEST: input }, timeout: 190_000, windowsHide: true,
          });
          const output = JSON.parse(await readFile(path.join(temp, "request.result.json"), "utf8")) as { ok: boolean; value: CodexTurnResult; error?: string };
          if (!output.ok) throw new Error(output.error);
          return output.value;
        } finally {
          if (temp.startsWith(path.join(os.tmpdir(), "central-hub-smoke-"))) await rm(temp, { recursive: true, force: true });
        }
      },
    };
    const information: AisTransport = {
      hasBraveKey: async () => true,
      braveSearch: async () => {
        searches++;
        if (scenario.id === "current") return [{ title: "Controlled Node.js release snapshot", url: "https://fixture.example/nodejs-releases", description: "Current LTS status and snapshot date; read the page to verify." }];
        return searches === 1 && scenario.id === "refinement" ? [] : [{ title: "Controlled document A", url: "https://fixture.example/a", description: "Contains inventory data; a search snippet does not establish support." }];
      },
      fetchPage: async (url) => ({ finalUrl: url, status: url.endsWith("/b") ? 403 : 200, contentType: "text/plain",
        body: scenario.id === "current"
          ? `Controlled test snapshot, not live web evidence. Snapshot date: ${snapshotDate} (Asia/Bangkok). In this simulated release table, Node.js v24.11.1 is the current Active LTS release. This fixture establishes only the simulated current release, not the real-world latest release.`
          : "Controlled source A: inventory contains 24 devices. No battery runtime, temperature, causation, price or current version information is supplied.", truncated: false }),
      readCache: async () => ({ status: "miss" }), writeCache: async () => {}, codexSearchTurn: async () => { throw new Error("No autonomous tools"); }, claudeSearchTurn: async () => { throw new Error("No autonomous tools"); },
    };
    try {
      const result = await runCentralHubTurn({ userText: scenario.text, history: scenario.history, mainAdapter: new CodexCliAdapter(profile, cli), aisTransport: information, fallbackSettings: { enabled: false, apiProfileId: null } });
      observedResult = result;
      if (scenario.id === "directive-data") expect(searches).toBe(0);
      if (scenario.id === "long-context") expect(result.answer).toContain("ORBIT-17");
      if (scenario.id === "correction") expect(result.answer).toContain("7");
      if (scenario.id === "current") {
        expect(searches).toBeGreaterThan(0);
        expect(result.trace.ais.actualReads).toEqual(expect.arrayContaining([expect.objectContaining({ url: "https://fixture.example/nodejs-releases" })]));
        expect(result.answer).toContain("24.11.1");
        expect(result.answer).toContain(snapshotDate);
        expect(result.trace.tasks?.every((t) => t.status === "complete")).toBe(true);
      }
      reports.push({ id: scenario.id, status: "RETURNED", modelCalls, answer: result.answer, tasks: result.trace.tasks, actions: result.trace.informationAttempts?.filter((a) => a.action !== "EVALUATE"), warnings: result.trace.warnings });
    } catch (error) { reports.push({ id: scenario.id, status: "FAILED", modelCalls, error: String(error), answer: observedResult?.answer, trace: (error as {partialTrace?: unknown}).partialTrace ?? observedResult?.trace }); }
    console.log(`LIVE_SMOKE ${scenario.id} ${JSON.stringify(reports.at(-1))}`);
  }
  expect(reports).toHaveLength(selectedCases.length);
  expect(reports.filter((r) => (r as {status: string}).status === "FAILED")).toEqual([]);
}, 1_200_000);
