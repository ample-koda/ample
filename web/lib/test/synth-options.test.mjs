// #1812: the web synth 2.0 editor offers the options of a section that the song does not write, as the native editor does (SynthEditing.OptionNames,
// OptionCardLogic.Shown, SynthEditing.AddNested), and the mod options the matrix has no column for.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { addNested, blockSections, optionNames, shownOptions, MATRIX_COLUMNS } from '../synth-editing.mjs';

const specs = JSON.parse(readFileSync(new URL('../../../spec/templates/synth.json', import.meta.url), 'utf8')).sections;
const song = 'composition "s" { ample 1  tempo 100 }\n\nsynth lead {\n  osc 1 { wave saw  unison { voices 3 } }\n  lfo 1 { shape sine }\n  mod 1 { from lfo1  to osc1.pitch  amount 20 % }\n}\n';
const lines = song.split('\n'), header = 2, spec = (kind) => specs.find((s) => s.kind === kind);
const section = (path) => blockSections(lines, header).find((s) => s.path === path);

test('the options of a section: the written ones first, then every option of the template, each once', () => {
  const names = optionNames(section('mod1'), spec('mod'));
  assert.deepEqual(names.slice(0, 3), ['from', 'to', 'amount']);
  assert.ok(names.includes('curve') && names.includes('smooth'));
  assert.equal(new Set(names).size, names.length);
  assert.deepEqual(names.filter((n) => !MATRIX_COLUMNS.includes(n)), spec('mod').options.map((o) => o.name).filter((n) => !MATRIX_COLUMNS.includes(n)));
});

test('a card shows the written options, the default set of its kind and the ones added, the rest is in the picker', () => {
  const osc = section('osc1');
  const shown = shownOptions(osc, spec('osc'), new Set());
  assert.deepEqual(shown, ['wave', 'level', 'pan'], 'the default set of osc that the synth template has');
  assert.ok(!shown.includes('fine'));
  assert.ok(shownOptions(osc, spec('osc'), new Set(['fine'])).includes('fine'));
  // a kind without a default set and nothing written: its first four options
  const macro = { kind: 'macro', params: [], sections: [] };
  assert.deepEqual(shownOptions(macro, spec('macro'), new Set()), spec('macro').options.slice(0, 4).map((o) => o.name));
});

test('a nested section the template knows is added inside its parent', () => {
  assert.ok(addNested(lines, header, 'lfo9', 'unison').error, 'no such section');
  assert.ok(addNested(lines, header, 'osc1', 'unison').error, 'osc1 has a unison already');
  const two = song.replace('  osc 1 { wave saw  unison { voices 3 } }\n', '  osc 1 { wave saw }\n').split('\n');
  const added = addNested(two, header, 'osc1', 'unison');
  assert.equal(added.lines[3], '  osc 1 { wave saw  unison { } }');
  assert.ok(blockSections(added.lines, header).find((s) => s.path === 'osc1').sections.some((s) => s.path === 'osc1.unison'));
});
