// The live AlienSpaceship room (alien-worklet.mjs) against the browser render (alienProcess), and the Fuse planner's choice of it.
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import test from 'node:test';
import { alienProcess } from '../clientside-reverb-alien.mjs';
import { liveFreeverb } from '../clientside-reverb-two.mjs';
import { sectionsOfText } from '../effect-sections.mjs';
import { chainNodes, planChain } from '../live-chain-model.mjs';
import { sameSamples, sameChannels } from './sample-compare.mjs';

let Processor;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = {}; } };
globalThis.registerProcessor = (name, cls) => { if (name === 'ample-alien') Processor = cls; };
globalThis.sampleRate = 44100;
await import('../alien-worklet.mjs');

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/reverb.json', import.meta.url), 'utf8')).sections;
const live = (text) => liveFreeverb(sectionsOfText(text), specs);
const noise = (frames, seed) => Float32Array.from({ length: frames }, (_, i) => (i < frames / 2 ? ((((i * seed) % 2001) - 1000) * 16) / 32768 : 0));
const render = (knobs, left, right) => alienProcess(knobs, left, right, 44100).map((side) => Float32Array.from(side, (v) => Math.max(-1, Math.min(1, v))));

// the worklet over the whole input in blocks of 128, with a message before block `at` (-1: none)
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

test('the live room reads the six knobs of its section', () => {
  assert.deepEqual(live('  room { model alien-spaceship }\n  alien-spaceship { regen 0.8  wet 0.3 }\n'),
    { alien: { regen: 0.8, derez: 0.5, filter: 0.5, early: 0.5, position: 0.5, wet: 0.3 } });
});

test('the worklet gives the samples of the offline render, bit for bit', () => {
  const left = noise(20000, 7919), right = noise(20000, 104729);
  for (const text of ['  room { model alien-spaceship }\n', '  room { model alien-spaceship }\n  alien-spaceship { regen 0.9  derez 0.4  filter 0.7  position 0.9  wet 0.8 }\n']) {
    const options = live(text);
    sameChannels(played({ knobs: options.alien }, left, right), render(options.alien, left, right), text);
  }
});

test('a knob turn keeps the tail, and a woken room is empty', () => {
  const left = noise(12000, 7919), right = noise(12000, 104729);
  const knobs = live('  room { model alien-spaceship }\n').alien, turned = { ...knobs, regen: 0.9 };
  const [l] = played({ knobs }, left, right, 40, { knobs: turned });
  const [plain] = played({ knobs }, left, right);
  sameSamples(l.subarray(0, 40 * 128), plain.subarray(0, 40 * 128));
  assert.notDeepEqual(l.subarray(40 * 128), plain.subarray(40 * 128));
  assert.ok(l.subarray(40 * 128, 41 * 128).some((v) => v !== 0));   // the tail goes on through the turn
  const [woken] = played({ knobs }, left, right, 30, { suspended: true });
  assert.ok(woken.subarray(30 * 128).every((v) => v === 0));
});

test('the Fuse planner makes an AlienSpaceship room a live effect with its own worklet', () => {
  const flatNodes = [
    { id: 'src', tpl: 'import-audio', params: {}, hasSections: false },
    { id: 'room', tpl: 'reverb', params: {}, hasSections: true },
  ];
  const links = [{ from: 'src', to: 'room', type: 'audio', inName: 'in', outName: 'audio' }];
  const plan = planChain({ nodes: chainNodes(flatNodes, () => true, () => live('  room { model alien-spaceship }\n')), links, target: 'room', takeOf: (id) => `take-${id}` });
  const room = plan.items.find((i) => i.id === 'room');
  assert.deepEqual([room.kind, room.tpl], ['effect', 'reverb alien']);
});
