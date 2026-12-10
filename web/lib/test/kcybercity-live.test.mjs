// kCyberCity (reverb 2.0, room { model kcybercity }) in the browser: the model gives the doubles of the plugin bit for bit (the same five checksums as
// ReverbKCyberCityTests), the offline render and the live worklet play the same samples, a knob turn keeps the tail, a woken room is empty, and the
// Fuse planner makes it a live effect.
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import test from 'node:test';
import { KCyberCityModel, KCYBERCITY_DEFAULTS } from '../clientside-reverb-kcybercity.mjs';
import { liveKCyberCity, reverbWithSections } from '../clientside-reverb-two.mjs';
import { sectionsOfText } from '../effect-sections.mjs';
import { chainNodes, planChain } from '../live-chain-model.mjs';
import { sameSamples } from './sample-compare.mjs';

let Processor;
globalThis.AudioWorkletProcessor = class { constructor() { this.port = {}; } };
globalThis.registerProcessor = (name, cls) => { if (name === 'ample-kcybercity') Processor = cls; };
globalThis.sampleRate = 44100;
await import('../kcybercity-worklet.mjs');

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/reverb.json', import.meta.url), 'utf8')).sections;
const live = (text) => liveKCyberCity(sectionsOfText(text), specs);

// the signal of the reference driver (16-bit noise in four segments), as ReverbKCyberCityTests makes it
function signal(frames) {
  const l = new Float64Array(frames), r = new Float64Array(frames);
  let a = 12345, b = 987654321;
  for (let n = 0; n < frames; n++) {
    a = (Math.imul(a, 1664525) + 1013904223) >>> 0;
    b = (Math.imul(b, 22695477) + 1) >>> 0;
    const seg = Math.floor(n / 3000) % 4;
    let vl = ((a >>> 16) & 0xFFFF) - 32768, vr = ((b >>> 16) & 0xFFFF) - 32768;
    if (seg === 1) { vl >>= 1; vr >>= 1; } else if (seg === 2) { vl >>= 5; vr >>= 5; } else if (seg === 3) { vl = ((n * 397) & 0xFFFF) - 32768; vr = ((n * 211) & 0xFFFF) - 32768; }
    if (vl === 0) vl = 1;
    if (vr === 0) vr = 1;
    l[n] = vl / 32768; r[n] = vr / 32768;
  }
  return [l, r];
}

function fnv(l, r) {
  let h = 0xcbf29ce484222325n;
  const dv = new DataView(new ArrayBuffer(8));
  for (let i = 0; i < l.length; i++) {
    for (const v of [l[i], r[i]]) {
      dv.setFloat64(0, v, true);
      for (let k = 0; k < 8; k++) { h ^= BigInt(dv.getUint8(k)); h = (h * 0x100000001b3n) & 0xffffffffffffffffn; }
    }
  }
  return h.toString(16).padStart(16, '0');
}

test('the model gives the doubles of the plugin bit for bit', () => {
  const cases = [
    [44100, 0.5, 1, 0.5, 'edc5d460ab003fbf'], [48000, 0.3, 0.7, 0.8, '77c35eb984a4bc20'], [96000, 0.9, 0.2, 1, '83049464b7377320'],
    [44100, 0.1, 1, 0.6, 'df3f2326ed106fc6'], [88200, 0.6, 0.5, 0.4, 'dc305afb11e7c390'],
  ];
  const [l, r] = signal(40000);
  for (const [rate, regen, position, dryWet, hash] of cases) {
    const model = new KCyberCityModel(), yl = new Float64Array(l.length), yr = new Float64Array(l.length);
    model.set(regen, position, dryWet, rate);
    for (let i = 0; i < l.length; i++) [yl[i], yr[i]] = model.next(l[i], r[i]);
    assert.equal(fnv(yl, yr), hash, `${rate} Hz ${regen} ${position} ${dryWet}`);
  }
});

test('the live room reads the knobs of the kcybercity section and the render plays the model', () => {
  assert.deepEqual(live('  room { model kcybercity }\n  kcybercity { regen 0.8  position 0.3  dry-wet 0.7 }\n'), { regen: 0.8, position: 0.3, dryWet: 0.7 });
  assert.deepEqual(live('  room { model kcybercity }\n'), { regen: KCYBERCITY_DEFAULTS[0], position: KCYBERCITY_DEFAULTS[1], dryWet: KCYBERCITY_DEFAULTS[2] });
  assert.equal(live('  room { type hall }\n'), null);
  const [l, r] = signal(6000), model = new KCyberCityModel();
  model.set(0.8, 0.3, 0.7, 44100);
  const out = reverbWithSections([l, r], { $sections: '  room { model kcybercity }\n  kcybercity { regen 0.8  position 0.3  dry-wet 0.7 }' }, 44100, undefined, {}, { specs });
  for (let i = 0; i < l.length; i++) {
    const [yl, yr] = model.next(l[i], r[i]);
    assert.equal(out[0][i], Math.fround(Math.max(-1, Math.min(1, yl))));
    assert.equal(out[1][i], Math.fround(Math.max(-1, Math.min(1, yr))));
  }
});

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

test('the worklet gives the samples of the model, a turn keeps the tail and a woken room is empty', () => {
  const [l64, r64] = signal(12800), left = Float32Array.from(l64), right = Float32Array.from(r64);
  const before = { regen: 0.6, position: 0.5, dryWet: 0.5 }, after = { regen: 0.9, position: 0.5, dryWet: 0.8 };
  const model = new KCyberCityModel();
  model.set(0.6, 0.5, 0.5, 44100);
  const plain = played(before, left, right);
  for (let i = 0; i < left.length; i++) assert.equal(plain[0][i], Math.fround(Math.max(-1, Math.min(1, model.next(left[i], right[i])[0]))));
  const at = 50, cut = at * 128, turned = played(before, left, right, at, after);
  sameSamples(turned[0].subarray(0, cut), plain[0].subarray(0, cut));
  assert.notDeepEqual(turned[0].subarray(cut, cut + 2000), plain[0].subarray(cut, cut + 2000), 'the turn is not heard');
  const fresh = new KCyberCityModel();
  fresh.set(0.9, 0.5, 0.8, 44100);
  const freshOut = Float32Array.from({ length: 2000 }, (_, i) => fresh.next(left[cut + i], right[cut + i])[0]);
  assert.notDeepEqual(turned[0].subarray(cut, cut + 2000), freshOut, 'the tail was dropped');
  const woken = played(before, left, right, at, { suspended: true });
  // the plugin has a room tone of its own (about 1e-8 at full scale, far below a 16-bit step), so an empty room is not exactly 0
  assert.ok(woken[0].subarray(cut).every((v) => Math.abs(v) < 1e-6));
  const node = new Processor({ processorOptions: before }), silence = new Float32Array(128);
  node.process([[left.subarray(0, 128), right.subarray(0, 128)]], [[new Float32Array(128), new Float32Array(128)]]);
  node.port.onmessage({ data: { suspended: true } }); node.port.onmessage({ data: { suspended: false } });
  const out = [new Float32Array(128), new Float32Array(128)];
  node.process([[silence, silence]], [out]);
  assert.ok(out[0].every((v) => Math.abs(v) < 1e-6) && out[1].every((v) => Math.abs(v) < 1e-6));
});

test('the Fuse planner makes a kCyberCity room a live effect', () => {
  const flatNodes = [{ id: 'src', tpl: 'import-audio', params: {}, hasSections: false }, { id: 'room', tpl: 'reverb', params: {}, hasSections: true }];
  const links = [{ from: 'src', to: 'room', type: 'audio', inName: 'in', outName: 'audio' }];
  const plan = (city) => planChain({ nodes: chainNodes(flatNodes, () => true, () => null, () => city), links, target: 'room', takeOf: (id) => `take-${id}` });
  const room = plan(live('  room { model kcybercity }\n')).items.find((i) => i.id === 'room');
  assert.deepEqual([room.kind, room.tpl], ['effect', 'reverb kcybercity']);
  const none = plan(null).items.find((i) => i.id === 'room');
  assert.deepEqual([none.kind, none.take], ['source', 'take-room']);
});
