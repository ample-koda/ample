import test from 'node:test';
import assert from 'node:assert/strict';
import { CAT_AVATAR, PARAMS, PRESETS, PAGES, avatarValues, lineValue, padLines, paramById, parseAvatar, presetLines, readAll, readValue, removeLines, visibleLayers } from '../miauw-model.mjs';

test('the avatar data parses within the limits and every value it follows is known', () => {
  const art = parseAvatar(CAT_AVATAR);
  assert.equal(art.width, 200);
  assert.ok(art.count > 10 && art.count <= 400);
  assert.throws(() => parseAvatar({ width: 200, height: 200, layers: [{ shape: 'ellipse', rx: { base: 1, nonsense: 2 } }] }), /unknown value/);
  assert.throws(() => parseAvatar({ width: 200, height: 200, layers: [{ shape: 'path', d: 'M 0 0 L 1 1 x' }] }), /not valid/);
  assert.throws(() => parseAvatar({ width: 200, height: 200, layers: [{ shape: 'ellipse', fill: 'red' }] }), /#rrggbb/);
  assert.throws(() => parseAvatar({ width: 5, height: 200, layers: [] }), /size/);
  assert.throws(() => parseAvatar({ width: 200, height: 200, layers: [{ shape: 'star' }] }), /unknown shape/);
});

test('the values the avatar follows: silent at rest (it blinks), mouth and pitch while it meows', () => {
  const rest = avatarValues({ singing: false }, 0.05);
  assert.deepEqual([rest.singing, rest.mouth, rest.level, rest.blink], [0, 0, 0, 1]);
  assert.equal(avatarValues({ singing: false }, 1).blink, 0);
  const v = avatarValues({ singing: true, level: 1, mouth: 0.5, pitch: 66, vibrato: 0.3 }, 0.0625);
  assert.equal(v.singing, 1);
  assert.equal(v.mouth, 0.7);   // 0.5 * (0.4 + 1)
  assert.equal(v.pitch, 0.5);   // (66 - 36) / 60
  assert.ok(Math.abs(v.vibrato - 0.3 * Math.sin(2 * Math.PI * 4 * 0.0625)) < 1e-12);
  assert.equal(avatarValues({ singing: true, level: 1, mouth: 1, pitch: 200 }, 0).pitch, 1);
});

test('singing swaps the closed face for the open mouth and moves the mouth numbers', () => {
  const art = parseAvatar(CAT_AVATAR);
  const mouthCy = (values) => visibleLayers(art.layers, values).find((s) => s.layer.shape === 'ellipse' && s.layer.fill === '#5a1f2a');
  assert.equal(mouthCy(avatarValues({ singing: false }, 1)), undefined);
  const open = mouthCy(avatarValues({ singing: true, level: 1, mouth: 1, pitch: 60 }, 0));
  assert.equal(open.cy, 116 + 7 * 1);
  assert.equal(open.ry, 3 + 15 * 1);
});

test('a preset becomes the right lines, voice by name and poly as on/off', () => {
  const byName = (n) => PRESETS.find((p) => p.name === n);
  assert.deepEqual(presetLines(byName('Lonely cat')), [
    { name: 'poly', value: 'off' }, { name: 'glide', value: '0.4' }, { name: 'decay', value: '2' }, { name: 'vibrato', value: '0.5' }]);
  assert.deepEqual(presetLines(byName('Tom')).find((l) => l.name === 'voice'), { name: 'voice', value: 'Bruno' });
  assert.deepEqual(presetLines(byName('Meow')), []);
  assert.equal(lineValue(paramById('say'), 0), 'nothing');
  assert.equal(lineValue(paramById('speed'), 2.4), '2');
  for (const preset of PRESETS) for (const l of presetLines(preset)) assert.ok(paramById(l.name), l.name);
});

test('values read back from the lines of the block, with defaults for missing or broken ones', () => {
  assert.equal(readValue(paramById('voice'), 'luna'), 2);
  assert.equal(readValue(paramById('voice'), '"Bruno"'), 3);
  assert.equal(readValue(paramById('poly'), 'off'), 0);
  assert.equal(readValue(paramById('decay'), 'junk'), 0.9);
  assert.equal(readValue(paramById('meow'), '7'), 1);
  assert.equal(readAll({}).chorus, 0.35);
});

test('remove my settings removes only the lines the block has; the pad writes meow and resonance', () => {
  assert.deepEqual(removeLines({ enabled: 'on', voice: 'Milo', gain: '0.5', other: 'x' }), [{ name: 'voice', remove: true }, { name: 'gain', remove: true }]);
  assert.deepEqual(removeLines({}), []);
  assert.deepEqual(padLines(paramById('meow'), paramById('resonance'), 0.5, 1.4), [{ name: 'meow', value: '0.5' }, { name: 'resonance', value: '1' }]);
});

test('the pages only name parameters that exist, each once', () => {
  const seen = [];
  for (const page of PAGES) for (const s of page.sections) seen.push(...s.params, ...(s.pad || []));
  for (const id of seen) assert.ok(paramById(id), id);
  assert.equal(new Set(seen).size, seen.length);
  assert.equal(PARAMS.length, seen.length);
});

test('a preset writes its values and removes every other cat line, as one change', async () => {
  const { presetChanges } = await import('../miauw-model.mjs');
  const lonely = PRESETS.find((p) => p.name === 'Lonely cat');
  const changes = presetChanges({ enabled: 'on', noise: '0.2', chorus: '0.5', decay: '1' }, lonely);
  assert.deepEqual(changes.filter((c) => c.remove), [{ name: 'chorus', remove: true }, { name: 'noise', remove: true }]);
  assert.deepEqual(changes.filter((c) => !c.remove).map((c) => c.name), ['decay', 'vibrato', 'poly', 'glide']);
  assert.ok(!changes.some((c) => c.name === 'enabled'));
  assert.deepEqual(presetChanges({}, lonely).filter((c) => c.remove), []);
  assert.deepEqual(presetChanges({ voice: 'Milo' }, PRESETS.find((p) => p.name === 'Meow')), [{ name: 'voice', remove: true }]);
});

test('the picker shows the preset whose values are exactly the written lines, else (none)', async () => {
  const { presetOf } = await import('../miauw-model.mjs');
  assert.equal(presetOf({ poly: 'off', glide: '0.4', decay: '2', vibrato: '0.5' }), 'Lonely cat');
  assert.equal(presetOf({ poly: 'off', glide: '0.4', decay: '2', vibrato: '0.5', noise: '0.1' }), '(none)');
  assert.equal(presetOf({ voice: 'Bruno' }), '(none)');
  assert.equal(presetOf({ voice: 'Milo' }), 'Meow voice');
  assert.equal(presetOf({ poly: 'off', glide: '0.4', decay: '2' }), '(none)');
  assert.equal(presetOf({ enabled: 'off' }), 'Meow');
});
