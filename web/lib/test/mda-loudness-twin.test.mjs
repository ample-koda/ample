// The browser twin of the mda-loudness block (mda-loudness-core.mjs): the float output of the compiled original (spec-tests/mda/loudness-reference.json)
// bit for bit, the 16-bit takes of the C# renderer from option text (spec-tests/mda/loudness-cases.json) through the build preview, and a state that
// does not depend on the buffers. @ample:mda-loudness
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { LoudnessEngine, knobsOfText, toSample, DEFAULTS } from '../mda-loudness-core.mjs';
import { loudnessAudio } from '../clientside-mda-loudness.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));
const load = (file) => JSON.parse(readFileSync(root + file, 'utf8'));
const template = load('spec/templates/mda-loudness.json');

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

function play(rate, knobs, inL, inR, pieces = [1, 63, 100, 7777]) {
  const n = inL.length, a = Float32Array.from(inL, (x) => x / 32768), b = Float32Array.from(inR, (x) => x / 32768);
  const l = new Float32Array(n), r = new Float32Array(n), e = new LoudnessEngine(rate, knobs);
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
  const ref = load('spec-tests/mda/loudness-reference.json');
  assert.ok(ref.cases.length >= 5);
  for (const c of ref.cases) {
    const [inL, inR] = input(c.length, ...c.input);
    const [l, r] = play(c.rate, c.params.map(Math.fround), inL, inR);
    for (let i = 0; i < c.left.length; i++) {
      assert.equal(l[i * c.every], Math.fround(c.left[i]), `${c.name} left ${i * c.every}`);
      assert.equal(r[i * c.every], Math.fround(c.right[i]), `${c.name} right ${i * c.every}`);
    }
    assert.equal(fnv([l, r], floatBits), c.hash, c.name);
  }
});

test('the text cases give the 16-bit takes of the build, also through the build preview', async () => {
  for (const c of load('spec-tests/mda/loudness-cases.json').cases) {
    const [inL, inR] = input(c.length, ...c.input);
    let left = inL, right = inR;
    if (c.text.enabled !== 'off') {
      const [l, r] = play(c.rate, knobsOfText(c.text), inL, inR);
      left = Int16Array.from(l, toSample); right = Int16Array.from(r, toSample);
    }
    assert.equal(fnv([left, right], shortBits), c.hash, c.name);
    const preview = await loudnessAudio({ sampleRate: c.rate, channels: [Float32Array.from(inL, (x) => x / 32768), Float32Array.from(inR, (x) => x / 32768)] }, c.text);
    const back = preview.channels.map((ch) => Int16Array.from(ch, (x) => Math.round(x * 32768)));
    assert.equal(fnv(back, shortBits), c.hash, `${c.name} (build preview)`);
  }
});

test('the buffers do not matter, and a knob turned while it plays keeps the filter memories', () => {
  const [inL, inR] = input(9000, 50, 20, 0);
  const one = play(44100, DEFAULTS, inL, inR, [9000]), many = play(44100, DEFAULTS, inL, inR, [1, 2, 3, 61, 64, 65, 127, 128, 129, 500]);
  assert.deepEqual(many, one);
  const e = new LoudnessEngine(44100, DEFAULTS), x = new Float32Array(128).fill(0.25), y = new Float32Array(128);
  e.process(x, x, y, y, 100);
  const kept = [...e.Z, ...e.z];
  e.set(knobsOfText({ loudness: '-10 dB' }));
  assert.deepEqual([...e.Z, ...e.z], kept);   // sample-compare-ok: eight filter memories
});

test('the template, the knob names and the defaults agree', () => {
  const names = template.parameters.map((p) => p.name);
  for (const n of ['loudness', 'output', 'link']) assert.ok(names.includes(n), n);
  const defaults = Object.fromEntries(template.parameters.map((p) => [p.name, p.default]));
  assert.deepEqual(knobsOfText(defaults), DEFAULTS);
});
