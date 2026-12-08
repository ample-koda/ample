import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';
import { OLD_CHOICES, oldChoiceReadAs } from '../old-choices.mjs';
import { stepParams } from '../ample-steps.mjs';

const spec = JSON.parse(readFileSync(new URL('../../../spec/old-choices.json', import.meta.url), 'utf8'));
const templates = new URL('../../../spec/templates/', import.meta.url);

test('the browser copy is spec/old-choices.json', () => {
  assert.deepEqual(OLD_CHOICES, spec.types);
});

test('every row lists the choices its template takes now', () => {
  for (const [type, params] of Object.entries(spec.types)) {
    const t = JSON.parse(readFileSync(new URL(`${type}.json`, templates), 'utf8'));
    for (const [name, rule] of Object.entries(params)) {
      assert.deepEqual(rule.options, t.parameters.find((p) => p.name === name)?.options, `${type} ${name}`);
    }
  }
  assert.ok(readdirSync(templates).length > 0);
});

test('an ample 1 fade reads an unknown direction as out and linear as lin; an unknown shape stays refused', () => {
  assert.equal(oldChoiceReadAs('fade', 'direction', 'inn'), 'out');
  assert.equal(oldChoiceReadAs('fade', 'shape', 'linear'), 'lin');
  assert.equal(oldChoiceReadAs('fade', 'shape', 'LIN'), 'lin');
  assert.equal(oldChoiceReadAs('fade', 'shape', 'curvy'), null);
  assert.equal(stepParams('fade', { direction: 'inn', shape: 'linear' }, { version: 1 }).direction, 'out');
  assert.equal(stepParams('fade', { direction: 'inn', shape: 'linear' }, { version: 1 }).shape, 'lin');
  assert.equal(stepParams('fade', { direction: 'inn' }, { version: 2 }).direction, 'inn');
});

test('every shared case is read as 0.1.32 read it', () => {
  const cases = JSON.parse(readFileSync(new URL('../../../spec-tests/old-choices/cases.json', import.meta.url), 'utf8')).cases;
  for (const [type, name, word, params, expected] of cases) {
    const quoted = word.length > 1 && word.startsWith('"') && word.endsWith('"');   // a word in quotes is written with them
    assert.equal(oldChoiceReadAs(type, name, quoted ? word.slice(1, -1) : word, params, quoted), expected, `${type} ${name} ${word}`);
  }
});
