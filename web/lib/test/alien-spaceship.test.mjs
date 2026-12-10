// The reverb model alien-spaceship in the browser against the compiled Airwindows kAlienSpaceship (g++ -O2 -ffp-contract=off, its double path, the
// generator seeded with 17): FNV-1a 64 over the bytes of every output double, the same hashes as ReverbAlienSpaceshipTests in C#.
import test from 'node:test';
import assert from 'node:assert/strict';
import { AlienSpaceshipModel, alienProcess } from '../clientside-reverb-alien.mjs';
import { sameSamples } from './sample-compare.mjs';

const knobsOf = (k) => ({ regen: k[0], derez: k[1], filter: k[2], early: k[3], position: k[4], wet: k[5] });

// the driver's signal: a rising sweep on the left, 97 Hz on the right, 16-bit, plus half a step so it is never 0
const input = (rate, i) => {
  const t = i / rate;
  return [Math.trunc(0.6 * 32767 * Math.sin(2 * Math.PI * 220 * t * (1 + t))) / 32768 + 1 / 65536,
    Math.trunc(0.9 * 32767 * Math.sin(2 * Math.PI * 97 * t)) / 32768 + 1 / 65536];
};

function hash(rate, frames, knobs, turnAt = -1, knobs2 = null) {
  const model = new AlienSpaceshipModel(rate, knobsOf(knobs));
  const at = turnAt < 0 ? -1 : Math.ceil(turnAt / 512) * 512;
  const view = new DataView(new ArrayBuffer(8));
  let h = 0xcbf29ce484222325n;
  for (let i = 0; i < frames; i++) {
    if (i === at) model.configure(knobsOf(knobs2));
    const [l, r] = input(rate, i);
    for (const v of model.next(l, r)) {
      view.setFloat64(0, v, true);
      for (let b = 0; b < 8; b++) h = ((h ^ BigInt(view.getUint8(b))) * 0x100000001b3n) & 0xffffffffffffffffn;
    }
  }
  return h.toString(16).padStart(16, '0');
}

const rows = [
  [44100, 44100, [0.5, 0.5, 0.5, 0.5, 0.5, 0.5], '74cb4c6c16291030'],   // the plugin's defaults
  [44100, 44100, [0.9, 0.3, 0.7, 0.2, 1.0, 0.8], '9b91e49599c3b45c'],
  [44100, 44100, [0.2, 0.8, 0.3, 0.9, 0.0, 1.0], 'c3e56ca9469a6033'],
  [44100, 44100, [1, 1, 1, 1, 1, 1], '9fcb5a6e7e5f3325'],
  [48000, 48000, [0.6, 0.4, 0.6, 0.5, 0.3, 0.7], '3488cf79bfded275'],
  [96000, 48000, [0.6, 0.4, 0.6, 0.5, 0.3, 0.7], 'c6b1e614abd5eb9d'],
  [192000, 48000, [0.7, 1, 0.9, 0.4, 0.6, 0.5], 'bb8643d9091db471'],
];

test('the browser model gives the doubles of the compiled plugin', () => {
  for (const [rate, frames, knobs, expected] of rows) assert.equal(hash(rate, frames, knobs), expected, `${rate} ${knobs}`);
});

test('knobs turned while it plays give the plugin turned at that buffer', () => {
  assert.equal(hash(44100, 44100, [0.5, 0.5, 0.5, 0.5, 0.5, 0.5], 20000, [0.8, 0.2, 0.9, 0.1, 0.7, 0.6]), '9cde713454cb0a65');
});

test('clear empties the room as a new model, and the render runs the model on the 16-bit grid', () => {
  const k = knobsOf([0.6, 0.5, 0.4, 0.5, 0.5, 0.7]);
  const used = new AlienSpaceshipModel(44100, k), fresh = new AlienSpaceshipModel(44100, k);
  for (let i = 0; i < 5000; i++) used.next(...input(44100, i));
  used.clear();
  for (let i = 0; i < 5000; i++) sameSamples([...used.next(...input(44100, i))], [...fresh.next(...input(44100, i))]);
  const left = Float32Array.from({ length: 3000 }, (_, i) => input(44100, i)[0]), right = Float32Array.from({ length: 3000 }, (_, i) => input(44100, i)[1]);
  const [outL, outR] = alienProcess(k, left, right, 44100), model = new AlienSpaceshipModel(44100, k);
  for (let i = 0; i < 3000; i++) {
    const [l, r] = model.next(Math.round(left[i] * 32768) / 32768, Math.round(right[i] * 32768) / 32768);
    assert.equal(outL[i], l);
    assert.equal(outR[i], r);
  }
});

test('powInt is the correctly rounded power, as AirwindowsMath.PowInt in C#', async () => {
  const { powInt } = await import('../airwindows-math.mjs');
  const bits = (v) => { const b = new DataView(new ArrayBuffer(8)); b.setFloat64(0, v); return b.getBigUint64(0).toString(16); };
  assert.equal(bits(powInt(0.39999997615814209, 3)), '3fb0624da1cac0b4');   // regen 0.6
  assert.equal(bits(powInt(0.87360000610351562, 3)), '3fe555b328b41f58');   // regen 0.1264: glibc's FMA build of pow gives ...59 here
  assert.equal(bits(powInt(1.000001, 7)), '3ff00007570dc7bd');
});
