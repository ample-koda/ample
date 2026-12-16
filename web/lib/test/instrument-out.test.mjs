import test from 'node:test';
import assert from 'node:assert/strict';
import { setFloatAll } from '../float-all.mjs';
import { instrumentSum, sumsToFloat, doublesToFloat } from '../instrument-out.mjs';
import { renderBassFrames } from '../bass-core.mjs';
import { renderPianoNotes } from '../piano-core.mjs';
import { pianoToneGain } from '../gain-curve.mjs';
import { sampleMath } from '../sample-math.mjs';
import { endDeclickFloat } from '../sf2-twin-render.mjs';
import { cutTail } from '../master-tail.mjs';
import { to16 as basskitTo16, grid16 as basskitGrid } from '../basskit-core.mjs';
import { to16 as orbitTo16, grid16 as orbitGrid } from '../orbitkick-core.mjs';
import { clickBars } from '../clientside-click.mjs';
import { floatMasterRender } from '../float-take.mjs';
import { sameSamples } from './sample-compare.mjs';

const withFloat = (fn) => { setFloatAll(true); try { return fn(); } finally { setFloatAll(false); } };
const BASS = { sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000, beatsPerBar: 4 };
const NOTES = [{ bar: 1, beat: 0, beats: 4, pitch: 48, velocity: 100 }];

test('a float sample is the sum over 32768, with a Q15 gain over 32768 twice', () => {
  assert.equal(instrumentSum(70000), Math.fround(70000 / 32768));
  assert.equal(instrumentSum(65536, 16384), Math.fround(65536 * 16384 / 32768 / 32768));
  assert.deepEqual([...sumsToFloat([1, -98304, 100])], [1, -98304, 100].map((v) => Math.fround(v / 32768)));
  assert.equal(doublesToFloat([40000.5])[0], Math.fround(40000.5 / 32768));
});

test('the bass keeps a sum above full scale in ample 3 and clips it in ample 2', () => {
  const sixteen = renderBassFrames(NOTES, { ...BASS, gain: '12' });
  const float = renderBassFrames(NOTES, { ...BASS, gain: '12', float: true });
  assert.ok(Math.max(...sixteen.map(Math.abs)) <= 1);
  assert.ok(Math.max(...float.map(Math.abs)) > 1.5);
});

test('the bass without a gain is the same numbers in both modes where nothing clips', () => {
  const sixteen = renderBassFrames(NOTES, BASS), float = renderBassFrames(NOTES, { ...BASS, float: true });
  sameSamples([...float], [...sixteen]);
});

test('the piano sum is not kept inside -1..1 in float mode', () => {
  const M = sampleMath(true);
  const notes = Array.from({ length: 24 }, () => ({ bar: 1, beat: 0, beats: 4, pitch: 60 }));
  const sixteen = renderPianoNotes(notes, 8000, 1, 1, 8000, M);
  const float = withFloat(() => renderPianoNotes(notes, 8000, 1, 1, 8000, M));
  assert.ok(Math.max(...sixteen.map(Math.abs)) <= 1);
  assert.ok(Math.max(...float.map(Math.abs)) > 1);
});

test('the piano gain does not round or clip in float mode', () => {
  const channel = Float32Array.from([0.9, 1e-6, -0.9]);
  const rounded = pianoToneGain(channel, '12');
  const float = withFloat(() => pianoToneGain(channel, '12'));
  assert.ok(Math.max(...rounded.map(Math.abs)) <= 1);
  assert.ok(float[0] > 1 && float[2] < -1);
  assert.notEqual(float[1], 0);
  assert.equal(rounded[1], 0);
});

test('the gm end fade keeps fractions and leaves a silent end alone', () => {
  const buffer = new Float64Array(4410).fill(1.5);
  endDeclickFloat(buffer, buffer.length, 44100);
  assert.equal(buffer[0], 1.5);
  assert.notEqual(buffer[4410 - 1500], Math.floor(buffer[4410 - 1500]));
  assert.equal(buffer[4409], 0);
  const quiet = new Float64Array(4410); quiet[10] = 1000;
  endDeclickFloat(quiet, quiet.length, 44100);
  assert.equal(quiet[10], 1000);
});

test('the master tail reads a float take as it is: a value under one 16-bit step is quiet only when it is far under', () => {
  const rate = 8000, length = rate * 2, faint = new Float32Array(length).fill(1e-7);
  const cut = withFloat(() => cutTail({ sampleRate: rate, channels: [faint] }, 100));
  assert.equal(cut.channels[0].length, 100);
  const loud = new Float32Array(length).fill(0.01);
  assert.equal(withFloat(() => cutTail({ sampleRate: rate, channels: [loud] }, 100)).channels[0].length, length);
});

test('basskit and orbitkick leave the 16-bit grid out in float mode', () => {
  const x = 3e-6;
  for (const f of [basskitTo16, basskitGrid, orbitTo16, orbitGrid]) {
    assert.notEqual(f(x), x);
    withFloat(() => assert.equal(f(x), x));
  }
  withFloat(() => assert.equal(basskitTo16(1.7), 1.7));
});

test('a click burst falls without an integer step in ample 3', () => {
  const params = { accent: 'off' }, args = [params, 1, 44100, 44100];   // at 8 kHz every level of the burst is whole
  const sixteen = clickBars(...args);
  const float = withFloat(() => clickBars(...args));
  assert.ok([...sixteen].every((v) => Number.isInteger(v * 32768)));
  assert.ok([...float].some((v) => v !== 0 && !Number.isInteger(Math.round(v * 32768 * 1e6) / 1e6)));
  for (let i = 0; i < 100; i++) assert.ok(Math.abs(float[i] * 32768 - sixteen[i] * 32768) < 1);
});

test('the float master keeps the limited values as floats', () => {
  const rate = 8000, mix = Float32Array.from({ length: rate }, (_, i) => 0.3 * Math.sin(i * 0.03) + 1e-6);
  mix[2000] = 3;
  const [out] = floatMasterRender([mix], -100, rate);
  assert.ok(Math.max(...out.map(Math.abs)) <= 1);
  assert.ok(out.some((v) => v !== 0 && Math.abs(v * 32768 - Math.round(v * 32768)) > 0.01));
});
