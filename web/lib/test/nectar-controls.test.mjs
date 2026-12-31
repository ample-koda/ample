import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { GROUPS, LEFT_OUT, QUICK, effectGroups, fitsStrip } from '../effect-list.mjs';
import { SOUNDS, controlGroups, nextSound, soundOf } from '../instrument-panel.mjs';
import { sectionDiffers, sectionsQuestion } from '../synth-sections.mjs';
import { copiedValue, pasteable } from '../control-values.mjs';
import { editorOf } from '../block-editor.mjs';

const read = (path) => JSON.parse(readFileSync(new URL(`../../../${path}`, import.meta.url), 'utf8'));
const folder = new URL('../../../spec/templates/', import.meta.url);
const templates = Object.fromEntries(readdirSync(folder).filter((f) => f.endsWith('.json')).map((f) => JSON.parse(readFileSync(new URL(f, folder), 'utf8'))).filter((t) => t.id).map((t) => [t.id, t]));

test('the groups are those of the shared file', () => {
  const shared = read('spec-tests/nectar/effects.json');
  assert.deepEqual(QUICK.map(([id]) => id), shared.quick);
  assert.deepEqual(GROUPS.map(([name, types]) => ({ name, types })), shared.groups);
  assert.deepEqual({ ...LEFT_OUT }, shared.leftOut);
});
test('every type in a group is a block, and every block that fits is offered once outside the favourites', () => {
  for (const [group, types] of GROUPS) for (const id of types) assert.ok(templates[id], `${id} of ${group}`);
  const offered = effectGroups(templates).filter((g) => g.group !== 'Favourites').flatMap((g) => g.effects.map((e) => e.id));
  assert.equal(new Set(offered).size, offered.length);
  assert.deepEqual([...offered].sort(), Object.values(templates).filter(fitsStrip).map((t) => t.id).sort());
});
test('the search takes every word, and the stars come first', () => {
  assert.deepEqual([...new Set(effectGroups(templates, { query: 'compr' }).flatMap((g) => g.effects.map((e) => e.id)))], ['compressor']);
  assert.equal(effectGroups(templates, { favourites: ['tape'] })[0].effects[0].id, 'tape');
  assert.equal(effectGroups(templates, { query: 'no such effect' }).length, 0);
});
test('the sounds are those of the shared file, and each is valid for the synth', () => {
  const shared = read('spec-tests/nectar/instrument-panel.json'), specs = new Map(templates.synth.parameters.map((p) => [p.name, p]));
  assert.deepEqual(SOUNDS.synth.map((s) => ({ name: s.name, values: { ...s.values } })), shared.synth);
  for (const { name, values } of SOUNDS.synth) {
    assert.equal(soundOf(SOUNDS.synth, values), name);
    for (const [param, value] of Object.entries(values)) {
      const spec = specs.get(param), number = Number.parseFloat(value);
      if (spec.options) assert.ok(spec.options.includes(value), `${name} ${param}`); else assert.ok(number >= spec.min && number <= spec.max, `${name} ${param} ${value}`);
    }
  }
  assert.equal(nextSound(SOUNDS.synth, SOUNDS.synth.at(-1).name, 1), SOUNDS.synth[0]);
  assert.equal(nextSound(SOUNDS.synth, null, -1), SOUNDS.synth.at(-1));
});
test('the controls of the synth stand in groups; a template without groups stays as it was', () => {
  const groups = controlGroups(templates.synth.parameters, { math: 'exact' });
  assert.deepEqual(groups.map((g) => g.group), ['sound', 'envelope', 'advanced']);
  assert.deepEqual(groups[1].definitions.map((d) => d.name), ['attack', 'decay', 'sustain', 'release']);
  assert.deepEqual(groups[2].written, ['math']);
  assert.equal(controlGroups([{ name: 'mix' }]), null);
});
test('a copied value fits a control with the same unit only', () => {
  assert.equal(copiedValue({ value: -6.00001, unit: 'dB' }), '-6 dB');
  assert.ok(pasteable({ value: 1, unit: 'dB' }, 'dB'));
  assert.ok(!pasteable({ value: 40, unit: '%' }, 'Hz'));
  assert.ok(!pasteable(null, ''));
});
test('every block has an editor', () => {
  for (const t of Object.values(templates)) assert.ok(['rack', 'tracker', 'roll', 'melody', 'steps', 'lyrics', 'mixer', 'window', 'properties'].includes(editorOf({ tpl: t.id, params: {} }, t)), t.id);
  assert.equal(editorOf({ tpl: 'midi-clip', params: { melody: '"0"' } }, templates['midi-clip']), 'melody');
});
test('before a synth gets sections the question says what will not sound the same, in the words of the Studio', () => {
  assert.equal(sectionsQuestion('lead', { wave: 'saw' }).length, 1);
  assert.match(sectionsQuestion('lead', {})[0], /^lead becomes a synth with sections.*can change a little.*Undo/);
  const rule = readFileSync(new URL('../../../src/Ample.Language/SongEdits/SynthSectionEdits.cs', import.meta.url), 'utf8');
  assert.ok(rule.includes(sectionsQuestion('X', {})[0].slice(1)));
  const said = sectionDiffers({ wave: 'noise', attack: 'auto(1:5, 2:50)', gain: '"auto(1:-6, 2:0)"' });
  assert.equal(said.length, 3);
  assert.ok(rule.includes(said[0]) && rule.includes(said[2]));
  assert.equal(said[1], 'attack follows a curve: it keeps the first value of it.');
  assert.equal(sectionDiffers({ cutoff: 'auto(1:200, 5:4000)' }).length, 0);   // the filter of the sections follows the same curve
});
test('a sampler without sections has its file first, then its envelope', () => {
  const groups = controlGroups(templates.sampler.parameters, {});
  assert.deepEqual(groups.map((g) => g.group), ['sound', 'envelope', 'advanced']);
  assert.deepEqual(groups[0].definitions.map((d) => d.name), ['file', 'root', 'mode', 'gain']);
  assert.deepEqual(groups[1].definitions.map((d) => d.name), ['release']);
});
test('a setting that only keeps the sound of an older version stands under advanced, never between the knobs of the sound', () => {
  // every block at once: one parameter with a group turns the groups on for its whole block (controlGroups), so its other words need one too, or none of them has one
  const wrong = [];
  for (const [type, template] of Object.entries(templates)) {
    const groups = controlGroups(template.parameters ?? [], {});
    for (const { group, definitions } of groups ?? []) {
      const old = definitions.filter((d) => d.options?.some((o) => String(o).startsWith('ample-legacy')));
      if (group !== 'advanced') wrong.push(...old.map((d) => `${type} ${d.name}`));
    }
  }
  assert.deepEqual(wrong, []);
});
test('a word that keeps the sound of an older version never changes the controls of its block, and one of ample 4 is in no new block', () => {
  // gap-notes had a group in 23 blocks without groups: their controls went into groups, with the other old words between the knobs of the sound
  const isOld = (p) => p.options?.some((o) => String(o).startsWith('ample-legacy'));
  const turned = Object.entries(templates).filter(([, { parameters = [] }]) => !controlGroups(parameters.filter((p) => !isOld(p))) && controlGroups(parameters)).map(([type]) => type);
  assert.deepEqual(turned, [], 'only an old word has a "group" here: leave it out');
  // the words of ample 2 and 3 that a new block writes; a later word does not join this list, its option has "unwritten": true
  const WRITTEN = new Set(['crop', 'math', 'ties', 'tuning', 'meter', 'feel', 'oversample', 'limit', 'chord-symbols', 'melody-lengths', 'level-decimals', 'level-curves']);
  const wrong = Object.entries(templates).flatMap(([type, { parameters = [] }]) => parameters.filter((p) => isOld(p) && !p.unwritten && !WRITTEN.has(p.name)).map((p) => `${type} ${p.name}`));
  assert.deepEqual(wrong, [], 'give the option "unwritten": true');
});
