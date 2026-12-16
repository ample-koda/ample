import test from 'node:test';
import assert from 'node:assert/strict';
import { playedParams, stepParams } from '../ample-steps.mjs';

// The browser twin of AmpleVersions.ForBuild for one block (the drum steps are tested in drum-grid.test.mjs).
test('an ample 1 sampler that says nothing about ties strikes every piece again; ample 2 and a written word keep theirs', () => {
  assert.equal(stepParams('sampler', { file: 'a.wav' }, { version: 1 }).ties, 'restrike');
  assert.equal(stepParams('sampler', { file: 'a.wav', ties: 'join' }, { version: 1 }).ties, 'join');
  assert.equal(stepParams('sampler', { file: 'a.wav' }, { version: 2 }).ties, undefined);
});

test('an ample 1 compressor is cut to its 1.x range; other blocks pass unchanged', () => {
  assert.equal(stepParams('compressor', { ratio: '30' }, { version: 1 }).ratio, '20');
  const delay = { time: '9000' };
  assert.equal(stepParams('delay', delay, { version: 1 }), delay);
});

// review of #2021 (P1-1): only trim had sections in 0.1.32, so a block with sections is read as ample 2 and no step applies (AmpleVersions.HasOldShape)
test('an ample 1 sampler with sections joins its ties; one without sections restrikes', () => {
  assert.equal(stepParams('sampler', { file: 'a.wav' }, { sections: true, version: 1 }).ties, undefined);
  assert.equal(stepParams('sampler', { file: 'a.wav' }, { sections: false, version: 1 }).ties, 'restrike');
  assert.equal(stepParams('midi-humanize', { amount: '10' }, { sections: true, version: 1 }).meter, undefined);
});

test('blockVersion reads a block with sections as the current version, except trim', async () => {
  const { blockVersion } = await import('../drum-grid.mjs');
  assert.equal(blockVersion({ tpl: 'drums', hasSections: true }, 1), 2);
  assert.equal(blockVersion({ tpl: 'drums', hasSections: false }, 1), 1);
  assert.equal(blockVersion({ tpl: 'trim', hasSections: true }, 1), 1);
  assert.equal(blockVersion(undefined, 1), 1);
});

// review of #2021 (Q1): 0.1.32 compared enabled with its quotes (cut "off" played on) and did not read enabled of a map
test('an ample 1 cut with a quoted off and a map with enabled off play on', () => {
  assert.equal(stepParams('cut', { enabled: '"off"' }, { version: 1 }).enabled, 'on');
  assert.equal(stepParams('cut', { enabled: 'off' }, { version: 1 }).enabled, 'off');
  assert.equal(stepParams('join', { enabled: '"off"' }, { version: 1 }).enabled, 'on');
  assert.equal(stepParams('map', { enabled: 'off' }, { version: 1 }).enabled, 'on');
  assert.equal(stepParams('map', { enabled: 'off' }, { version: 2 }).enabled, 'off');
});

// review P2-6 of #2021: the live chain plays every block through the steps, with the knob changes on top, one case per step
test('the live chain reads every block of an ample 1 song through the steps', () => {
  const node = (tpl, params, hasSections = false) => ({ tpl, params, hasSections });
  assert.equal(playedParams(node('compressor', { ratio: '40' }), {}, 1).ratio, '20');   // 1.x range
  assert.equal(playedParams(node('compressor', {}), { ratio: '40' }, 1).ratio, '20');   // a knob change is read the same way
  assert.equal(playedParams(node('sampler', {}), {}, 1).ties, 'restrike');
  assert.equal(playedParams(node('midi-humanize', {}), {}, 1).meter, 'ample-legacy-v0.1.32');
  assert.equal(playedParams(node('quantize', {}), {}, 1).meter, 'ample-legacy-v0.1.32');
  assert.equal(playedParams(node('fade', { direction: 'inn' }), {}, 1).direction, 'out');   // choice word
  assert.equal(playedParams(node('cut', { enabled: '"off"' }), {}, 1).enabled, 'on');   // quoted
  assert.equal(playedParams(node('map', { enabled: 'off' }), {}, 1).enabled, 'on');   // not read by 0.1.32
  assert.deepEqual(playedParams(node('compressor', { ratio: '40' }), {}, 2), { ratio: '40' });   // ample 2: as written
  assert.deepEqual(playedParams(node('sampler', {}, true), {}, 1), { math: 'ample-legacy-v0.2.2' });   // sections: newer than 0.1.32; read as ample 2, it keeps the maths of 2 (#2515)
  assert.deepEqual(playedParams(undefined, { gain: '1' }, 1), { gain: '1' });
});

// owner V3 (review of #2021): a block written in a module or component file follows that file's own ample version, not the song's
test('a block from a module file follows the module version in either direction', () => {
  const sampler = (ampleVersion) => ({ tpl: 'sampler', params: {}, hasSections: false, ampleVersion });
  assert.equal(playedParams(sampler(2), {}, 1).ties, undefined);   // ample 2 module in an ample 1 song
  assert.equal(playedParams(sampler(1), {}, 2).ties, 'restrike');   // ample 1 module in an ample 2 song
  assert.equal(playedParams(sampler(null), {}, 1).ties, 'restrike');   // a block of the song itself
});

test('an ample 1 or 2 distortion keeps the shaping of 0.2.2; ample 3 and a written word keep theirs (DistortionVersions.KeepOldShaping)', () => {
  for (const version of [1, 2]) assert.equal(stepParams('distortion', { mode: 'hard' }, { version }).oversample, 'ample-legacy-v0.2.2');
  assert.equal(stepParams('distortion', { mode: 'hard' }, { version: 2, sections: true }).oversample, 'ample-legacy-v0.2.2');
  assert.equal(stepParams('distortion', { mode: 'hard' }, { version: 3 }).oversample, undefined);
  assert.equal(stepParams('distortion', { oversample: '4x' }, { version: 2 }).oversample, '4x');
  // a saturation model does not run the plain distortion: left as it is, as KeepOldShaping (the server sends the model as saturationModel)
  for (const model of ['density3', 'peaksonly']) assert.equal(stepParams('distortion', {}, { version: 2, sections: true, model }).oversample, undefined);
  assert.equal(playedParams({ tpl: 'distortion', params: {}, hasSections: true, saturationModel: 'tube2' }, {}, 2).oversample, undefined);
  assert.equal(playedParams({ tpl: 'distortion', params: {}, hasSections: true, saturationModel: null }, {}, 2).oversample, 'ample-legacy-v0.2.2');
  assert.equal(playedParams({ tpl: 'distortion', params: {}, hasSections: false }).oversample, undefined);   // no version: the current one
});
