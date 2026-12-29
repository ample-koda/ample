import test from 'node:test';
import assert from 'node:assert/strict';
import { importedPort, placeImportedAudio, placeImportedPorts } from '../clientside-import-audio.mjs';
import { playedParams } from '../ample-steps.mjs';
import { isDeepWav } from '../float-wav.mjs';
import { placeLoop } from '../loop-place.mjs';
import { sameSamples } from './sample-compare.mjs';

const audio = (left, right, sampleRate) => ({ sampleRate, channels: [Float32Array.from(left), ...(right ? [Float32Array.from(right)] : [])] });
const samples = (channel) => [...channel].map((sample) => Math.round(sample * 1e6) / 1e6);

test('imported audio crops the source, applies seconds offset and places it on the song timeline', () => {
  const result = placeImportedAudio(audio([0.1, 0.2, 0.3, 0.4], null, 1), { start: '1s', end: '3s', offset: '1s', loop: 'off' }, 4, 2, null, 1, 1);
  assert.deepEqual(samples(result.channels[0]), [0, 0.2, 0.3, 0, 0, 0, 0, 0]);
});

test('imported audio accepts beat offsets and extracts a selected arrangement range', () => {
  const result = placeImportedAudio(audio([0.1, 0.2, 0.3, 0.4], null, 1), { offset: '1 beat', loop: 'off' }, 4, 8, { firstBar: 3, bars: 2 }, 3, 1);
  assert.equal(result.channels[0].length, 8);
  assert.deepEqual(samples(result.channels[0]), [0, 0.1, 0.2, 0.3, 0.4, 0, 0, 0]);
});

test('loop crossfade blends the start of each repeat with the tail of the one before; the first pass plays plain, as the server does', () => {
  const result = placeImportedAudio(audio([0.1, 0.2, 0.3, 0.4], null, 1), { loop: 'on', crossfade: '2s' }, 4, 2, null, 1, 1);
  // a blend is a 16-bit value, as AudioCut.Blend rounds it: within half a step of the exact mix and on the grid of 1/32768
  const near = (got, want) => got.forEach((v, i) => assert.ok(Math.abs(v - want[i]) <= 0.5 / 32768 + 1e-9, `${i}: ${v} against ${want[i]}`));
  near(result.channels[0], [0.1, 0.2, 0.31543219, 0.33784927, 0.31543219, 0.33784927, 0.31543219, 0.33784927]);
  result.channels[0].slice(2).forEach((v) => assert.ok(Number.isInteger(v * 32768), `${v} is a 16-bit value`));
});

test('the ports of a loop: body is the loop without its seam, region only the seam, and together they are the sound (issue 79)', () => {
  const placed = placeImportedPorts(audio([0.1, 0.2, 0.3, 0.4], [0.4, 0.3, 0.2, 0.1], 1), { loop: 'on', crossfade: '2s' }, 4, 2, null, 1, 1);
  const body = importedPort(placed, 'body'), region = importedPort(placed, 'region');
  assert.deepEqual([...placed.seam], [0, 0, 1, 1, 1, 1, 1, 1]);
  assert.deepEqual(samples(body.channels[0]), [0.1, 0.2, 0, 0, 0, 0, 0, 0]);
  assert.deepEqual(samples(region.channels[1]).slice(0, 3), [0, 0, samples(placed.audio.channels[1])[2]]);
  placed.audio.channels.forEach((channel, c) => channel.forEach((value, i) => assert.equal(body.channels[c][i] + region.channels[c][i], value)));
  assert.equal(importedPort(placed, 'audio'), placed.audio);
});

test('a loop without a crossfade has no seam, and loop_start and loop_end make an intro and an outro', () => {
  const plain = placeImportedPorts(audio([0.1, 0.2, 0.3, 0.4], null, 1), { loop: 'on' }, 4, 2, null, 1, 1);
  assert.ok(![...plain.seam].includes(1));
  assert.ok(importedPort(plain, 'region').channels[0].every((v) => v === 0));
  const framed = placeImportedPorts(audio([0.1, 0.2, 0.3, 0.4, 0.5, 0.6], null, 1), { loop: 'on', loop_start: '1', loop_end: '5' }, 6, 2, null, 1, 1);
  assert.deepEqual(samples(framed.audio.channels[0]).slice(0, 12), [0.1, 0.2, 0.3, 0.4, 0.5, 0.2, 0.3, 0.4, 0.5, 0.2, 0.3, 0.6]);   // the intro once, the loop 1..5, the outro once at the end
});

test('placements restart: the file begins again at every placement, with its offset and its loop, and the gap is silent', () => {
  const places = [{ offset: 0, bars: 1 }, { offset: 2, bars: 2 }], at = (params, range = null, from = 1) =>
    samples(placeImportedPorts(audio([0.1, 0.2, 0.3], null, 1), params, 2, 5, range, from, 1, 4, null, places).audio.channels[0]);
  assert.deepEqual(at({ loop: 'off' }), [0.1, 0.2, 0, 0, 0.1, 0.2, 0.3, 0, 0, 0]);
  assert.deepEqual(at({ loop: 'off', offset: '1s' }), [0, 0.1, 0, 0, 0, 0.1, 0.2, 0.3, 0, 0]);
  assert.deepEqual(at({ loop: 'on' }), [0.1, 0.2, 0, 0, 0.1, 0.2, 0.3, 0.1, 0, 0]);
  assert.deepEqual(at({ loop: 'off' }, { firstBar: 4, bars: 2 }), [0.3, 0, 0, 0]);   // a range that begins inside a placement
});

// the same numbers by hand as ImportAudioPlacementTests.Two_clips_that_overlap_flow_into_each_other
test('two placements that overlap flow into each other, a 16-bit file and a deep one', () => {
  const file = Array.from({ length: 150 }, (_, i) => (i + 1) / 256), places = [{ offset: 0, bars: 2 }, { offset: 1, bars: 2 }];
  for (const deep of [false, true]) {
    for (const curve of ['linear', 'equal-power']) {
      const params = { loop: 'off', crossfade_curve: curve }, sound = { ...audio(file, null, 1), deep };
      const at = (range = null) => [...placeImportedPorts(sound, params, 100, 3, range, 1, 1, 4, null, places).audio.channels[0]].map((v) => v * 256);
      const all = at();
      assert.deepEqual([all[0], all[99], all[200], all[249], all[250]], [1, 100, 101, 150, 0]);
      for (const i of [0, 10, 25, 49, 50, 80, 99]) {
        const t = (i + 0.5) / 100, one = i < 50 ? 101 + i : 0, two = 1 + i;
        const want = curve === 'linear' ? one * (1 - t) + two * t : one * Math.cos(t * Math.PI / 2) + two * Math.sin(t * Math.PI / 2);
        assert.ok(Math.abs(all[100 + i] - want) < 0.005, `${curve} ${i}: ${all[100 + i]} against ${want}`);
      }
      assert.deepEqual(at({ firstBar: 2, bars: 1 }), all.slice(100, 200));   // a range that is only the crossfade
      assert.deepEqual(at({ firstBar: 3, bars: 1 }), all.slice(200, 300));
    }
  }
});

test('a placement inside another ends it, and a loop has no seam where two placements overlap', () => {
  const file = Array.from({ length: 6 }, (_, i) => (i + 1) / 256);
  const of = (places, params = {}) => placeImportedPorts(audio(file, null, 1), { loop: 'off', ...params }, 2, 3, null, 1, 1, 4, null, places);
  assert.deepEqual([...of([{ offset: 0, bars: 3 }, { offset: 1, bars: 1 }]).audio.channels[0]].slice(4), [0, 0]);
  assert.deepEqual([...of([{ offset: 0, bars: 2 }, { offset: 1, bars: 2 }], { loop: 'on', loop_end: '2s', crossfade: '1s' }).seam].slice(2, 4), [0, 0]);
});

// counts what a call allocates and clears, in samples, in place of its time: the same on every machine
function costOf(work) {
  const Real = globalThis.Float32Array, fill = Real.prototype.fill;
  let made = 0, cleared = 0;
  globalThis.Float32Array = class extends Real {
    constructor(...args) { super(...args); made += this.length; }
    static get [Symbol.species]() { return Real; }
  };
  Real.prototype.fill = function (value, from = 0, to = this.length) { cleared += Math.max(0, to - from); return fill.call(this, value, from, to); };
  try { work(); } finally { globalThis.Float32Array = Real; Real.prototype.fill = fill; }
  return { made, cleared };
}

test('hundreds of clips cost what they play, and a range of a song only what plays there', () => {
  const file = Array.from({ length: 50 }, (_, i) => (i + 1) / 256), bar = 100;
  for (const params of [{ loop: 'off' }, { loop: 'on', crossfade: '10s', loop_start: '5', loop_end: '45' }]) {
    for (const deep of [false, true]) {
      const sound = { ...audio(file, null, 1), deep }, songOf = (count) => Array.from({ length: count }, (_, i) => ({ offset: i, bars: 2 }));
      const place = (count, range = null) => placeImportedPorts(sound, params, bar, count + 1, range, 1, 1, 4, null, songOf(count)).audio.channels[0];
      const few = costOf(() => place(100)), many = costOf(() => place(400));
      assert.ok(many.made <= 4.1 * few.made, `400 clips made ${many.made} samples, 100 made ${few.made}`);
      assert.ok(many.made <= 5 * 401 * bar && many.cleared <= 2 * 401 * bar, `${many.made} made and ${many.cleared} cleared for ${401 * bar}`);
      const range = { firstBar: 200, bars: 2 }, part = costOf(() => place(400, range));
      assert.ok(part.made <= 10 * 2 * bar && part.cleared <= 4 * bar, `two bars made ${part.made} samples and cleared ${part.cleared}`);
      sameSamples(place(400, range), place(400).slice(199 * bar, 201 * bar));
    }
  }
});

test('placeLoop makes a part of a loop with the same samples and the same seam as the whole', () => {
  const stretch = Float32Array.from({ length: 40 }, (_, i) => (i + 1) / 256);
  for (const offset of [-7, 0, 5]) {
    for (const how of [{}, { loop: true }, { loop: true, crossfade: 6 }, { loop: true, crossfade: 6, loopFrom: 8, loopTo: 31 }, { loop: true, crossfade: 30, loopFrom: 2, loopTo: 9 }]) {
      const seam = new Uint8Array(120), whole = placeLoop(stretch, { ...how, offset, length: 120, seam });
      for (const [first, last] of [[0, 120], [0, 1], [3, 50], [47, 100], [100, 120], [60, 60]]) {
        const joins = new Uint8Array(last - first), part = placeLoop(stretch, { ...how, offset, length: 120, first, last, seam: joins });
        sameSamples(part, whole.slice(first, last));
        assert.deepEqual([...joins], [...seam.slice(first, last)]);   // sample-compare-ok: the marks of the seam, not samples
      }
    }
  }
});

test('file-start ample-legacy-v0.3.2 counts the offset of a deep file the other way, and only of such a file', () => {
  const old = { 'file-start': 'ample-legacy-v0.3.2' }, at = (params, deep = true, how = [null, 1, 1, 4, null, null]) =>
    samples(placeImportedPorts({ ...audio([0.1, 0.2, 0.3], null, 1), deep }, params, 4, 2, ...how).audio.channels[0]);
  assert.deepEqual(at({ ...old, offset: '1s' }), [0.2, 0.3, 0, 0, 0, 0, 0, 0]);
  assert.deepEqual(at({ ...old, offset: '-1s' }), [0, 0.1, 0.2, 0.3, 0, 0, 0, 0]);
  for (const [params, deep] of [[{ ...old, offset: '1s' }, false], [{ offset: '1s' }, true]]) assert.deepEqual(at(params, deep), [0, 0.1, 0.2, 0.3, 0, 0, 0, 0]);
  assert.deepEqual(at({ ...old, offset: '1s', loop: 'on' }), at({ offset: '1s', loop: 'on' }));
  assert.deepEqual(at({ ...old, offset: '1s' }, true, [{ firstBar: 1, bars: 2 }, 2, 1, 4, null, null]), [0, 0, 0, 0, 0.2, 0.3, 0, 0]);   // silent before the block
  assert.deepEqual(at({ ...old, offset: '1s' }, true, [null, 1, 1, 4, null, [{ offset: 0, bars: 1 }, { offset: 1, bars: 1 }]]), [0.2, 0.3, 0, 0, 0.2, 0.3, 0, 0]);
  assert.deepEqual(at(old, true, [null, 2, 1, 4, null, null, 1]), [0, 0, 0, 0, 0, 0, 0, 0]);   // written "at 2, 1": it began one bar into the file
  const word = (params, ample, type = 'import-audio') => playedParams({ tpl: type, params }, {}, ample)['file-start'];
  assert.equal(word({ offset: '1s' }, 3), 'ample-legacy-v0.3.2');
  for (const params of [{ loop: 'on' }, { placements: 'restart' }]) assert.equal(word(params, 3), undefined);
  assert.equal(word({ offset: '1s' }, 4), undefined);
  assert.equal(word({}, 3, 'sampler'), undefined);
});

test('the depth of a WAV is read from its head', () => {
  const wav = (bits, rate) => {
    const b = Buffer.alloc(56);
    for (const [at, text] of [[0, 'RIFF'], [8, 'WAVEfmt '], [36, 'data']]) b.write(text, at);
    for (const [at, value] of [[16, 16], [24, rate], [40, 12]]) b.writeUInt32LE(value, at);
    for (const [at, value] of [[20, 1], [22, 1], [34, bits]]) b.writeUInt16LE(value, at);
    return new Uint8Array(b);
  };
  assert.deepEqual([wav(24, 44100), wav(16, 44100), wav(24, 48000), new Uint8Array(4)].map((b) => isDeepWav(b, 44100)), [true, false, false, false]);
});

test('stereo channels keep independent source content and align to the output length', () => {
  const result = placeImportedAudio(audio([0.1, 0.2], [0.7, 0.8], 11025), { loop: 'off' }, 4, 1, null, 1, 11025);
  assert.deepEqual(samples(result.channels[0]), [0.1, 0.2, 0, 0]);
  assert.deepEqual(samples(result.channels[1]), [0.7, 0.8, 0, 0]);
});
