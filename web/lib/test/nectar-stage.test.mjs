// The live measured reverb: the stage equals the offline rooms (clientside-reverb-nectar.mjs, twin of the engine's ReverbNectar) frame for frame in any block size, a seek-free
// retune to the same knobs keeps the tail, a changed knob makes the rooms again; and the chain plans a reverb with room { model nectar } as a live effect.
import test from 'node:test';
import assert from 'node:assert/strict';
import { NectarStage, grid16, to16 } from '../nectar-stage.mjs';
import { nectarWet } from '../clientside-reverb-nectar.mjs';
import { planChain } from '../live-chain-model.mjs';
import { sameSamples } from './sample-compare.mjs';

const base = { lowCut: 0.05, highCut: 0.4, predelay: 0.05, size: 0.45, diffusion: 1, colour: 0.3, decay: 0.05,
  damping: 0.2, dry: 0.8, wet: 0.5, modulationRate: 0, modulationDepth: 0, shape: 'lines' };
const moving = { ...base, size: 0.8, modulationRate: 0.7, modulationDepth: 1.2 };
const tank = { ...base, shape: 'tank', modulationRate: 1.1, modulationDepth: 0.9 };

const sound = (frames) => [
  Float32Array.from({ length: frames }, (_, i) => Math.round((0.3 * Math.sin(i * 0.031) + ((i * 7919) % 2000) / 40000) * 32768) / 32768),
  Float32Array.from({ length: frames }, (_, i) => Math.round((0.2 * Math.sin(i * 0.017) + ((i * 104729) % 1500) / 40000) * 32768) / 32768),
];

// the render of the whole sound: the offline rooms, the levels and the build's rounding
function render(k, [l, r], rate, origin) {
  const inL = Float64Array.from(l, grid16), inR = Float64Array.from(r, grid16);
  const mono = k.shape === 'tank' ? Float64Array.from(inL, (v, i) => (v + inR[i]) / 2) : null;
  const wl = nectarWet(k, mono ?? inL, rate, false, origin), wr = nectarWet(k, mono ?? inR, rate, true, origin);
  return [Float32Array.from(inL, (v, i) => to16(v * k.dry + wl[i] * k.wet)), Float32Array.from(inR, (v, i) => to16(v * k.dry + wr[i] * k.wet))];
}

for (const [name, k, origin] of [['lines', base, 0], ['lines, moving, from bar 3', moving, 176400], ['tank, moving', tank, 0]]) {
  test(`the live stage equals the offline rooms in any block size (${name})`, () => {
    const rate = 44100, frames = 12000, input = sound(frames), want = render(k, input, rate, origin);
    for (const block of [128, 1, 77, 5000]) {
      const stage = new NectarStage(rate, k, origin), got = [new Float32Array(frames), new Float32Array(frames)];
      for (let at = 0; at < frames; at += block) stage.process(input, got, at, Math.min(frames, at + block));
      sameSamples(got[0], want[0], `left, block ${block}`);
      sameSamples(got[1], want[1], `right, block ${block}`);
    }
    assert.ok(want[0].some((v, i) => v !== input[0][i]));
  });
}

test('a retune to the same knobs keeps the tail; a changed knob makes the rooms again; a mono source feeds both sides', () => {
  const rate = 44100, input = sound(8000), out = [new Float32Array(8000), new Float32Array(8000)], plain = [new Float32Array(8000), new Float32Array(8000)];
  const a = new NectarStage(rate, base);
  a.process(input, out, 0, 4000);
  a.configure({ ...base });
  a.process(input, out, 4000, 8000);
  new NectarStage(rate, base).process(input, plain, 0, 8000);
  sameSamples(out[0], plain[0], 'same knobs');
  // a changed knob: the rooms start again, as a new stage would
  const b = new NectarStage(rate, base), c = new NectarStage(rate, { ...base, wet: 0.9 });
  b.process(input, [new Float32Array(8000), new Float32Array(8000)], 0, 4000);
  b.configure({ ...base, wet: 0.9 });
  const changed = [new Float32Array(8000), new Float32Array(8000)], fresh = [new Float32Array(8000), new Float32Array(8000)];
  b.process(input, changed, 0, 8000);
  c.process(input, fresh, 0, 8000);
  sameSamples(changed[0], fresh[0], 'a changed knob');
  const mono = [input[0]], both = [new Float32Array(8000), new Float32Array(8000)];
  new NectarStage(rate, { ...base, wet: 0.7 }).process(mono, both, 0, 8000);
  assert.ok(both[1].some((v, i) => v !== both[0][i]), 'the two sides have their own lines');
});

test('a reverb 2.0 with room { model nectar } is a live effect in the chain; another reverb 2.0 plays its take', () => {
  const nodes = (extra) => [{ id: 's', tpl: 'synth', params: {}, hasSections: false }, { id: 'r', tpl: 'reverb', params: {}, hasSections: true, ...extra }];
  const links = [{ from: 's', to: 'r', type: 'audio', inName: 'in' }];
  const live = planChain({ nodes: nodes({ nectar: base }), links, target: 'r', takeOf: () => 'take' });
  assert.ok(live.ok, live.reason);
  assert.deepEqual(live.items.find((i) => i.id === 'r') && [live.items.find((i) => i.id === 'r').tpl, live.items.find((i) => i.id === 'r').kind], ['reverb nectar', 'effect']);
  const take = planChain({ nodes: nodes({}), links, target: 'r', takeOf: () => 'take' });
  assert.notEqual(take.items.find((i) => i.id === 'r')?.kind, 'effect');
});
