import test from 'node:test';
import assert from 'node:assert/strict';
import { autoFixGroupTitle, groupAutoFixes, isAutoFix } from '../quick-fixes.mjs';

const item = (label, autofix, log) => ({ label, autofix, run: () => log.push(label) });

test('one autofix keeps its own row', () => {
  const log = [];
  const rows = groupAutoFixes([item('Add tail 1bar', true, log), item('Use auto span', false, log), item('Expand notes', false, log)]);
  assert.deepEqual(rows.map((r) => r.label), ['Add tail 1bar', 'Use auto span', 'Expand notes']);
  assert.ok(rows.every((r) => !r.children));
});

test('more than one autofix go into one submenu row at the place of the first, and the second runs the second edit', () => {
  const log = [];
  const rows = groupAutoFixes([
    item('Expand notes', false, log), item('Write kit ample-circuit', true, log), item('Use auto span', false, log), item('Write kit ample-legacy-v0.1.32', true, log),
  ]);
  assert.deepEqual(rows.map((r) => r.label), ['Expand notes', autoFixGroupTitle(2), 'Use auto span']);
  assert.equal(autoFixGroupTitle(2), 'Auto fixes available (2)');
  const group = rows[1];
  assert.deepEqual(group.children.map((r) => r.label), ['Write kit ample-circuit', 'Write kit ample-legacy-v0.1.32']);
  group.children[1].run();
  assert.deepEqual(log, ['Write kit ample-legacy-v0.1.32']);
});

test('an autofix is a quick fix the server marks with data.autofix', () => {
  assert.equal(isAutoFix({ kind: 'quickfix', data: { autofix: true } }), true);
  assert.equal(isAutoFix({ kind: 'quickfix', data: { autofix: false } }), false);
  assert.equal(isAutoFix({ kind: 'quickfix' }), false);
  assert.equal(isAutoFix({ kind: 'refactor.rewrite', data: { autofix: true } }), false);
});
