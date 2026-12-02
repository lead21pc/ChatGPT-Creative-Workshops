import type { FileReader } from "../types";

export function createV22FixtureFiles(): Record<string, string> {
  return {
    "HUB_ROUTER_v2.1.yaml": `
format_version: '1'
module_id: HUB-CORE-ROUTER
runtime_role: CORE_ROUTER
router_version: '2.1'
status: ACTIVE
contracts:
  architecture: {file: HUB_ARCHITECTURE_v2.2.md, module_id: HUB-CORE-ARCH, version: '2.2', status: ACTIVE}
  root_catalog: {file: HUB_PACKAGE_CATALOG_v2.2.yaml, module_id: HUB-CORE-PACKAGE-CATALOG, version: '2.2', status: ACTIVE}
  ci: HUB_CI_v2.1.md
`,
    "HUB_CI_v2.1.md": "OUTPUT / EXPLANATION\nUse clear Vietnamese.",
    "HUB_ARCHITECTURE_v2.2.md": [
      "# Central Hub shared architecture",
      "",
      "Module ID: HUB-CORE-ARCH",
      "Runtime role: CORE_ARCHITECTURE",
      "Scope: shared topology, ownership, technical composition and contextual data interfaces",
      "Status: ACTIVE",
      "Version: 2.2",
      "",
      "## Core services by need",
      "",
      "AIS binding: exact source tool_pipelines/AIS/AIS_PIPELINE_v2.0.md, Module ID HUB-CORE-AIS, role TOOL_PIPELINE, ACTIVE, version 2.0.",
    ].join("\n"),
    "HUB_PACKAGE_CATALOG_v2.2.yaml": `
format_version: '1'
module_id: HUB-CORE-PACKAGE-CATALOG
runtime_role: PACKAGE_CATALOG
status: ACTIVE
version: '2.2'
packages:
- package_id: HUB-PKG-TECHNICAL
  entrypoint_module_id: HUB-TECH-ENTRY
  runtime_role: REASONING_PROFILE
  status: ACTIVE
  version: '1.2'
  applicability: Mechanism reasoning and diagnosis.
  source: library_modules/Technical/HUB-TECH-ENTRY_v1.2.md
  requires: []
- package_id: HUB-PKG-AUTHORING
  entrypoint_module_id: HUB-AUTH-ENTRY
  runtime_role: CAPABILITY
  status: ACTIVE
  version: '1.1'
  applicability: Admit /AT, /AT P1 or /AT P2 only.
  source: library_modules/Authoring/HUB-AUTH-ENTRY_v1.1.md
  requires: []
- package_id: HUB-PKG-SHOPPING
  entrypoint_module_id: HUB-SHOP-ENTRY
  runtime_role: DOMAIN_CONTROL
  status: ACTIVE
  version: '1.3'
  applicability: Purchase comparison and constraints.
  source: library_modules/Shopping/HUB-SHOP-ENTRY_v1.3.md
  requires: []
- package_id: HUB-PKG-FOOD
  entrypoint_module_id: HUB-FOOD-ENTRY
  runtime_role: DOMAIN_CONTROL
  status: ACTIVE
  version: '0.4'
  applicability: Culinary diagnosis and planning.
  source: library_modules/Food/HUB-FOOD-ENTRY_v0.4.md
  requires: []
- package_id: HUB-PKG-MEDIA
  entrypoint_module_id: HUB-MEDIA-ENTRY
  runtime_role: DOMAIN_CONTROL
  status: ACTIVE
  version: '1.2'
  applicability: Film and music analysis.
  source: library_modules/Media/HUB-MEDIA-ENTRY_v1.2.md
  requires: []
`,
    "tool_pipelines/AIS/AIS_PIPELINE_v2.0.md":
      "# AIS\nModule ID: HUB-CORE-AIS\nRuntime role: TOOL_PIPELINE\nStatus: ACTIVE\nVersion: 2.0\n",
    "library_modules/Technical/HUB-TECH-ENTRY_v1.2.md":
      "# Tech\nModule ID: HUB-TECH-ENTRY\nPackage ID: HUB-PKG-TECHNICAL\nRuntime role: REASONING_PROFILE\nStatus: ACTIVE\nVersion: 1.2\nBody.",
    "library_modules/Authoring/HUB-AUTH-ENTRY_v1.1.md":
      "# Auth\nModule ID: HUB-AUTH-ENTRY\nPackage ID: HUB-PKG-AUTHORING\nRuntime role: CAPABILITY\nStatus: ACTIVE\nVersion: 1.1\nBody.",
    "library_modules/Shopping/HUB-SHOP-ENTRY_v1.3.md":
      "# Shop\nModule ID: HUB-SHOP-ENTRY\nPackage ID: HUB-PKG-SHOPPING\nRuntime role: DOMAIN_CONTROL\nStatus: ACTIVE\nVersion: 1.3\n\nSelect HUB-SHOP-SEARCH / HUB-PKG-SHOPPING / DOMAIN_PROCEDURE / ACTIVE / 1.2 only when needed. Its exact source is library_modules/Shopping/HUB-SHOP-SEARCH_v1.2.md.",
    "library_modules/Shopping/HUB-SHOP-SEARCH_v1.2.md":
      "# Shop Search\nModule ID: HUB-SHOP-SEARCH\nPackage ID: HUB-PKG-SHOPPING\nRuntime role: DOMAIN_PROCEDURE\nStatus: ACTIVE\nVersion: 1.2\nBody.",
    "library_modules/Food/HUB-FOOD-ENTRY_v0.4.md":
      "# Food\nModule ID: HUB-FOOD-ENTRY\nPackage ID: HUB-PKG-FOOD\nRuntime role: DOMAIN_CONTROL\nStatus: ACTIVE\nVersion: 0.4\nBody.",
    "library_modules/Media/HUB-MEDIA-ENTRY_v1.2.md": [
      "# Media",
      "Module ID: HUB-MEDIA-ENTRY",
      "Package ID: HUB-PKG-MEDIA",
      "Runtime role: DOMAIN_CONTROL",
      "Status: ACTIVE",
      "Version: 1.2",
      "",
      "| Module ID | Role | Status | Version | Source |",
      "| --- | --- | --- | --- | --- |",
      "| HUB-MEDIA-MOVIE | DOMAIN_PROCEDURE | ACTIVE | 1.1 | library_modules/Media/HUB-MEDIA-MOVIE_v1.1.md |",
      "| HUB-MEDIA-MUSIC | DOMAIN_PROCEDURE | ACTIVE | 1.1 | library_modules/Media/HUB-MEDIA-MUSIC_v1.1.md |",
    ].join("\n"),
    "library_modules/Media/HUB-MEDIA-MOVIE_v1.1.md":
      "# Movie\nModule ID: HUB-MEDIA-MOVIE\nPackage ID: HUB-PKG-MEDIA\nRuntime role: DOMAIN_PROCEDURE\nStatus: ACTIVE\nVersion: 1.1\nBody.",
    "library_modules/Media/HUB-MEDIA-MUSIC_v1.1.md":
      "# Music\nModule ID: HUB-MEDIA-MUSIC\nPackage ID: HUB-PKG-MEDIA\nRuntime role: DOMAIN_PROCEDURE\nStatus: ACTIVE\nVersion: 1.1\nBody.",
  };
}

export function readerFromMap(files: Record<string, string>): FileReader {
  return async (relPath: string) => {
    const key = relPath.replace(/\\/g, "/");
    if (!(key in files)) {
      throw new Error(`Missing file: ${key}`);
    }
    return files[key];
  };
}
