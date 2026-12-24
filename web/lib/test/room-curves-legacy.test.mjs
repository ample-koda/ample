import test from 'node:test';
import assert from 'node:assert/strict';
import { stepParams } from '../ample-steps.mjs';
import { ROOM_LEGACY, roomParams } from '../room-curves.mjs';
import { processReverbBuffer } from '../clientside-reverb.mjs';
import { delayAudio } from '../clientside-delay.mjs';
import { distortionAudio } from '../clientside-distortion.mjs';
import { setFloatAll } from '../float-all.mjs';

// RoomCurves.cs twin: ample 3 played a room curve on a float take as the block's default; ample 4 follows it, curves ample-legacy-v0.3.0 keeps the old reading

const rate = 8000, frames = 2 * rate, timing = { tempo: 120, beatsPerBar: 4, firstBar: 1 };
const tone = () => Float32Array.from({ length: frames }, (_, i) => 0.25 * Math.sin(2 * Math.PI * 220.3 * i / rate) * (0.5 + (0.5 * i / frames))); // sample-math-ok: test input
const same = (a, b) => a.length === b.length && a.every((v, i) => v === b[i]);
const reverb = (params, float) => { setFloatAll(float); try { return processReverbBuffer([tone()], { mix: '50', ...params }, rate, undefined, timing)[0]; } finally { setFloatAll(false); } };
const delay = async (params, float) => {
  setFloatAll(float);
  try { return (await delayAudio({ sampleRate: rate, channels: [tone()] }, { mix: '50%', ...params }, new AbortController().signal, 120, 1)).channels[0]; } finally { setFloatAll(false); }
};
const curve = { size: 'auto(1:20, 2:95)', decay: 'auto(1:30, 2:90)' };
const delayCurve = { time: 'auto(1:80, 2:300)', feedback: 'auto(1:20, 2:70)' };

test('the step from ample 3 writes the old reading into a delay or reverb with a curve (RoomCurves.KeepLegacy)', () => {
  assert.equal(stepParams('reverb', curve, { version: 3 }).curves, ROOM_LEGACY);
  assert.equal(stepParams('delay', delayCurve, { version: 3 }).curves, ROOM_LEGACY);
  assert.equal(stepParams('reverb', { size: '70' }, { version: 3 }).curves, undefined);
  assert.equal(stepParams('reverb', curve, { version: 3, sections: true }).curves, undefined);
  assert.equal(stepParams('delay', { ...delayCurve, curves: 'follow' }, { version: 3 }).curves, 'follow');
  assert.equal(stepParams('reverb', curve, { version: 4 }).curves, undefined);
});

const distortion = async (params, float) => {
  setFloatAll(float);
  try { return (await distortionAudio({ sampleRate: rate, channels: [tone()] }, { drive: '18 dB', ...params }, new AbortController().signal, 120, 1, 4)).channels[0]; } finally { setFloatAll(false); }
};

test('the step from ample 3 writes the old reading into a distortion with a mix curve, with sections too', () => {
  assert.equal(stepParams('distortion', { mix: 'auto(1:20, 2:90)' }, { version: 3 }).curves, ROOM_LEGACY);
  assert.equal(stepParams('distortion', { mix: 'fadein(1, 2)' }, { version: 3, sections: true }).curves, ROOM_LEGACY);
  assert.equal(stepParams('distortion', { mix: '40%', drive: 'auto(1:6, 2:24)' }, { version: 3 }).curves, undefined);
});

test('a float distortion with the old reading plays its mix at 100 %, and follows the curve without it', async () => {
  const mix = { mix: 'auto(1:10, 2:90)' };
  const old = await distortion({ ...mix, curves: ROOM_LEGACY }, true);
  assert.ok(same(old, await distortion({ mix: '100%' }, true)));
  assert.ok(!same(old, await distortion(mix, true)));
  assert.ok(same(await distortion({ ...mix, curves: ROOM_LEGACY }, false), await distortion(mix, false)));
});

test('the old reading leaves the curves out on a float take only', () => {
  const legacy = { ...curve, curves: ROOM_LEGACY };
  assert.deepEqual(roomParams('reverb', legacy, true), { curves: ROOM_LEGACY });
  assert.equal(roomParams('reverb', legacy, false), legacy);
  assert.equal(roomParams('reverb', curve, true), curve);
});

test('a float reverb with the old reading plays the default size and decay, and follows its curves without it', () => {
  const old = reverb({ ...curve, curves: ROOM_LEGACY }, true);
  assert.ok(same(old, reverb({ size: '50', decay: '60' }, true)));
  assert.ok(!same(old, reverb(curve, true)));
  assert.ok(same(reverb({ ...curve, curves: ROOM_LEGACY }, false), reverb(curve, false)));   // the 16-bit path follows in every version
});

test('a float delay with the old reading plays the default time and feedback, and follows its curves without it', async () => {
  const old = await delay({ ...delayCurve, curves: ROOM_LEGACY }, true);
  assert.ok(same(old, await delay({ time: '250 ms', feedback: '35%' }, true)));
  assert.ok(!same(old, await delay(delayCurve, true)));
  assert.ok(same(await delay({ ...delayCurve, curves: ROOM_LEGACY }, false), await delay(delayCurve, false)));
});
