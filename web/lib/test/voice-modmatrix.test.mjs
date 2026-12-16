import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  createModMatrix, createEnvelopeFollower, findModDestination, applyModDestination, modRandom, modKey, modAge, accentValue, modMatrixProblems, MOD_SOURCES,
} from '../voice-modmatrix.mjs';
import { EXACT } from '../sample-math.mjs';   // the engine's maths, as the C# twins play

// The shared corpus of the modulation matrix (plan instrument-depth ID05); tests/Ample.Audio.Tests/VoiceModMatrixTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/voice-modmatrix/cases.json', import.meta.url), 'utf8'));
const near = (a, b, what) => assert.ok(Math.abs(a - b) <= 1e-9, `${what}: ${a} against ${b}`);
const values = (o) => { const v = new Array(MOD_SOURCES.length).fill(0); for (const [k, x] of Object.entries(o)) v[MOD_SOURCES.indexOf(k)] = x; return v; };

test('every slot set, destination, random value, key, age, accent and follower of the corpus gives the same value', () => {
  for (const c of corpus.cases) {
    const m = createModMatrix(c.slots, corpus.rate, EXACT);
    assert.deepEqual(m.destinations, c.destinations, c.id);
    corpus.frames.forEach((f, i) => { m.evaluate(values(f)); c.offsets[i].forEach((o, d) => near(m.offsets[d], o, `${c.id} frame ${i} destination ${d}`)); });
  }
  for (const d of corpus.destinations) near(applyModDestination(findModDestination(d.path, corpus.counts), d.base, d.offset, EXACT), d.value, `${d.path} ${d.offset}`);
  for (const p of corpus.missing) assert.equal(findModDestination(p, corpus.counts), null, `"${p}" is not a destination`);
  for (const r of corpus.randoms) near(modRandom(r.seed, r.note), r.value, `random ${r.seed} ${r.note}`);
  for (const k of corpus.keys) near(modKey(k.note), k.value, `key ${k.note}`);
  for (const a of corpus.ages) near(modAge(a.seconds), a.value, `age ${a.seconds}`);
  for (const a of corpus.accent) near(accentValue({ threshold: a.threshold, amount: a.amount }, a.velocity), a.value, `accent ${a.velocity}`);
  const f = createEnvelopeFollower(corpus.follower.attackMs, corpus.follower.releaseMs, corpus.rate, EXACT);
  corpus.follower.input.forEach((x, i) => near(f.process(x), corpus.follower.values[i], `follower ${i}`));
});

test('the sources are the eight envelopes, LFOs and macros, the fixed ones and the 128 controllers', () => {
  assert.equal(MOD_SOURCES.length, 24 + 15 + 128 + 1);   // timbre comes last
  const names = ['env8', 'lfo8', 'macro8', 'velocity', 'release-velocity', 'key', 'aftertouch', 'poly-aftertouch', 'modwheel', 'pitchbend'];
  names.push('x', 'y', 'pressure', 'age', 'random', 'follow', 'constant', 'accent', 'cc0', 'cc127', 'timbre');
  for (const n of names) assert.ok(MOD_SOURCES.includes(n), n);
  assert.ok(!MOD_SOURCES.includes('env9') && !MOD_SOURCES.includes('cc128'));
});

test('slots add up, an amount is bipolar, via scales it and a curve is symmetric', () => {
  const m = createModMatrix([{ source: 'env1', destination: 'osc1.pitch', amount: 0.5 }, { source: 'env2', destination: 'osc1.pitch', amount: -0.5, curve: 'exponential' }], 1000, EXACT);
  m.evaluate(values({ env1: 1, env2: 0.5 }));
  near(m.offsetOf('osc1.pitch'), 0.5 + 0.5 * -0.25 * -1 * -1, 'sum');
  near(m.offsetOf('nothing'), 0, 'unused');
  const v = createModMatrix([{ source: 'pitchbend', destination: 'amp.pitch', amount: 1, curve: 's-curve', via: 'modwheel' }], 1000, EXACT);
  v.evaluate(values({ pitchbend: -0.5, modwheel: 0.5 }));
  near(v.offsetOf('amp.pitch'), -(0.25 * 2.0) * 0.5, 's-curve of -0.5 times the wheel');
});

test('smoothing follows slowly and starts again at a note', () => {
  const m = createModMatrix([{ source: 'constant', destination: 'amp.level', amount: 1, smoothMs: 10 }], 1000, EXACT);
  m.evaluate(values({ constant: 1 }));
  const first = m.offsetOf('amp.level');
  assert.ok(first > 0 && first < 0.2);
  for (let i = 0; i < 100; i++) m.evaluate(values({ constant: 1 }));
  assert.ok(m.offsetOf('amp.level') > 0.99);
  m.reset(); m.evaluate(values({ constant: 1 }));
  near(m.offsetOf('amp.level'), first, 'reset');
});

test('a source, via, curve, destination, amount or smoothing that does not exist is a problem, and so is a matrix over the limit', () => {
  const counts = { oscillators: 2, filters: 1, envelopes: 2, lfos: 1 };
  const bad = [{ source: 'env9', destination: 'filter1.cutoff' }, { source: 'env1', destination: 'filter2.cutoff' }, { source: 'env1', destination: 'filter1.cutoff', via: 'x9' },
    { source: 'env1', destination: 'filter1.cutoff', curve: 'wavy' }, { source: 'env1', destination: 'filter1.cutoff', amount: 2 }, { source: 'env1', destination: 'filter1.cutoff', smoothMs: -1 }];
  for (const s of bad) assert.equal(modMatrixProblems([s], counts).length, 1, JSON.stringify(s));
  assert.deepEqual(modMatrixProblems([{ source: 'env1', destination: 'osc2.unison.detune' }], counts), []);
  const many = Array.from({ length: 33 }, () => ({ source: 'env1', destination: 'amp.level' }));
  assert.match(modMatrixProblems(many, counts)[0], /33 mod-slots, the project allows 32/);
  assert.throws(() => createModMatrix([{ source: 'nope', destination: 'amp.level' }], 1000, EXACT), /not a modulation source/);
});

test('accent is the amount from the threshold up', () => {
  assert.equal(accentValue({ threshold: 100, amount: 0.7 }, 99), 0);
  assert.equal(accentValue({ threshold: 100, amount: 0.7 }, 100), 0.7);
  assert.equal(accentValue(undefined, 127), 0);
});

test('ID07: timbre is the last source, so no older source changes its place', () => {
  assert.equal(MOD_SOURCES.at(-1), 'timbre');
  assert.equal(MOD_SOURCES.indexOf('age'), 24 + 10);
  assert.equal(MOD_SOURCES.indexOf('cc0'), 24 + 15);
});
