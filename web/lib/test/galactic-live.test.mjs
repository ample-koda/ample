import test from 'node:test';
import assert from 'node:assert/strict';
import { GalacticStage, GalacticCore, galacticSettings, grid16, to16 } from '../galactic-core.mjs';
import { galacticAudio } from '../clientside-galactic.mjs';
import { loadVectors, serverChannels, quantizedInput, buildTake, deviationDb } from '../dsp-conformance.mjs';
import { CONFORMANCE_TEMPO } from '../dsp-references.mjs';
import { sameChannels, sameSamples } from './sample-compare.mjs';

const vectors = loadVectors();

// the live block as the worklet runs it: blocks of 128 frames of the build's take, the same arithmetic as the C# twin (StreamingEffects.GalacticTwin)
function liveRender(channels, rate, params, block = 128) {
  const stage = new GalacticStage(rate, params), length = channels[0].length;
  const outs = [new Float32Array(length), new Float32Array(length)];
  for (let start = 0; start < length; start += block) {
    const end = Math.min(length, start + block);
    stage.process(channels, outs, start, end);
  }

  return outs;
}

for (const name of ['galactic', 'galactic~small-dark']) {
  test(`${name}: the live block in blocks of 128 gives the engine's samples (the vector of the real build)`, () => {
    const entry = vectors.cases[name], take = buildTake(quantizedInput(), entry.tempo ?? CONFORMANCE_TEMPO);
    const server = serverChannels(entry);
    const live = liveRender(take.channels, entry.sampleRate, entry.params).map((c) => c.subarray(0, server[0].length));
    assert.ok(deviationDb(server, live, entry.sampleRate) <= -150, `${name} is not exact`);
    // sample for sample, not only in energy
    for (let c = 0; c < 2; c++) sameSamples(live[c], server[c], `${name} channel ${c}`);
  });
}

test('the live block equals the offline render whatever the block size, a mono source included', async () => {
  const params = { replace: '70 %', brightness: '60 %', detune: '80 %', bigness: '30 %', mix: '55 %' };
  const mono = Float32Array.from({ length: 6000 }, (_, i) => grid16(Math.sin(i * 0.05) * 0.5 * Math.exp(-(i % 3000) / 900)));
  const offline = (await galacticAudio({ sampleRate: 44100, channels: [mono] }, params)).channels;
  for (const block of [1, 100, 128, 977]) sameChannels(liveRender([mono], 44100, params, block), offline);
});

test('a knob that turns keeps the lines: same values change nothing, new values are not a remake', () => {
  const input = Float32Array.from({ length: 9000 }, (_, i) => grid16(i % 4000 < 40 ? 0.6 : 0));
  const first = { replace: '60 %', bigness: '25 %' }, other = { replace: '90 %', brightness: '80 %', bigness: '25 %', mix: '70 %' };
  const plain = liveRender([input], 44100, first);
  const stage = new GalacticStage(44100, first), outs = [new Float32Array(9000), new Float32Array(9000)];
  stage.process([input], outs, 0, 4100);
  stage.configure(first);
  stage.process([input], outs, 4100, 9000);
  sameChannels(outs, plain);

  const moved = new GalacticStage(44100, first), movedOut = [new Float32Array(9000), new Float32Array(9000)];
  moved.process([input], movedOut, 0, 4100);
  moved.configure(other);
  moved.process([input], movedOut, 4100, 9000);
  const remade = liveRender([input], 44100, other);   // the new values from an empty room
  let kept = 0;
  for (let i = 4100; i < 9000; i++) if (movedOut[0][i] !== remade[0][i]) kept++;
  assert.ok(kept > 100, 'the tail of the old room is still there after the knob turned');
});

test('settings are retuned like GalacticCore.Retune: the coefficients and the delays, not the lines', () => {
  const core = new GalacticCore(44100, galacticSettings({ bigness: '100 %' }));
  core.next(0.5, 0.5);
  const lines = core.line, count = Int32Array.from(core.count);
  core.retune(galacticSettings({ bigness: '30 %', replace: '20 %', mix: '40 %' }));
  assert.equal(core.line, lines);
  sameSamples(core.count, count, 'counts');
  const fresh = new GalacticCore(44100, galacticSettings({ bigness: '30 %', replace: '20 %', mix: '40 %' }));
  sameSamples(core.delay, fresh.delay, 'delays');
  assert.equal(core.regen, fresh.regen);
  assert.equal(core.wet, fresh.wet);
});

test('the output sample is the build rounding: half to even on the 16-bit grid, clipped', () => {
  assert.equal(to16(0.5 / 32768), 0);   // 0.5 steps rounds to the even 0
  assert.equal(to16(1.5 / 32768), 2 / 32768);
  assert.equal(to16(2.5 / 32768), 2 / 32768);
  assert.equal(to16(3), 32767 / 32768);
  assert.equal(to16(-3), -1);
});
