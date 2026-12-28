// What the garbage gates of the live AudioWorklets play (#2744), shared by the worklet-gates-*.test.mjs files: every gated worklet in each of its
// modes, made as the page makes it. Each entry: { id, group, file, name, kind, make(P) -> processor, key, lfo, warm, heard, parameters (of an AudioParam) }; heard is the least count
// of samples of the first second that are not 0 (0 for a meter, whose output stays silent). Importing this loads no worklet: make() is called with the
// class that worklet-gate.mjs's processorOf() gives. The gate files call gateTests and unconnectedTest, so one list feeds every budget.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { BOUND, RATE, gate, processorOf } from './worklet-gate.mjs';
import { knobsOf as dx10Knobs } from '../mda-dx10-core.mjs';
import { oplPreset } from '../tracker-host/opl-sound.mjs';
import { knobsOf as epianoKnobs, loadNodeWaves } from '../mda-epiano-core.mjs';
import { llamaSettings } from '../clientside-delay-llama.mjs';
import { ENGINE_NAMES, knobsOf as macroKnobs, gainFactor } from '../macro-core.mjs';
import { loadNodeSamples } from '../modal-core.mjs';
import { MODELS } from '../stk/stk-models.mjs';

export const LEGACY = 'ample-legacy-v0.2.2';
const NOTES = [48, 55, 60, 64];
const withOptions = (options) => (P) => new P({ processorOptions: options });

// the effects: a tone in (a voice on a key input, a sweep on an lfo input)
const effect = (id, file, name, options, extra = {}) => {
  const make = extra.key ? (P) => { const p = new P({ processorOptions: options }); p.port.onmessage({ data: { key: true } }); return p; } : withOptions(options);
  return { id, group: 'effects', file, name, kind: 'effect', make, key: !!extra.key, lfo: !!extra.lfo, warm: extra.warm ?? 2, heard: extra.meter ? 0 : RATE / 2,
    parameters: extra.parameters };
};
const EFFECTS = [];
for (const kind of ['flanger', 'phaser', 'eq', 'peq']) {
  EFFECTS.push(effect(`fx ${kind}`, 'fx-worklet.mjs', 'ample-fx', { kind, params: {} }, { lfo: kind === 'flanger' || kind === 'phaser' }));
}
EFFECTS.push(effect('filter-pair', 'filter-pair-worklet.mjs', 'ample-filter-pair', { params: { cutoff: 800, depth: 0.5 } }, { lfo: true }));
for (const [model, type] of [['clean', 'lowpass'], ['clean', 'peak'], ['clean', 'comb+'], ['clean', 'formant'], ['ladder', 'lowpass'], ['diode', 'lowpass'], ['nectar-svf', 'lowpass'],
  ['nectar-fast', 'lowpass']]) {
  const spec = { model, type, slope: 24, cutoff: 800, resonance: 40, drive: 20, gainDb: 6, vowel: 1.5, depth: 0.5 };
  EFFECTS.push(effect(`filter-model ${model} ${type}`, 'filter-model-worklet.mjs', 'ample-filter-model', { spec }, { lfo: true }));
}
EFFECTS.push(effect('bitcrusher', 'bitcrusher-worklet.mjs', 'ample-bitcrusher', { params: {} }));
EFFECTS.push(effect('distortion', 'distortion-worklet.mjs', 'ample-distortion', { params: {} }));
for (const kind of ['gate', 'deesser', 'limiter', 'compressor', 'repsycho']) {
  EFFECTS.push(effect(`dynamics ${kind}`, 'dynamics-worklet.mjs', 'ample-dynamics', { kind, params: {} }));
}
EFFECTS.push(effect('dynamics compressor keyed', 'dynamics-worklet.mjs', 'ample-dynamics', { kind: 'compressor', params: {} }, { key: true }));
EFFECTS.push(effect('ensemble', 'ensemble-worklet.mjs', 'ample-ensemble', { ensemble: { depth: 0.5, level: 1 } }));
EFFECTS.push(effect('basskit', 'basskit-worklet.mjs', 'ample-basskit', { params: {} }));
for (const math of ['exact', LEGACY]) EFFECTS.push(effect(`orbitkick ${math}`, 'orbitkick-worklet.mjs', 'ample-orbitkick', { params: { math } }));
EFFECTS.push(effect('pressure filter', 'pressure-filter-worklet.mjs', 'ample-pressure-filter', {}, { parameters: { open: Float32Array.of(0.2) } }));
EFFECTS.push(effect('tape', 'tape-worklet.mjs', 'ample-tape', { params: {} }));
EFFECTS.push(effect('galactic', 'galactic-worklet.mjs', 'ample-galactic', { params: {} }));
EFFECTS.push(effect('leslie', 'mda-leslie-worklet.mjs', 'ample-mda-leslie', { params: {} }));
EFFECTS.push(effect('loudness', 'mda-loudness-worklet.mjs', 'ample-mda-loudness', { params: {} }));
for (const math of ['exact', LEGACY]) {
  EFFECTS.push(effect(`talkbox ${math}`, 'talkbox-worklet.mjs', 'ample-talkbox', { params: { math }, voiceGain: 'estimate' }, { key: true }));
}
// the meter measures 10 times a second (its integrated loudness), so V8 compiles that path late: a longer warm-up
EFFECTS.push(effect('lufs', 'lufs-worklet.mjs', 'ample-lufs', {}, { warm: 8, meter: true }));
for (const type of ['oscillator', 'distort', 'divide', 'invert']) {
  EFFECTS.push(effect(`mda subsynth ${type}`, 'mda-subsynth-worklet.mjs', 'ample-mda-subsynth', { params: { type, level: '80 %', dry: '0 %' } }));
}

// the rooms: a tone in
const room = (id, file, name, options) => ({ id, group: 'rooms', file, name, kind: 'effect', make: withOptions(options), key: false, lfo: false, warm: 2,
  heard: RATE / 2 });
const NECTAR = {
  lowCut: 0.05, highCut: 0.4, predelay: 0.05, size: 0.45, diffusion: 1, colour: 0.3, decay: 0.05, damping: 0.2, dry: 0.8, wet: 0.5,
  modulationRate: 0.7, modulationDepth: 1.2, shape: 'lines',
};
const KNOBS = { roomSize: 0.5, damping: 0.5, width: 1, wet: 0.333, dry: 0.5 };
const ROOMS = [
  room('nectar lines', 'nectar-worklet.mjs', 'ample-nectar', { nectar: NECTAR, origin: 0 }),
  room('nectar tank', 'nectar-worklet.mjs', 'ample-nectar', { nectar: { ...NECTAR, shape: 'tank' }, origin: 0 }),
  room('alien', 'alien-worklet.mjs', 'ample-alien', { knobs: { regen: 0.5, derez: 0.5, filter: 0.5, early: 0.5, position: 0.5, wet: 0.5 } }),
  room('freeverb', 'freeverb-worklet.mjs', 'ample-freeverb', { knobs: KNOBS, freeze: 0 }),
  room('freeverb stk', 'freeverb-worklet.mjs', 'ample-freeverb', { knobs: { ...KNOBS, flavour: 'stk' }, freeze: 0 }),
  room('freeverb held', 'freeverb-worklet.mjs', 'ample-freeverb', { knobs: KNOBS, freeze: 1 }),
  room('kcybercity', 'kcybercity-worklet.mjs', 'ample-kcybercity', { regen: 0.5, position: 1, dryWet: 0.5 }),
  room('reverb', 'reverb-worklet.mjs', 'ample-reverb', { size: 50, decay: 50, mix: 30 }),
];

// the instruments: four held notes, no input
const instrument = (id, file, name, make, heard = RATE / 2) => ({ id, group: 'instruments', file, name, kind: 'instrument', make, key: false, lfo: false,
  warm: 2, heard });
const play = (processor, extra = {}) => {
  for (const pitch of NOTES) processor.port.onmessage({ data: { type: 'on', pitch, velocity: 100, at: 0, ...extra } });
  return processor;
};
const oplOf = (P, preset, voices) => {
  const p = new P(), { bytes } = oplPreset(preset);
  p.port.onmessage({ data: { type: 'settings', sound: { bytes, voices, deepTremolo: true, deepVibrato: true, cents: null }, gain: 0.5 } });
  return play(p);
};
const INSTRUMENTS = [
  instrument('synth', 'synth-worklet.mjs', 'ample-synth', (P) => {
    const p = new P();
    p.port.onmessage({ data: { type: 'settings', params: {} } });
    return play(p, { duration: 60 });
  }),
  // the wheel of the keys: the reader of bend-source.mjs, the same for every instrument that is made with it
  { ...instrument('synth bent', 'synth-worklet.mjs', 'ample-synth', (P) => {
    const p = new P();
    p.port.onmessage({ data: { type: 'settings', params: {} } });
    return play(p, { duration: 60 });
  }), parameters: { detune: Float32Array.of(100) } },
  instrument('dx10', 'mda-dx10-worklet.mjs', 'mda-dx10', (P) => {
    const p = new P();
    p.port.onmessage({ data: { type: 'settings', knobs: dx10Knobs('bright-e-piano', () => null), gain: 0.5 } });
    return play(p);
  }),
  instrument('opl', 'tracker-host/opl-worklet.mjs', 'ample-opl', (P) => oplOf(P, 'reed', 18)),
  instrument('opl four operators', 'tracker-host/opl-worklet.mjs', 'ample-opl', (P) => oplOf(P, 'wide-organ', 9)),
  instrument('epiano', 'mda-epiano-worklet.mjs', 'mda-epiano', async (P) => {
    await loadNodeWaves();
    const p = new P();
    p.port.onmessage({ data: { type: 'settings', knobs: epianoKnobs('classic', () => null), gain: 0.5 } });
    return play(p);
  }),
  instrument('mda piano', 'mda-piano-worklet.mjs', 'ample-mda-piano', (P) => {
    const bytes = readFileSync(new URL('../../../src/Ample.Audio/Instruments/MdaPianoWaves.bin', import.meta.url));
    const p = new P();
    p.port.onmessage({ data: { type: 'waves', bytes } });
    p.port.onmessage({ data: { type: 'settings', params: {} } });
    return play(p);
  }),
];
// the llama with the clean limit of ample 3 and the soft knee of ample 2 (6 dB up, so the knee is reached); it sings with the engine's maths in both (#2790)
for (const version of [3, 2]) {
  INSTRUMENTS.push(instrument(`llama ample ${version}`, 'llama-worklet.mjs', 'delay-llama', (P) => {
    const p = new P();
    p.port.onmessage({ data: { type: 'settings', settings: { ...llamaSettings({}, version), gainDb: 6 } } });
    return play(p);
  }));
}
// the felt piano, 16 held notes in both maths; a note lasts 600 s, longer than any gate
for (const exact of [true, false]) {
  INSTRUMENTS.push(instrument(`piano ${exact ? 'exact' : LEGACY}`, 'piano-worklet.mjs', 'ample-piano', (P) => {
    const p = new P();
    for (let v = 0; v < 16; v++) p.port.onmessage({ data: { type: 'on', at: currentFrame / RATE, exact, pitch: 36 + ((v * 5) % 60), duration: 600 } });
    return p;
  }));
}
// the physical models, four voices each
for (const model of Object.keys(MODELS)) {
  INSTRUMENTS.push(instrument(`physical ${model}`, 'physical-worklet.mjs', 'physical', (P) => {
    const p = new P();
    p.port.onmessage({ data: { type: 'settings', params: { model, voices: '4' }, seed: 1 } });
    return play(p, { at: currentTime });
  }, 1));
}

// the macro block (Plaits): each of the 24 engines with the knobs left alone and in a drone with three voices and the envelopes on
const TABLES = readFileSync(fileURLToPath(new URL('../../../src/Ample.Audio/Mutable/Plaits/PlaitsTables.bin', import.meta.url)));
export const DRONE = { mode: 'drone', voices: '3', output: 'mix', 'timbre-env': '50 %', 'morph-env': '-40 %', 'pitch-env': '30 %' };
/** A macro processor playing `engine` with `params` (four held notes for 600 s). */
export function macroOf(P, engine, params) {
  const processor = new P(), length = 600 * RATE;
  const knobs = macroKnobs((name) => name === 'engine' ? engine : String(params[name] ?? ''));
  const notes = NOTES.map((pitch, i) => ({ start: i * 1000, held: length - 5000, pitch, velocity: 100 }));
  const tables = TABLES.buffer.slice(TABLES.byteOffset, TABLES.byteOffset + TABLES.byteLength);
  processor.message({ type: 'init', tables, knobs, notes, seed: '7', length, gain: gainFactor('0 dB') });
  processor.message({ type: 'play', on: true });
  return processor;
}
const MACRO = [];
for (const engine of ENGINE_NAMES) {
  for (const [mode, params] of [['plain', {}], ['drone', DRONE]]) {
    MACRO.push({ id: `macro ${engine} ${mode}`, group: 'macro', file: 'macro-worklet.mjs', name: 'ample-macro', kind: 'instrument',
      make: (P) => macroOf(P, engine, params), key: false, lfo: false, warm: 2, heard: RATE / 4 });
  }
}

// the modal block (Rings): the models, the exciters (mallet, sample player, particles, bow, blow and tube), the reverb (and its freeze), the low cut
const MODAL_SETTINGS = {
  modal: {},
  string: { model: 'string' },
  'string endless': { model: 'string', damping: '100 %', brightness: '90 %' },
  strings: { model: 'strings', voices: '8' },
  ominous: { model: 'ominous', serial: '777' },
  bow: { bow: '100 %', 'bow-speak': '50 %', strike: '0 %' },
  'blow tube': { blow: '100 %', strike: '0 %', damping: '60 %' },
  'sample player': { mallet: '0 %', 'strike-timbre': '10 %' },
  particles: { mallet: '100 %', 'strike-timbre': '80 %' },
  freeze: { space: '180 %' },
  'low cut': { 'low-cut': '80 Hz', voices: '4', space: '100 %' },
};
const MODAL = Object.entries(MODAL_SETTINGS).map(([id, params]) => ({
  id: `modal ${id}`, group: 'modal', file: 'modal-worklet.mjs', name: 'ample-modal', kind: 'instrument', key: false, lfo: false, warm: 2, heard: RATE / 4,
  make: async (P) => {
    await loadNodeSamples();
    const processor = new P();
    processor.ready = true;   // the samples are loaded here (the page sends them in a 'samples' message)
    processor.port.onmessage({ data: { type: 'settings', params, seed: 1 } });
    play(processor);
    return processor;
  },
}));

// the sound of a tracker (X-06): the worker's part is a stand-in that hands every piece straight back, as the mix alone and as the mix with eight lanes; the pieces are of 256 frames
function trackerSound(outputs) {
  const events = new Map(), port = { onmessage: null, postMessage({ back }) { for (let i = 0; i < back.length; i++) port.onmessage(events.get(back[i])); } };
  return (P) => {
    const processor = new P({ numberOfOutputs: outputs });
    processor.port.onmessage({ data: { port } });
    for (let n = 0; n < 8; n++) {
      const sounds = Array.from({ length: outputs }, (_, o) => Float32Array.from({ length: 512 }, (_v, i) => 0.3 * Math.sin((i + 1 + o) / 9)));
      const event = { data: { at: -1, place: n * 256, version: 1, sounds, levels: null, last: false, pause: false } };
      events.set(sounds, event);
      port.onmessage(event);
    }
    return processor;
  };
}
const TRACKER = [1, 9].map((outputs) => ({ id: `tracker sound ${outputs}`, group: 'instruments', file: 'tracker-host/sound-worklet.mjs', name: 'ample-tracker-sound',
  kind: 'instrument', make: trackerSound(outputs), key: false, lfo: false, warm: 2, heard: RATE / 4 }));

/** Every gated worklet in each of its modes, by group. */
const PLAIN = [...EFFECTS, ...ROOMS, ...INSTRUMENTS, ...MACRO, ...MODAL, ...TRACKER];
/** The worklets that leave their 16-bit steps out in a song of ample 3: other code, so each of their entries is played in that mode too (the reverb made 2.8 MB a second there). */
export const FLOAT_FILES = ['alien', 'bitcrusher', 'distortion', 'dynamics', 'ensemble', 'galactic', 'mda-leslie', 'mda-loudness', 'mda-subsynth', 'nectar', 'reverb', 'tape']
  .map((name) => `${name}-worklet.mjs`);
const inFloat = (spec) => ({ ...spec, id: `${spec.id} float`, make: async (P) => { const p = await spec.make(P); p.float = true; return p; } });
export const SPECS = [...PLAIN, ...PLAIN.filter((spec) => FLOAT_FILES.includes(spec.file)).map(inFloat)];

/** The specs of these groups; fails when a group has none (a misspelt group would test nothing). */
export function specsOf(...groups) {
  const specs = SPECS.filter((s) => groups.includes(s.group));
  assert.ok(specs.length > 0, `no gated worklet in ${groups.join(', ')}`);
  return specs;
}

/** A spec by its id; fails on an id the catalogue does not have. */
export function specOf(id) {
  const spec = SPECS.find((s) => s.id === id);
  assert.ok(spec, `no gated worklet ${id}`);
  return spec;
}

/** Plays one spec through the gate: { heard, grown, collections }. */
export async function gateOf(spec, kind = spec.kind) {
  const processor = await spec.make(await processorOf(spec.file, spec.name));
  return gate(processor, { kind, key: spec.key, lfo: spec.lfo, warm: spec.warm, parameters: spec.parameters });
}

/** One test per spec of these groups, in this process, one after another, as a page plays its blocks; `under` names the budget. */
export function gateTests(groups, under = '') {
  for (const spec of specsOf(...groups)) {
    test(`${spec.id} plays with no garbage once warm${under} (the gate of an AudioWorklet)`, async () => {
      const { heard, grown, collections } = await gateOf(spec);
      assert.ok(heard >= spec.heard, `${spec.id}: ${heard} samples of the first second are not 0, at least ${spec.heard} expected`);
      assert.equal(collections, 0, `${spec.id}: young collections in a quiet second`);
      assert.ok(grown < BOUND, `${spec.id}: the heap grew ${grown} bytes in a second`);
    });
  }
}

/** One test that plays every effect spec of the group with an input that nothing feeds (no channels, as Web Audio hands it). */
export function unconnectedTest(group) {
  test(`every spec of ${group} plays an input that nothing feeds (no channels) with no garbage once warm`, async () => {
    for (const spec of specsOf(group)) {
      const { grown, collections } = await gateOf(spec, 'unconnected');
      assert.equal(collections, 0, `${spec.id}: no young collection in a quiet second`);
      assert.ok(grown < BOUND, `${spec.id}: the heap grew ${grown} bytes in a second with nothing at its input`);
    }
  });
}
