import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { tipsOf, withTips } from './pack-tips.mjs';

const packs = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'audio-packs');
const read = (name) => JSON.parse(fs.readFileSync(path.join(packs, name), 'utf8'));

// packs.json (the manifest the zips are made from) is not in every copy of the repository; without it there is nothing to compare
const manifestMissing = fs.existsSync(path.join(packs, 'packs.json')) ? false : 'audio-packs/packs.json is not in this copy of the repository';

test('the tips in packs.json are the tips of the catalog the program embeds (run node tools/build-sample-pack-zips.mjs --tips)', { skip: manifestMissing }, () => {
  const manifest = read('packs.json');
  const index = read('packs-index.json');
  assert.deepEqual(index, withTips(index, manifest.packs));
  // the licence kind (and the licence text) of the catalog are the ones of packs.json; the zips are not touched by a change of the kind
  for (const pack of manifest.packs) {
    const entry = index.find((p) => p.id === pack.id);
    assert.ok(entry, `${pack.id} is not in packs-index.json`);
    assert.equal(entry.licenseKind, pack.licenseKind, `${pack.id}: licenseKind differs between packs.json and packs-index.json`);
    assert.equal(entry.license, pack.license, `${pack.id}: license text differs`);
  }
  assert.ok(index.find((p) => p.id === 'big-rusty-drums').tips.kit.includes('pack:big-rusty'));
  for (const pack of manifest.packs) {
    for (const set of pack.sets.filter((s) => 'tip' in s)) {
      const ok = typeof set.tip === 'string' && set.tip.length > 0 && set.tip.length <= 600;
      assert.ok(ok, `${pack.id}/${set.name}: a tip is a text of at most 600 characters (PackCatalog.MaxTipLength)`);
    }
  }
});

test('a pack without tips gets no tips field, and an old tips field is replaced', () => {
  const index = [{ id: 'a', sha256: 'x', tips: { old: 'gone' } }, { id: 'b', sha256: 'y' }];
  const manifestPacks = [{ id: 'a', sets: [{ name: 'kit', tip: 'Use it.' }, { name: 'spare' }] }, { id: 'b', sets: [{ name: 'kit' }] }];
  assert.deepEqual(withTips(index, manifestPacks), [{ id: 'a', sha256: 'x', tips: { kit: 'Use it.' } }, { id: 'b', sha256: 'y' }]);
  assert.equal(tipsOf(undefined), undefined);
});
