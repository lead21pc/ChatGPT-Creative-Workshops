import { parseDocument } from 'yaml';
import { checkCancelled, HubError } from './contract';

export type Binding = { moduleId: string; packageId?: string; role: string; version: string; status: string; path: string };
export type Dependency = { module_id: string; package_id?: string };
export type Source = Binding & { content: string; requires: Dependency[]; readEvidence: 'FULL_FILE'; leaves: Binding[] };
export type PackageRow = Binding & { applicability: string; requires: Dependency[] };
export type Core = { ci: Source; router: Source; architecture: Source; catalog: Source; packages: PackageRow[] };
export type SourceReader = (path: string) => Promise<string>;

function fail(message: string): never { throw new HubError('SOURCE_INVALID', message); }
function yaml(text: string): Record<string, any> {
  const doc = parseDocument(text, { uniqueKeys: true });
  if (doc.errors.length || doc.warnings.length) fail('YAML không hợp lệ hoặc có cú pháp chưa được chấp nhận');
  const value = doc.toJS({ maxAliasCount: 0 });
  if (!value || typeof value !== 'object' || Array.isArray(value)) fail('Nguồn YAML không phải mapping');
  return value;
}
function field(value: unknown, name: string): string {
  if (typeof value !== 'string' || !value.trim()) fail(`Thiếu metadata ${name}`);
  return value;
}
function mdField(text: string, label: string, optional = false): string | undefined {
  const hits = [...text.matchAll(new RegExp(`^${label}: (.+)$`, 'gm'))];
  if (hits.length !== 1) { if (optional && !hits.length) return undefined; fail(`Metadata ${label} thiếu hoặc trùng`); }
  return hits[0][1].trim();
}
function dependencies(value: unknown): Dependency[] {
  if (value === undefined) return [];
  if (!Array.isArray(value) || value.some(d => !d || typeof d.module_id !== 'string' || (d.package_id !== undefined && typeof d.package_id !== 'string')))
    fail('Khai báo REQUIRES không được hỗ trợ');
  return value as Dependency[];
}

export class SourceStore {
  readonly loaded = new Map<string, Source>();
  core?: Core;
  constructor(private read: SourceReader) {}

  async load(binding: Binding, signal?: AbortSignal): Promise<Source> {
    checkCancelled(signal);
    const content = await this.read(binding.path);
    checkCancelled(signal);
    const isYaml = binding.path.endsWith('.yaml');
    const data = isYaml ? yaml(content) : undefined;
    const actual = {
      moduleId: data ? data.module_id : mdField(content, 'Module ID'),
      packageId: data ? data.package_id : mdField(content, 'Package ID', true),
      role: data ? data.runtime_role : mdField(content, 'Runtime role'),
      version: data ? data.version ?? data.router_version : mdField(content, 'Version'),
      status: data ? data.status : mdField(content, 'Status'),
    };
    for (const key of ['moduleId', 'packageId', 'role', 'version', 'status'] as const) {
      if (actual[key] !== binding[key]) fail(`Binding lệch ${key}: ${binding.moduleId}`);
    }
    if (binding.status !== 'ACTIVE') fail(`Nguồn không ACTIVE: ${binding.moduleId}`);
    if (!binding.path.endsWith(`${binding.moduleId}_v${binding.version}.${isYaml ? 'yaml' : 'md'}`) && !binding.moduleId.startsWith('HUB-CORE-'))
      fail(`Tên nguồn không khớp danh tính: ${binding.moduleId}`);
    const requiresHeader = isYaml ? undefined : mdField(content, 'Requires', true);
    const requires = dependencies(data?.requires ?? (requiresHeader ? yaml(`requires: ${requiresHeader}`).requires : undefined));
    const source: Source = { ...binding, content, requires, readEvidence: 'FULL_FILE', leaves: [] };
    this.loaded.set(binding.moduleId, source);
    return source;
  }

  async loadCore(signal?: AbortSignal): Promise<Core> {
    checkCancelled(signal);
    const readme = await this.read('README.md');
    const pin = (prefix: string) => {
      const paths = [...new Set(readme.match(new RegExp(`${prefix}_v[0-9.]+\\.(?:md|yaml)`, 'g')) ?? [])];
      if (paths.length !== 1) fail(`README không xác định duy nhất ${prefix}`);
      return paths[0];
    };
    const ciPath = pin('HUB_CI');
    const routerPath = pin('HUB_ROUTER');
    const routerText = await this.read(routerPath);
    const routerData = yaml(routerText);
    if (routerData.module_id !== 'HUB-CORE-ROUTER' || routerData.status !== 'ACTIVE' || routerData.contracts?.ci !== ciPath)
      fail('Router và CI không cùng binding được README chấp nhận');
    const corePin = (key: 'architecture' | 'root_catalog', prefix: string): Binding => {
      const p = routerData.contracts?.[key];
      if (!p || p.file !== pin(prefix) || p.status !== 'ACTIVE') fail(`Core binding lệch: ${key}`);
      return { moduleId: field(p.module_id, 'module_id'), role: key === 'architecture' ? 'CORE_ARCHITECTURE' : 'PACKAGE_CATALOG',
        path: field(p.file, 'file'), version: field(p.version, 'version'), status: 'ACTIVE' };
    };
    // CI is a plain instruction artifact; its exact path/version comes from README and Router.
    const ciContent = await this.read(ciPath);
    if (!ciContent.trim()) fail('CI trống');
    const ci: Source = { moduleId: 'HUB-CORE-CI', role: 'CORE_CI', status: 'ACTIVE', path: ciPath,
      version: /_v([0-9.]+)\.md$/.exec(ciPath)![1], content: ciContent, requires: [], leaves: [], readEvidence: 'FULL_FILE' };
    const router = await this.load({ moduleId: 'HUB-CORE-ROUTER', role: 'CORE_ROUTER', status: 'ACTIVE', path: routerPath, version: field(routerData.router_version, 'router_version') }, signal);
    const architecture = await this.load(corePin('architecture', 'HUB_ARCHITECTURE'), signal);
    const catalog = await this.load(corePin('root_catalog', 'HUB_PACKAGE_CATALOG'), signal);
    const data = yaml(catalog.content);
    if (data.active !== true || !Array.isArray(data.packages)) fail('Catalog không hoạt động');
    const ids = new Set<string>();
    const packages: PackageRow[] = data.packages.map((p: Record<string, unknown>) => {
      const packageId = field(p.package_id, 'package_id');
      if (ids.has(packageId)) fail(`Package ID trùng: ${packageId}`);
      ids.add(packageId);
      return { packageId, moduleId: field(p.entrypoint_module_id, 'entrypoint_module_id'), role: field(p.runtime_role, 'runtime_role'),
        version: field(p.version, 'version'), status: field(p.status, 'status'), path: field(p.source, 'source'),
        applicability: field(p.applicability, 'applicability'), requires: dependencies(p.requires) };
    });
    this.core = { ci, router, architecture, catalog, packages };
    return this.core;
  }

  package(packageId: string): PackageRow {
    const row = this.core?.packages.find(p => p.packageId === packageId);
    if (!row) fail(`Package ID không có trong Catalog: ${packageId}`);
    return row;
  }

  async entry(packageId: string, signal?: AbortSignal): Promise<Source> {
    const row = this.package(packageId);
    const source = await this.load(row, signal);
    const leaves: Binding[] = [];
    // Read only the selected entrypoint's explicit current inline interface, never a global leaf scan.
    for (const line of source.content.split(/\r?\n/)) {
      const match = /^\| (HUB-[\w-]+) \| (\w+) \| (ACTIVE) \| ([\d.]+) \| (\S+) \|$/.exec(line);
      if (match) leaves.push({ moduleId: match[1], packageId, role: match[2], status: match[3], version: match[4], path: match[5] });
    }
    const inline = /Select (HUB-[\w-]+) \/ (HUB-PKG-[\w-]+) \/ (\w+) \/ (ACTIVE) \/ ([\d.]+)[\s\S]*?Its exact source is ([\w/.-]+\.md)/g;
    for (const m of source.content.matchAll(inline)) {
      if (m[2] !== packageId) fail('Interface lá trỏ sai package');
      leaves.push({ moduleId: m[1], packageId, role: m[3], status: m[4], version: m[5], path: m[6] });
    }
    if (new Set(leaves.map(l => l.moduleId)).size !== leaves.length) fail('Interface có lá trùng danh tính');
    source.leaves = leaves;
    source.requires = row.requires;
    return source;
  }

  async leaf(packageId: string, moduleId: string, signal?: AbortSignal): Promise<Source> {
    const entry = this.loaded.get(this.package(packageId).moduleId);
    if (!entry) fail('Chưa đọc entrypoint của package');
    const matches = entry.leaves.filter(l => l.moduleId === moduleId);
    if (matches.length !== 1) fail(`Lá không thuộc interface đã đọc: ${moduleId}`);
    return this.load(matches[0], signal);
  }

  async closeDependencies(roots: Source[], signal?: AbortSignal): Promise<Source[]> {
    const done = new Map<string, Source>();
    const visiting = new Set<string>();
    const visit = async (source: Source): Promise<void> => {
      const key = `${source.packageId}/${source.moduleId}`;
      if (visiting.has(key)) fail(`REQUIRES cycle: ${source.moduleId}`);
      if (done.has(key)) return;
      visiting.add(key);
      for (const edge of source.requires) {
        const owner = edge.package_id ?? source.packageId;
        if (!owner) fail('REQUIRES thiếu package sở hữu');
        const row = this.package(owner);
        const entry = this.loaded.get(row.moduleId) ?? await this.entry(owner, signal);
        const dependency = edge.module_id === row.moduleId ? entry : await this.leaf(owner, edge.module_id, signal);
        await visit(dependency);
      }
      visiting.delete(key); done.set(key, source);
    };
    for (const root of roots) await visit(root);
    return [...done.values()];
  }
}
