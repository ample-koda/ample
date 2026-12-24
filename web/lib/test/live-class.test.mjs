import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { LIVE_CLASS, liveClassOf, whyNotLive, hasLocalPreview } from '../live-class.mjs';
import { shippedTemplateIds } from '../../../tools/shipped-templates.mjs';

const dir = new URL('../../../spec/templates/', import.meta.url);
// the templates the tree ships: a block that stays private (release-paths.txt) is not in the tables of the public files
const templates = shippedTemplateIds().map((id) => ({ id, json: JSON.parse(readFileSync(new URL(`${id}.json`, dir), 'utf8')) }));

test('every template has a live class and no stale entries remain', () => {
  const ids = templates.map((t) => t.id);
  assert.deepEqual(ids.filter((id) => !LIVE_CLASS[id]), []);
  assert.deepEqual(Object.keys(LIVE_CLASS).filter((id) => !ids.includes(id)), []);
});

// instruments that play live notes from their own engine (a worklet), not through the live effect graph the livePreview flag names
const LIVE_INSTRUMENTS = new Set(['delay-llama', 'physical', 'modal', 'mda-epiano', 'mda-dx10', 'mda-piano', 'opl']);   // instruments with their own live worklet

test('the class agrees with the livePreview flag of the template', () => {
  for (const { id, json } of templates) {
    if (json.livePreview === true) assert.equal(liveClassOf(id), 'live', id);
    else if (!LIVE_INSTRUMENTS.has(id)) assert.notEqual(liveClassOf(id), 'live', id);
  }
});

test('every block that is not live has a reason', () => {
  for (const { id } of templates) if (liveClassOf(id) !== 'live') assert.ok(whyNotLive(id).length > 10, id);
  assert.equal(whyNotLive('delay'), '');
});

test('visual and data blocks have a reason that can follow "No audio of its own:"', async () => {
  const { liveClassOf, whyNotLive } = await import('../live-class.mjs');
  for (const id of ['scorer', 'variants', 'mood-scene', 'lyrics', 'curve', 'follow']) {
    assert.ok(['visual', 'data'].includes(liveClassOf(id)), id);
    assert.ok(whyNotLive(id).length > 10, id);
  }
});

test('the Advanced window previews the same blocks as before the hard-coded set was retired', () => {
  const before = ['eq', 'filter', 'compressor', 'duck', 'distortion', 'delay', 'reverb', 'volume', 'convolution', 'denoise', 'chorus', 'tremolo', 'pan', 'width',
    'phaser', 'flanger', 'gate', 'limiter', 'bitcrusher', 'deesser', 'master', 'basskit', 'orbitkick', 'galactic'];   // basskit, orbitkick, galactic: live worklets
  const since = ['mda-leslie', 'tape', 'talkbox', 'mda-loudness', 'mda-subsynth'];   // added later, with its own worklet in the live chain (studio/preview/audio.js)
  assert.deepEqual(Object.keys(LIVE_CLASS).filter(hasLocalPreview).sort(), [...before, ...since].sort());
});

test('every template flagged livePreview has a live class and a window preview (or a documented own path)', () => {
  for (const { id, json } of templates) if (json.livePreview === true) assert.ok(hasLocalPreview(id) || ['peq', 'delay-llama', 'physical'].includes(id), id);
});

test('the physical block plays live in its own worklet, not in the Advanced window on its input', () => {
  assert.equal(liveClassOf('physical'), 'live');
  assert.equal(whyNotLive('physical'), '');
  assert.equal(hasLocalPreview('physical'), false);
});
