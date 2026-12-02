import yaml from "js-yaml";
import type {
  CoreContractBinding,
  DependencyEdge,
  FileReader,
  HubLeafSpec,
  HubPackageSpec,
  HubSnapshot,
  ReadEvidence,
} from "./types";

const ROUTER_PATH = "HUB_ROUTER_v2.1.yaml";

interface RawContractRef {
  file?: string;
  module_id?: string;
  version?: string;
  status?: string;
}

interface RawRouterDoc {
  module_id?: string;
  runtime_role?: string;
  router_version?: string;
  status?: string;
  contracts?: {
    ci?: string;
    root_catalog?: RawContractRef;
    architecture?: RawContractRef;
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
  runtime_role?: string;
  status?: string;
  version?: string;
  packages?: RawCatalogPackage[];
}

export function isForbiddenSourcePath(relPath: string): boolean {
  const norm = relPath.replace(/\\/g, "/").trim().toLowerCase();
  if (!norm) return true;
  const segments = norm.split("/");
  if (segments.some((s) => s === ".." || s === "source_archive" || s === "candidates" || s === ".git")) {
    return true;
  }
  return !(norm.endsWith(".md") || norm.endsWith(".yaml") || norm.endsWith(".yml"));
}

export function extractMarkdownHeader(content: string): Record<string, string> {
  const headers: Record<string, string> = {};
  const lines = content.split(/\r?\n/).slice(0, 30);
  for (const raw of lines) {
    const match = raw.match(/^(Module ID|Package ID|Runtime role|Status|Version):\s*(.+?)\s*$/i);
    if (match) {
      headers[match[1].toLowerCase()] = match[2].trim();
    }
  }
  return headers;
}

export function parseAisBindingFromArchitecture(archContent: string): CoreContractBinding | null {
  // Exact line in HUB_ARCHITECTURE_v2.2.md:
  // AIS binding: exact source tool_pipelines/AIS/AIS_PIPELINE_v2.0.md, Module ID HUB-CORE-AIS, role TOOL_PIPELINE, ACTIVE, version 2.0.
  const match = archContent.match(
    /AIS binding:\s*exact source\s+([^\s,]+),\s*Module ID\s+([A-Z0-9-]+),\s*role\s+([A-Z_]+),\s*([A-Z_]+),\s*version\s+([0-9]+(?:\.[0-9]+)*)/i
  );
  if (!match) return null;
  const [, file, moduleId, runtimeRole, status, version] = match;
  return {
    file: file.trim(),
    moduleId: moduleId.trim(),
    runtimeRole: runtimeRole.trim(),
    status: status.trim(),
    version: version.trim(),
  };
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

function checkArtifactFilename(relPath: string, expectedModuleId: string, expectedVersion: string): string | null {
  const base = relPath.replace(/\\/g, "/").split("/").pop() ?? "";
  const expectedName = `${expectedModuleId}_v${expectedVersion}.md`;
  if (base !== expectedName) {
    return `${relPath}: tên tệp không khớp quy ước ${expectedName} (thực tế ${base}).`;
  }
  return null;
}

function verifyMarkdownHeaders(
  content: string,
  expected: {
    moduleId: string;
    packageId?: string;
    runtimeRole: string;
    status: string;
    version: string;
    enforceModuleFilename?: boolean;
  },
  relPath: string
): string | null {
  if (!content.trim()) {
    return `${relPath}: nội dung tệp rỗng.`;
  }
  if (expected.enforceModuleFilename) {
    const nameErr = checkArtifactFilename(relPath, expected.moduleId, expected.version);
    if (nameErr) return nameErr;
  }
  const hdr = extractMarkdownHeader(content);
  if (hdr["module id"] !== expected.moduleId) {
    return `${relPath}: Module ID không khớp (kỳ vọng ${expected.moduleId}, thực tế ${hdr["module id"] ?? "thiếu"}).`;
  }
  if (expected.packageId && hdr["package id"] !== expected.packageId) {
    return `${relPath}: Package ID không khớp (kỳ vọng ${expected.packageId}, thực tế ${hdr["package id"] ?? "thiếu"}).`;
  }
  if (hdr["runtime role"] !== expected.runtimeRole) {
    return `${relPath}: Runtime role không khớp (kỳ vọng ${expected.runtimeRole}, thực tế ${hdr["runtime role"] ?? "thiếu"}).`;
  }
  if (hdr["status"] !== expected.status) {
    return `${relPath}: Status không phải ${expected.status} (thực tế ${hdr["status"] ?? "thiếu"}).`;
  }
  if (hdr["version"] !== expected.version) {
    return `${relPath}: Version không khớp (kỳ vọng ${expected.version}, thực tế ${hdr["version"] ?? "thiếu"}).`;
  }
  return null;
}

function makeReadEvidence(
  relPath: string,
  content: string,
  meta: { moduleId: string; packageId?: string; runtimeRole: string; status: string; version: string }
): ReadEvidence {
  return {
    relPath,
    moduleId: meta.moduleId,
    ...(meta.packageId ? { packageId: meta.packageId } : {}),
    runtimeRole: meta.runtimeRole,
    status: meta.status,
    version: meta.version,
    byteLength: new TextEncoder().encode(content).byteLength,
  };
}

/**
 * Load and verify ONLY the 4 shared core control sources (Router, CI, Architecture, Root Catalog)
 * and index the registered active packages. Package entrypoints, leaves, and AIS are NOT eagerly
 * read or activated until explicitly selected/needed (selection != availability != reading).
 */
export async function loadHubSnapshot(readFile: FileReader): Promise<HubSnapshot> {
  const verifiedFiles: string[] = [];
  const readEvidence: ReadEvidence[] = [];
  const errors: string[] = [];

  // 1. Router
  const routerRaw = await readFile(ROUTER_PATH);
  const routerDoc = yaml.load(routerRaw) as RawRouterDoc | null;
  if (
    !routerDoc ||
    routerDoc.module_id !== "HUB-CORE-ROUTER" ||
    routerDoc.runtime_role !== "CORE_ROUTER" ||
    routerDoc.status !== "ACTIVE" ||
    !routerDoc.contracts?.ci ||
    !routerDoc.contracts?.root_catalog?.file ||
    !routerDoc.contracts?.architecture?.file
  ) {
    throw new Error(`${ROUTER_PATH} không hợp lệ hoặc thiếu khai báo contracts ACTIVE (ci/architecture/root_catalog).`);
  }
  const routerVersion = String(routerDoc.router_version ?? "2.1");
  verifiedFiles.push(ROUTER_PATH);
  readEvidence.push(
    makeReadEvidence(ROUTER_PATH, routerRaw, {
      moduleId: routerDoc.module_id,
      runtimeRole: routerDoc.runtime_role,
      status: routerDoc.status,
      version: routerVersion,
    })
  );

  const ciPath = String(routerDoc.contracts.ci).trim();
  const archContract = routerDoc.contracts.architecture;
  const catalogContract = routerDoc.contracts.root_catalog;
  const archPath = String(archContract.file ?? "").trim();
  const catalogPath = String(catalogContract.file ?? "").trim();

  if (
    isForbiddenSourcePath(ciPath) ||
    isForbiddenSourcePath(archPath) ||
    isForbiddenSourcePath(catalogPath)
  ) {
    throw new Error("Đường dẫn lõi trong Router nằm trong khu vực bị cấm hoặc sai phần mở rộng.");
  }

  // 2. Hub CI
  const ciContent = await readFile(ciPath);
  verifiedFiles.push(ciPath);
  readEvidence.push(
    makeReadEvidence(ciPath, ciContent, {
      moduleId: "HUB-CORE-CI",
      runtimeRole: "CORE_CI",
      status: "ACTIVE",
      version: ciPath.match(/_v([0-9.]+)/)?.[1] ?? "2.1",
    })
  );

  // 3. Shared Architecture (active bound control declared by Router)
  const archExpectedModuleId = String(archContract.module_id ?? "HUB-CORE-ARCH").trim();
  const archExpectedVersion = String(archContract.version ?? "2.2").trim();
  const archExpectedStatus = String(archContract.status ?? "ACTIVE").trim();
  const architectureContent = await readFile(archPath);
  const archHdrErr = verifyMarkdownHeaders(
    architectureContent,
    {
      moduleId: archExpectedModuleId,
      runtimeRole: "CORE_ARCHITECTURE",
      status: archExpectedStatus,
      version: archExpectedVersion,
    },
    archPath
  );
  if (archHdrErr) {
    throw new Error(`Xác minh Architecture thất bại: ${archHdrErr}`);
  }
  verifiedFiles.push(archPath);
  readEvidence.push(
    makeReadEvidence(archPath, architectureContent, {
      moduleId: archExpectedModuleId,
      runtimeRole: "CORE_ARCHITECTURE",
      status: archExpectedStatus,
      version: archExpectedVersion,
    })
  );

  // Derive exact AIS binding from verified Architecture (no hardcoded AIS_PATH)
  const aisBinding = parseAisBindingFromArchitecture(architectureContent);
  let aisError: string | undefined;
  if (!aisBinding) {
    aisError = `${archPath}: không tìm thấy khai báo AIS binding hợp lệ.`;
    errors.push(aisError);
  } else if (aisBinding.status !== "ACTIVE" || isForbiddenSourcePath(aisBinding.file)) {
    aisError = `${archPath}: AIS binding không hợp lệ hoặc trỏ tới đường dẫn bị cấm (${aisBinding.file}).`;
    errors.push(aisError);
  }

  // 4. Root Package Catalog (index only; do NOT eagerly read package entrypoints or leaves)
  const catalogRaw = await readFile(catalogPath);
  const catalogDoc = yaml.load(catalogRaw) as RawCatalogDoc | null;
  const expectedCatModuleId = String(catalogContract.module_id ?? "HUB-CORE-PACKAGE-CATALOG").trim();
  const expectedCatVersion = String(catalogContract.version ?? "2.2").trim();
  const expectedCatStatus = String(catalogContract.status ?? "ACTIVE").trim();
  if (
    !catalogDoc ||
    catalogDoc.module_id !== expectedCatModuleId ||
    catalogDoc.runtime_role !== "PACKAGE_CATALOG" ||
    catalogDoc.status !== expectedCatStatus ||
    String(catalogDoc.version ?? "") !== expectedCatVersion ||
    !Array.isArray(catalogDoc.packages)
  ) {
    throw new Error(
      `${catalogPath} không khớp identity/role/status/version khai báo trong ${ROUTER_PATH}.`
    );
  }
  verifiedFiles.push(catalogPath);
  readEvidence.push(
    makeReadEvidence(catalogPath, catalogRaw, {
      moduleId: expectedCatModuleId,
      runtimeRole: "PACKAGE_CATALOG",
      status: expectedCatStatus,
      version: expectedCatVersion,
    })
  );

  const packages: HubPackageSpec[] = [];
  const seenPackageIds = new Set<string>();
  const seenEntrypointIds = new Set<string>();

  for (const rawPkg of catalogDoc.packages) {
    const packageId = String(rawPkg.package_id ?? "").trim();
    const entrypointModuleId = String(rawPkg.entrypoint_module_id ?? "").trim();
    const runtimeRole = String(rawPkg.runtime_role ?? "").trim();
    const status = String(rawPkg.status ?? "").trim();
    const version = String(rawPkg.version ?? "").trim();
    const applicability = String(rawPkg.applicability ?? "").trim();
    const source = String(rawPkg.source ?? "").trim();
    const requires = Array.isArray(rawPkg.requires)
      ? rawPkg.requires.map((r) => String(r).trim()).filter(Boolean)
      : [];

    if (!packageId || !entrypointModuleId || !runtimeRole || !version || !source) {
      errors.push(`Mục package trong ${catalogPath} thiếu trường bắt buộc.`);
      continue;
    }
    if (seenPackageIds.has(packageId) || seenEntrypointIds.has(entrypointModuleId)) {
      errors.push(`Trùng lặp định danh '${packageId}' / '${entrypointModuleId}' trong ${catalogPath}.`);
      continue;
    }
    seenPackageIds.add(packageId);
    seenEntrypointIds.add(entrypointModuleId);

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
    } else if (isForbiddenSourcePath(source)) {
      spec.error = `${packageId} trỏ tới nguồn bị cấm: ${source}.`;
      errors.push(spec.error);
    }

    packages.push(spec);
  }

  return {
    loadedAt: new Date().toISOString(),
    routerVersion,
    architectureVersion: archExpectedVersion,
    catalogVersion: expectedCatVersion,
    ciPath,
    ciContent,
    architecturePath: archPath,
    architectureContent,
    aisBinding,
    aisPath: aisBinding?.file ?? "",
    aisError,
    packages,
    verifiedFiles,
    readEvidence,
    errors,
  };
}

export interface DependencyClosureResult {
  orderedPackageIds: string[];
  directEdges: DependencyEdge[];
  blockers: string[];
}

/**
 * Compute transitive REQUIRES closure for a selected set of root package IDs.
 * Detects missing targets, inadmissible (non-ACTIVE/forbidden) targets, and cycles.
 * Only blocks work depending on the unresolved edge.
 */
export function closeHardDependencies(
  rootPackageIds: string[],
  catalogPackages: HubPackageSpec[]
): DependencyClosureResult {
  const byPackageId = new Map(catalogPackages.map((p) => [p.packageId, p]));
  const byEntrypointId = new Map(catalogPackages.map((p) => [p.entrypointModuleId, p]));

  const resolveRef = (ref: string): HubPackageSpec | null => {
    const trimmed = ref.trim();
    if (byPackageId.has(trimmed)) return byPackageId.get(trimmed)!;
    if (byEntrypointId.has(trimmed)) return byEntrypointId.get(trimmed)!;
    // Support explicit "HUB-PKG-X/HUB-X-ENTRY" or "HUB-PKG-X::HUB-X-ENTRY"
    const sep = trimmed.includes("::") ? "::" : trimmed.includes("/") ? "/" : null;
    if (sep) {
      const [pkgPart, modPart] = trimmed.split(sep).map((s) => s.trim());
      const pkg = byPackageId.get(pkgPart);
      if (pkg && (!modPart || pkg.entrypointModuleId === modPart)) {
        return pkg;
      }
    }
    return null;
  };

  const directEdges: DependencyEdge[] = [];
  const edgeSeen = new Set<string>();
  const blockers: string[] = [];
  const orderedPackageIds: string[] = [];
  const visited = new Set<string>();
  const activeStack: string[] = [];

  const visit = (pkgId: string): boolean => {
    if (visited.has(pkgId)) return true;
    const cycleIdx = activeStack.indexOf(pkgId);
    if (cycleIdx !== -1) {
      const cycleChain = [...activeStack.slice(cycleIdx), pkgId].join(" -> ");
      blockers.push(`Phát hiện vòng phụ thuộc REQUIRES (cycle): ${cycleChain}.`);
      return false;
    }

    const pkg = byPackageId.get(pkgId);
    if (!pkg) {
      blockers.push(`Gói '${pkgId}' không tồn tại trong Root Catalog.`);
      return false;
    }
    if (pkg.error || pkg.status !== "ACTIVE") {
      blockers.push(`Gói '${pkgId}' không hợp lệ để kích hoạt: ${pkg.error ?? pkg.status}.`);
      return false;
    }

    activeStack.push(pkgId);
    let ok = true;
    for (const reqRef of pkg.requires) {
      const target = resolveRef(reqRef);
      const edgeKey = `${pkgId}->${target ? target.packageId : reqRef}`;
      if (!edgeSeen.has(edgeKey)) {
        edgeSeen.add(edgeKey);
        directEdges.push({ from: pkgId, to: target ? target.packageId : reqRef });
      }
      if (!target) {
        blockers.push(`Gói '${pkgId}' yêu cầu REQUIRES '${reqRef}' nhưng không tìm thấy trong Catalog.`);
        ok = false;
        continue;
      }
      if (target.error || target.status !== "ACTIVE") {
        blockers.push(
          `Phụ thuộc REQUIRES '${target.packageId}' của '${pkgId}' bị chặn: ${target.error ?? target.status}.`
        );
        ok = false;
        continue;
      }
      if (!visit(target.packageId)) {
        ok = false;
      }
    }
    activeStack.pop();

    if (ok) {
      visited.add(pkgId);
      if (!orderedPackageIds.includes(pkgId)) {
        orderedPackageIds.push(pkgId);
      }
    }
    return ok;
  };

  for (const rootId of rootPackageIds) {
    visit(rootId);
  }

  return { orderedPackageIds, directEdges, blockers };
}

/**
 * Perform SOURCE_RESOLUTION (FULL_FILE read + exact header/role/version/filename verification)
 * for ONE selected package entrypoint on demand.
 */
export async function resolveSelectedPackageEntry(
  pkg: HubPackageSpec,
  readFile: FileReader,
  turnCache?: Map<string, HubPackageSpec>
): Promise<{ ok: true; spec: HubPackageSpec } | { ok: false; error: string }> {
  const cached = turnCache?.get(pkg.packageId);
  if (cached && cached.content && cached.readEvidence) {
    return { ok: true, spec: cached };
  }
  if (pkg.error) {
    return { ok: false, error: pkg.error };
  }
  if (pkg.status !== "ACTIVE") {
    return { ok: false, error: `${pkg.packageId} không ở trạng thái ACTIVE (${pkg.status}).` };
  }
  if (isForbiddenSourcePath(pkg.source)) {
    return { ok: false, error: `${pkg.packageId} trỏ tới nguồn bị cấm: ${pkg.source}.` };
  }

  let content: string;
  try {
    content = await readFile(pkg.source);
  } catch (err) {
    return {
      ok: false,
      error: `Không đọc được ${pkg.packageId} (${pkg.source}): ${err instanceof Error ? err.message : String(err)}`,
    };
  }

  const hdrErr = verifyMarkdownHeaders(
    content,
    {
      moduleId: pkg.entrypointModuleId,
      packageId: pkg.packageId,
      runtimeRole: pkg.runtimeRole,
      status: "ACTIVE",
      version: pkg.version,
      enforceModuleFilename: true,
    },
    pkg.source
  );
  if (hdrErr) {
    return { ok: false, error: hdrErr };
  }

  const leaves = discoverLeavesFromEntry(content);
  const resolved: HubPackageSpec = {
    ...pkg,
    content,
    readEvidence: makeReadEvidence(pkg.source, content, {
      moduleId: pkg.entrypointModuleId,
      packageId: pkg.packageId,
      runtimeRole: pkg.runtimeRole,
      status: "ACTIVE",
      version: pkg.version,
    }),
    leaves,
  };
  turnCache?.set(pkg.packageId, resolved);
  return { ok: true, spec: resolved };
}

/**
 * Perform SOURCE_RESOLUTION (FULL_FILE read + exact header/role/version/filename verification)
 * for ONE package-selected leaf on demand.
 */
export async function resolveSelectedLeaf(
  parentPkg: HubPackageSpec,
  leaf: HubLeafSpec,
  readFile: FileReader,
  turnLeafCache?: Map<string, HubLeafSpec>
): Promise<{ ok: true; leaf: HubLeafSpec } | { ok: false; error: string }> {
  const cacheKey = `${parentPkg.packageId}::${leaf.moduleId}`;
  const cached = turnLeafCache?.get(cacheKey);
  if (cached && cached.content && cached.readEvidence) {
    return { ok: true, leaf: cached };
  }
  if (leaf.status !== "ACTIVE") {
    return { ok: false, error: `Lá ${leaf.moduleId} không ở trạng thái ACTIVE (${leaf.status}).` };
  }
  if (isForbiddenSourcePath(leaf.source)) {
    return { ok: false, error: `Lá ${leaf.moduleId} trỏ tới nguồn bị cấm: ${leaf.source}.` };
  }

  let content: string;
  try {
    content = await readFile(leaf.source);
  } catch (err) {
    return {
      ok: false,
      error: `Không đọc được lá ${leaf.moduleId} (${leaf.source}): ${err instanceof Error ? err.message : String(err)}`,
    };
  }

  const hdrErr = verifyMarkdownHeaders(
    content,
    {
      moduleId: leaf.moduleId,
      packageId: parentPkg.packageId,
      runtimeRole: leaf.role,
      status: "ACTIVE",
      version: leaf.version,
      enforceModuleFilename: true,
    },
    leaf.source
  );
  if (hdrErr) {
    return { ok: false, error: hdrErr };
  }

  const resolved: HubLeafSpec = {
    ...leaf,
    content,
    readEvidence: makeReadEvidence(leaf.source, content, {
      moduleId: leaf.moduleId,
      packageId: parentPkg.packageId,
      runtimeRole: leaf.role,
      status: "ACTIVE",
      version: leaf.version,
    }),
  };
  turnLeafCache?.set(cacheKey, resolved);
  return { ok: true, leaf: resolved };
}

/**
 * Perform SOURCE_RESOLUTION for the Architecture-bound AIS pipeline contract on demand.
 */
export async function resolveAisContract(
  snapshot: HubSnapshot,
  readFile: FileReader
): Promise<{ ok: true; content: string; evidence: ReadEvidence } | { ok: false; error: string }> {
  if (snapshot.aisError || !snapshot.aisBinding) {
    return {
      ok: false,
      error: snapshot.aisError ?? "Thiếu khai báo AIS binding trong HUB_ARCHITECTURE.",
    };
  }
  const binding = snapshot.aisBinding;
  if (isForbiddenSourcePath(binding.file)) {
    return { ok: false, error: `AIS binding trỏ tới đường dẫn bị cấm: ${binding.file}.` };
  }

  let content: string;
  try {
    content = await readFile(binding.file);
  } catch (err) {
    return {
      ok: false,
      error: `Không đọc được ${binding.file}: ${err instanceof Error ? err.message : String(err)}`,
    };
  }

  const hdrErr = verifyMarkdownHeaders(
    content,
    {
      moduleId: binding.moduleId,
      runtimeRole: binding.runtimeRole,
      status: binding.status,
      version: binding.version,
    },
    binding.file
  );
  if (hdrErr) {
    return { ok: false, error: hdrErr };
  }

  return {
    ok: true,
    content,
    evidence: makeReadEvidence(binding.file, content, {
      moduleId: binding.moduleId,
      runtimeRole: binding.runtimeRole,
      status: binding.status,
      version: binding.version,
    }),
  };
}
