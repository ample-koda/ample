import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import test from 'node:test';
import { freeverbProcess, freeverbCoefficients, freeverbLength } from '../clientside-reverb-freeverb.mjs';
import { processReverbBuffer } from '../clientside-reverb.mjs';
import { sameSamples } from './sample-compare.mjs';

const rate = 44100;

// the test signal of the reference driver (tests/Ample.Engine.Tests/ReverbFreeverbTests.cs): a 16-bit noise burst on each side, then silence
function signal(length = 88200) {
  const l = new Float32Array(length), r = new Float32Array(length);
  for (let i = 0; i < l.length; i++) {
    l[i] = i < 22050 ? ((((i * 7919) % 2001) - 1000) * 16) / 32768 : 0;
    r[i] = i < 11025 ? ((((i * 104729) % 1999) - 999) * 9) / 32768 : 0;
  }
  return [l, r];
}

// FNV-1a 64 over the bits of the left and the right float of every frame
function hash(l, r) {
  let h = 0xcbf29ce484222325n;
  const bits = new Uint32Array(1), view = new Float32Array(bits.buffer);
  const add = (v) => {
    view[0] = v;
    for (let k = 0; k < 4; k++) h = ((h ^ BigInt((bits[0] >>> (8 * k)) & 0xff)) * 0x100000001b3n) & 0xffffffffffffffffn;
  };
  for (let i = 0; i < l.length; i++) { add(l[i]); add(r[i]); }
  return h.toString(16).padStart(16, '0');
}

// the same numbers as the C# test: the original Freeverb built with g++ gives them
const CASES = [
  [{ roomSize: 0.5, damping: 0.5, wet: 0.333, dry: 0.5, width: 1 }, 0, 'e5f2148eadc3ea90', -0.0915985852],
  [{ roomSize: 0.9, damping: 0.2, wet: 0.8, dry: 0.1, width: 0.3 }, 0, '3421dfaa05e9f0f6', -0.401702881],
  [{ roomSize: 0.7, damping: 0.6, wet: 0.5, dry: 0, width: 0.8 }, 30000, '96828a6cb968ff29', -0.27724576],
  // ten seconds at the shortest room: the tail reaches the denormal range, where the original flushes it to 0
  [{ roomSize: 0, damping: 0, wet: 1, dry: 0, width: 1 }, -441000, '7a392512cfa285e3', -0.492260903],
];

test('the twin gives the floats of the original bit for bit', () => {
  for (const [k, freezeAt, expected, at12345] of CASES) {
    const [l, r] = signal(freezeAt < 0 ? -freezeAt : 88200);
    const [yl, yr] = freeverbProcess(k, l, r, rate, (i) => (freezeAt > 0 && i >= freezeAt ? 1 : 0));
    assert.equal(hash(yl, yr), expected);
    assert.equal(yl[12345], Math.fround(at12345));
  }
});

test('the tuning and the coefficients are those of tuning.h and update()', () => {
  assert.deepEqual([freeverbLength(1116, 44100), freeverbLength(1116, 48000), freeverbLength(1116, 22050), freeverbLength(1116, 96000)], [1116, 1215, 558, 2429]);
  const c = freeverbCoefficients({ roomSize: 0.5, damping: 0.5, wet: 0.333, dry: 0.5, width: 1 }, false);
  assert.equal(c.feedback, Math.fround(Math.fround(Math.fround(0.5) * Math.fround(0.28)) + Math.fround(0.7)));
  assert.equal(c.dry, 1);
  assert.equal(c.wet2, 0);
  const held = freeverbCoefficients({ roomSize: 0.5, damping: 0.5, wet: 0.333, dry: 0.5, width: 1 }, true);
  assert.deepEqual([held.feedback, held.damp1, held.damp2, held.gain], [1, 0, 1, 0]);
});

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/reverb.json', import.meta.url), 'utf8')).sections;
const NL = String.fromCharCode(10);
const block = (sections, input) => processReverbBuffer(input, { $sections: sections }, rate, undefined, { tempo: 120, beatsPerBar: 4, firstBar: 1 }, { specs });

test('reverb freeverb block: the model with the defaults of the template, a mono source into both inputs', () => {
  const x = new Float32Array(rate);
  for (let i = 0; i < 2000; i++) x[i] = ((((i * 7919) % 2001) - 1000) * 10) / 32768;
  const [l, r] = block('  room { model freeverb }', [x]);
  const [el, er] = freeverbProcess({ roomSize: 0.5, damping: 0.5, width: 1, wet: 0.333, dry: 0.5, freeze: 'off' }, x, x, rate);
  sameSamples([...l], [...el]);
  sameSamples([...r], [...er]);
  assert.notDeepEqual([...l.slice(2000, 4000)], [...r.slice(2000, 4000)]);
  assert.throws(() => block('  room { model freeverb }' + NL + '  freeverb { room-size 2 }', [x]), /room-size 2 is outside 0 to 1/);
});

test('reverb freeverb block: a freeze curve holds the room from 50 %', () => {
  const x = new Float32Array(rate * 4);
  for (let i = 0; i < 4410; i++) x[i] = ((((i * 7919) % 2001) - 1000) * 10) / 32768;
  // a bar is 2 s at 120 bpm: auto(1:0, 2:100) passes 50 % at 1 s
  const [l] = block('  room { model freeverb }' + NL + '  freeverb { dry 0  freeze auto(1:0, 2:100) }', [x]);
  const rms = (y, from, to) => Math.sqrt(y.slice(from, to).reduce((s, v) => s + v * v, 0) / (to - from));
  const [free] = block('  room { model freeverb }' + NL + '  freeverb { dry 0 }', [x]);
  assert.ok(rms(l, 3 * rate, 4 * rate) > 10 * rms(free, 3 * rate, 4 * rate));
});
