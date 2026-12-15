// The order of the stages of a sampler 2.0 note (owner decision, twin of SamplerVoiceOrderTests.cs): the waveshaper first, then the SFZ amplitude move, then
// amp.level. A constant full-scale sample through a hard clip with 12 dB drive is 1.0; halving after the clip gives 16384, halving before it would clip again.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { shapeSamplerVoice, samplerVoiceOf } from '../voice-sampler.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

const HALF_AS_LEVEL = -6.020599913279624 / 48;   // amp.level spans 48 dB
const HARD = { type: 'hard', driveDb: 12, bias: 0, mix: 100, after: true, bits: 16, downsample: 1, steps: 256, quality: 'draft' };
const slot = (source, destination, amount) => ({ source, destination, amount, curve: 'linear', via: '', smoothMs: 0, table: null, stepCc: 0 });
const spec = (mod, shaper) => ({ filters: [], envelopes: new Array(8).fill(null), lfos: new Array(8).fill(null), mods: [mod], shaper });
const shape = (s) => shapeSamplerVoice(new Int16Array(4000).fill(32767), s, 8000, 60, 100, Number.MAX_SAFE_INTEGER, 0, 120, 4, 0, false, 0, {}, null, EXACT);

test('the shaper runs before amp.level', () => {
  const out = shape(spec(slot('constant', 'amp.level', HALF_AS_LEVEL), HARD));
  assert.ok(Math.abs(out[2000] - 16384) <= 1, String(out[2000]));
});

test('the shaper runs before the sfz amplitude move', () => {
  const out = shape(spec(slot('constant', 'sfz.amp.amplitude', -0.5), HARD));
  assert.ok(Math.abs(out[2000] - 16384) <= 1, String(out[2000]));
});

test('an sfz region with its own sound keeps the shaper of the block', () => {
  const block = spec(slot('constant', 'amp.level', 0), HARD), region = spec(slot('constant', 'sfz.amp.amplitude', -0.5), null);
  const played = samplerVoiceOf(region, block);
  assert.equal(played.shaper, HARD);
  assert.deepEqual(played.mods, region.mods);
  assert.equal(samplerVoiceOf(null, block), block);
  assert.equal(samplerVoiceOf(region, null), region);
  assert.ok(Math.abs(shape(played)[2000] - 16384) <= 1);
});
