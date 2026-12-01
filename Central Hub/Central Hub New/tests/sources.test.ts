import { expect, it } from 'vitest';
import { SourceStore } from '../src/sources';
import { actualReader } from './helpers';

it('reads current active core and every actual package interface without a duplicate catalog', async () => {
  const store = new SourceStore(actualReader); const core = await store.loadCore();
  expect(core.ci.version).toBe('2.1'); expect(core.router.version).toBe('2.1');
  expect(core.architecture.version).toBe('2.2'); expect(core.catalog.version).toBe('2.2');
  expect(core.packages).toHaveLength(5);
  for (const row of core.packages) {
    const entry = await store.entry(row.packageId!);
    for (const binding of entry.leaves) expect((await store.leaf(row.packageId!, binding.moduleId)).readEvidence).toBe('FULL_FILE');
  }
  expect(store.loaded.get('HUB-SHOP-ENTRY')?.leaves.map(l => l.moduleId)).toEqual(['HUB-SHOP-SEARCH']);
  expect(store.loaded.get('HUB-MEDIA-ENTRY')?.leaves.map(l => l.moduleId)).toEqual(['HUB-MEDIA-MOVIE', 'HUB-MEDIA-MUSIC']);
});
it('blocks identity/version mismatch and undeclared leaves instead of falling back', async () => {
  const store = new SourceStore(async path => (await actualReader(path)).replace('Version: 1.2', 'Version: 99.0'));
  await store.loadCore(); await expect(store.entry('HUB-PKG-TECHNICAL')).rejects.toThrow('Binding');
  const actual = new SourceStore(actualReader); await actual.loadCore(); await actual.entry('HUB-PKG-MEDIA');
  await expect(actual.leaf('HUB-PKG-MEDIA', 'HUB-SHOP-SEARCH')).rejects.toThrow('interface');
});
it('closes explicit REQUIRES and detects missing/cyclic dependencies without implicit autoload', async () => {
  const store = new SourceStore(actualReader); await store.loadCore();
  const media = await store.entry('HUB-PKG-MEDIA');
  const food = await store.entry('HUB-PKG-FOOD');
  media.requires = [{ package_id: 'HUB-PKG-FOOD', module_id: 'HUB-FOOD-ENTRY' }];
  expect((await store.closeDependencies([media])).map(m => m.moduleId)).toEqual(['HUB-FOOD-ENTRY', 'HUB-MEDIA-ENTRY']);
  food.requires = [{ package_id: 'HUB-PKG-MEDIA', module_id: 'HUB-MEDIA-ENTRY' }];
  await expect(store.closeDependencies([media])).rejects.toThrow('cycle');
  food.requires = [{ package_id: 'HUB-PKG-MISSING', module_id: 'MISSING' }];
  await expect(store.closeDependencies([media])).rejects.toThrow('Catalog');
});
