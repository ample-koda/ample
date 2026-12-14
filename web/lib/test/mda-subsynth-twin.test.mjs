// The browser twin of the mda-subsynth block (mda-subsynth-core.mjs): the float output of the compiled original (spec-tests/mda/subsynth-reference.json)
// bit for bit, the 16-bit takes of the C# renderer from option text (spec-tests/mda/subsynth-cases.json) through the build preview, and a state that
// does not depend on the buffers. @ample:mda-subsynth
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { SubSynthEngine, knobsOfText, toSample, knobOfHz, knobOfMs } from '../mda-subsynth-core.mjs';
import { subsynthAudio } from '../clientside-mda-subsynth.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));
const load = (file) => JSON.parse(readFileSync(root + file, 'utf8'));
const template = load('spec/templates/mda-subsynth.json');

function fnv(channels, bitsOf) {
  let h = 2166136261;
  for (const ch of channels) for (let i = 0; i < ch.length; i++) h = Math.imul((h ^ bitsOf(ch, i)) >>> 0, 16777619) >>> 0;
  return '0x' + h.toString(16).padStart(8, '0');
}
const floatBits = (() => { const u = new Uint32Array(1), v = new Float32Array(u.buffer); return (ch, i) => { v[0] = ch[i]; return u[0]; }; })();
const shortBits = (ch, i) => ch[i] & 0xffff;

// the test input of tools/mda-reference/fxref.cpp: 16-bit samples of a saw and an LCG noise, silent in every third stretch of gap frames
function input(length, saw, noise, gap) {
  const L = new Int16Array(length), R = new Int16Array(length), st = [12345, 67890];
  for (let i = 0; i < length; i++) {
    for (let ch = 0; ch < 2; ch++) {
      st[ch] = (Math.imul(st[ch], 1664525) + 1013904223) >>> 0;
      const s = ((i * (ch + 2)) % 200) * 300 - 30000, n = (st[ch] >>> 16) - 32768;
      let v = Math.trunc((s * saw + n * noise) / 100);
      if (gap > 0 && Math.floor(i / gap) % 3 === 2) v = 0;
      (ch ? R : L)[i] = Math.max(-32768, Math.min(32767, v));
    }
  }
  return [L, R];
}

function play(knobs, inL, inR, pieces = [1, 63, 100, 7777]) {
  const n = inL.length, a = Float32Array.from(inL, (x) => x / 32768), b = Float32Array.from(inR, (x) => x / 32768);
  const l = new Float32Array(n), r = new Float32Array(n), e = new SubSynthEngine(knobs);
  let at = 0;
  for (const piece of pieces) {
    const m = Math.min(piece, n - at);
    e.process(a.subarray(at), b.subarray(at), l.subarray(at), r.subarray(at), m);
    at += m;
  }
  e.process(a.subarray(at), b.subarray(at), l.subarray(at), r.subarray(at), n - at, true);
  return [l, r];
}

test('the twin plays what the compiled original plays, bit for bit', () => {
  const ref = load('spec-tests/mda/subsynth-reference.json');
  assert.ok(ref.cases.length >= 8);
  for (const c of ref.cases) {
    const [inL, inR] = input(c.length, ...c.input);
    const [l, r] = play(c.params.map(Math.fround), inL, inR);
    for (let i = 0; i < c.left.length; i++) {
      assert.equal(l[i * c.every], Math.fround(c.left[i]), `${c.name} left ${i * c.every}`);
      assert.equal(r[i * c.every], Math.fround(c.right[i]), `${c.name} right ${i * c.every}`);
    }
    assert.equal(fnv([l, r], floatBits), c.hash, c.name);
  }
});

test('the text cases give the 16-bit takes of the build, also through the build preview', async () => {
  for (const c of load('spec-tests/mda/subsynth-cases.json').cases) {
    const [inL, inR] = input(c.length, ...c.input);
    let left = inL, right = inR;
    if (c.text.enabled !== 'off') {
      const [l, r] = play(knobsOfText(c.text, c.rate), inL, inR);
      left = Int16Array.from(l, toSample); right = Int16Array.from(r, toSample);
    }
    assert.equal(fnv([left, right], shortBits), c.hash, c.name);
    const preview = await subsynthAudio({ sampleRate: c.rate, channels: [Float32Array.from(inL, (x) => x / 32768), Float32Array.from(inR, (x) => x / 32768)] }, c.text);
    const back = preview.channels.map((ch) => Int16Array.from(ch, (x) => Math.round(x * 32768)));
    assert.equal(fnv(back, shortBits), c.hash, `${c.name} (build preview)`);
  }
});

test('the buffers do not matter, and a knob turned while it plays keeps the filter memories', () => {
  const [inL, inR] = input(9000, 50, 20, 0);
  const defaults = knobsOfText({}, 44100);
  const osc = knobsOfText({ type: 'oscillator', threshold: '-40 dB' }, 44100);
  for (const knobs of [defaults, osc]) {
    const one = play(knobs, inL, inR, [9000]), many = play(knobs, inL, inR, [1, 2, 3, 61, 64, 65, 127, 128, 129, 500]);
    assert.deepEqual(many, one);
  }
  const e = new SubSynthEngine(osc), x = new Float32Array(128).fill(0.25), y = new Float32Array(128);
  e.process(x, x, y, y, 100);
  const kept = [e.f1, e.f2, e.f3, e.f4, e.phi, e.env];
  e.set(knobsOfText({ type: 'divide', level: '90 %' }, 44100));
  assert.deepEqual([e.f1, e.f2, e.f3, e.f4, e.phi, e.env], kept);   // sample-compare-ok: the filter memories, phase and envelope
  assert.equal(e.dvd, 1);   // the octave divider restarts
});

test('tune and release in Hz and ms come back as the original shows them', () => {
  for (const rate of [22050, 44100, 48000]) {
    for (const k of [0, 0.25, 0.6, 1]) {
      const hz = 0.0726 * rate * 10 ** (-2.5 + 1.5 * k);
      assert.ok(Math.abs(knobOfHz(hz, rate) - k) < 1e-6, `${rate} Hz ${k}`);
      const ms = -301.03 / (rate * Math.log10(1 - 10 ** (-2 - 3 * k)));
      assert.ok(Math.abs(knobOfMs(ms, rate) - k) < 1e-5, `${rate} ms ${k}`);
    }
  }
  assert.equal(knobOfHz(0, 44100), 0);
  assert.equal(knobOfMs(1e9, 44100), 1);
});

test('the template, the knob names and the defaults agree', () => {
  const names = template.parameters.map((p) => p.name);
  for (const n of ['type', 'level', 'tune', 'dry', 'threshold', 'release']) assert.ok(names.includes(n), n);
  const defaults = Object.fromEntries(template.parameters.map((p) => [p.name, p.default]));
  assert.deepEqual(knobsOfText(defaults, 44100), knobsOfText({}, 44100));
  assert.deepEqual(template.parameters.find((p) => p.name === 'type').options, ['distort', 'divide', 'invert', 'oscillator']);
});
