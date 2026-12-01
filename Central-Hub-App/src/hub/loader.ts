import yaml from "js-yaml";
import type { FileReader, HubLeafSpec, HubPackageSpec, HubSnapshot } from "./types";

const ROUTER_PATH = "HUB_ROUTER_v2.1.yaml";
const AIS_PATH = "tool_pipelines/AIS/AIS_PIPELINE_v2.0.md";

interface RawRouterDoc {
  module_id?: string;
  router_version?: string;
  status?: string;
  contracts?: {
    ci?: string;
    root_catalog?: { file?: string; version?: string; status?: string };
    architecture?: { file?: string; version?: string; status?: string };
  };
}

interface RawCatalogPackage {
  package_id?: string;
  entrypoint_module_id?: string;
  runtime_role?: string;
  status?: string;
  version?: string;
  applicability?: string;
  source?: string;
  requires?: string[];
}

interface RawCatalogDoc {
  module_id?: string;
  status?: string;
  version?: string;
  packages?: RawCatalogPackage[];
}

function isForbiddenSourcePath(relPath: string): boolean {
  const norm = relPath.replace(/\\/g, "/").toLowerCase();
  return (
    norm.includes("source_archive/") ||
    norm.startsWith("candidates/") ||
    norm.includes("..")
  );
}

export function extractMarkdownHeader(content: string): Record<string, string> {
  const headers: Record<string, string> = {};
  const lines = content.split(/\r?\n/).slice(0, 25);
  for (const raw of lines) {
    const match = raw.match(/^(Module ID|Package ID|Runtime role|Status|Version):\s*(.+?)\s*$/i);
    if (match) {
      headers[match[1].toLowerCase()] = match[2].trim();
    }
  }
  return headers;
}

export function discoverLeavesFromEntry(entryContent: string): HubLeafSpec[] {
  const leaves: HubLeafSpec[] = [];
  const seen = new Set<string>();

  // Pattern 1: Markdown leaf table (e.g. HUB-MEDIA-ENTRY)
  // | Module ID | Role | Status | Version | Source |
  for (const line of entryContent.split(/\r?\n/)) {
    const row = line.match(
      /^\|\s*(HUB-[A-Z0-9-]+)\s*\|\s*([A-Z_]+)\s*\|\s*(ACTIVE)\s*\|\s*([0-9.]+)\s*\|\s*([^\s|]+\.md)\s*\|$/
    );
    if (row) {
      const [, moduleId, role, status, version, source] = row;
      if (!seen.has(moduleId)) {
        seen.add(moduleId);
        leaves.push({ moduleId, role, status, version, source });
      }
    }
  }

  // Pattern 2: Inline declared optional leaf (e.g. HUB-SHOP-ENTRY -> HUB-SHOP-SEARCH)
  // "Select HUB-SHOP-SEARCH / HUB-PKG-SHOPPING / DOMAIN_PROCEDURE / ACTIVE / 1.2 ... Its exact source is library_modules/Shopping/HUB-SHOP-SEARCH_v1.2.md."
  const inlineRegex =
    /(HUB-[A-Z0-9-]+)\s*\/\s*HUB-PKG-[A-Z0-9-]+\s*\/\s*([A-Z_]+)\s*\/\s*(ACTIVE)\s*\/\s*([0-9.]+)[\s\S]{0,260}?source is\s+([A-Za-z0-9_./-]+\.md)/gi;
  let m: RegExpExecArray | null;
  while ((m = inlineRegex.exec(entryContent)) !== null) {
    const [, moduleId, role, status, version, source] = m;
    if (!seen.has(moduleId)) {
      seen.add(moduleId);
      leaves.push({ moduleId, role, status, version, source });
    }
  }

  return leaves;
}

function verifyMarkdownHeaders(
  content: string,
  expected: { moduleId: string; packageId?: string; status: string; version: string },
  label: string
): string | null {
  const hdr = extractMarkdownHeader(content);
  if (hdr["module id"] !== expected.moduleId) {
    return `${label}: Module ID không khớp (kỳ vọng ${expected.moduleId}, thực tế ${hdr["module id"] ?? "thiếu"}).`;
  }
  if (expected.packageId && hdr["package id"] !== expected.packageId) {
    return `${label}: Package ID không khớp (kỳ vọng ${expected.packageId}, thực tế ${hdr["package id"] ?? "thiếu"}).`;
  }
  if (hdr["status"] !== expected.status) {
    return `${label}: Status không phải ${expected.status} (thực tế ${hdr["status"] ?? "thiếu"}).`;
  }
  if (hdr["version"] !== expected.version) {
    return `${label}: Version không khớp (kỳ vọng ${expected.version}, thực tế ${hdr["version"] ?? "thiếu"}).`;
  }
  return null;
}

export async function loadHubSnapshot(readFile: FileReader): Promise<HubSnapshot> {
  const verifiedFiles: string[] = [];
  const errors: string[] = [];

  const routerRaw = await readFile(ROUTER_PATH);
  const routerDoc = yaml.load(routerRaw) as RawRouterDoc | null;
  if (!routerDoc || routerDoc.status !== "ACTIVE" || !routerDoc.contracts?.ci || !routerDoc.contracts?.root_catalog?.file) {
    throw new Error(`${ROUTER_PATH} không hợp lệ hoặc thiếu khai báo contracts ACTIVE.`);
  }
  verifiedFiles.push(ROUTER_PATH);

  const ciPath = routerDoc.contracts.ci;
  const catalogPath = routerDoc.contracts.root_catalog.file;
  if (isForbiddenSourcePath(ciPath) || isForbiddenSourcePath(catalogPath)) {
    throw new Error("Đường dẫn lõi trong Router nằm trong khu vực bị cấm.");
  }

  const ciContent = await readFile(ciPath);
  verifiedFiles.push(ciPath);

  const catalogRaw = await readFile(catalogPath);
  const catalogDoc = yaml.load(catalogRaw) as RawCatalogDoc | null;
  if (!catalogDoc || catalogDoc.status !== "ACTIVE" || !Array.isArray(catalogDoc.packages)) {
    throw new Error(`${catalogPath} không hợp lệ hoặc không ở trạng thái ACTIVE.`);
  }
  verifiedFiles.push(catalogPath);

  let aisContent: string | undefined;
  let aisError: string | undefined;
  try {
    const rawAis = await readFile(AIS_PATH);
    const hdrErr = verifyMarkdownHeaders(
      rawAis,
      { moduleId: "HUB-CORE-AIS", status: "ACTIVE", version: "2.0" },
      AIS_PATH
    );
    if (hdrErr) {
      aisError = hdrErr;
      errors.push(hdrErr);
    } else {
      aisContent = rawAis;
      verifiedFiles.push(AIS_PATH);
    }
  } catch (err) {
    aisError = `Không đọc được ${AIS_PATH}: ${err instanceof Error ? err.message : String(err)}`;
    errors.push(aisError);
  }

  const packages: HubPackageSpec[] = [];
  const seenPackageIds = new Set<string>();

  for (const rawPkg of catalogDoc.packages) {
    const packageId = String(rawPkg.package_id ?? "").trim();
    const entrypointModuleId = String(rawPkg.entrypoint_module_id ?? "").trim();
    const runtimeRole = String(rawPkg.runtime_role ?? "").trim();
    const status = String(rawPkg.status ?? "").trim();
    const version = String(rawPkg.version ?? "").trim();
    const applicability = String(rawPkg.applicability ?? "").trim();
    const source = String(rawPkg.source ?? "").trim();
    const requires = Array.isArray(rawPkg.requires) ? rawPkg.requires.map(String) : [];

    if (!packageId || !entrypointModuleId || !source) {
      errors.push(`Mục package trong ${catalogPath} thiếu trường bắt buộc.`);
      continue;
    }
    if (seenPackageIds.has(packageId)) {
      errors.push(`Trùng lặp package_id '${packageId}' trong ${catalogPath}.`);
      continue;
    }
    seenPackageIds.add(packageId);

    const spec: HubPackageSpec = {
      packageId,
      entrypointModuleId,
      runtimeRole,
      status,
      version,
      applicability,
      source,
      requires,
      leaves: [],
    };

    if (status !== "ACTIVE") {
      spec.error = `${packageId} không ở trạng thái ACTIVE (${status}).`;
      errors.push(spec.error);
      packages.push(spec);
      continue;
    }
    if (isForbiddenSourcePath(source)) {
      spec.error = `${packageId} trỏ tới nguồn bị cấm: ${source}.`;
      errors.push(spec.error);
      packages.push(spec);
      continue;
    }

    try {
      const content = await readFile(source);
      const hdrErr = verifyMarkdownHeaders(
        content,
        { moduleId: entrypointModuleId, packageId, status: "ACTIVE", version },
        source
      );
      if (hdrErr) {
        spec.error = hdrErr;
        errors.push(hdrErr);
      } else {
        spec.content = content;
        verifiedFiles.push(source);

        const discoveredLeaves = discoverLeavesFromEntry(content);
        for (const leaf of discoveredLeaves) {
          if (isForbiddenSourcePath(leaf.source)) {
            leaf.error = `${leaf.moduleId} trỏ tới nguồn bị cấm: ${leaf.source}.`;
            errors.push(leaf.error);
            spec.leaves.push(leaf);
            continue;
          }
          try {
            const leafContent = await readFile(leaf.source);
            const leafHdrErr = verifyMarkdownHeaders(
              leafContent,
              {
                moduleId: leaf.moduleId,
                packageId,
                status: "ACTIVE",
                version: leaf.version,
              },
              leaf.source
            );
            if (leafHdrErr) {
              leaf.error = leafHdrErr;
              errors.push(leafHdrErr);
            } else {
              leaf.content = leafContent;
              verifiedFiles.push(leaf.source);
            }
          } catch (leafErr) {
            leaf.error = `Không đọc được lá ${leaf.moduleId} (${leaf.source}): ${
              leafErr instanceof Error ? leafErr.message : String(leafErr)
            }`;
            errors.push(leaf.error);
          }
          spec.leaves.push(leaf);
        }
      }
    } catch (pkgErr) {
      spec.error = `Không đọc được ${packageId} (${source}): ${
        pkgErr instanceof Error ? pkgErr.message : String(pkgErr)
      }`;
      errors.push(spec.error);
    }

    packages.push(spec);
  }

  return {
    loadedAt: new Date().toISOString(),
    routerVersion: String(routerDoc.router_version ?? "2.1"),
    catalogVersion: String(catalogDoc.version ?? "2.2"),
    ciPath,
    ciContent,
    aisPath: AIS_PATH,
    aisContent,
    aisError,
    packages,
    verifiedFiles,
    errors,
  };
}
