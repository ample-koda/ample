// The browser twin of the macro block (Plaits): the shared corpus of MacroCorpusTests.cs bit for bit, the voice cases of PlaitsVoiceTests.cs, and
// the options, the user data and the resampler against numbers worked out by hand.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { corpus, renderCase, textOf } from './macro-corpus.mjs';
import { knobsOf, DEFAULT_KNOBS, loudness, cvAt, gainFactor, toInt16, checkUserData, asStored, userDataSlots, renderModule } from '../macro-core.mjs';
import { resample, sourceLength } from '../mutable-resampler.mjs';
import { exp10, sin, cos } from '../deterministic-math.mjs';
import { PITCH_RATIO_HIGH, PITCH_RATIO_LOW } from '../macro-pitch-tables.mjs';
import { Voice, makePatch, makeModulations } from '../macro-voice.mjs';
import { StmRandom, f } from '../macro-stmlib.mjs';
import { loadNodeTables } from '../macro-tables.mjs';
import { sameSamples } from './sample-compare.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));

test('every case of the shared corpus gives the hash of the C# renderer', async () => {
  const cases = corpus().cases;
  assert.ok(cases.length >= 60);
  for (const c of cases) {
    const { hash } = await renderCase(c);
    assert.equal('0x' + hash.toString(16).padStart(8, '0'), c.hash, c.name);
  }
});

// the cases of PlaitsVoiceTests.cs: the voice alone, block by block, as PlaitsReference.cs drives it (the hashes there come from the C++ module)
test('every voice case of PlaitsVoiceTests gives the hash of the C++ module', async () => {
  await loadNodeTables();
  const source = readFileSync(root + 'tests/Ample.Audio.Tests/Mutable/PlaitsVoiceTests.cs', 'utf8');
  const cases = [...source.matchAll(/InlineData\("([^"]+)",\s*(\d+)u\)/g)];
  assert.ok(cases.length >= 120, `${cases.length} cases`);
  for (const [, args, expected] of cases) {
    const [engine, note, harmonics, timbre, morph, decay, colour, fm, timbreAmt, morphAmt, level, blocks, gate] = args.split(/\s+/).map(Number);
    const voice = new Voice(new StmRandom());
    const patch = makePatch({ engine, note: f(note), harmonics: f(harmonics), timbre: f(timbre), morph: f(morph), decay: f(decay), lpgColour: f(colour),
      frequencyModulationAmount: f(fm), timbreModulationAmount: f(timbreAmt), morphModulationAmount: f(morphAmt) });
    const m = makeModulations({ triggerPatched: gate >= 0, levelPatched: level >= 0 });
    const out = new Int16Array(12), aux = new Int16Array(12);
    let h = 2166136261;
    for (let b = 0; b < blocks; b++) {
      m.trigger = gate >= 0 && b < gate ? 1 : 0;
      m.level = level >= 0 && (gate < 0 || (b >= 5 && b < gate + 5)) ? f(level) : 0;
      voice.render(patch, m, out, aux);
      for (let i = 0; i < 12; i++) for (const s of [out[i], aux[i]]) h = Math.imul((h ^ (s & 0xffff)) >>> 0, 16777619) >>> 0;
    }
    assert.equal(h, Number(expected), `${args}`);
  }
});

test('writing every default equals writing nothing, in the knobs', () => {
  const nothing = knobsOf(textOf({}));
  assert.deepEqual(nothing, { ...DEFAULT_KNOBS });
  const template = JSON.parse(readFileSync(root + 'spec/templates/macro.json', 'utf8'));
  const all = Object.fromEntries(template.parameters.map((p) => [p.name, String(p.default ?? '')]));
  assert.deepEqual(knobsOf(textOf(all)), nothing);
});

test('each option is read as the C# reads it (numbers worked out by hand)', () => {
  const k = knobsOf(textOf({ engine: 'hi-hat', harmonics: '25 %', timbre: '"80 %"', 'pitch-env': '-40 %', voices: '20', octave: '-12', tune: '37 cents',
    velocity: '0 %', mode: 'drone', output: 'stereo', 'chord-set': 'extended', decay: '150 %', colour: 'x' }));
  assert.equal(k.engine, 23);
  assert.equal(k.harmonics, Math.fround(0.25));
  assert.equal(k.timbre, Math.fround(0.8));
  assert.equal(k.pitchEnv, Math.fround(-0.4));
  assert.equal(k.voices, 8);          // clamped to 8 voices
  assert.equal(k.octave, -9);         // clamped to -9
  assert.equal(k.tune, 37);
  assert.equal(k.velocity, 0);
  assert.equal(k.mode, 'drone');
  assert.equal(k.output, 'stereo');
  assert.equal(k.extendedChords, true);
  assert.equal(k.decay, 1);           // 150 % clamped to 1
  assert.equal(k.colour, 0.5);        // not a number: the fallback
  assert.equal(knobsOf(textOf({ engine: 'nope' })).engine, 8);
  assert.equal(knobsOf(textOf({ tune: '0x10' })).tune, 0);   // not a decimal number
});

test('loudness, the CV mean and the gain are the numbers worked out by hand', () => {
  // 1 - 0.5 + 0.5 x 64 / 127 = 0.751968...
  assert.ok(Math.abs(loudness(64, f(0.5)) - 0.7519685) < 1e-7);
  assert.equal(loudness(127, f(0.3)), 1);
  assert.equal(loudness(0, 1), Math.fround(1 / 127));   // velocity clamped to 1
  // (2 + 3) / 2 x 0.5
  assert.equal(cvAt(Float32Array.from([1, 2, 3, 4]), 1, 2, 0.5), 1.25);
  assert.equal(cvAt(Float32Array.from([1, 2]), 5, 12, 1), 0);
  assert.equal(cvAt(null, 0, 12, 1), 0);
  // 10^(-6/20) x 32768 = 0.5011872 x 32768 = 16422.90...
  assert.ok(Math.abs(gainFactor('-6 dB') - 16422.903) < 1e-2);
  assert.equal(gainFactor(''), 32768);
  assert.equal(gainFactor('-100 dB'), exp10(-36 / 20) * 32768);   // clamped to -36 dB
  assert.deepEqual([...toInt16(Float32Array.from([2.5, -2.5, 1e9, -1e9, 0.49]), 1)], [3, -3, 32767, -32768, 0]);
});

test('the deterministic math gives exact powers of ten and the known sines', () => {
  assert.equal(exp10(2), 100);
  assert.equal(exp10(-1), 0.1);
  assert.equal(exp10(0), 1);
  assert.equal(sin(0), 0);
  assert.equal(cos(0), 1);
  assert.equal(sin(Math.PI / 6), 0.49999999999999994);   // the double nearest to pi/6 is a little below it
});

test('the pitch tables are the decimal text of Units.cs rounded to float', () => {
  const source = readFileSync(root + 'src/Ample.Audio/Mutable/Stmlib/Units.cs', 'utf8');
  const tableOf = (name) => {
    const start = source.indexOf(`${name} = StmDsp.ToFloats(`), open = source.indexOf('[', start), close = source.indexOf(']', open);
    return Float32Array.from(source.slice(open + 1, close).split(',').map((s) => s.trim()).filter(Boolean).map(Number));
  };
  assert.deepEqual(PITCH_RATIO_HIGH, tableOf('PitchRatioHigh'));
  assert.deepEqual(PITCH_RATIO_LOW, tableOf('PitchRatioLow'));
  assert.equal(PITCH_RATIO_HIGH.length, 257);
});

test('the resampler copies at the same rate and keeps the look-ahead', () => {
  assert.equal(sourceLength(44100, 48000, 44100), 48018);   // 48000 + 16 + 2
  const input = Float32Array.from({ length: 100 }, (_, i) => i / 100), out = new Float32Array(120);
  resample(input, 44100, out, 44100);
  sameSamples([...out.subarray(0, 100)], [...input]);
  assert.equal(out[110], 0);
  // a DC input stays DC inside (the kernel taps sum to 1)
  const dc = new Float32Array(4800).fill(0.5), down = new Float32Array(4410);
  resample(dc, 48000, down, 44100);
  assert.ok(Math.abs(down[2000] - 0.5) < 1e-6);
});

test('user data: the exact size, the .syx header and checksum, the wave numbers, and the slot mark', () => {
  const page = new Uint8Array(4096);
  assert.throws(() => checkUserData('fx', 'terrain', 'a.bin', 'terrain', new Uint8Array(4095)), /4095 bytes; a terrain is 4096 bytes/);
  const bad = Uint8Array.from(page); bad[10] = 207;
  assert.throws(() => checkUserData('fx', 'wavetable-bank', 'w.bin', 'wavetable-bank', bad), /wave number 207 at byte 10 is above 206/);
  const syx = new Uint8Array(4104); syx.set([0xF0, 0x43, 0x00, 0x09, 0x20, 0x00]); syx[4103] = 0xF7; syx[6] = 5;
  assert.throws(() => checkUserData('fx', 'six-op-bank', 'b.syx', 'six-op-bank', syx), /checksum/);
  syx[4102] = (-5) & 0x7F;
  assert.equal(checkUserData('fx', 'six-op-bank', 'b.syx', 'six-op-bank', syx)[0], 5);
  syx[1] = 0x44;
  assert.throws(() => checkUserData('fx', 'six-op-bank', 'b.syx', 'six-op-bank', syx), /\.syx header/);
  const stored = asStored(page, 13);
  assert.deepEqual([stored[4094], stored[4095]], [0x55, 0x20 + 13]);
  assert.equal(page[4094], 0);   // the page given is not changed
  const slots = userDataSlots({ engine: 8 }, page, page, page);
  assert.ok(slots(13) && slots(5));
  assert.equal(slots(2), null);   // a six-op bank only goes to the six-op engine that is chosen
  assert.ok(userDataSlots({ engine: 4 }, null, null, page)(4));
});

test('a note sounds at its own time: nothing before the hit, the kick on its sample', () => {
  const k = { ...DEFAULT_KNOBS, engine: 21 };
  const { left } = renderModule(k, [{ start: 4800, held: 4800, pitch: 36, velocity: 127 }], 48000, 0n, 9600);
  // before the hit only the -1 LSB rest level of the 16-bit output stage
  for (let i = 0; i < 4800; i++) assert.ok(Math.abs(left[i]) <= 1 / 32768, `sample ${i}`);
  assert.ok(Math.abs(left[4801]) + Math.abs(left[4802]) + Math.abs(left[4803]) > 0);
});
