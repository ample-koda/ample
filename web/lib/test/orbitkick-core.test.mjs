// The browser twin of the orbitkick block against the compiled Airwindows plugin (spec-tests/airwindows/orbitkick-reference.json, made by tools/airwindows-reference):
// the same fixed signal gives the same doubles up to the last place of cos and cbrt (the browser's own, not the engine's C library); and the live stage equals the
// block render in any block size.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { OrbitKickCore, OrbitKickStage, orbitkickSettings } from '../orbitkick-core.mjs';
import { orbitkickAudio } from '../clientside-orbitkick.mjs';
import { sameSamples } from './sample-compare.mjs';
import { EXACT } from '../sample-math.mjs';

const reference = JSON.parse(readFileSync(fileURLToPath(new URL('../../../spec-tests/airwindows/orbitkick-reference.json', import.meta.url)), 'utf8'));

// the signal of orbitkick-ref.cpp (integers only)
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

const view = new DataView(new ArrayBuffer(8));
const fromHex = (hex) => { view.setBigUint64(0, BigInt('0x' + hex)); return view.getFloat64(0); };

test('every case of the reference gives the doubles of the compiled plugin (to far below the 16-bit grid)', () => {
  let worst = 0, kicked = false;
  for (const c of reference.cases) {
    const [drop, shape, start, finish, threshold, mix] = c.params.map(Math.fround);
    const core = new OrbitKickCore(c.rate, { drop, shape, start, finish, threshold, mix });
    const [l, r] = signal(c.frames);
    for (let i = 0, k = 0; i < c.frames; i++) {
      core.next(l[i], r[i]);
      if (Math.abs(core.outLeft) > 1e-3) kicked = true;
      if (i % 97 === 0) {
        const [wl, wr] = c.samples[k++].split(':').map(fromHex);
        worst = Math.max(worst, Math.abs(core.outLeft - wl), Math.abs(core.outRight - wr));
      }
    }
  }
  assert.ok(kicked);
  assert.ok(worst < 1e-9, `largest difference ${worst}`);
});

const audioOf = (frames, rate) => {
  const [l, r] = signal(frames);
  return { sampleRate: rate, channels: [Float32Array.from(l, (x) => Math.round(x * 32768) / 32768), Float32Array.from(r, (x) => Math.round(x * 32768) / 32768)] };
};

test('the live stage equals the block render in any block size, and a mono source stays mono', async () => {
  const params = { drop: '30 %', start: '80 %', mix: '70 %' }, frames = 20000, rate = 44100;
  const audio = audioOf(frames, rate), want = await orbitkickAudio(audio, params);
  for (const block of [128, 1, 77, 5000]) {
    const stage = new OrbitKickStage(rate, params), got = [new Float32Array(frames), new Float32Array(frames)];
    for (let at = 0; at < frames; at += block) stage.process(audio.channels, got, at, Math.min(frames, at + block));
    sameSamples(got[0], want.channels[0], `left, block ${block}`);
    sameSamples(got[1], want.channels[1], `right, block ${block}`);
  }
  const mono = { sampleRate: rate, channels: [audio.channels[0]] }, monoWant = await orbitkickAudio(mono, params);
  assert.equal(monoWant.channels.length, 1);
  const stage = new OrbitKickStage(rate, params), got = [new Float32Array(frames)];
  stage.process(mono.channels, got, 0, frames);
  sameSamples(got[0], monoWant.channels[0], 'mono');
  assert.ok(want.channels[0].some((v, i) => v !== audio.channels[0][i]));
});

test('a retune keeps the state; the settings read the units of the song', () => {
  const a = new OrbitKickStage(44100, { drop: '60 %' }), audio = audioOf(8000, 44100), out = [new Float32Array(8000), new Float32Array(8000)];
  a.process(audio.channels, out, 0, 4000);
  a.configure({ drop: '60 %' });
  a.process(audio.channels, out, 4000, 8000);
  const b = new OrbitKickStage(44100, { drop: '60 %' }), plain = [new Float32Array(8000), new Float32Array(8000)];
  b.process(audio.channels, plain, 0, 8000);
  sameSamples(out[0], plain[0], 'a retune to the same values');
  assert.deepEqual(orbitkickSettings({ drop: '100 %', shape: '0 %', mix: '20 %' }), { drop: 1, shape: 0, start: 0.5, finish: 0.5, threshold: 0.5, mix: Math.fround(0.2), math: EXACT });
});
