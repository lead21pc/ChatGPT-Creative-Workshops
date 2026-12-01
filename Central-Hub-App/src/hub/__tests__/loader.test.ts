import { readFile as fsReadFile } from "node:fs/promises";
import path from "node:path";
import { describe, expect, it } from "vitest";
import { loadHubSnapshot } from "../loader";
import type { FileReader } from "../types";
import { createV22FixtureFiles, readerFromMap } from "./fixtures";

describe("loadHubSnapshot", () => {
  it("loads and verifies all 12 active v2.2 controls and discovers leaves", async () => {
    const snap = await loadHubSnapshot(readerFromMap(createV22FixtureFiles()));
    expect(snap.errors).toEqual([]);
    expect(snap.verifiedFiles.length).toBe(12);
    const shopping = snap.packages.find((p) => p.packageId === "HUB-PKG-SHOPPING");
    expect(shopping?.leaves.map((l) => l.moduleId)).toEqual(["HUB-SHOP-SEARCH"]);
    const media = snap.packages.find((p) => p.packageId === "HUB-PKG-MEDIA");
    expect(media?.leaves.map((l) => l.moduleId)).toEqual(["HUB-MEDIA-MOVIE", "HUB-MEDIA-MUSIC"]);
  });

  it("fails closed per package on version mismatch or forbidden archive source", async () => {
    const files = createV22FixtureFiles();
    files["library_modules/Food/HUB-FOOD-ENTRY_v0.4.md"] =
      "# Food\nModule ID: HUB-FOOD-ENTRY\nPackage ID: HUB-PKG-FOOD\nStatus: ACTIVE\nVersion: 9.9\n";
    files["HUB_PACKAGE_CATALOG_v2.2.yaml"] = files["HUB_PACKAGE_CATALOG_v2.2.yaml"].replace(
      "library_modules/Technical/HUB-TECH-ENTRY_v1.2.md",
      "Source_archive/HUB-TECH-ENTRY_v1.2.md"
    );

    const snap = await loadHubSnapshot(readerFromMap(files));
    const food = snap.packages.find((p) => p.packageId === "HUB-PKG-FOOD");
    const tech = snap.packages.find((p) => p.packageId === "HUB-PKG-TECHNICAL");
    const media = snap.packages.find((p) => p.packageId === "HUB-PKG-MEDIA");

    expect(food?.error).toContain("Version không khớp");
    expect(tech?.error).toContain("nguồn bị cấm");
    expect(media?.error).toBeUndefined();
  });

  it("verifies real local Central Hub v2.2 directory when CENTRAL_HUB_TEST_DIR is provided", async () => {
    const hubDir = process.env.CENTRAL_HUB_TEST_DIR;
    if (!hubDir) return;
    const reader: FileReader = async (rel) => fsReadFile(path.join(hubDir, rel), "utf8");
    const snap = await loadHubSnapshot(reader);
    expect(snap.errors).toEqual([]);
    expect(snap.verifiedFiles.length).toBe(12);
    const shopping = snap.packages.find((p) => p.packageId === "HUB-PKG-SHOPPING");
    expect(shopping?.leaves.map((l) => l.moduleId)).toEqual(["HUB-SHOP-SEARCH"]);
    const media = snap.packages.find((p) => p.packageId === "HUB-PKG-MEDIA");
    expect(media?.leaves.map((l) => l.moduleId)).toEqual(["HUB-MEDIA-MOVIE", "HUB-MEDIA-MUSIC"]);
  });
});
