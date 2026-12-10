import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { StkRandom, Voicer, frequencyOf } from '../stk/stk-core.mjs';
import { addGroup2 } from '../stk/stk-group2.mjs';

// The JS twin of group 2 against the C++ reference of STK (spec-tests/physical/stk-reference-g2.json: every step-th sample of each case), driven as
// tests/Ample.Audio.Tests/StkCaseRunnerG2.cs drives the C#: the same voices, events (controls, then note-offs, then note-ons) and seed.
const spec = new URL('../../../spec-tests/physical/', import.meta.url);
const reference = new Map(JSON.parse(readFileSync(new URL('stk-reference-g2.json', spec), 'utf8')).cases.map((c) => [c.name, c]));
const models = addGroup2({});
const none = () => '';

function readCases() {
  const cases = [];
  let c = null;
  for (const line of readFileSync(new URL('stk-cases-g2.txt', spec), 'utf8').split(/\r?\n/)) {
    const t = line.trim().split(/\s+/);
    if (t[0] === 'case') c = { name: t[1], voices: 1, seed: 1, notes: [], controls: [] };
    else if (!c || !t[0] || t[0].startsWith('#')) continue;
    else if (t[0] === 'end') { cases.push(c); c = null; }
    else if (t[0] === 'note') c.notes.push({ on: +t[1], off: +t[2], midi: +t[3], velocity: +t[4] });
    else if (t[0] === 'cc') c.controls.push({ at: +t[1], number: +t[2], value: +t[3] });
    else if (t[0] === 'ccramp') {
      const from = +t[1], to = +t[2], step = +t[3], v0 = +t[5], v1 = +t[6];
      for (let x = from; x < to; x += step) c.controls.push({ at: x, number: +t[4], value: v0 + ((v1 - v0) * (x - from) / (to - from)) });
    } else c[t[0]] = Number.isNaN(+t[1]) ? t[1] : +t[1];
  }
  return cases;
}

function render(c) {
  const random = new StkRandom(1);
  const voices = [];
  for (let i = 0; i < c.voices; i++) voices.push(models[c.model].make(none, c.rate, random));
  random.state = c.seed >>> 0;   // srand(seed) after the voices are made, as the harness does
  const voicer = new Voicer(voices, c.rate);
  const events = [];
  let order = 0;
  c.notes.forEach((n, i) => { events.push([n.on, 2, i, order++]); events.push([n.off, 1, i, order++]); });
  c.controls.forEach((x, i) => events.push([x.at, 0, i, order++]));
  events.sort((a, b) => a[0] - b[0] || a[1] - b[1] || a[3] - b[3]);
  const tags = [], out = new Float64Array(c.length);
  let next = 0;
  for (let i = 0; i < c.length; i++) {
    while (next < events.length && events[next][0] === i) {
      const [, kind, index] = events[next++];
      if (kind === 2) { const n = c.notes[index]; tags[index] = voicer.noteOn(n.midi, frequencyOf(n.midi), n.velocity); }
      else if (kind === 1) voicer.noteOff(tags[index], 64.0);
      else for (const v of voices) v.controlChange(c.controls[index].number, c.controls[index].value);
    }
    out[i] = voicer.tick();
  }
  return out;
}

const cases = readCases().filter((c) => models[c.model]);

test('the JS twin of every group 2 model is in the cases', () => {
  assert.deepEqual([...new Set(cases.map((c) => c.model))].sort(), Object.keys(models).sort());
});

for (const c of cases) {
  test(`${c.name} equals STK's C++`, () => {
    const ref = reference.get(c.name), out = render(c);
    assert.equal(out.length, ref.count);
    let max = 0;
    ref.samples.forEach((s, k) => { max = Math.max(max, Math.abs(out[k * ref.step] - s)); });
    assert.ok(max <= 1e-12 * Math.max(1, ref.peak), `${c.name}: max difference ${max}`);
    assert.ok(ref.peak > 0);
  });
}

// an option written in percent is the STK control (0..128) the C# sends; auto and left out send nothing
const options = (o) => (name) => o[name] ?? '';
const run = (voice, n = 4000) => { voice.noteOn(220, 0.8); const a = new Float64Array(n); for (let i = 0; i < n; i++) a[i] = voice.tick(); return a; };
const cases2 = [
  ['modalbar', { hardness: '25%' }, 2, 32], ['modalbar', { position: '75' }, 4, 96], ['modalbar', { stick: '50%' }, 8, 64],
  ['rhodey', { modulation: '25%' }, 2, 32], ['wurley', { crossfade: '75%' }, 4, 96], ['fmvoices', { vowel: '50%' }, 4, 64],
  ['voicform', { noise: '50%' }, 2, 64], ['voicform', { vowel: '40%' }, 4, 51.2], ['resonate', { resonance: '90%' }, 4, 115.2],
  ['bandedwg', { pressure: '50%' }, 2, 64], ['mesh2d', { position: '25%' }, 1, 32],
];
for (const [model, o, number, value] of cases2) {
  test(`${model} ${Object.keys(o)[0]} ${Object.values(o)[0]} is control ${number} = ${value}`, () => {
    const byOption = run(models[model].make(options(o), 48000, new StkRandom(3)));
    const byControl = models[model].make(none, 48000, new StkRandom(3));
    byControl.controlChange(number, value);
    assert.deepEqual(byOption, run(byControl));
    assert.notDeepEqual(byOption, run(models[model].make(options({ [Object.keys(o)[0]]: 'auto' }), 48000, new StkRandom(3))));
  });
}

test('a preset word is the STK preset; an unknown word keeps the default', () => {
  const glass = models.bandedwg.make(options({ preset: 'glass', pressure: '60%' }), 48000), ref = models.bandedwg.make(none, 48000);
  ref.setPreset(2); ref.controlChange(2, 0.6 * 128);
  assert.deepEqual(run(glass), run(ref));
  assert.deepEqual(run(models.modalbar.make(options({ preset: 'nonsense' }), 48000)), run(models.modalbar.make(none, 48000)));
  assert.notDeepEqual(run(models.modalbar.make(options({ preset: 'agogo' }), 48000)), run(models.modalbar.make(none, 48000)));
});

test('bandedwg plucks for velocity and a curve: no bow control', () => {
  for (const p of ['velocity', 'auto(0 50%, 1 80%)', 'ctl:mod']) assert.deepEqual(run(models.bandedwg.make(options({ pressure: p }), 48000)), run(models.bandedwg.make(none, 48000)));
});
