import type { HubSnapshot, RouteDecision } from "./types";

export const ROUTE_JSON_SCHEMA = {
  type: "object",
  additionalProperties: false,
  required: ["selected_packages", "selected_leaves", "needs_ais", "ais_scope", "reason"],
  properties: {
    selected_packages: {
      type: "array",
      items: { type: "string" },
    },
    selected_leaves: {
      type: "array",
      items: {
        type: "object",
        additionalProperties: false,
        required: ["package_id", "leaf_ids"],
        properties: {
          package_id: { type: "string" },
          leaf_ids: {
            type: "array",
            items: { type: "string" },
          },
        },
      },
    },
    needs_ais: { type: "boolean" },
    ais_scope: { type: "string" },
    reason: { type: "string" },
  },
} as const;

/**
 * Build a compact semantic routing instruction (~600-900 tokens) derived directly
 * from the active HUB_PACKAGE_CATALOG_v2.2.yaml instead of sending ~55 KB of full docs.
 */
export function buildCompactRouterPrompt(snapshot: HubSnapshot): string {
  const packageLines = snapshot.packages
    .filter((pkg) => pkg.packageId !== "HUB-PKG-AUTHORING") // /AT is parsed deterministically in code
    .map((pkg) => {
      const leafInfo =
        pkg.leaves.length > 0
          ? ` | Optional leaves: ${pkg.leaves.map((l) => l.moduleId).join(", ")}`
          : "";
      return `- ${pkg.packageId} (${pkg.runtimeRole}): ${pkg.applicability}${leafInfo}`;
    })
    .join("\n");

  return [
    "You are the Central Hub v2.2 Root Semantic Router.",
    "Select ONLY the packages and optional leaves materially needed for the current user turn.",
    "Ordinary chat, simple explanations, translation, writing or lightweight questions need NO package (selected_packages: []).",
    "Prior turn selections do not carry over automatically. Reassess every turn.",
    "Never select HUB-PKG-AUTHORING here (handled deterministically by /AT parser).",
    "",
    "Registered active packages:",
    packageLines,
    "",
    "Leaf selection guidance:",
    "- Under HUB-PKG-SHOPPING: select HUB-SHOP-SEARCH only when commerce-specific external research preparation or interpretation is needed.",
    "- Under HUB-PKG-MEDIA: select HUB-MEDIA-MOVIE for film tasks and/or HUB-MEDIA-MUSIC for music tasks.",
    "",
    "AIS external evidence dispatch (needs_ais):",
    "- Set needs_ais=true ONLY when the current turn has material external-evidence needs, recency/changing facts, product prices/stock/specs verification, or an explicit web lookup request.",
    "- If needs_ais=true, put a concise scope description in ais_scope; otherwise empty string.",
    "",
    "Return ONLY valid JSON with this exact shape:",
    '{"selected_packages":[],"selected_leaves":[],"needs_ais":false,"ais_scope":"","reason":""}',
    'Example when selecting leaves: "selected_leaves":[{"package_id":"HUB-PKG-MEDIA","leaf_ids":["HUB-MEDIA-MOVIE"]}]',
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
  const rawPkgs = obj.selected_packages;
  const rawLeaves = obj.selected_leaves;
  const needsAis = obj.needs_ais;
  const aisScope = obj.ais_scope;
  const reason = obj.reason;

  if (!Array.isArray(rawPkgs) || !rawPkgs.every((v) => typeof v === "string")) {
    throw new Error("Router field 'selected_packages' phải là mảng chuỗi.");
  }
  if (typeof needsAis !== "boolean") {
    throw new Error("Router field 'needs_ais' phải là boolean.");
  }
  if (typeof aisScope !== "string" || typeof reason !== "string") {
    throw new Error("Router field 'ais_scope' và 'reason' phải là chuỗi.");
  }
  if (
    rawLeaves !== undefined &&
    rawLeaves !== null &&
    !Array.isArray(rawLeaves) &&
    typeof rawLeaves !== "object"
  ) {
    throw new Error("Router field 'selected_leaves' phải là mảng hoặc object.");
  }

  const validPackages = new Map(snapshot.packages.map((p) => [p.packageId, p]));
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

  const leafEntries: Array<[string, unknown]> = [];
  if (Array.isArray(rawLeaves)) {
    for (const item of rawLeaves) {
      if (!item || typeof item !== "object" || Array.isArray(item)) {
        throw new Error("Mỗi phần tử trong 'selected_leaves' phải là object {package_id, leaf_ids}.");
      }
      const entry = item as Record<string, unknown>;
      if (typeof entry.package_id !== "string") {
        throw new Error("Thiếu 'package_id' hợp lệ trong phần tử 'selected_leaves'.");
      }
      leafEntries.push([entry.package_id, entry.leaf_ids]);
    }
  } else if (rawLeaves && typeof rawLeaves === "object") {
    for (const [pid, list] of Object.entries(rawLeaves as Record<string, unknown>)) {
      leafEntries.push([pid, list]);
    }
  }

  const selectedLeaves: Record<string, string[]> = {};
  for (const [pid, leafList] of leafEntries) {
    if (!selectedPackages.includes(pid)) {
      continue;
    }
    if (!Array.isArray(leafList) || !leafList.every((v) => typeof v === "string")) {
      throw new Error(`Router field 'selected_leaves.${pid}' phải là mảng chuỗi.`);
    }
    const pkg = validPackages.get(pid)!;
    const validLeafIds = new Set(pkg.leaves.map((l) => l.moduleId));
    const cleanLeaves = selectedLeaves[pid] ?? [];
    for (const lid of leafList as string[]) {
      if (!validLeafIds.has(lid)) {
        throw new Error(`Router chọn leaf không hợp lệ '${lid}' cho gói '${pid}'.`);
      }
      if (!cleanLeaves.includes(lid)) {
        cleanLeaves.push(lid);
      }
    }
    if (cleanLeaves.length > 0) {
      selectedLeaves[pid] = cleanLeaves;
    }
  }

  return {
    selectedPackages,
    selectedLeaves,
    needsAis,
    aisScope: aisScope.trim(),
    reason: reason.trim(),
  };
}
