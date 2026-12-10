// The chorus model stereo-ensemble in the browser (Airwindows StereoEnsemble): the core against the plugin compiled from its own sources (the same
// FNV-1a 64 hashes of every output double as ChorusStereoEnsembleTests), the offline render of a chorus with the model, the worklet against that render
// with a knob turn that keeps the lines, and the Fuse planner that makes it a live effect.
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import test from 'node:test';
import { StereoEnsembleCore, StereoEnsembleStage } from '../stereo-ensemble-core.mjs';
import { chorusAudio } from '../clientside-chorus.mjs';
import { liveEnsemble } from '../clientside-chorus-two.mjs';
import { sectionsOfText } from '../effect-sections.mjs';
import { chainNodes, planChain } from '../live-chain-model.mjs';
import { sameSamples } from './sample-compare.mjs';

let Processor;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = {}; } };
globalThis.registerProcessor = (name, cls) => { if (name === 'ample-ensemble') Processor = cls; };
globalThis.sampleRate = 44100;
await import('../ensemble-worklet.mjs');

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/chorus.json', import.meta.url), 'utf8')).sections;

function hash(rate, frames, depth, level, turnAt = -1, depth2 = 0, level2 = 0) {
  const core = new StereoEnsembleCore(rate, depth, level), at = turnAt < 0 ? -1 : Math.ceil(turnAt / 512) * 512;
  const view = new DataView(new ArrayBuffer(8)), all = new Float64Array(frames * 2);
  for (let i = 0; i < frames; i++) {
    if (i === at) core.retune(depth2, level2);
    const t = i / rate;
    const l = Math.trunc(0.6 * 32767 * Math.sin(2 * Math.PI * 220 * t * (1 + t))) / 32768 + 1 / 65536;
    const r = Math.trunc(0.9 * 32767 * Math.sin(2 * Math.PI * 97 * t)) / 32768 + 1 / 65536;
    const out = core.next(l, r); all[i * 2] = out[0]; all[i * 2 + 1] = out[1];
  }
  let h = 0xcbf29ce484222325n;
  for (const v of all) { view.setFloat64(0, v, true); for (let b = 0; b < 8; b++) h = ((h ^ BigInt(view.getUint8(b))) * 0x100000001b3n) & ((1n << 64n) - 1n); }
  return h.toString(16).padStart(16, '0');
}

test('the core gives the doubles of the compiled StereoEnsemble, also above 88.2 kHz and with a knob turned', () => {
  for (const [rate, frames, depth, level, want] of [
    [44100, 44100, 0.5, 1.0, 'dfc63e5d83c2e2e6'], [44100, 44100, 0.2, 0.6, 'a19c1bba4f6bf86e'], [44100, 44100, 1, 0.3, 'b108b4bf1637bb52'],
    [48000, 48000, 0.5, 1.0, '74acbabcbc28ea56'], [96000, 96000, 0.7, 0.8, 'f10338a63b6d6c24'], [132300, 66150, 0.6, 0.5, 'cb6dbc6b86252d91'],
    [192000, 96000, 0.4, 0.9, '6ae30dd629787c00'],
  ]) assert.equal(hash(rate, frames, depth, level), want, `${rate} ${depth} ${level}`);
  assert.equal(hash(44100, 44100, 0.5, 1.0, 20000, 0.1, 0.4), 'd982eb025ff769c0');
});

const tone = (n, f) => Float32Array.from({ length: n }, (_, i) => Math.round(12000 * Math.sin(i * f)) / 32768);

test('a chorus with the model renders the stage; the worklet plays that render and a turn keeps the lines', async () => {
  const left = tone(20000, 0.013), right = tone(20000, 0.007);
  const sections = sectionsOfText('  voices { model stereo-ensemble }\n  stereo-ensemble { depth 30 %  level 70 % }\n');
  const offline = await chorusAudio({ sampleRate: 44100, channels: [left, right] }, { depth: '9 ms', mix: '10 %' }, undefined, 120, 1, { sections, specs });
  assert.deepEqual(liveEnsemble(sections, specs), { depth: 0.3, level: 0.7 });
  const node = new Processor({ processorOptions: { ensemble: { depth: 0.3, level: 0.7 } } }), got = [new Float32Array(20000), new Float32Array(20000)];
  const turned = new StereoEnsembleStage(44100, { depth: 0.3, level: 0.7 }), want = [new Float32Array(20000), new Float32Array(20000)];
  for (let from = 0, block = 0; from < 20000; from += 128, block++) {
    const n = Math.min(128, 20000 - from), out = [new Float32Array(n), new Float32Array(n)];
    if (block === 100) { node.port.onmessage({ data: { ensemble: { depth: 0.8, level: 0.4 } } }); turned.configure({ depth: 0.8, level: 0.4 }); }
    node.process([[left.subarray(from, from + n), right.subarray(from, from + n)]], [out]);
    got[0].set(out[0], from); got[1].set(out[1], from);
    turned.process([left, right], want, from, from + n);
  }
  sameSamples(got[0].subarray(0, 12800), offline.channels[0].subarray(0, 12800));
  sameSamples(got[1].subarray(0, 12800), offline.channels[1].subarray(0, 12800));
  assert.deepEqual(got, want);
  assert.equal(liveEnsemble(sectionsOfText('  voices { count 2 }\n'), specs), null);
});

test('Fuse plays the model live and another chorus 2.0 from its take', () => {
  const nodes = chainNodes([
    { id: 'src', tpl: 'piano', params: {} },
    { id: 'ens', tpl: 'chorus', params: {}, hasSections: true },
  ], () => true, (id) => (id === 'ens' ? { depth: 0.5, level: 1 } : null));
  const links = [{ from: 'src', to: 'ens', type: 'audio', inName: 'in' }];
  const plan = planChain({ nodes, links, target: 'ens', takeOf: () => 'take' });
  assert.ok(plan.ok, JSON.stringify(plan));
  assert.deepEqual(plan.items.find((i) => i.id === 'ens')?.kind, 'effect');
  const other = planChain({ nodes: chainNodes(nodes.map((n) => ({ ...n, ensemble: undefined })), () => true), links, target: 'ens', takeOf: () => 'take' });
  assert.notEqual(other.items.find((i) => i.id === 'ens')?.kind, 'effect');
});
