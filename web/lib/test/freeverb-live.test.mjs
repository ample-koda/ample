// The live Freeverb room in the browser (reverb 2.0, room { model freeverb }): the worklet plays the samples of the offline render, a knob turn keeps
// the tail, a woken room is empty, and the Fuse planner makes it a live effect (a freeze curve and the other 2.0 rooms play their take).
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import test from 'node:test';
import { freeverbProcess } from '../clientside-reverb-freeverb.mjs';
import { liveFreeverb } from '../clientside-reverb-two.mjs';
import { sectionsOfText } from '../effect-sections.mjs';
import { chainNodes, planChain } from '../live-chain-model.mjs';
import { sameSamples } from './sample-compare.mjs';

let Processor;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = {}; } };
globalThis.registerProcessor = (name, cls) => { if (name === 'ample-freeverb') Processor = cls; };
globalThis.sampleRate = 44100;
await import('../freeverb-worklet.mjs');

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/reverb.json', import.meta.url), 'utf8')).sections;
const live = (text) => liveFreeverb(sectionsOfText(text), specs);
const noise = (frames, seed) => Float32Array.from({ length: frames }, (_, i) => (i < frames / 2 ? ((((i * seed) % 2001) - 1000) * 16) / 32768 : 0));

// the worklet over the whole input in blocks of 128, with a message before block `at` (null: none)
function played(options, left, right, at = -1, message = null) {
  const node = new Processor({ processorOptions: options }), outL = new Float32Array(left.length), outR = new Float32Array(left.length);
  for (let from = 0, block = 0; from < left.length; from += 128, block++) {
    if (block === at && message) node.port.onmessage({ data: message });
    const n = Math.min(128, left.length - from), out = [new Float32Array(n), new Float32Array(n)];
    node.process([[left.subarray(from, from + n), right.subarray(from, from + n)]], [out]);
    outL.set(out[0], from); outR.set(out[1], from);
  }
  return [outL, outR];
}

test('the live room reads the knobs of the freeverb section and a fixed freeze, and leaves a freeze curve to the render', () => {
  const wide = live('  room { model freeverb }\n  freeverb { room-size 0.9  damping 0.2  width 0.3  wet 0.6  dry 0.3  freeze 60 % }\n');
  assert.deepEqual(wide, { knobs: { roomSize: 0.9, damping: 0.2, width: 0.3, wet: 0.6, dry: 0.3, flavour: 'jezar', mix: 0.75 }, freeze: 0.6 });
  assert.deepEqual(live('  room { model freeverb }\n'), {
    knobs: { roomSize: 0.5, damping: 0.5, width: 1, wet: 0.333, dry: 0.5, flavour: 'jezar', mix: 0.75 }, freeze: 0,
  });
  // the stk flavour starts at the STK constructor's room size and damping when they are not written
  assert.deepEqual(live('  room { model freeverb }\n  freeverb { flavour stk  mix 0.4 }\n').knobs,
    { roomSize: 0.75, damping: 0.25, width: 1, wet: 0.333, dry: 0.5, flavour: 'stk', mix: 0.4 });
  assert.equal(live('  room { model freeverb }\n  freeverb { freeze on }\n').freeze, 1);
  assert.equal(live('  room { model freeverb }\n  freeverb { freeze auto(1:0, 2:100) }\n'), null);
  assert.equal(live('  room { model nectar }\n'), null);
  assert.equal(live('  room { type hall }\n'), null);
});

test('the worklet gives the samples of the offline render, bit for bit', () => {
  const left = noise(30000, 7919), right = noise(30000, 104729);
  for (const text of ['  room { model freeverb }\n', '  room { model freeverb }\n  freeverb { room-size 0.9  damping 0.2  width 0.3  wet 0.6  dry 0.3 }\n']) {
    const options = live(text), [l, r] = played(options, left, right);
    const [el, er] = freeverbProcess(options.knobs, left, right, 44100).map((side) => side.map((v) => Math.max(-1, Math.min(1, v))));
    assert.deepEqual([l, r], [el, er], text);
  }
  // a fixed freeze from the start is the render with the freeze lane at that level
  const frozen = live('  room { model freeverb }\n  freeverb { freeze 60 % }\n');
  assert.deepEqual(played(frozen, left, right)[0], freeverbProcess(frozen.knobs, left, right, 44100, () => 0.6)[0]);
});

test('a knob turn keeps the tail, and a woken room is empty', () => {
  const left = noise(20000, 7919), right = noise(20000, 104729), before = live('  room { model freeverb }\n  freeverb { room-size 0.6 }\n');
  const after = live('  room { model freeverb }\n  freeverb { room-size 0.95  wet 0.5 }\n'), at = 100, cut = at * 128;
  const turned = played(before, left, right, at, after)[0], plain = played(before, left, right)[0];
  const fresh = freeverbProcess(after.knobs, left.subarray(cut), right.subarray(cut), 44100)[0];
  sameSamples(turned.subarray(0, cut), plain.subarray(0, cut));
  assert.notDeepEqual(turned.subarray(cut, cut + 2000), plain.subarray(cut, cut + 2000), 'the turn is not heard');
  assert.notDeepEqual(turned.subarray(cut, cut + 2000), fresh.subarray(0, 2000), 'the tail was dropped');
  const silence = new Float32Array(20000), woken = played(before, left, right, at, { suspended: true });
  assert.ok(woken[0].subarray(cut).every((v) => v === 0));
  const node = new Processor({ processorOptions: before });
  node.process([[left.subarray(0, 128), right.subarray(0, 128)]], [[new Float32Array(128), new Float32Array(128)]]);
  node.port.onmessage({ data: { suspended: true } }); node.port.onmessage({ data: { suspended: false } });
  const out = [new Float32Array(128), new Float32Array(128)];
  node.process([[silence.subarray(0, 128), silence.subarray(0, 128)]], [out]);
  assert.ok(out[0].every((v) => v === 0));
});

test('the Fuse planner makes a Freeverb room a live effect; a freeze curve and the other 2.0 rooms play their take', () => {
  const flatNodes = [
    { id: 'src', tpl: 'import-audio', params: {}, hasSections: false },
    { id: 'room', tpl: 'reverb', params: {}, hasSections: true },
  ];
  const links = [{ from: 'src', to: 'room', type: 'audio', inName: 'in', outName: 'audio' }];
  const take = (id) => `take-${id}`;
  const plan = (freeverb) => planChain({ nodes: chainNodes(flatNodes, () => true, () => freeverb), links, target: 'room', takeOf: take });
  const freeverb = plan(live('  room { model freeverb }\n')).items.find((i) => i.id === 'room');
  assert.deepEqual([freeverb.kind, freeverb.tpl], ['effect', 'reverb freeverb']);
  const curve = plan(live('  room { model freeverb }\n  freeverb { freeze auto(1:0, 2:100) }\n')).items.find((i) => i.id === 'room');
  assert.deepEqual([curve.kind, curve.take], ['source', 'take-room']);
});

test('the stk flavour plays live as the render, and a turn to the other flavour starts an empty room of that flavour', () => {
  const left = noise(30000, 7919), right = noise(30000, 104729);
  const k = live('  room { model freeverb }\n  freeverb { flavour stk  room-size 0.8  mix 0.5 }\n');
  const [wl, wr] = played(k, left, right);
  const [rl, rr] = freeverbProcess(k.knobs, left, right, 44100);
  sameSamples(wl, Float32Array.from(rl, (v) => Math.max(-1, Math.min(1, v))));
  sameSamples(wr, Float32Array.from(rr, (v) => Math.max(-1, Math.min(1, v))));
  const jezar = live('  room { model freeverb }\n  freeverb { room-size 0.8 }\n');
  const [sl] = played(k, left, right, 120, jezar);
  const [jl] = freeverbProcess(jezar.knobs, new Float32Array(30000 - 120 * 128), new Float32Array(30000 - 120 * 128), 44100);
  sameSamples(sl.subarray(120 * 128), jl.map((v) => Math.max(-1, Math.min(1, v))));
});
