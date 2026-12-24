// The edits of the opl panel on the text of a song: the cases of spec-tests/opl/editing.json, which the native Studio reads too (OplEditingTests). @ample:opl
import { blockParameters } from '../clientside-sampler-two.mjs';
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { blockSections } from '../synth-editing.mjs';
import { oplBasis, readOpl } from '../tracker-host/opl-block.mjs';
import { setOplBytes, setOplConnection, setOplField, setOplPreset } from '../tracker-host/opl-editing.mjs';
import { oplFromHex } from '../tracker-host/opl-sound.mjs';

const read = (name) => JSON.parse(readFileSync(new URL(`../../../${name}`, import.meta.url), 'utf8'));
const template = read('spec/templates/opl.json');

/** The sound the block of a case has before the edit. */
function patchOf(lines) {
  const params = { preset: 'none' };
  for (const line of lines) {
    const m = /^\s*(file|preset)\s+("[^"]*"|\S+)/.exec(line);
    if (m) params[m[1]] = m[2];
  }
  const sections = blockSections(lines, 0);
  return { bytes: readOpl('bells', sections, template.sections, oplBasis('bells', params, sections)).bytes };
}

for (const c of read('spec-tests/opl/editing.json').cases) {
  test(`FN-11 ${c.name}`, () => {
    const [what, value, number] = c.do, before = [...c.before];
    const made = what === 'field' ? setOplField(before, 0, patchOf(before), value, number)
      : what === 'bytes' ? setOplBytes(before, 0, oplFromHex(value))
        : what === 'preset' ? setOplPreset(before, 0, value) : setOplConnection(before, 0, value);
    assert.deepEqual(before, c.before, 'the lines that came in stay as they are');
    if (c.error) assert.ok(made.error?.includes(c.error), made.error ?? 'it was written');
    else assert.deepEqual(made, { lines: c.after });
  });
}

test('FN-11 the panel reads the words of the opl block, not only those a sampler has too', () => {
  const lines = ['composition "t" { ample 4  tempo 125 }', 'opl fx {', '  preset glass-bells', '  connection additive', '  from m.notes -> notes', '}'];
  assert.deepEqual(blockParameters(lines, 1, undefined, null), { preset: 'glass-bells', connection: 'additive' });
  assert.deepEqual(blockParameters(lines, 1), {});   // the words of a sampler, as its preview asks for them
});
