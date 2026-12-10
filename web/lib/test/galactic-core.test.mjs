import test from 'node:test';
import assert from 'node:assert/strict';
import { GalacticCore, galacticSettings, unit } from '../galactic-core.mjs';
import { galacticAudio } from '../clientside-galactic.mjs';
import { sameChannels } from './sample-compare.mjs';

const RATE = 44100, FIRST_TAP_LEFT = 111, FIRST_TAP_RIGHT = 254;   // tap of the held vibrato: (sin 3 + 1) * 127 = 144.9 and (cos 3 + 1) * 127 = 1.27
const DEFAULTS = { replace: '50 %', brightness: '50 %', detune: '50 %', bigness: '100 %', mix: '100 %' };   // spec/templates/galactic.json

const impulse = (core, frames, a = 1, b = a) => {
  const l = new Float64Array(frames), r = new Float64Array(frames);
  for (let i = 0; i < frames; i++) [l[i], r[i]] = core.next(i === 0 ? a : 0, i === 0 ? b : 0);
  return [l, r];
};
const firstNonZero = (x) => x.findIndex((v) => v !== 0);

test('writing each default equals leaving it out', () => {
  assert.deepEqual(galacticSettings({}), galacticSettings(DEFAULTS));
  for (const [name, value] of Object.entries(DEFAULTS)) assert.deepEqual(galacticSettings({ [name]: value }), galacticSettings({}), name);
  assert.deepEqual(galacticSettings({}), { replace: 0.5, brightness: 0.5, detune: 0.5, bigness: 1, mix: 1 });
});

test('percent texts are read as the engine reads them: the leading number, clamped to 0..100', () => {
  assert.equal(unit('25 %', 50), 0.25);
  assert.equal(unit('"40"', 50), 0.4);
  assert.equal(unit('140 %', 50), 1);
  assert.equal(unit('-5', 50), 0);
  assert.equal(unit('abc', 50), 0.5);
  assert.equal(unit(undefined, 100), 1);
});

test('coefficients are worked out by hand from the plugin', () => {
  // replace 50 %: regen 0.09375, attenuate (1 - 0.75) * 1.333; brightness 50 %: b = 0.50001, lowpass b * b; detune 50 %: 0.5^3 * 0.001
  const core = new GalacticCore(RATE, galacticSettings({}));
  assert.equal(core.regen, 0.09375);
  assert.equal(core.attenuate, 0.25 * 1.333);
  assert.ok(Math.abs(core.lowpass - 0.2500100001) < 1e-12);
  assert.ok(Math.abs(core.drift - 0.000125) < 1e-18);
  assert.equal(core.wet, 1);
  assert.equal(core.delay[0], 6371);   // bigness 100 %: size 1.87, 3407 * 1.87 = 6371.09 cut to 6371
  // mix 40 %: wet = 1 - 0.6^3
  assert.ok(Math.abs(new GalacticCore(RATE, galacticSettings({ mix: '40 %' })).wet - 0.784) < 1e-12);
});

test('the room answers an impulse after the shortest line of each block plus the pre-delay', () => {
  // bigness 100 %: size 1.87, the shortest lines L 331, D 461 and H 1597 cut to 618, 862 and 2986
  const [l, r] = impulse(new GalacticCore(RATE, { replace: 1, brightness: 1, detune: 0, bigness: 1, mix: 1 }), 5200);
  assert.equal(firstNonZero(l), 618 + 862 + 2986 + FIRST_TAP_LEFT);
  assert.equal(firstNonZero(r), 618 + 862 + 2986 + FIRST_TAP_RIGHT);
});

test('replace 0 sends nothing into the room, mix 0 gives back the dry sound', () => {
  const [silent] = impulse(new GalacticCore(RATE, { replace: 0, brightness: 1, detune: 0, bigness: 0, mix: 1 }), 2000);
  assert.ok(silent.every((v) => v === 0));
  const core = new GalacticCore(RATE, { replace: 0.5, brightness: 0.5, detune: 0.5, bigness: 1, mix: 0 });
  assert.deepEqual(core.next(0.25, -0.5), [0.25, -0.5]);
});

test('the render steps once per cycle of the rate', () => {
  for (const [rate, cycle] of [[44100, 1], [48000, 1], [88200, 2], [96000, 2], [176400, 4], [192000, 4]]) {
    assert.equal(new GalacticCore(rate, galacticSettings({})).cycleEnd, cycle, String(rate));
  }
});

test('the same numbers as the engine on a short render (GalacticTests.The_core_matches_the_browser_twin_on_a_short_render)', () => {
  const core = new GalacticCore(RATE, { replace: 0.5, brightness: 0.5, detune: 0.5, bigness: 0.1, mix: 1 });
  let sum = 0;
  const seen = {};
  for (let i = 0; i < 6000; i++) {
    const [l, r] = core.next(i === 0 ? 0.5 : 0, i === 0 ? -0.25 : 0);
    sum += l * l + r * r;
    if (i === 1000 || i === 3000 || i === 5999) seen[i] = [l, r];
  }

  assert.deepEqual(seen[1000], [0.000063426823121389447, -0.00015996894300953149]);
  assert.deepEqual(seen[3000], [-0.00034143913985557826, -0.000038521307602997293]);
  assert.deepEqual(seen[5999], [0.00011002607396317871, -0.00036077365314836043]);
  assert.ok(Math.abs(sum - 0.0048022232680573597) < 1e-14);
});

test('galacticAudio: a mono source gets a stereo room on the 16-bit grid, off and a dry mix pass the sound', async () => {
  const mono = Float32Array.from({ length: 4000 }, (_, i) => (i < 200 ? Math.round(Math.sin(i * 0.3) * 20000) / 32768 : 0));
  const wet = await galacticAudio({ sampleRate: RATE, channels: [mono] }, { bigness: '10 %' });
  assert.equal(wet.channels.length, 2);
  assert.ok(wet.channels[0].some((v) => v !== 0) && wet.channels[0].some((v, i) => v !== wet.channels[1][i]));
  assert.ok(wet.channels.every((c) => c.every((v) => Number.isInteger(v * 32768))));
  const off = { sampleRate: RATE, channels: [mono] };
  assert.equal(await galacticAudio(off, { enabled: 'off' }), off);
  const dry = await galacticAudio(off, { mix: '0 %' });
  sameChannels(dry.channels, [mono, mono]);
});
