import type { HubPackageSpec, HubSnapshot, PortionRoute, RouteDecision } from "./types";

/**
 * Root Router schema: splits independent portions and admits ONLY top-level packages.
 * Root Router owns NO global leaf inventory and NEVER selects package leaves.
 */
export const ROUTE_JSON_SCHEMA = {
  type: "object",
  additionalProperties: false,
  required: ["portions"],
  properties: {
    portions: {
      type: "array",
      items: {
        type: "object",
        additionalProperties: false,
        required: ["id", "scope", "selected_packages", "needs_ais", "ais_scope", "reason"],
        properties: {
          id: { type: "string" },
          scope: { type: "string" },
          selected_packages: {
            type: "array",
            items: { type: "string" },
          },
          needs_ais: { type: "boolean" },
          ais_scope: { type: "string" },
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
 * Build a compact Root Router prompt derived solely from HUB_PACKAGE_CATALOG_v2.2.yaml.
 * Applies NO global leaf inventory — packages own their own leaf selection.
 */
export function buildCompactRouterPrompt(snapshot: HubSnapshot): string {
  const packageLines = snapshot.packages
    .filter((pkg) => pkg.packageId !== "HUB-PKG-AUTHORING") // /AT is parsed deterministically in code
    .map((pkg) => `- ${pkg.packageId} (${pkg.runtimeRole}): ${pkg.applicability}`)
    .join("\n");

  return [
    "You are the Central Hub v2.2 Root Semantic Router.",
    "Split the user request into one or more independent task portions (P1, P2, ...).",
    "For EACH portion, select ONLY the registered top-level packages materially needed for that portion.",
    "Ordinary chat, simple explanations, translation, writing or lightweight questions need NO package (selected_packages: []).",
    "Prior turn selections do not carry over automatically. Reassess every turn.",
    "Never select HUB-PKG-AUTHORING here (handled deterministically by /AT parser).",
    "Do NOT select leaf modules; each selected package selects its own optional leaves.",
    "",
    "Registered active packages (entrypoints only):",
    packageLines,
    "",
    "AIS external evidence dispatch (needs_ais) per portion:",
    "- Set needs_ais=true ONLY when that portion has material external-evidence needs, recency/changing facts, product prices/stock/specs verification, or an explicit web lookup request.",
    "- If needs_ais=true, put a concise scope description in ais_scope; otherwise empty string.",
    "",
    "Return ONLY valid JSON with this exact shape:",
    '{"portions":[{"id":"P1","scope":"...","selected_packages":[],"needs_ais":false,"ais_scope":"","reason":""}]}',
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

function validatePortionEntry(
  raw: Record<string, unknown>,
  fallbackId: string,
  validPackages: Map<string, HubPackageSpec>
): PortionRoute {
  const rawPkgs = raw.selected_packages;
  const needsAis = raw.needs_ais;
  const aisScope = raw.ais_scope;
  const reason = raw.reason;
  const scope = typeof raw.scope === "string" && raw.scope.trim() ? raw.scope.trim() : "general";
  const id = typeof raw.id === "string" && raw.id.trim() ? raw.id.trim() : fallbackId;

  if (!Array.isArray(rawPkgs) || !rawPkgs.every((v) => typeof v === "string")) {
    throw new Error(`Router field '${id}.selected_packages' phải là mảng chuỗi.`);
  }
  if (typeof needsAis !== "boolean") {
    throw new Error(`Router field '${id}.needs_ais' phải là boolean.`);
  }
  if (typeof aisScope !== "string" || typeof reason !== "string") {
    throw new Error(`Router field '${id}.ais_scope' và 'reason' phải là chuỗi.`);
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

  return {
    id,
    scope,
    selectedPackages,
    needsAis,
    aisScope: aisScope.trim(),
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

  const validPackages = new Map(snapshot.packages.map((p) => [p.packageId, p]));
  const rawPortions = obj.portions;
  let portions: PortionRoute[];

  if (Array.isArray(rawPortions)) {
    if (rawPortions.length === 0) {
      portions = [
        {
          id: "P1",
          scope: "general",
          selectedPackages: [],
          needsAis: false,
          aisScope: "",
          reason: "Baseline (NONE)",
        },
      ];
    } else {
      const seenIds = new Set<string>();
      portions = rawPortions.map((item, idx) => {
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
  } else if ("selected_packages" in obj) {
    // Graceful compatibility if a model returns a single flat portion object without leaves
    portions = [validatePortionEntry(obj, "P1", validPackages)];
  } else {
    throw new Error("Router output thiếu mảng 'portions' hợp lệ.");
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
    portions,
    selectedPackages,
    needsAis,
    aisScope: aisScopes.join(" ; "),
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
