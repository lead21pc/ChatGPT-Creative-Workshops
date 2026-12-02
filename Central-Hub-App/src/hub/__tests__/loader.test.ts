import { readFile as fsReadFile } from "node:fs/promises";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  closeHardDependencies,
  loadHubSnapshot,
  resolveAisContract,
  resolveSelectedLeaf,
  resolveSelectedPackageEntry,
} from "../loader";
import type { FileReader } from "../types";
import { createV22FixtureFiles, readerFromMap } from "./fixtures";

describe("loadHubSnapshot & on-demand SOURCE_RESOLUTION", () => {
  it("loads and verifies ONLY the 4 shared core controls initially and derives AIS binding from Architecture", async () => {
    const readLog: string[] = [];
    const baseReader = readerFromMap(createV22FixtureFiles());
    const trackedReader: FileReader = async (rel) => {
      readLog.push(rel);
      return baseReader(rel);
    };

    const snap = await loadHubSnapshot(trackedReader);
    expect(snap.errors).toEqual([]);
    expect(snap.verifiedFiles).toEqual([
      "HUB_ROUTER_v2.1.yaml",
      "HUB_CI_v2.1.md",
      "HUB_ARCHITECTURE_v2.2.md",
      "HUB_PACKAGE_CATALOG_v2.2.yaml",
    ]);
    // Selection != availability != reading: no package entry, leaf, or AIS read eagerly
    expect(readLog).toEqual(snap.verifiedFiles);
    expect(snap.aisBinding).toEqual({
      file: "tool_pipelines/AIS/AIS_PIPELINE_v2.0.md",
      moduleId: "HUB-CORE-AIS",
      runtimeRole: "TOOL_PIPELINE",
      status: "ACTIVE",
      version: "2.0",
    });
    expect(snap.packages.every((p) => p.content === undefined && p.leaves.length === 0)).toBe(true);

    // On-demand package entry resolution discovers leaves without reading unselected leaves
    const mediaSpec = snap.packages.find((p) => p.packageId === "HUB-PKG-MEDIA")!;
    const resolvedMedia = await resolveSelectedPackageEntry(mediaSpec, trackedReader);
    expect(resolvedMedia.ok).toBe(true);
    if (resolvedMedia.ok) {
      expect(resolvedMedia.spec.leaves.map((l) => l.moduleId)).toEqual([
        "HUB-MEDIA-MOVIE",
        "HUB-MEDIA-MUSIC",
      ]);
      expect(readLog).not.toContain("library_modules/Media/HUB-MEDIA-MOVIE_v1.1.md");
      expect(readLog).not.toContain("library_modules/Media/HUB-MEDIA-MUSIC_v1.1.md");

      const movieLeaf = resolvedMedia.spec.leaves[0];
      const resolvedMovie = await resolveSelectedLeaf(
        resolvedMedia.spec,
        movieLeaf,
        trackedReader
      );
      expect(resolvedMovie.ok).toBe(true);
      expect(readLog).toContain("library_modules/Media/HUB-MEDIA-MOVIE_v1.1.md");
      expect(readLog).not.toContain("library_modules/Media/HUB-MEDIA-MUSIC_v1.1.md");
    }

    // On-demand AIS contract resolution uses Architecture binding
    const aisRes = await resolveAisContract(snap, trackedReader);
    expect(aisRes.ok).toBe(true);
    expect(readLog).toContain("tool_pipelines/AIS/AIS_PIPELINE_v2.0.md");
  });

  it("fails closed when HUB_ARCHITECTURE_v2.2.md has mismatched headers or missing AIS binding", async () => {
    const files = createV22FixtureFiles();
    files["HUB_ARCHITECTURE_v2.2.md"] =
      "# Arch\nModule ID: HUB-CORE-ARCH\nRuntime role: CORE_ARCHITECTURE\nStatus: ACTIVE\nVersion: 9.9\n";
    await expect(loadHubSnapshot(readerFromMap(files))).rejects.toThrow(/Xác minh Architecture/);

    const filesNoAis = createV22FixtureFiles();
    filesNoAis["HUB_ARCHITECTURE_v2.2.md"] =
      "# Arch\nModule ID: HUB-CORE-ARCH\nRuntime role: CORE_ARCHITECTURE\nStatus: ACTIVE\nVersion: 2.2\n";
    const snapNoAis = await loadHubSnapshot(readerFromMap(filesNoAis));
    expect(snapNoAis.aisBinding).toBeNull();
    const aisRes = await resolveAisContract(snapNoAis, readerFromMap(filesNoAis));
    expect(aisRes.ok).toBe(false);
  });

  it("rejects duplicate keys and multi-doc YAML with current js-yaml parser", async () => {
    const dupFiles = createV22FixtureFiles();
    dupFiles["HUB_ROUTER_v2.1.yaml"] += "\nstatus: ACTIVE\n";
    await expect(loadHubSnapshot(readerFromMap(dupFiles))).rejects.toThrow(/duplicated mapping key/i);

    const multiDocFiles = createV22FixtureFiles();
    multiDocFiles["HUB_ROUTER_v2.1.yaml"] += "\n---\nstatus: ACTIVE\n";
    await expect(loadHubSnapshot(readerFromMap(multiDocFiles))).rejects.toThrow(/single document/i);
  });

  it("fails closed per package on version/role/filename mismatch or forbidden archive source", async () => {
    const files = createV22FixtureFiles();
    files["library_modules/Food/HUB-FOOD-ENTRY_v0.4.md"] =
      "# Food\nModule ID: HUB-FOOD-ENTRY\nPackage ID: HUB-PKG-FOOD\nRuntime role: WRONG_ROLE\nStatus: ACTIVE\nVersion: 0.4\n";
    files["HUB_PACKAGE_CATALOG_v2.2.yaml"] = files["HUB_PACKAGE_CATALOG_v2.2.yaml"].replace(
      "library_modules/Technical/HUB-TECH-ENTRY_v1.2.md",
      "Source_archive/HUB-TECH-ENTRY_v1.2.md"
    );

    const reader = readerFromMap(files);
    const snap = await loadHubSnapshot(reader);
    const tech = snap.packages.find((p) => p.packageId === "HUB-PKG-TECHNICAL")!;
    const food = snap.packages.find((p) => p.packageId === "HUB-PKG-FOOD")!;
    const media = snap.packages.find((p) => p.packageId === "HUB-PKG-MEDIA")!;

    expect(tech.error).toContain("nguồn bị cấm");
    const foodRes = await resolveSelectedPackageEntry(food, reader);
    expect(foodRes.ok).toBe(false);
    if (!foodRes.ok) expect(foodRes.error).toContain("Runtime role");

    const mediaRes = await resolveSelectedPackageEntry(media, reader);
    expect(mediaRes.ok).toBe(true);
  });

  it("computes transitive REQUIRES closure and detects missing dependencies and cycles", async () => {
    const files = createV22FixtureFiles();
    files["HUB_PACKAGE_CATALOG_v2.2.yaml"] = files["HUB_PACKAGE_CATALOG_v2.2.yaml"]
      .replace(
        "source: library_modules/Food/HUB-FOOD-ENTRY_v0.4.md\n  requires: []",
        "source: library_modules/Food/HUB-FOOD-ENTRY_v0.4.md\n  requires: [HUB-PKG-SHOPPING]"
      )
      .replace(
        "source: library_modules/Shopping/HUB-SHOP-ENTRY_v1.3.md\n  requires: []",
        "source: library_modules/Shopping/HUB-SHOP-ENTRY_v1.3.md\n  requires: [HUB-TECH-ENTRY]"
      );
    const snap = await loadHubSnapshot(readerFromMap(files));
    const closure = closeHardDependencies(["HUB-PKG-FOOD"], snap.packages);
    expect(closure.blockers).toEqual([]);
    expect(closure.orderedPackageIds).toEqual([
      "HUB-PKG-TECHNICAL",
      "HUB-PKG-SHOPPING",
      "HUB-PKG-FOOD",
    ]);
    expect(closure.directEdges).toEqual([
      { from: "HUB-PKG-FOOD", to: "HUB-PKG-SHOPPING" },
      { from: "HUB-PKG-SHOPPING", to: "HUB-PKG-TECHNICAL" },
    ]);

    // Cycle detection
    const cycFiles = createV22FixtureFiles();
    cycFiles["HUB_PACKAGE_CATALOG_v2.2.yaml"] = cycFiles["HUB_PACKAGE_CATALOG_v2.2.yaml"]
      .replace(
        "source: library_modules/Food/HUB-FOOD-ENTRY_v0.4.md\n  requires: []",
        "source: library_modules/Food/HUB-FOOD-ENTRY_v0.4.md\n  requires: [HUB-PKG-SHOPPING]"
      )
      .replace(
        "source: library_modules/Shopping/HUB-SHOP-ENTRY_v1.3.md\n  requires: []",
        "source: library_modules/Shopping/HUB-SHOP-ENTRY_v1.3.md\n  requires: [HUB-PKG-FOOD]"
      );
    const cycSnap = await loadHubSnapshot(readerFromMap(cycFiles));
    const cycClosure = closeHardDependencies(["HUB-PKG-FOOD"], cycSnap.packages);
    expect(cycClosure.blockers.some((b) => /cycle/i.test(b))).toBe(true);
    expect(cycClosure.orderedPackageIds).toEqual([]);

    // Missing dependency detection
    const missFiles = createV22FixtureFiles();
    missFiles["HUB_PACKAGE_CATALOG_v2.2.yaml"] = missFiles["HUB_PACKAGE_CATALOG_v2.2.yaml"].replace(
      "source: library_modules/Food/HUB-FOOD-ENTRY_v0.4.md\n  requires: []",
      "source: library_modules/Food/HUB-FOOD-ENTRY_v0.4.md\n  requires: [HUB-PKG-DOES-NOT-EXIST]"
    );
    const missSnap = await loadHubSnapshot(readerFromMap(missFiles));
    const missClosure = closeHardDependencies(["HUB-PKG-FOOD"], missSnap.packages);
    expect(missClosure.blockers.some((b) => b.includes("HUB-PKG-DOES-NOT-EXIST"))).toBe(true);
    expect(missClosure.orderedPackageIds).toEqual([]);
  });

  it("verifies real local Central Hub v2.2 directory when CENTRAL_HUB_TEST_DIR is provided", async () => {
    const hubDir = process.env.CENTRAL_HUB_TEST_DIR;
    if (!hubDir) return;
    const reader: FileReader = async (rel) => fsReadFile(path.join(hubDir, rel), "utf8");
    const snap = await loadHubSnapshot(reader);
    expect(snap.errors).toEqual([]);
    expect(snap.verifiedFiles.length).toBe(4);
    expect(snap.aisBinding?.file).toBe("tool_pipelines/AIS/AIS_PIPELINE_v2.0.md");

    const aisRes = await resolveAisContract(snap, reader);
    expect(aisRes.ok).toBe(true);

    for (const pkg of snap.packages) {
      const entryRes = await resolveSelectedPackageEntry(pkg, reader);
      expect(entryRes.ok).toBe(true);
      if (entryRes.ok) {
        for (const leaf of entryRes.spec.leaves) {
          const leafRes = await resolveSelectedLeaf(entryRes.spec, leaf, reader);
          expect(leafRes.ok).toBe(true);
        }
      }
    }
  });
});
