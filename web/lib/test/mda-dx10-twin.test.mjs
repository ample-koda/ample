// The browser twin of the mda-dx10 block (mda-dx10-core.mjs): the float output of the compiled original (spec-tests/mda/dx10-reference.json) bit for
// bit, the 16-bit takes of the C# renderer from option text (spec-tests/mda/dx10-cases.json), a state that does not depend on the buffers, live notes and
// a knob turned while a note sounds. @ample:mda-dx10
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { DX10Engine, knobsOf, knobsOfText, gainFactor, toInt16, renderDX10, PRESETS } from '../mda-dx10-core.mjs';
import { sameSamples } from './sample-compare.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));
const load = (file) => JSON.parse(readFileSync(root + file, 'utf8'));
const template = load('spec/templates/mda-dx10.json');
const DEFAULTS = Object.fromEntries(template.parameters.map((p) => [p.name, String(p.default ?? '')]));
const notesOf = (c) => c.notes.map(([start, held, pitch, velocity]) => ({ start, held, pitch, velocity }));

function fnv(channels, bitsOf) {
  let h = 2166136261;
  for (const ch of channels) for (let i = 0; i < ch.length; i++) h = Math.imul((h ^ bitsOf(ch, i)) >>> 0, 16777619) >>> 0;
  return '0x' + h.toString(16).padStart(8, '0');
}
const floatBits = (() => { const u = new Uint32Array(1), v = new Float32Array(u.buffer); return (ch, i) => { v[0] = ch[i]; return u[0]; }; })();
const shortBits = (ch, i) => ch[i] & 0xffff;

test('the twin plays what the compiled original plays, bit for bit', () => {
  const ref = load('spec-tests/mda/dx10-reference.json');
  assert.ok(ref.cases.length >= 5);
  for (const c of ref.cases) {
    const out = renderDX10(c.params.map(Math.fround), notesOf(c), c.rate, c.length);
    for (let i = 0; i < c.left.length; i++) {
      assert.equal(out[i * c.every], Math.fround(c.left[i]), `${c.name} ${i * c.every}`);
      assert.equal(Math.fround(c.right[i]), Math.fround(c.left[i]), `${c.name}: the original is mono`);
    }
    assert.equal(fnv([out, out], floatBits), c.hash, c.name);
  }
});

const textOf = (written) => (name) => {
  const v = String(written[name] ?? '').trim().replace(/^"+|"+$/g, '');
  return v.length > 0 ? v : DEFAULTS[name] ?? '';
};
const writtenOf = (written) => (name) => {
  const v = String(written[name] ?? '').trim().replace(/^"+|"+$/g, '');
  return v.length > 0 ? v : null;
};

test('every case of the option text gives the take of the C# renderer', () => {
  const { cases } = load('spec-tests/mda/dx10-cases.json');
  assert.ok(cases.length >= 6);
  for (const c of cases) {
    const text = textOf(c.text);
    let samples = new Int16Array(c.length);
    if (text('enabled') !== 'off') samples = toInt16(renderDX10(knobsOfText(text, writtenOf(c.text)), notesOf(c), c.rate, c.length), gainFactor(text('gain')));
    assert.equal(fnv([samples, samples], shortBits), c.hash, c.name);
  }
});

test('the knobs are read as the C# reads them', () => {
  const k = knobsOf('e-bass', (name) => ({ attack: '50 %', octave: '1', tune: '-50 cents', vibrato: 'x', 'lfo-rate': '170' }[name] ?? null));
  assert.equal(k[0], Math.fround(0.5));
  assert.equal(Math.floor(k[11] * 6.9) - 3, 1);           // one octave up, as the original shows it
  assert.equal(k[12], Math.fround(0.25));                  // -50 cents: 0.5 - 50/200
  assert.equal(k[10], PRESETS['e-bass'][10]);             // not a number: the preset's value
  assert.equal(k[15], 1);                                  // clamped to 100 %
  for (const octave of [-3, -2, -1, 0, 1, 2, 3, 9, -9]) {
    const p = knobsOf('harp', (name) => (name === 'octave' ? String(octave) : null))[11];
    assert.equal(Math.floor(p * 6.9) - 3, Math.max(-3, Math.min(3, octave)), String(octave));
  }
  assert.deepEqual(knobsOf('nope', () => null), [...PRESETS['bright-e-piano']]);   // sample-compare-ok: 16 knob values
  assert.equal(Object.keys(PRESETS).length, 32);
  assert.deepEqual(template.parameters.find((p) => p.name === 'preset').options, Object.keys(PRESETS));
});

test('the state does not depend on the buffers, live notes sound, and a knob turns while a note sounds', () => {
  const k = knobsOf('space-pad', () => null);
  const notes = [{ start: 0, held: 9000, pitch: 60, velocity: 100 }, { start: 3000, held: 9000, pitch: 67, velocity: 70 }, { start: 15000, held: 900, pitch: 72, velocity: 90 }];
  const whole = renderDX10(k, notes, 44100, 20000);
  const engine = new DX10Engine(k, notes, 44100, 20000), out = new Float32Array(20000);
  for (let at = 0; at < 20000; at += 129) engine.render(out, Math.min(129, 20000 - at), at);
  sameSamples(out, whole, 'buffers of 129');
  const live = new DX10Engine(k, [], 48000);
  const o = new Float32Array(4800);
  live.render(o, 128);
  assert.ok(o.every((v) => v === 0));
  live.noteOn(64, 100);
  live.render(o, 4800 - 128, 128);
  assert.ok(Math.max(...o.map(Math.abs)) > 0.01);
  const before = new Float32Array(2400), after = new Float32Array(2400);
  const twin = new DX10Engine(k, [], 48000);
  twin.noteOn(64, 100); twin.render(before, 2400);
  live.update(knobsOf('space-pad', (name) => (name === 'waveform' ? '0 %' : null)));
  live.render(after, 2400);
  twin.render(before, 2400);
  assert.notDeepEqual(after, before);   // the new waveform is heard at once
  live.allOff();
  const tail = new Float32Array(96000);
  live.render(tail, 96000);
  assert.ok(Math.max(...tail.subarray(90000).map(Math.abs)) < 1e-3);   // the release ends it
});
