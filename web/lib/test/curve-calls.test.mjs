import test from 'node:test';
import assert from 'node:assert/strict';
import * as fs from 'node:fs';
import { fileURLToPath } from 'node:url';
import { canonicalCurveCall, canonicalParams, curveCallsValue, curveCallsWord, isSpacedCurveCall } from '../curve-calls.mjs';
import { isCurveOption, isCurveParameter } from '../curve-parameters.mjs';
import { stepParams } from '../ample-steps.mjs';
import { blockSectionsAsRead } from '../synth-editing.mjs';
import { allSections } from '../sections.mjs';

const table = JSON.parse(fs.readFileSync(fileURLToPath(new URL('../../../spec-tests/curve-calls/cases.json', import.meta.url)), 'utf8'));

test('a curve call with whitespace before its bracket is written without it, as the shared table says', () => {
  for (const c of table.canonical) {
    assert.equal(canonicalCurveCall(c.value), c.canonical, JSON.stringify(c.value));
    assert.equal(isSpacedCurveCall(c.value), c.value !== c.canonical, JSON.stringify(c.value));
  }
});

test('a block of ample 4 reads the spaced call as the call, a block of ample 3 keeps its text (the shared table)', () => {
  for (const c of table.blocks) {
    assert.deepEqual(stepParams(c.type ?? 'volume', c.params, { version: c.version }), c.played, c.name);
  }
});

test('a spaced curve call in the section options of a block of ample 4 is read as the call (the shared table)', () => {
  for (const c of table.sections) {
    const lines = c.lines;
    const read = blockSectionsAsRead(lines, 0, c.version).flatMap(allSections);
    const options = Object.fromEntries(read.flatMap((s) => s.params.map((p) => [`${s.path}.${p.name}`, p.value])));
    assert.deepEqual(options, c.options, c.name);
  }
});

test('the curve-calls word of a block is read from its own lines, as the shared table says (the parsed block of the C# twin)', () => {
  for (const c of table.written) {
    const lines = c.song.split('\n');
    const header = lines.findIndex((l) => new RegExp(`^\\s*[a-z-]+\\s+${c.block}\\b`).test(l));
    assert.ok(header >= 0, c.name);
    const value = curveCallsValue(lines, header);
    assert.equal(value === null ? null : curveCallsWord(value), c.word, c.name);
  }
});

test('a block with the legacy word keeps a spaced curve in the sections, any other word does not (the C# twin refuses it with AMP2119)', () => {
  const song = (line) => `composition "c" { ample 4  tempo 120  master-seed 7 }\nsynth s {\n${line}  osc 1 { level auto (1:-3) }\n}\n`.split('\n');
  const level = (lines) => blockSectionsAsRead(lines, 1, 4).flatMap(allSections).flatMap((s) => s.params).find((p) => p.name === 'level')?.value;
  assert.equal(level(song('')), 'auto(1:-3)');
  assert.equal(level(song('  curve-calls ample-legacy-v0.3.0\n')), 'auto (1:-3)');
  assert.equal(level(song('  curve-calls ample-legacy-v0.3.0 # old\n')), 'auto (1:-3)');
  assert.equal(level(song('  curve-calls AMPLE-LEGACY-V0.3.0\n')), 'auto(1:-3)');
  assert.equal(level(song('  curve-calls ample-legacy-v0.3.0\n  curve-calls nope\n')), 'auto(1:-3)');
});

test('a text option takes a curve only where its template says so, and its doc says the same', () => {
  const dir = fileURLToPath(new URL('../../../spec/templates/', import.meta.url));
  const says = /takes a curve|a curve \(auto|auto, lfo, env/i;
  const walk = (id, list, found) => {
    for (const s of list ?? []) {
      for (const o of s.options ?? []) {
        if (o.kind !== 'text') continue;
        assert.equal(o.curve === true, says.test(o.doc ?? ''), `${id} ${s.kind}.${o.name}: curve and its doc say the same`);
        assert.equal(isCurveOption(id, s.kind, o.name), o.curve === true, `${id} ${s.kind}.${o.name}`);
        found.n++;
      }
      walk(id, s.sections, found);
    }
  };
  const found = { n: 0 };
  for (const file of fs.readdirSync(dir).filter((f) => f.endsWith('.json'))) {
    const t = JSON.parse(fs.readFileSync(dir + file, 'utf8'));
    walk(t.id, t.sections, found);
  }

  assert.ok(found.n > 50);
  const text = [['synth', 'macro', 'name'], ['sampler', 'zone', 'file'], ['chorus', 'lfo', 'rate'], ['synth', 'voice', 'glide']];
  for (const [type, kind, name] of text) assert.equal(isCurveOption(type, kind, name), false);
  for (const [type, kind, name] of [['reverb', 'room', 'freeze'], ['eq', 'low', 'gain']]) assert.equal(isCurveOption(type, kind, name), true);
});

test('a parameter of a block no template knows (a custom component) is never read as a curve', () => {
  assert.equal(isCurveParameter('my-component', 'gain'), false);
  assert.equal(isCurveOption('my-component', 'zone', 'gain'), false);
  assert.deepEqual(canonicalParams({ gain: 'auto (1:2)' }, 'my-component'), { gain: 'auto (1:2)' });
});
