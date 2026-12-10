// The browser twin of the modal block (Elements): the shared corpus of ModalCorpusTests.cs bit for bit, and the options, the strength, the
// gain, the noise gate and the module length against numbers worked out by hand.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { corpus, renderCase, textOf } from './modal-corpus.mjs';
import { knobsOf, DEFAULT_KNOBS, strengthOf, gainFactor, toInt16, moduleLength, renderModule, MODAL, STRING, STRINGS, OMINOUS } from '../modal-core.mjs';
import { exp10 } from '../deterministic-math.mjs';
import { frequencyOf } from '../modal-voice.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));
const hex = (h) => '0x' + h.toString(16).padStart(8, '0');

test('every case of the shared corpus gives the hash of the C# renderer', async () => {
  const cases = corpus().cases;
  assert.ok(cases.length >= 70);
  for (const c of cases) assert.equal(hex((await renderCase(c)).hash), c.hash, c.name);
});

test('cases marked same give the same hash, the others differ', () => {
  const cases = corpus().cases, byName = Object.fromEntries(cases.map((c) => [c.name, c.hash]));
  for (const c of cases.filter((x) => x.same)) assert.equal(c.hash, byName[c.same], c.name);
  const distinct = cases.filter((c) => !c.same).map((c) => c.hash);
  assert.equal(new Set(distinct).size, distinct.length);
});

test('writing every default equals writing nothing, in the knobs', () => {
  const nothing = knobsOf(textOf({}));
  assert.deepEqual(nothing, { ...DEFAULT_KNOBS });
  const template = JSON.parse(readFileSync(root + 'spec/templates/modal.json', 'utf8'));
  const all = Object.fromEntries(template.parameters.map((p) => [p.name, String(p.default ?? '')]));
  assert.deepEqual(knobsOf(textOf(all)), nothing);
});

test('each option is read as the C# reads it (numbers worked out by hand)', () => {
  const k = knobsOf(textOf({ model: 'strings', voices: '20', legato: 'on', velocity: '40 %', contour: '"30 %"', bow: '150 %', 'bow-timbre': '100 %',
    'bow-speak': '25 %', blow: '-5 %', flow: '12.5 %', 'blow-timbre': 'x', strike: '0 %', mallet: '70 %', 'strike-timbre': '100 %', geometry: '55 %',
    brightness: '90 %', damping: '100 %', position: '10 %', space: '250 %', fm: '-150 %', serial: '12.9', 'low-cut': '500 Hz' }));
  assert.equal(k.model, STRINGS);
  assert.equal(k.voices, 8);                          // clamped to 8
  assert.equal(k.legato, true);
  assert.equal(k.velocity, Math.fround(0.4));
  assert.equal(k.contour, Math.fround(0.3));          // the quotes are cut
  assert.equal(k.bow, 1);                             // 150 % clamped to 1
  assert.equal(k.bowTimbre, Math.fround(0.9995));     // the top of a knob that indexes a table
  assert.equal(k.bowSpeak, 0.25);
  assert.equal(k.blow, 0);                            // -5 % clamped to 0
  assert.equal(k.flow, 0.125);
  assert.equal(k.blowTimbre, 0.5);                    // not a number: the default
  assert.equal(k.strike, 0);
  assert.equal(k.mallet, Math.fround(0.7));
  assert.equal(k.strikeTimbre, Math.fround(0.995));
  assert.equal(k.geometry, Math.fround(0.55));
  assert.equal(k.damping, Math.fround(0.9995));
  assert.equal(k.space, 2);                           // space reaches 200 %
  assert.equal(k.fm, -1);
  assert.equal(k.serial, 12);                         // whole numbers: 12.9 is 12
  assert.equal(k.lowCut, 200);                        // at most 200 Hz
  for (const [word, model] of [['modal', MODAL], ['string', STRING], ['ominous', OMINOUS], ['Modal', MODAL]]) {
    assert.equal(knobsOf(textOf({ model: word })).model, model, word);
  }
  assert.equal(knobsOf(textOf({ legato: 'yes' })).legato, false);
  assert.equal(knobsOf(textOf({ serial: '99999999999' })).serial, 4294967295);
});

test('strength, gain, module length and pitch are the numbers worked out by hand', () => {
  // 0.5 + 1 x (64 / 127 - 0.5) = 0.503937...; velocity 0 % keeps 0.5 for every note
  assert.equal(strengthOf(64, 1), Math.fround(0.5 + Math.fround(Math.fround(64 / 127) - 0.5)));
  assert.equal(strengthOf(1, 0), 0.5);
  assert.equal(strengthOf(127, 1), 1);
  assert.equal(strengthOf(500, 1), 1);                // velocity clamped to 127
  assert.equal(gainFactor('-6 dB'), exp10(-6 / 20) * 32768);
  assert.equal(gainFactor('40 dB'), exp10(24 / 20) * 32768);   // clamped to +24 dB
  assert.deepEqual([...toInt16(Float32Array.of(0.5, -0.5, 1.5, 1 / 65536), 32768)], [16384, -16384, 32767, 1]);   // 0.5 rounds away from zero
  // 13230 samples at 44.1 kHz are 9600 at 32 kHz, plus 16 of look-ahead, 2, and one block of 16
  assert.equal(moduleLength(13230, 44100), 9634);
  // A4 = 440 Hz: 440 / 32000 cycles per sample, from the module's two tables (1/256 semitone steps)
  assert.ok(Math.abs(frequencyOf(69) - 440 / 32000) < 1e-7);
  assert.ok(Math.abs(frequencyOf(81) / frequencyOf(69) - 2) < 1e-5);
});

test('the noise gate passes a loud input and mutes one below -80 dB', async () => {
  const k = { ...DEFAULT_KNOBS, strike: 0 };
  const length = 3200, loud = new Float32Array(length).fill(0.25), quiet = new Float32Array(length).fill(0.00001);
  const peak = (x) => x.reduce((m, v) => Math.max(m, Math.abs(v)), 0);
  const { loadNodeSamples } = await import('../modal-core.mjs');
  await loadNodeSamples();
  const run = (blow) => renderModule(k, [{ start: 0, held: 4000, pitch: 60, velocity: 100 }], 32000, 0n, length, { blow, strike: null, fm: null });
  const none = run(null), withLoud = run(loud), withQuiet = run(quiet);
  assert.ok(peak(withLoud.left) > 0.01, `loud ${peak(withLoud.left)}`);
  // -100 dB in: the gate gain is level / 0.0001 with level about (1e-5)^2, so the input reaches the module at about 1e-10 of its size
  assert.ok(peak(withQuiet.left) < 1e-7, `quiet ${peak(withQuiet.left)}`);
  assert.ok(peak(none.left) === 0 && peak(none.right) === 0);   // no strike, no bow, no blow: silence
});

test('an ominous note falls silent after its release (the strength is let go at note-off)', async () => {
  const { loadNodeSamples } = await import('../modal-core.mjs');
  await loadNodeSamples();
  const k = { ...DEFAULT_KNOBS, model: OMINOUS };
  const { right } = renderModule(k, [{ start: 0, held: 3200, pitch: 50, velocity: 127 }], 32000, 0n, 64000);
  const rms = (from, n) => Math.sqrt(right.subarray(from, from + n).reduce((s, v) => s + v * v, 0) / n);
  assert.ok(rms(0, 3200) > 1e-3);
  assert.ok(rms(60000, 3200) < rms(0, 3200) * 1e-3, `${rms(60000, 3200)}`);
});
