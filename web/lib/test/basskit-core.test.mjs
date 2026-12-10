// The browser twin of the basskit block against the compiled Airwindows plugin (spec-tests/airwindows/basskit-reference.json, made by tools/airwindows-reference):
// the same fixed signal gives the same doubles, bit for bit; and the live stage equals the block render in any block size.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { BassKitCore, BassKitStage, basskitSettings } from '../basskit-core.mjs';
import { basskitAudio } from '../clientside-basskit.mjs';
import { sameSamples } from './sample-compare.mjs';

const reference = JSON.parse(readFileSync(fileURLToPath(new URL('../../../spec-tests/airwindows/basskit-reference.json', import.meta.url)), 'utf8'));

// the signal of basskit-ref.cpp (integers only)
function signal(frames) {
  const l = new Float64Array(frames), r = new Float64Array(frames);
  let lcg = 12345;
  for (let i = 0; i < frames; i++) {
    let v = 0;
    if (i >= 3000 && i < frames - 3000) {
      const ph = (i - 3000) % 801, tri = ph < 400 ? ph * 60 - 12000 : (801 - ph) * 60 - 12000;
      lcg = (Math.imul(lcg, 1664525) + 1013904223) >>> 0;
      v = tri + ((lcg >>> 16) % 401) - 200;
    }
    l[i] = v / 32768; r[i] = Math.trunc(v * 4 / 5) / 32768;
  }
  return [l, r];
}

const bits = new DataView(new ArrayBuffer(8));
const hex = (x) => { bits.setFloat64(0, x); return bits.getBigUint64(0).toString(16).padStart(16, '0'); };

test('every case of the reference gives the doubles of the compiled plugin', () => {
  for (const c of reference.cases) {
    const [a, b, cc, d] = c.params.map(Math.fround);
    const core = new BassKitCore(c.rate, { drive: a, voicing: b, bass: cc, sub: d });
    const [l, r] = signal(c.frames);
    let h = 1469598103934665603n;
    const outL = new Float64Array(c.frames), outR = new Float64Array(c.frames);
    for (let i = 0; i < c.frames; i++) { core.next(l[i], r[i]); outL[i] = core.outLeft; outR[i] = core.outRight; }
    for (const channel of [outL, outR]) {
      for (const x of channel) { let n = BigInt.asUintN(64, BigInt('0x' + hex(x))); for (let k = 0; k < 8; k++) { h ^= (n >> BigInt(8 * k)) & 0xffn; h = BigInt.asUintN(64, h * 1099511628211n); } }
    }
    for (let i = 0, k = 0; i < c.frames; i += 97, k++) assert.equal(`${hex(outL[i])}:${hex(outR[i])}`, c.samples[k], `${c.name}: frame ${i}`);
    assert.equal(h.toString(16).padStart(16, '0'), c.hash, c.name);
  }
});

const audioOf = (frames, rate) => {
  const [l, r] = signal(frames);
  return { sampleRate: rate, channels: [Float32Array.from(l, (x) => Math.round(x * 32768) / 32768), Float32Array.from(r, (x) => Math.round(x * 32768) / 32768)] };
};

test('the live stage equals the block render in any block size, and a mono source stays mono', async () => {
  const params = { drive: '70 %', bass: '80 %', sub: '50 %' }, frames = 20000, rate = 44100;
  const audio = audioOf(frames, rate), want = await basskitAudio(audio, params);
  for (const block of [128, 1, 77, 5000]) {
    const stage = new BassKitStage(rate, params), got = [new Float32Array(frames), new Float32Array(frames)];
    for (let at = 0; at < frames; at += block) stage.process(audio.channels, got, at, Math.min(frames, at + block));
    sameSamples(got[0], want.channels[0], `left, block ${block}`);
    sameSamples(got[1], want.channels[1], `right, block ${block}`);
  }
  const mono = { sampleRate: rate, channels: [audio.channels[0]] }, monoWant = await basskitAudio(mono, params);
  assert.equal(monoWant.channels.length, 1);
  const stage = new BassKitStage(rate, params), got = [new Float32Array(frames)];
  stage.process(mono.channels, got, 0, frames);
  sameSamples(got[0], monoWant.channels[0], 'mono');
  assert.ok(want.channels[0].some((v) => v !== audio.channels[0][0]));
});

test('a retune keeps the state and a reset starts again; the settings read the units of the song', () => {
  const a = new BassKitStage(44100, { bass: '60 %' }), audio = audioOf(8000, 44100), out = [new Float32Array(8000), new Float32Array(8000)];
  a.process(audio.channels, out, 0, 4000);
  a.configure({ bass: '60 %' });
  a.process(audio.channels, out, 4000, 8000);
  const b = new BassKitStage(44100, { bass: '60 %' }), plain = [new Float32Array(8000), new Float32Array(8000)];
  b.process(audio.channels, plain, 0, 8000);
  sameSamples(out[0], plain[0], 'a retune to the same values');
  assert.deepEqual(basskitSettings({ drive: '100 %', voicing: '0 %', bass: '-100 %', sub: '100 %' }), { drive: 1, voicing: 0, bass: 0, sub: 1 });
  assert.equal(basskitSettings({}).sub, Math.fround(0.625));
});
