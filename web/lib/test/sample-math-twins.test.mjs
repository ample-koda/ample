// The browser twins under `math exact` (#2515): the exact maths object is whole, the length of a bin is Complex.Magnitude's formula, and the twins that
// were moved to the block's maths call no platform function while they render exact (tools/check-sample-math-js.mjs finds a new call in the source).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import * as engine from '../engine-math.mjs';
import { EXACT, PLATFORM, REGISTER, sampleMath } from '../sample-math.mjs';
import { createFilter, cutoffFor } from '../voice-filters.mjs';
import { llamaSettings, renderLlama } from '../clientside-delay-llama.mjs';
import { LlamaStream } from '../llama-stream.mjs';
import { ringmodAudio } from '../clientside-ringmod.mjs';
import { bendChannels } from '../clientside-autotune.mjs';
import { renderGuitarFrames } from '../guitar-core.mjs';
import { guitarJob } from '../clientside-guitar.mjs';
import { processDenoiseChannel } from '../../app/studio/preview/denoise.js';
import { readSection, sectionStart } from '../sections.mjs';
import { readSynthPatch, readSectionText } from '../voice-synth-patch.mjs';
import { renderSynth } from '../voice-synth.mjs';
import { renderSampler } from '../voice-sampler.mjs';
import { readCcLanes } from '../cc-lanes.mjs';
import { DRUM_VOICE_PRESETS, renderDrumVoice } from '../drum-voice.mjs';
import { renderPianoNotes } from '../piano-core.mjs';
import { sfzVoice } from '../sfz-voice.mjs';
import { messageMath } from '../sample-math.mjs';
import { PARITY_REFERENCES } from '../dsp-references.mjs';
import { loadVectors, sectionSpecs } from '../dsp-conformance.mjs';

// the workers of the piano and of the pitched samples, run as a worker runs them: each sets self.onmessage when it is loaded
const posted = [];
globalThis.self = { postMessage: (message) => posted.push(message) };
await import('../clientside-piano-worker.js');
const pianoWorker = globalThis.self.onmessage;
await import('../clientside-pitched-samples-worker.js');
const pitchedWorker = globalThis.self.onmessage;

const bits = (v) => { const b = new DataView(new ArrayBuffer(8)); b.setFloat64(0, v); return b.getBigUint64(0).toString(16).padStart(16, '0'); };

// re, im and what Complex.Abs (double.Hypot) gives in .NET 9, printed with "R": 4000 pairs of a seeded probe with every branch (zeros, subnormals, very large and
// very small parts scaled by 2^600, exponents far apart, equal exponents) and pairs where Math.hypot of V8 gives other bits; the C# test ComplexMagnitudeTests
// checks Complex.Abs against the same file, so a .NET that changes it is found too
const MAGNITUDES = readFileSync(new URL('../../../spec-tests/engine-math/magnitudes.tsv', import.meta.url), 'utf8').split('\n')
  .filter((line) => line && !line.startsWith('#')).map((line) => line.split('\t').map(Number));

test('the length of a bin under exact is Complex.Magnitude of .NET 9, bit for bit; the legacy reading keeps Math.hypot', () => {
  assert.equal(MAGNITUDES.length, 4000);
  for (const [re, im, expected] of MAGNITUDES) {
    assert.equal(bits(engine.magnitude(re, im)), bits(expected), `${re}, ${im}`);
    assert.equal(bits(engine.magnitude(im, -re)), bits(expected), `${im}, ${-re}`);
  }
  assert.equal(EXACT.hypot, engine.magnitude);
  assert.equal(PLATFORM.hypot, Math.hypot);
  assert.equal(engine.magnitude(Infinity, NaN), Infinity);
  assert.ok(Number.isNaN(engine.magnitude(NaN, 1)));
  // the pairs where the platform's hypot is not .NET's (measured on node 22, V8): the twin would drift without the formula
  assert.equal(MAGNITUDES.filter(([re, im, expected]) => bits(Math.hypot(re, im)) !== bits(expected)).length, 665);
});

test('the exact maths has every function of the platform one, each a function of engine-math', () => {
  assert.deepEqual(Object.keys(EXACT).sort(), Object.keys(PLATFORM).sort());
  for (const [name, f] of Object.entries(EXACT)) if (name !== 'exact' && name !== 'cores') assert.equal(typeof f, 'function', name);
  for (const x of [-25, -3.2, -0.4, 0, 0.7, 2.5, 30]) {
    assert.equal(EXACT.tanh(x), x === 0 ? 0 : Math.sign(x) * ((engine.exp(2 * Math.abs(x)) - 1) / (engine.exp(2 * Math.abs(x)) + 1)) || Math.sign(x));
    assert.equal(EXACT.exp2(x), engine.exp2(x));
    assert.equal(EXACT.exp10(x / 20), engine.exp10(x / 20));
    assert.equal(PLATFORM.exp2(x), 2 ** x);
    assert.equal(PLATFORM.exp10(x / 20), 10 ** (x / 20));
  }
  assert.equal(EXACT.tanh(25), 1);
  assert.equal(EXACT.tanh(-25), -1);
});

const PLATFORM_NAMES = ['pow', 'exp', 'log', 'log2', 'log10', 'sin', 'cos', 'tan', 'atan', 'atan2', 'asin', 'acos', 'sinh', 'cosh', 'tanh', 'cbrt', 'expm1',
  'log1p', 'hypot'];

// runs the render with every platform function of Math throwing; the twins kept their platform functions in the PLATFORM object, which still holds them
async function withoutPlatformMaths(render) {
  const saved = PLATFORM_NAMES.map((name) => [name, Math[name]]);
  for (const name of PLATFORM_NAMES) Math[name] = () => { throw new Error(`Math.${name} was called under exact`); };
  try {
    return await render();
  } finally {
    for (const [name, f] of saved) Math[name] = f;
  }
}

const tone = (n, rate, hz) => Float32Array.from({ length: n }, (_, i) => 0.4 * Math.sin(2 * Math.PI * hz * i / rate) + 0.05 * ((i * 7919) % 13 - 6) / 6);

test('the filters of the voice engine call no platform function under exact, and take the block\'s maths', async () => {
  const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/voice-filters/cases.json', import.meta.url), 'utf8'));
  const render = (maths) => corpus.cases.map((c) => {
    const f = createFilter({ ...c.spec, maths }, corpus.rate);
    return corpus.input.map((x, i) => f.process(x, c.sweep ? c.sweep[0] + (c.sweep[1] - c.sweep[0]) * i / corpus.input.length : (c.spec.cutoff ?? 1000)));
  });
  const exact = await withoutPlatformMaths(() => render(EXACT));
  const legacy = render(PLATFORM);
  // the legacy reading is the corpus, bit for bit; the exact one moves (a little) where a filter calls tan, tanh, sin or exp
  corpus.cases.forEach((c, k) => assert.deepEqual(legacy[k], c.output, c.id));
  assert.ok(corpus.cases.some((c, k) => exact[k].some((y, i) => y !== legacy[k][i])));
  const nectar = { cutoff: 800, envelopeAmount: 50, envelopeLaw: 'nectar', keyTracking: 50 };
  const exactHz = await withoutPlatformMaths(() => cutoffFor({ ...nectar, maths: EXACT }, 72, 100, 0.5, 44100));
  assert.ok(Math.abs(exactHz - cutoffFor({ ...nectar, maths: PLATFORM }, 72, 100, 0.5, 44100)) < 1e-6);
});

test('the llama sings with the engine\'s maths in every reading, as a render and as a stream, and reads no math word (#2790)', async () => {
  for (const settings of [llamaSettings({}, 3), llamaSettings({ math: 'ample-legacy-v0.2.2' }, 3), llamaSettings({}, 2)]) assert.equal('exact' in settings, false);
  const rate = 8000, notes = [{ start: 0, length: rate, pitch: 57, velocity: 100 }];
  const settings = { unison: 3, echo: 0.3, leveler: 0.5 };
  const exact = await withoutPlatformMaths(() => renderLlama(notes, settings, rate, rate, 1, { gainDb: new Float32Array(rate).fill(-3) }));
  assert.ok(exact.left.some((v) => v !== 0));   // (the take is Float32: the last bits of the doubles rarely show in it)
  const stream = new LlamaStream(rate, 1);
  stream.settings({ unison: 2 });
  stream.noteOn(60, 100, 0);
  const left = new Float32Array(2048), right = new Float32Array(2048);
  await withoutPlatformMaths(() => stream.render(left, right, 2048, 0));
  assert.ok(left.some((v) => v !== 0));
  assert.equal(stream.maths, EXACT);
  stream.settings({ exact: false });   // a leftover key of older settings changes nothing
  assert.equal(stream.maths, EXACT);
});

test('the ring mod, the guitar, the denoise and the spectral autotune call no platform function under exact', async () => {
  const rate = 8000, audio = { sampleRate: rate, channels: [tone(rate, rate, 220)] };
  const ring = await withoutPlatformMaths(() => ringmodAudio(audio, { frequency: '100.3', wobble_rate: '3', wobble_depth: '40', math: 'exact' }, 120, 1));
  assert.ok(ring.channels[0].some((v) => v !== 0));
  const job = guitarJob({ voicing: 'power', stagger: '10', strum: 'D', steps: '1', gain: '-3.5' });
  const recording = tone(16000, 8000, 130.8);
  const guitar = (math) => renderGuitarFrames({ samples: [{ pitch: 48, sourceRate: 8000, samples: recording.slice().buffer }],
    notes: [{ bar: 1, beat: 0, beats: 4, pitch: 61 }], params: { ...job.params, math }, sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000,
    strums: job.strums, activeBars: [1], songBars: 1, stepsPerBar: 1, beatsPerBar: 4 });
  const guitarExact = await withoutPlatformMaths(() => guitar('exact'));
  assert.ok(guitarExact.some((v) => v !== 0));
  for (const noise of ['start', 'auto']) {
    const params = { noise, learn_from: '0', learn: '.2', reduction: '12', sensitivity: '50' };
    const exact = await withoutPlatformMaths(() => processDenoiseChannel(audio.channels[0], rate, params, EXACT));
    const legacy = processDenoiseChannel(audio.channels[0], rate, params, PLATFORM);
    assert.equal(exact.length, legacy.length, noise);
    assert.ok(exact.some((v) => v !== 0), noise);
  }
  const bent = await withoutPlatformMaths(() => bendChannels(audio.channels, rate, () => 2, true, sampleMath(true)));
  assert.ok(bent[0].some((v) => v !== 0));
});

// every voice of a corpus or of the vectors under exact: the songs of the vectors are ample 1 (the legacy reading), so they are played as ample 3 here
const asExact = (song) => song.replace(/ample 1\b/, 'ample 3');
const energy = (...channels) => channels.reduce((sum, c) => sum + c.reduce((s, x) => s + x * x, 0), 0);
const differs = (a, b) => a.length !== b.length || a.some((x, i) => x !== b[i]);

test('the synth 2.0 voice (oscillators, wavetables, FM, envelopes, LFOs, matrix, shaper) calls no platform function under exact', async () => {
  const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/voice-synth/cases.json', import.meta.url), 'utf8'));
  const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
  const render = (c, maths) => {
    const { patch } = readSynthPatch('synth', readSectionText(c.text, readSection, sectionStart).sections, template.sections, corpus.rate, -6, true, maths);
    const side = c.sidechain ? Float64Array.from({ length: corpus.frames }, (_, i) => (i > 2000 && i < 5000 ? ((i * 37) % 200 - 100) / 125 : 0)) : null;
    return renderSynth(patch, c.notes, corpus.frames, corpus.rate, 7n, { bpm: 120, beatsPerBar: 4, songStart: c.songStart, sidechain: side,
      cc: readCcLanes(c.controls ?? [], 1, 16000, corpus.rate, corpus.frames) });
  };
  let moved = 0;
  for (const c of corpus.cases) {
    const exact = await withoutPlatformMaths(() => render(c, EXACT)), legacy = render(c, PLATFORM);
    assert.ok(energy(exact.left, exact.right) > 0, c.id);
    if (differs(exact.left, legacy.left) || differs(exact.right, legacy.right)) moved++;
  }
  assert.ok(moved > corpus.cases.length / 2, `${moved} of ${corpus.cases.length} voices move under exact`);   // the doubles of the two maths differ in the last bits
  // the vectors: the wavetable and sample files, the FM operators, the nectar qualities and the plain synth, as the song renders them
  const vectors = Object.entries(loadVectors().cases).filter(([type]) => type.startsWith('synth~'));
  assert.equal(vectors.length, 49);   // 49 with new-note cut, off and fade and a tuning file: they run here too, under exact
  for (const [type, entry] of vectors) {
    const out = await withoutPlatformMaths(() => PARITY_REFERENCES.synth(null, { ...entry.params, song: asExact(entry.params.song) }, entry.tempo, 1, { specs: sectionSpecs('synth') }));
    if (type === 'synth~one-off') assert.equal(energy(...out.channels), 0, type);   // enabled off: silence
    else assert.ok(energy(...out.channels) > 0, type);
  }
});

test('the sampler 2.0 voice (its filters, SFZ regions, matrix, shaper and gains) calls no platform function under exact', async () => {
  const vectors = Object.entries(loadVectors().cases).filter(([type]) => type.startsWith('sampler~'));
  // 44 with sampler~bend (#2789), 51 with two sustain loops, new-note, duplicate and a tuning file: each runs here under exact
  assert.equal(vectors.length, 51);
  for (const [type, entry] of vectors) {
    const out = await withoutPlatformMaths(() => PARITY_REFERENCES.sampler(null, { ...entry.params, song: asExact(entry.params.song) }, entry.tempo, 1, { specs: sectionSpecs('sampler') }));
    assert.ok(energy(...out.channels) > 0, type);
  }
  const table = JSON.parse(readFileSync(new URL('../../../spec-tests/sfz-voice/cases.json', import.meta.url), 'utf8'));
  const voices = await withoutPlatformMaths(() => table.cases.map((c) => sfzVoice(new Map(Object.entries(c.opcodes).map(([k, v]) => [k, String(v)])), [], null, EXACT)));
  assert.equal(voices.filter(Boolean).length, table.cases.filter((c) => c.expect !== null).length);
});

test('a drum voice, the felt piano and the pitched samples call no platform function under exact', async () => {
  for (const [name, preset] of Object.entries(DRUM_VOICE_PRESETS)) {
    const exact = await withoutPlatformMaths(() => renderDrumVoice(preset, 127, 44100, 7n, EXACT));
    assert.ok(energy(exact) > 0, name);
  }
  const notes = Array.from({ length: 24 }, (_, k) => ({ bar: 1 + (k >> 3), beat: (k % 8) / 2, beats: 0.5 + (k % 5) / 3, pitch: 30 + k * 3, velocity: 60 + k }));
  const piano = await withoutPlatformMaths(() => renderPianoNotes(notes, 44100, 1, 3, 88200, EXACT));
  assert.ok(differs(piano, renderPianoNotes(notes, 44100, 1, 3, 88200, PLATFORM)));
  const message = { notes, sampleRate: 44100, firstBar: 1, bars: 3, samplesPerBar: 88200 };
  posted.length = 0;
  await withoutPlatformMaths(() => pianoWorker({ data: { ...message, exact: true } }));
  assert.ok(!differs(new Float32Array(posted[0].channel), piano));
  const sample = Float32Array.from({ length: 6000 }, (_, i) => ((i * 31) % 100 - 50) / 100);
  const pitched = { samples: [{ pitch: 48, sourceRate: 22050, data: null }], notes, mode: 'piano', gainDb: '-4.5', sampleRate: 44100, firstBar: 1, bars: 3, samplesPerBar: 88200 };
  for (const mode of ['piano', 'bass']) {
    posted.length = 0;
    await withoutPlatformMaths(() => pitchedWorker({ data: { ...pitched, mode, samples: [{ ...pitched.samples[0], data: sample.slice().buffer }], exact: true } }));
    assert.equal(posted[0].error, undefined, mode);
    assert.ok(energy(new Float32Array(posted[0].channel)) > 0, mode);
  }
});

test('a voice twin refuses to play without the block\'s maths (#2707): a patch, a render and a message name it', () => {
  const template = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8'));
  const { patch } = readSynthPatch('synth', readSectionText('osc 1 { wave saw }', readSection, sectionStart).sections, template.sections, 8000, -6, false);
  assert.equal(patch.maths, undefined);   // a reader of names and costs leaves it out
  assert.throws(() => renderSynth(patch, [{ start: 0, held: 100, pitch: 60, velocity: 100 }], 400, 8000, 1n), /the maths of the block is required/);
  assert.throws(() => renderSampler({ params: {}, patch: null, notes: [], files: {}, rate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000, beatsPerBar: 4 }),
    /the maths of the block is required/);
  assert.throws(() => renderDrumVoice(DRUM_VOICE_PRESETS['808-kick'], 127, 8000, 1n), /the maths of the block is required/);
  assert.throws(() => messageMath(undefined), /exact true or false is required/);
  assert.throws(() => messageMath('true'), /exact true or false is required/);
  assert.equal(messageMath(true), EXACT);
  assert.equal(messageMath(false), PLATFORM);
  posted.length = 0;
  pianoWorker({ data: { notes: [], sampleRate: 8000, firstBar: 1, bars: 1, samplesPerBar: 8000 } });
  assert.match(posted[0].error, /exact true or false is required/);
});

// FixedAudio.GainFromCentiDb of every input and FixedAudio.Increment of every note at 44.1 kHz, one line each; FixedGainTableTests pins the same hash in C#
const FIXED_TABLES = '47c8952fe51a0aed935e8ebcabc01c17ced4683170dfc534ea40420c51abdd9c';

test('the Q15 gains of hundredths of a decibel and the phase steps are FixedAudio\'s decimal sums, made with no platform function (#2515)', async () => {
  // a copy of its own (a new module instance), so its tables are made inside the window too
  const fixed = await withoutPlatformMaths(async () => {
    const m = await import(`../fixed-math.mjs?fresh=${Date.now()}`);
    let text = '';
    for (let c = -6000; c <= 4800; c++) text += `gain ${c} ${m.gainFromCentiDb(c)}\n`;
    for (let n = 0; n < 128; n++) text += `step ${n} ${m.phaseIncrement(n, 44100)}\n`;
    return { m, text };
  });
  assert.equal(createHash('sha256').update(fixed.text).digest('hex'), FIXED_TABLES);
  assert.equal(fixed.m.gainFromCentiDb(-600), 16423);   // BusGainCurveTests
  assert.equal(fixed.m.gainFromCentiDb(-99999), fixed.m.gainFromCentiDb(-6000));
  assert.equal(fixed.m.gainFromCentiDb(99999), fixed.m.gainFromCentiDb(4800));
  assert.throws(() => fixed.m.gainFromCentiDb(-350.5), /whole hundredths/);   // FixedAudio takes an int: a fraction is a caller's mistake, not a gain
});

test('the cores of both maths give the bits of their plain functions, on the register (#2744)', () => {
  assert.deepEqual(Object.keys(EXACT.cores).sort(), ['cbrt', 'cos', 'exp', 'exp2', 'sin', 'tanh']);
  assert.deepEqual(Object.keys(PLATFORM.cores).sort(), Object.keys(EXACT.cores).sort());
  const xs = [0, -0, 5e-324, -1e-310, 1e300, Infinity, -Infinity, NaN];
  for (let i = 0; i < 4000; i++) xs.push((i - 2000) / 97.3, (i - 2000) * 1e-9, (i - 2000) * 1234.5);
  for (const M of [EXACT, PLATFORM]) {
    for (const name of Object.keys(M.cores)) {
      // the angles stay where engine-math takes them (it refuses beyond 1e6 and NaN; the platform's take anything)
      const usable = name === 'sin' || name === 'cos' ? xs.filter((x) => Number.isFinite(x) && Math.abs(x) <= 1e6) : xs;
      const differ = usable.filter((x) => { REGISTER[0] = x; M.cores[name](); return !Object.is(REGISTER[0], M[name](x)); });
      assert.deepEqual(differ, [], `${M.exact ? 'exact' : 'platform'} ${name}`);
    }
  }
  // both maths share one function per core and choose by a flag (#2774): the values above only tell the maths apart where they differ, so there must be such
  // values for every core
  for (const name of Object.keys(EXACT.cores)) {
    assert.equal(EXACT.cores[name], PLATFORM.cores[name], `${name}: one function for both maths`);
    const apart = xs.filter((x) => Number.isFinite(x) && Math.abs(x) <= 1e6 && !Object.is(EXACT[name](x), PLATFORM[name](x)));
    assert.ok(apart.length > 100, `${name}: ${apart.length} of the values tell the two maths apart`);
  }
});
