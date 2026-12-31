import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync, readdirSync } from 'node:fs';
import { drumVoiceOf } from '../drum-voice.mjs';
import { readSection } from '../sections.mjs';
import { kitHits, renderKitChannels, voiceSoundOf } from '../drum-kits.mjs';
import { kitOf } from '../clientside-drums.mjs';
import { blockVersion, playParams } from '../drum-grid.mjs';
import { stepParams } from '../ample-steps.mjs';
import { EXACT } from '../sample-math.mjs';
import { keepsVoicePeaks } from '../sound-words.mjs';

// The corpora of tests/Ample.Engine.Tests/VoicePeaksTests.cs: a voice louder than full scale keeps its peaks from ample 4 (VoicePeaks).
const read = (name) => JSON.parse(readFileSync(new URL(`../../../spec-tests/drum-voice/${name}`, import.meta.url), 'utf8'));
const sha = (samples) => createHash('sha256').update(new Uint8Array(samples.buffer, samples.byteOffset, samples.byteLength)).digest('hex').toUpperCase();

test('loud voices have the samples and the headroom of the server', () => {
  const { rate, seed, cases } = read('peaks.json');
  for (const c of cases) {
    const { section } = readSection([`voice x { ${c.options} }`], 0, 0);
    const voice = drumVoiceOf(Object.fromEntries(section.params.map((p) => [p.name, p.value])), 'x', section.sections);
    const sound = voiceSoundOf(voice, BigInt(seed), rate, EXACT, c.keep);
    assert.deepEqual({ headroom: sound.headroom, sha256: sha(sound.samples) }, { headroom: c.headroom, sha256: c.sha256 }, `${c.options} (keep ${c.keep})`);
  }
});

const play = (row, version, extra = {}) => ({ kit: row.kit, params: { kit: row.kit, pattern: `"${row.pattern}"`, humanize: '0', ...extra }, seed: BigInt(row.seed), sampleRate: 44100,
  firstBar: 1, bars: 1, activeBars: [1], context: { version } });

// the parameters as the preview plays them (clientside-preview.js): the steps to the current version, then those of the drums
const played = (row) => playParams(stepParams('drums', { kit: row.kit, pattern: `"${row.pattern}"`, humanize: '0', math: 'exact' }, { version: row.ample }), row.ample);

test('a block of loud voices without the word is the take of the server, in every ample', () => {
  const rows = read('peaks-blocks.json');
  assert.deepEqual([...new Set(rows.map((r) => r.ample))].sort(), [1, 2, 3, 4]);
  for (const row of rows) {
    const params = played(row), base = play(row, blockVersion({ tpl: 'drums' }, row.ample));
    assert.equal(params['voice-peaks'], undefined);   // the version decides, not a word of the test
    const [left] = renderKitChannels({ ...base, kit: kitOf(params), params, float: row.ample >= 3 });
    assert.equal(sha(left), row.sha256, `${row.kit} (ample ${row.ample})`);
  }
});

test('the word of the block brings the old reading back, and a live hit keeps its peaks', () => {
  const rows = read('peaks-blocks.json'), three = rows.find((r) => r.kit === '909' && r.ample === 3);
  const peak = (hits) => Math.max(...hits.map((h) => h.samples.reduce((m, x) => Math.max(m, Math.abs(x)), 0)));
  assert.equal(keepsVoicePeaks({}, 4), true);
  assert.equal(keepsVoicePeaks({}, 3), false);
  assert.equal(keepsVoicePeaks({ 'voice-peaks': 'ample-legacy-v0.3.2' }, 4), false);
  assert.equal(sha(renderKitChannels({ ...play({ ...three, kit: '909 modern' }, 4, { 'voice-peaks': 'ample-legacy-v0.3.2' }), float: true })[0]), three.sha256);
  const loud = { kit: 'synth:pad', seed: 7n, sampleRate: 44100, firstBar: 1, bars: 1, activeBars: [1], params: { pattern: '"kick:X..............."' } };
  const text = 'drum-voice pad {\n  voice kick { preset 909-kick  gain 9 dB }\n}\n';
  assert.ok(peak(kitHits({ ...loud, context: { text, version: 4 } }).hits) > 40000);
  assert.ok(peak(kitHits({ ...loud, context: { text, version: 3 } }).hits) <= 32768);
});

test('every place in the page that renders a kit gives it the song around the block, so its version', () => {
  const app = new URL('../../app/', import.meta.url), calls = [];
  for (const name of readdirSync(app).filter((f) => f.endsWith('.js'))) {
    const text = readFileSync(new URL(name, app), 'utf8');
    for (const m of text.matchAll(/(?:await|return) renderBuiltinDrumChannels\([^;]*;/g)) calls.push([name, m[0]]);
  }
  assert.ok(calls.length >= 4);
  for (const [name, call] of calls) assert.match(call, /drumContext\(item\.id\)|resolved\.context/, name);
});

test('a drum-voice block with a place is the kit of a drums block', () => {
  const base = { kit: 'synth:pad', params: { pattern: '"kick:X..............."' }, seed: 7n, sampleRate: 44100, firstBar: 1, bars: 1, activeBars: [1] };
  const [free, placed, more] = ['', ' at 1 for 1', ' at 1 for 1, 9 for 4'].map((place) => {
    const text = `drum-voice pad${place} {\n  voice kick { preset 909-kick }\n}\n`;
    return sha(renderKitChannels({ ...base, context: { text, version: 4 } })[0]);
  });
  assert.equal(placed, free);
  assert.equal(more, free);
});
