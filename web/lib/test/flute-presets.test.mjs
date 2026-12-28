// The flute presets and options of ample 3 in the JS twin: the same samples as the C# (tests/Ample.Engine.Tests/PhysicalFlutePresetPinTests.cs, the
// first 16 hex digits of the SHA-256 of the 16-bit samples, seed 7), and every preset in tune note by note from C4 to C6 (within 10 cents).
import test from 'node:test';
import assert from 'node:assert/strict';
import { sameSamples } from './sample-compare.mjs';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { blockText, withTuning } from '../physical-stream.mjs';
import { playerOf } from '../physical-song.mjs';
import { synthOneVoices } from '../synth-one.mjs';
import { songNotes } from '../dsp-song-render.mjs';
import { FLUTE_PRESETS, addGroup1 } from '../stk/stk-group1.mjs';
import { StkRandom } from '../stk/stk-core.mjs';

const RATE = 44100, BAR = 2 * RATE;
const template = JSON.parse(readFileSync(new URL('../../../spec/templates/physical.json', import.meta.url), 'utf8'));
const defaults = Object.fromEntries(template.parameters.map((p) => [p.name, String(p.default ?? '')]));
const OPTIONS = 'jet 150 %|jet-reflection 30 %|end-reflection 70 %|breath-sustain 60 %|legato on|voices 1|glide 20 ms|breath-attack 30 ms|noise-delay 50 ms|noise-fade 200 ms';
const PINS = {
  'preset velvet|high-notes ample-legacy-v0.3.2': 'da83a17a472f005b', 'preset velvet-pure|high-notes ample-legacy-v0.3.2': '823bdedbed449872',
  'preset crystal': 'd25d86b855ecf4ab', [OPTIONS]: '79c1fb973b119524',
};

// touching notes (bar:beat:beats:pitch:velocity), rendered through the block's player as the build does
function render(lines, pitches, beats = 1) {
  const perBar = 4 / beats, bars = Math.ceil(pitches.length / perBar);
  const text = pitches.map((p, i) => `${Math.floor(i / perBar) + 1}:${(i % perBar) * beats}:${beats}:${p}:96`).join(' ');
  const song = `composition "t" { ample 3  tempo 120  master-seed 7 }\n\nmidi-clip notes at 1 for ${bars + 1} {\n  notes "${text}"\n}\n`;
  const { voices } = synthOneVoices(songNotes(song), { firstBar: 1, barCount: bars + 1, samplesPerBar: BAR, beatsPerBar: 4, rate: RATE });
  const notes = voices.map((n) => ({ start: n.start, held: n.held, pitch: n.pitch + (n.fine / 100.0), velocity: n.velocity }));
  const written = withTuning({ model: 'flute', ...Object.fromEntries(lines.split('|').map((l) => [l.slice(0, l.indexOf(' ')), l.slice(l.indexOf(' ') + 1)])) }, 3);
  const length = (bars + 1) * BAR, pcm = new Int16Array(length);
  const player = playerOf(blockText(written, defaults), notes, { rate: RATE, samplesPerBar: BAR, length, seed: 7n });
  for (let i = 0; i < length; i++) pcm[i] = player.nextSample();
  return pcm;
}

// f0 by the normalized square difference: the first peak over 0.8 of the highest, refined by a parabola
function f0(x, from, to) {
  const W = to - from, nsdf = [];
  for (let L = 0; L <= RATE / 60 && L < W / 2; L++) {
    let ac = 0, e = 0;
    for (let i = 0; i + L < W; i++) { ac += x[from + i] * x[from + i + L]; e += x[from + i] ** 2 + x[from + i + L] ** 2; }
    nsdf.push(2 * ac / (e + 1e-20));
  }
  const min = Math.round(RATE / 3000), peak = (L) => nsdf[L] >= nsdf[L - 1] && nsdf[L] >= nsdf[L + 1];
  let top = 0; for (let L = min; L < nsdf.length - 1; L++) if (peak(L)) top = Math.max(top, nsdf[L]);
  for (let L = min; L < nsdf.length - 1; L++) if (peak(L) && nsdf[L] >= 0.8 * top) return RATE / (L + ((nsdf[L - 1] - nsdf[L + 1]) / (2 * (nsdf[L - 1] - 2 * nsdf[L] + nsdf[L + 1]))));
  return 0;
}

test('the presets and options give the samples of the C# (PhysicalFlutePresetPinTests)', () => {
  const pitches = [60, 64, 67, 72, 76, 79, 84, 72];
  for (const [lines, pin] of Object.entries(PINS)) {
    assert.equal(createHash('sha256').update(Buffer.from(render(lines, pitches).buffer)).digest('hex').slice(0, 16), pin, lines);
  }
});

test('every preset plays each note from C4 to C6 within 10 cents (legato eighth notes at 120)', () => {
  const pitches = []; for (let m = 60; m <= 84; m++) pitches.push(m);
  for (const preset of Object.keys(FLUTE_PRESETS)) {
    const x = Float64Array.from(render(`preset ${preset}`, pitches, 0.5)), step = RATE / 4;
    pitches.forEach((m, i) => {
      // the first note blows from silence and settles in about 0.15 s; the others follow legato
      const hz = f0(x, i * step + Math.round((i === 0 ? 0.15 : 0.06) * RATE), (i + 1) * step - Math.round(0.02 * RATE));
      const cents = 1200 * Math.log2(hz / (440 * 2 ** ((m - 69) / 12)));
      assert.ok(Math.abs(cents) <= 10, `${preset} note ${m}: ${cents.toFixed(1)} cents`);
    });
  }
});

// every option a flute preset sets, written at its STK value, and the setter that gives that value by hand (PhysicalFluteOptionsTests.StkValues)
const STK_VALUES = {
  'jet': ['50 %', (f) => f.controlChange(2, 64)],
  'jet-reflection': ['50 %', (f) => f.setJetReflection(0.5)],
  'end-reflection': ['50 %', (f) => f.setEndReflection(0.5)],
  'breath-sustain': ['80 %', (f) => f.setBreathSustain(0.8)],
  'glide': ['0 ms', (f) => { f.glideSamples = 0; }],
  'breath-attack': ['0 ms', (f) => { f.attackSamples = 0; }],
  'noise-delay': ['0 ms', (f) => { f.noiseDelaySamples = 0; }],
  'noise-fade': ['0 ms', (f) => { f.noiseFadeSamples = 0; }],
  'noise': ['37.5 %', (f) => f.controlChange(4, 48)],
  'vibrato': ['12.5 %', (f) => f.controlChange(1, 16)],
  'vibrato-rate': ['5.925 Hz', (f) => f.setVibratoFrequency(5.925)],
};

const models = {}; addGroup1(models);
function flute(written) {
  return models.flute.make((n) => (n === 'model' ? 'flute' : written[n] ?? ''), RATE, new StkRandom(1));
}

// C5 for half a second, then E5 at the same sample (legato), then a note-off: the C# Melody
function melody(f, set) {
  set?.(f);
  const y = new Float64Array(RATE);
  f.noteOn(523.25, 0.75);
  for (let i = 0; i < RATE; i++) {
    if (i === RATE / 2) { f.noteOff(0.5); f.noteOn(659.26, 0.75); }
    if (i === 3 * RATE / 4) f.noteOff(0.5);
    y[i] = f.tick();
  }
  return y;
}

const same = (a, b) => a.every((v, i) => Object.is(v, b[i]));

test('an option at its STK value overrides a preset, and leaves the flute alone without one', () => {
  for (const [name, [value, set]] of Object.entries(STK_VALUES)) {
    const written = melody(flute({ preset: 'velvet', [name]: value }));
    assert.ok(same(written, melody(flute({ preset: 'velvet' }), set)), `${name} ${value}: not the setter's samples`);
    assert.ok(!same(written, melody(flute({ preset: 'velvet' }))), `${name} ${value}: the preset's samples`);
    assert.ok(same(melody(flute({ [name]: value })), melody(flute({}))), `${name} ${value}: changes the flute without a preset`);
  }
});

test('a velvet flute holds the tone of its high notes from ample 4 on', () => {
  // how much of a held note is its tone: the normalized autocorrelation at one period, in the last half second of a note of two seconds
  const toneOf = (lines, pitch) => {
    const x = render(lines, [pitch], 4), from = Math.round(1.4 * RATE), W = Math.round(0.4 * RATE), L0 = RATE / (440 * 2 ** ((pitch - 69) / 12));
    let best = 0;
    for (let L = Math.floor(L0) - 1; L <= Math.ceil(L0) + 1; L++) {
      let ac = 0, e = 0;
      for (let i = 0; i + L < W; i++) { ac += x[from + i] * x[from + i + L]; e += x[from + i] ** 2 + x[from + i + L] ** 2; }
      best = Math.max(best, 2 * ac / (e + 1e-20));
    }
    return best;
  };
  for (const preset of ['velvet', 'velvet-pure']) {
    for (const pitch of [84, 86, 88]) assert.ok(toneOf(`preset ${preset}`, pitch) > 0.8, `${preset} ${pitch}: ${toneOf(`preset ${preset}`, pitch)}`);
    sameSamples(render(`preset ${preset}`, [72, 79]), render(`preset ${preset}|high-notes ample-legacy-v0.3.2`, [72, 79]), 'up to g5 the two readings are one');
  }
});
