import type {
  HubEvidenceDecision,
  HubEvidenceRequirement,
  HubPackageSpec,
  HubSnapshot,
  PortionRoute,
  RouteDecision,
} from "./types";

/**
 * Combined Hub/Router schema for ONE physical semantic model call with explicit ownership split:
 * - hub.evidence: owned by Hub CI (decides material external evidence need & bounded requirements)
 * - portions: owned by Root Router (splits portions, admits top-level packages, dispatches Hub-owned requirement IDs)
 * Root Router owns NO global leaf inventory and NEVER selects package leaves.
 */
export const ROUTE_JSON_SCHEMA = {
  type: "object",
  additionalProperties: false,
  required: ["hub", "portions"],
  properties: {
    hub: {
      type: "object",
      additionalProperties: false,
      required: ["evidence"],
      properties: {
        evidence: {
          type: "object",
          additionalProperties: false,
          required: ["needed", "requirements"],
          properties: {
            needed: { type: "boolean" },
            requirements: {
              type: "array",
              items: {
                type: "object",
                additionalProperties: false,
                required: ["id", "scope"],
                properties: {
                  id: { type: "string" },
                  scope: { type: "string" },
                },
              },
            },
          },
        },
      },
    },
    portions: {
      type: "array",
      items: {
        type: "object",
        additionalProperties: false,
        required: ["id", "scope", "selected_packages", "evidence_requirement_ids", "reason"],
        properties: {
          id: { type: "string" },
          scope: { type: "string" },
          selected_packages: {
            type: "array",
            items: { type: "string" },
          },
          evidence_requirement_ids: {
            type: "array",
            items: { type: "string" },
          },
          reason: { type: "string" },
        },
      },
    },
  },
} as const;

/**
 * Package-local leaf selection schema: invoked ONLY after a growing package entrypoint
 * has been admitted and verified via SOURCE_RESOLUTION.
 */
export const PACKAGE_LEAF_JSON_SCHEMA = {
  type: "object",
  additionalProperties: false,
  required: ["selected_leaf_ids", "reason"],
  properties: {
    selected_leaf_ids: {
      type: "array",
      items: { type: "string" },
    },
    reason: { type: "string" },
  },
} as const;

/**
 * Build a compact combined Hub/Router prompt derived solely from HUB_PACKAGE_CATALOG_v2.2.yaml.
 * Applies NO global leaf inventory — packages own their own leaf selection.
 */
export function buildCompactRouterPrompt(snapshot: HubSnapshot): string {
  const packageLines = snapshot.packages
    .filter((pkg) => pkg.packageId !== "HUB-PKG-AUTHORING") // /AT is parsed deterministically in code
    .map((pkg) => `- ${pkg.packageId} (${pkg.runtimeRole}): ${pkg.applicability}`)
    .join("\n");

  return [
    "This single structured pass performs TWO strictly separated responsibilities:",
    "",
    "ROLE 1 — Hub CI Semantic Evidence Decision (hub.evidence):",
    "- Hub CI owns whether external evidence is materially required.",
    "- Set hub.evidence.needed=true ONLY for material factual dependencies, changing/recent facts, product price/stock/specs verification, source-dependent claims, or explicit natural-language web lookup requests.",
    "- When needed=true, define bounded items in hub.evidence.requirements as [{\"id\":\"E1\",\"scope\":\"...\"}] (keep independent evidence questions separate; do NOT construct AIS search_contract strategy, queries, or modes).",
    "- When needed=false, return hub.evidence.requirements: []. (Note: explicit /SEARCH ... # directives are deterministically admitted by the host and cannot be vetoed.)",
    "",
    "ROLE 2 — Central Hub v2.2 Root Semantic Router (portions):",
    "- Split the current request into independent task portions (P1, P2, ...).",
    "- For EACH portion, select ONLY the registered top-level packages materially needed for that portion.",
    "- Ordinary chat, simple explanations, translation, writing or lightweight questions need NO package (selected_packages: []).",
    "- Reassess package selection fresh every turn. Prior conversation context helps resolve references and topic continuity, NEVER carries over old package activation automatically.",
    "- Never select HUB-PKG-AUTHORING here (handled deterministically by /AT parser). Do NOT select leaf modules.",
    "- Router ONLY dispatches Hub-owned requirement IDs via evidence_requirement_ids (e.g. [\"E1\"]); NEVER originate new evidence needs or invent IDs. If hub.evidence.needed=false, evidence_requirement_ids MUST be [].",
    "",
    "Registered active packages (entrypoints only):",
    packageLines,
    "",
    "Return ONLY valid JSON with this exact shape:",
    '{"hub":{"evidence":{"needed":false,"requirements":[]}},"portions":[{"id":"P1","scope":"...","selected_packages":[],"evidence_requirement_ids":[],"reason":""}]}',
  ].join("\n");
}

/**
 * Build a scoped package-local leaf selection prompt using ONLY the verified owning
 * package entrypoint and its locally declared optional leaves.
 */
export function buildPackageLeafSelectionPrompt(
  pkg: HubPackageSpec,
  portionScope: string
): string {
  const leafList = pkg.leaves
    .map((l) => `- ${l.moduleId} (${l.role}, v${l.version})`)
    .join("\n");

  return [
    `You are performing package-local leaf selection for ${pkg.packageId} (${pkg.entrypointModuleId}).`,
    "Select ONLY the optional leaf modules declared by this package that materially serve the delegated portion.",
    "If the package entrypoint alone suffices, return selected_leaf_ids: [].",
    "Do NOT select packages or modules outside this package's declared leaves.",
    "",
    `Delegated portion scope: ${portionScope}`,
    "",
    "Declared optional leaves for this package:",
    leafList,
    "",
    "Owning package entrypoint rules:",
    pkg.content ?? "",
    "",
    'Return ONLY valid JSON: {"selected_leaf_ids":[],"reason":""}',
  ].join("\n");
}

function extractJsonText(raw: string): string {
  const trimmed = raw.trim();
  const fenced = trimmed.match(/^```(?:json)?\s*([\s\S]*?)\s*```$/i);
  if (fenced) {
    return fenced[1].trim();
  }
  const firstBrace = trimmed.indexOf("{");
  const lastBrace = trimmed.lastIndexOf("}");
  if (firstBrace !== -1 && lastBrace > firstBrace) {
    return trimmed.slice(firstBrace, lastBrace + 1);
  }
  return trimmed;
}

function validateHubEvidence(rawHub: unknown): HubEvidenceDecision {
  if (!rawHub || typeof rawHub !== "object" || Array.isArray(rawHub)) {
    throw new Error("Kết quả thiếu trường 'hub' hợp lệ do Hub CI sở hữu.");
  }
  const hubObj = rawHub as Record<string, unknown>;
  const rawEvidence = hubObj.evidence;
  if (!rawEvidence || typeof rawEvidence !== "object" || Array.isArray(rawEvidence)) {
    throw new Error("Kết quả thiếu trường 'hub.evidence' hợp lệ.");
  }
  const evObj = rawEvidence as Record<string, unknown>;
  if (typeof evObj.needed !== "boolean") {
    throw new Error("Trường 'hub.evidence.needed' phải là boolean.");
  }
  if (!Array.isArray(evObj.requirements)) {
    throw new Error("Trường 'hub.evidence.requirements' phải là mảng.");
  }

  const seenReqIds = new Set<string>();
  const requirements: HubEvidenceRequirement[] = evObj.requirements.map((item, idx) => {
    if (!item || typeof item !== "object" || Array.isArray(item)) {
      throw new Error(`Phần tử 'hub.evidence.requirements[${idx}]' phải là JSON object.`);
    }
    const reqObj = item as Record<string, unknown>;
    if (typeof reqObj.id !== "string" || typeof reqObj.scope !== "string") {
      throw new Error(
        `Phần tử 'hub.evidence.requirements[${idx}]' phải có 'id' và 'scope' dạng chuỗi.`
      );
    }
    const id = reqObj.id.trim();
    const scope = reqObj.scope.trim();
    if (!id) {
      throw new Error(`Phần tử 'hub.evidence.requirements[${idx}].id' không được rỗng.`);
    }
    if (seenReqIds.has(id)) {
      throw new Error(`Trùng lặp ID nhu cầu bằng chứng '${id}' trong 'hub.evidence.requirements'.`);
    }
    seenReqIds.add(id);
    return { id, scope };
  });

  return {
    needed: evObj.needed,
    requirements,
  };
}

function validatePortionEntry(
  raw: Record<string, unknown>,
  fallbackId: string,
  validPackages: Map<string, HubPackageSpec>
): {
  id: string;
  scope: string;
  selectedPackages: string[];
  rawEvidenceRequirementIds: string[];
  reason: string;
} {
  if ("needs_ais" in raw || "ais_scope" in raw) {
    throw new Error(
      `Root Router không được phép tự quyết định 'needs_ais'/'ais_scope' trong portion '${
        typeof raw.id === "string" && raw.id.trim() ? raw.id.trim() : fallbackId
      }' (chỉ được điều phối 'evidence_requirement_ids' thuộc hub.evidence).`
    );
  }
  const rawPkgs = raw.selected_packages;
  const rawReqIds = raw.evidence_requirement_ids;
  const reason = raw.reason;
  const scope = typeof raw.scope === "string" && raw.scope.trim() ? raw.scope.trim() : "general";
  const id = typeof raw.id === "string" && raw.id.trim() ? raw.id.trim() : fallbackId;

  if (!Array.isArray(rawPkgs) || !rawPkgs.every((v) => typeof v === "string")) {
    throw new Error(`Router field '${id}.selected_packages' phải là mảng chuỗi.`);
  }
  if (!Array.isArray(rawReqIds) || !rawReqIds.every((v) => typeof v === "string")) {
    throw new Error(`Router field '${id}.evidence_requirement_ids' phải là mảng chuỗi.`);
  }
  if (typeof reason !== "string") {
    throw new Error(`Router field '${id}.reason' phải là chuỗi.`);
  }

  const selectedPackages: string[] = [];
  for (const pid of rawPkgs as string[]) {
    if (pid === "HUB-PKG-AUTHORING") {
      // Authoring is strictly gated by deterministic /AT parser; never admit semantically
      continue;
    }
    if (!validPackages.has(pid)) {
      throw new Error(`Router chọn package không tồn tại trong Catalog v2.2: '${pid}'.`);
    }
    if (!selectedPackages.includes(pid)) {
      selectedPackages.push(pid);
    }
  }

  const rawEvidenceRequirementIds: string[] = [];
  for (const reqId of rawReqIds as string[]) {
    const trimmed = reqId.trim();
    if (!rawEvidenceRequirementIds.includes(trimmed)) {
      rawEvidenceRequirementIds.push(trimmed);
    }
  }

  return {
    id,
    scope,
    selectedPackages,
    rawEvidenceRequirementIds,
    reason: reason.trim(),
  };
}

export function parseAndValidateRoute(rawText: string, snapshot: HubSnapshot): RouteDecision {
  const jsonText = extractJsonText(rawText);
  let parsed: unknown;
  try {
    parsed = JSON.parse(jsonText);
  } catch (err) {
    throw new Error(
      `Router trả về JSON không hợp lệ: ${err instanceof Error ? err.message : String(err)}`
    );
  }

  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new Error("Router output phải là một JSON object.");
  }

  const obj = parsed as Record<string, unknown>;
  if ("selected_leaves" in obj) {
    throw new Error(
      "Root Router không được phép trả 'selected_leaves' (quyền chọn leaf thuộc về từng package)."
    );
  }
  if ("needs_ais" in obj || "ais_scope" in obj) {
    throw new Error(
      "Root Router không được phép trả trường cũ 'needs_ais'/'ais_scope' (quyền quyết định bằng chứng thuộc về hub.evidence)."
    );
  }

  const hubEvidence = validateHubEvidence(obj.hub);
  const hubReqMap = new Map(hubEvidence.requirements.map((r) => [r.id, r]));

  const validPackages = new Map(snapshot.packages.map((p) => [p.packageId, p]));
  const rawPortions = obj.portions;
  if (!Array.isArray(rawPortions)) {
    throw new Error("Router output thiếu mảng 'portions' hợp lệ.");
  }

  const topEvidenceBlockers: string[] = [];
  if (!hubEvidence.needed && hubEvidence.requirements.length > 0) {
    topEvidenceBlockers.push(
      "Kết quả không nhất quán: hub.evidence.needed=false nhưng vẫn khai báo requirements; nhánh bằng chứng bị chặn fail-closed."
    );
  }

  let parsedPortions: Array<{
    id: string;
    scope: string;
    selectedPackages: string[];
    rawEvidenceRequirementIds: string[];
    reason: string;
  }>;

  if (rawPortions.length === 0) {
    parsedPortions = [
      {
        id: "P1",
        scope: "general",
        selectedPackages: [],
        rawEvidenceRequirementIds: [],
        reason: "Baseline (NONE)",
      },
    ];
  } else {
    const seenIds = new Set<string>();
    parsedPortions = rawPortions.map((item, idx) => {
      if (!item || typeof item !== "object" || Array.isArray(item)) {
        throw new Error(`Phần tử portions[${idx}] phải là JSON object.`);
      }
      const entry = item as Record<string, unknown>;
      if ("selected_leaves" in entry) {
        throw new Error(
          "Root Router không được phép trả 'selected_leaves' trong portion (quyền chọn leaf thuộc về từng package)."
        );
      }
      const p = validatePortionEntry(entry, `P${idx + 1}`, validPackages);
      if (seenIds.has(p.id)) {
        throw new Error(`Trùng lặp portion id '${p.id}' trong kết quả Router.`);
      }
      seenIds.add(p.id);
      return p;
    });
  }

  let anyPortionDispatched = false;
  const portions: PortionRoute[] = parsedPortions.map((p) => {
    const pEvidenceBlockers: string[] = [];
    let validIds: string[] = [];
    let aisScope = "";
    let needsAis = false;

    if (p.rawEvidenceRequirementIds.length > 0) {
      if (!hubEvidence.needed) {
        const msg = `Router yêu cầu evidence_requirement_ids [${p.rawEvidenceRequirementIds.join(
          ", "
        )}] khi hub.evidence.needed=false; chặn nhánh AIS của portion ${p.id} (fail-closed).`;
        pEvidenceBlockers.push(msg);
      } else {
        const invalidIds: string[] = [];
        const resolvedScopes: string[] = [];
        for (const reqId of p.rawEvidenceRequirementIds) {
          const req = reqId ? hubReqMap.get(reqId) : undefined;
          if (!req || !req.scope) {
            invalidIds.push(reqId || "(empty)");
          } else {
            validIds.push(reqId);
            resolvedScopes.push(req.scope);
          }
        }
        if (invalidIds.length > 0) {
          validIds = [];
          const msg = `Router tham chiếu evidence_requirement_ids không hợp lệ [${invalidIds.join(
            ", "
          )}]; chặn nhánh AIS của portion ${p.id} (fail-closed).`;
          pEvidenceBlockers.push(msg);
        } else {
          needsAis = true;
          aisScope = resolvedScopes.join(" ; ");
          anyPortionDispatched = true;
        }
      }
    }

    return {
      id: p.id,
      scope: p.scope,
      selectedPackages: p.selectedPackages,
      evidenceRequirementIds: validIds,
      needsAis,
      aisScope,
      ...(pEvidenceBlockers.length > 0 ? { evidenceBlockers: pEvidenceBlockers } : {}),
      reason: p.reason,
    };
  });

  if (hubEvidence.needed) {
    if (hubEvidence.requirements.length === 0) {
      topEvidenceBlockers.push(
        "Kết quả không nhất quán: hub.evidence.needed=true nhưng hub.evidence.requirements rỗng; nhánh AIS bị chặn fail-closed."
      );
    } else if (!anyPortionDispatched && portions.every((p) => !(p.evidenceBlockers?.length))) {
      topEvidenceBlockers.push(
        "Kết quả không nhất quán: hub.evidence.needed=true nhưng không có portion nào điều phối evidence_requirement_ids hợp lệ; nhánh AIS bị chặn fail-closed."
      );
    }
  }

  const selectedPackages: string[] = [];
  const aisScopes: string[] = [];
  const reasons: string[] = [];
  let needsAis = false;

  for (const p of portions) {
    for (const pid of p.selectedPackages) {
      if (!selectedPackages.includes(pid)) {
        selectedPackages.push(pid);
      }
    }
    if (p.needsAis) {
      needsAis = true;
      if (p.aisScope) aisScopes.push(p.aisScope);
    }
    if (p.reason) {
      reasons.push(portions.length > 1 ? `[${p.id}] ${p.reason}` : p.reason);
    }
  }

  return {
    hubEvidence,
    portions,
    selectedPackages,
    needsAis,
    aisScope: aisScopes.join(" ; "),
    ...(topEvidenceBlockers.length > 0 ? { evidenceBlockers: topEvidenceBlockers } : {}),
    reason: reasons.join(" | "),
  };
}

export function parseAndValidatePackageLeaves(
  rawText: string,
  pkg: HubPackageSpec
): { selectedLeafIds: string[]; reason: string } {
  const jsonText = extractJsonText(rawText);
  let parsed: unknown;
  try {
    parsed = JSON.parse(jsonText);
  } catch (err) {
    throw new Error(
      `Chọn leaf cục bộ cho ${pkg.packageId} trả về JSON không hợp lệ: ${
        err instanceof Error ? err.message : String(err)
      }`
    );
  }

  if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) {
    throw new Error(`Kết quả chọn leaf của ${pkg.packageId} phải là JSON object.`);
  }
  const obj = parsed as Record<string, unknown>;
  const rawIds = obj.selected_leaf_ids;
  if (!Array.isArray(rawIds) || !rawIds.every((v) => typeof v === "string")) {
    throw new Error(`Trường 'selected_leaf_ids' của ${pkg.packageId} phải là mảng chuỗi.`);
  }
  const validLeafIds = new Set(pkg.leaves.map((l) => l.moduleId));
  const selectedLeafIds: string[] = [];
  for (const lid of rawIds as string[]) {
    if (!validLeafIds.has(lid)) {
      throw new Error(
        `Gói '${pkg.packageId}' chọn leaf không thuộc danh mục cục bộ: '${lid}'.`
      );
    }
    if (!selectedLeafIds.includes(lid)) {
      selectedLeafIds.push(lid);
    }
  }
  const reason = typeof obj.reason === "string" ? obj.reason.trim() : "";
  return { selectedLeafIds, reason };
}
