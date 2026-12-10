// The live tape in the browser: the worklet plays the samples of the offline render (tapeAudio, the engine's ToTape9 and TapeDust), a knob turn keeps
// the flutter, the head bump and the grain where they are, and the Fuse planner makes it a live effect.
import assert from 'node:assert/strict';
import test from 'node:test';
import { tapeAudio } from '../clientside-tape.mjs';
import { TapeStage } from '../tape-core.mjs';
import { LIVE_PARAMETERS } from '../live-parameters.mjs';
import { CHAIN_EFFECTS } from '../live-chain-model.mjs';
import { sameSamples } from './sample-compare.mjs';

let Processor;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = {}; } };
globalThis.registerProcessor = (name, cls) => { if (name === 'ample-tape') Processor = cls; };
globalThis.sampleRate = 44100;
await import('../tape-worklet.mjs');

const tone = (frames, f) => Float32Array.from({ length: frames }, (_, i) => Math.round(14000 * Math.sin(i * f)) / 32768);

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

test('the worklet plays the samples of the offline render, also with dust', async () => {
  const left = tone(20000, 0.013), right = tone(20000, 0.007);
  for (const params of [{}, { input: '90 %', flutter: '80 %', dust: '40 %', bias: '20 %' }]) {
    const offline = await tapeAudio({ sampleRate: 44100, channels: [left, right] }, params);
    const [l, r] = played({ params }, left, right);
    sameSamples(l, offline.channels[0]);
    sameSamples(r, offline.channels[1]);
  }
});

test('a knob turn keeps the state: the same as a stage that took the new knobs at that frame', () => {
  const left = tone(8000, 0.02), right = tone(8000, 0.011), turned = { input: '80 %', 'head-bump': '90 %', dust: '30 %' };
  const [l] = played({ params: { flutter: '70 %' } }, left, right, 20, { params: turned });
  const stage = new TapeStage(44100, { flutter: '70 %' }), want = new Float32Array(8000), other = new Float32Array(8000);
  stage.process([left, right], [want, other], 0, 20 * 128);
  stage.configure(turned);
  stage.process([left, right], [want, other], 20 * 128, 8000);
  assert.deepEqual(l, want);
  const fresh = new TapeStage(44100, turned), again = new Float32Array(8000);
  fresh.process([left, right], [again, other], 0, 8000);
  assert.notDeepEqual(l.subarray(20 * 128), again.subarray(20 * 128));
});

test('off hands the sound on; the tape is a live chain effect with every knob live', async () => {
  const audio = { sampleRate: 44100, channels: [tone(100, 0.1)] };
  assert.equal(await tapeAudio(audio, { enabled: 'off' }), audio);
  assert.ok(CHAIN_EFFECTS.has('tape'));
  assert.ok(LIVE_PARAMETERS.tape);
});
