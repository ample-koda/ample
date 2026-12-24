import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { AUTOMATABLE, curveTargets, learnCurveTargets, valueNow, whyNoCurve, sectionCurve } from '../automation-model.mjs';
import { ClipBars } from '../clip-bars.mjs';
import { evenBeats, setBarBeats } from '../meter.mjs';
import { blockSectionsAsRead } from '../synth-editing.mjs';
import { blockLate, blockOrigin, isArranged } from '../range-take.mjs';

const read = (path) => JSON.parse(readFileSync(new URL(`../../../${path}`, import.meta.url), 'utf8'));
const folder = new URL('../../../spec/templates/', import.meta.url);
const templates = readdirSync(folder).filter((f) => f.endsWith('.json')).map((f) => JSON.parse(readFileSync(new URL(f, folder), 'utf8'))).filter((t) => t.id);
const { blocks } = read('spec-tests/nectar/curve-targets.json');

test('what can get a curve comes from the templates, for every block', () => {
  for (const template of templates) {
    const got = curveTargets(template).map((t) => [t.name, t.min, t.max, t.unit, Boolean(t.log), t.reads]);
    assert.deepEqual(got, blocks[template.id] ?? [], template.id);
  }
});
test('the table of the editor knows every one of them after the templates came', () => {
  learnCurveTargets(templates);
  for (const [type, targets] of Object.entries(blocks)) for (const [name] of targets) assert.ok(AUTOMATABLE[type]?.[name], `${type} ${name}`);
  assert.equal(AUTOMATABLE.limiter.lookahead, undefined);
});
test('a value that is read once gets no curve, and says why', () => {
  const master = templates.find((t) => t.id === 'master'), synth = templates.find((t) => t.id === 'synth');
  assert.match(whyNoCurve(master, 'limiter'), /cannot follow a curve/);
  assert.equal(whyNoCurve(synth, 'cutoff'), null);
});
test('a new curve starts at the value that holds, also a default', () => {
  const synth = templates.find((t) => t.id === 'synth'), standard = synth.parameters.find((p) => p.name === 'attack').default;
  assert.equal(valueNow(synth, { attack: '1.5 s' }, 'attack'), 1500);
  assert.equal(valueNow(synth, {}, 'attack'), Number.parseFloat(standard));
  assert.equal(valueNow(synth, { attack: 'auto(1:10, 5:20)' }, 'attack'), null);
});
test('bar 1 of a curve', () => {
  for (const { name, blocks: list, origins } of read('spec-tests/nectar/curve-bars.json').cases) {
    for (const [block, want] of Object.entries(origins)) assert.equal(isArranged(list, block) ? 1 : blockOrigin(list, block), want, `${name}: ${block}`);
  }
});
test('a clip that lies inside its bar is heard later than its own time, and nothing else is', () => {
  for (const { name, blocks: list, late = {} } of read('spec-tests/nectar/curve-bars.json').cases) {
    for (const block of list) assert.equal(blockLate(list, block.name, 4), late[block.name] ?? 0, `${name}: ${block.name}`);
  }
});
test('the options inside a section that follow curves are those of the shared file', () => {
  const shared = read('spec-tests/nectar/section-curves.json'), of = (id) => templates.find((t) => t.id === id);
  for (const { type, option, min, max, unit, log } of shared.options) {
    assert.deepEqual(sectionCurve(type, option), { min, max, unit, ...(log ? { log } : {}), decimals: 2 }, `${type} ${option}`);
    assert.equal(whyNoCurve(of(type), option), null);
  }
  for (const name of shared.never) assert.equal(sectionCurve('synth', name), null, name);
  assert.match(whyNoCurve(of('synth'), 'osc1.level'), /modulation slot/);
  for (const { name, type, option, block, value } of shared.now) {
    const lines = ['composition "t" { ample 4  tempo 120  master-seed 1 }', '', ...block, ''], [path, own] = option.split('.');
    const written = blockSectionsAsRead(lines, 2).find((s) => s.path === path)?.params.find((p) => p.name === own)?.value,
      flat = Object.fromEntries(block.map((l) => /^ {2}(band\d_\w+) (.*)$/.exec(l)).filter(Boolean).map((m) => [m[1], m[2]]));
    assert.equal(valueNow(of(type), { ...flat, ...(written === undefined ? {} : { [option]: written }) }, option), value, name);
  }
});
test('a clip inside its bar is late only in a song whose bars are all as long', () => {
  const project = { beatsPerBar: 4 }, later = { beatsPerBar: 4, timeline: [{ kind: 'meter', bar: 9, top: 3, bottom: 4 }] };
  const blocks = [{ name: 'hit', type: 'import-audio', parameters: [], froms: [] }, { name: 'place', type: 'shift', parameters: [{ name: 'of', value: 'clip' },
    { name: 'beats', value: '2' }], froms: [{ block: 'hit' }] }];
  setBarBeats(4, ClipBars.of(project).even);
  assert.equal(blockLate(blocks, 'hit', evenBeats()), 0.5);
  setBarBeats(4, ClipBars.of(later).even);
  assert.equal(blockLate(blocks, 'hit', evenBeats()), 0);
  setBarBeats(4);
});
