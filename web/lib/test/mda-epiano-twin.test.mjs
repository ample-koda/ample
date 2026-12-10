// The browser twin of the mda-epiano block (mda-epiano-core.mjs): the float output of the compiled original (spec-tests/mda/epiano-reference.json)
// bit for bit, the 16-bit takes of the C# renderer from option text (spec-tests/mda/epiano-cases.json), a state that does not depend on the buffers,
// and live notes. @ample:mda-epiano
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { EPianoEngine, knobsOf, knobsOfText, gainFactor, toInt16, loadNodeWaves, renderEPiano, number, ln, PRESETS } from '../mda-epiano-core.mjs';
import { exp } from '../deterministic-math.mjs';
import { sameChannels } from './sample-compare.mjs';

const root = fileURLToPath(new URL('../../../', import.meta.url));
const load = (file) => JSON.parse(readFileSync(root + file, 'utf8'));
const template = load('spec/templates/mda-epiano.json');
const DEFAULTS = Object.fromEntries(template.parameters.map((p) => [p.name, String(p.default ?? '')]));
const notesOf = (c) => c.notes.map(([start, held, pitch, velocity]) => ({ start, held, pitch, velocity }));

function fnv(channels, bitsOf) {
  let h = 2166136261;
  for (const ch of channels) for (let i = 0; i < ch.length; i++) h = Math.imul((h ^ bitsOf(ch, i)) >>> 0, 16777619) >>> 0;
  return '0x' + h.toString(16).padStart(8, '0');
}
const floatBits = (() => { const u = new Uint32Array(1), v = new Float32Array(u.buffer); return (ch, i) => { v[0] = ch[i]; return u[0]; }; })();
const shortBits = (ch, i) => ch[i] & 0xffff;

test('the twin plays what the compiled original plays, bit for bit', async () => {
  await loadNodeWaves();
  const ref = load('spec-tests/mda/epiano-reference.json');
  assert.ok(ref.cases.length >= 3);
  for (const c of ref.cases) {
    const p = c.params.map(Math.fround);
    const k = { decay: p[0], release: p[1], hardness: p[2], treble: p[3], modulation: p[4], lfoRate: p[5], sensitivity: p[6], width: p[7],
      polyphony: p[8], tune: p[9], detune: p[10], overdrive: p[11], nearest: false };
    const { left, right } = renderEPiano(k, notesOf(c), c.rate, c.length);
    for (let i = 0; i < c.left.length; i++) {
      assert.equal(left[i * c.every], Math.fround(c.left[i]), `${c.name} left ${i * c.every}`);
      assert.equal(right[i * c.every], Math.fround(c.right[i]), `${c.name} right ${i * c.every}`);
    }
    assert.equal(fnv([left, right], floatBits), c.hash, c.name);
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

test('every case of the option text gives the take of the C# renderer', async () => {
  await loadNodeWaves();
  const { cases } = load('spec-tests/mda/epiano-cases.json');
  assert.ok(cases.length >= 6);
  for (const c of cases) {
    const text = textOf(c.text);
    let left = new Int16Array(c.length), right = new Int16Array(c.length);
    if (text('enabled') !== 'off') {
      const out = renderEPiano(knobsOfText(text, writtenOf(c.text)), notesOf(c), c.rate, c.length);
      const gain = gainFactor(text('gain'));
      left = toInt16(out.left, gain); right = toInt16(out.right, gain);
    }
    assert.equal(fnv([left, right], shortBits), c.hash, c.name);
  }
});

test('the knobs are read as the C# reads them', () => {
  const k = knobsOf('bright', (name) => ({ decay: '20 %', tune: '-80 cents', width: '150', polyphony: 'x', 'lfo-rate': '"7"' }[name] ?? null));
  assert.equal(k.decay, Math.fround(0.2));
  assert.equal(k.tune, Math.fround(0));                 // clamped to -50 cents
  assert.equal(k.width, 1);                             // clamped to 100 %
  assert.equal(k.polyphony, PRESETS.bright[8]);         // not a number: the preset's value
  assert.equal(k.hardness, PRESETS.bright[2]);
  assert.equal(knobsOf('nope', () => null).treble, PRESETS.classic[3]);
  assert.equal(number('12.5 dB', 0), 12.5);
  assert.equal(number('1e400', 3), 3);
  assert.equal(gainFactor('99 dB'), gainFactor('24 dB'));
  assert.ok(Math.abs(ln(0.5) - Math.log(0.5)) < 1e-15 && Math.abs(exp(ln(3.7)) - 3.7) < 1e-15);
});

test('the state does not depend on the buffers, and live notes sound', async () => {
  await loadNodeWaves();
  const k = knobsOf('tremolo', () => null);
  const notes = [{ start: 0, held: 9000, pitch: 60, velocity: 100 }, { start: 3000, held: 9000, pitch: 67, velocity: 70 }];
  const whole = renderEPiano(k, notes, 44100, 20000);
  const engine = new EPianoEngine(k, notes, 44100, 20000), left = new Float32Array(20000), right = new Float32Array(20000);
  for (let at = 0; at < 20000; at += 129) engine.render(left, right, Math.min(129, 20000 - at), at);
  sameChannels([left, right], [whole.left, whole.right], 'buffers of 129');
  const live = new EPianoEngine(k, [], 48000);
  const l = new Float32Array(4800), r = new Float32Array(4800);
  live.render(l, r, 128);
  assert.ok(l.every((v) => v === 0));
  live.noteOn(64, 100);
  live.render(l, r, 4800 - 128, 128);
  assert.ok(Math.max(...l.map(Math.abs)) > 0.05);
  live.allOff();
  const tail = new Float32Array(48000);
  live.render(tail, new Float32Array(48000), 48000);
  assert.ok(Math.max(...tail.subarray(40000).map(Math.abs)) < 1e-3);   // the release ends it
});
