import test from 'node:test';
import assert from 'node:assert/strict';
import { planDemos } from '../../../tools/lite-demos/demo-files.mjs';

const demo = (id, text) => ({ id, name: id, _files: { 'song.amplet': text } });
const entry = (id) => ({ id, name: id });

test('a demo that was changed by hand stays, a new one is written behind the one before it', () => {
  const read = (id) => ({ one: 'by hand', two: 'made' })[id] ?? null;
  const plan = planDemos([demo('one', 'made'), demo('new', 'made'), demo('two', 'made')], [entry('one'), entry('two'), entry('last')], read);
  assert.deepEqual(plan.write, [['new', 'song.amplet', 'made']]);
  assert.deepEqual(plan.kept, ['one']);
  assert.deepEqual(plan.catalog.map((d) => d.id), ['one', 'new', 'two', 'last']);
});

test('a changed entry of the catalog stays too, and --over writes the demo and its entry', () => {
  const kept = { ...entry('one'), description: 'by hand' }, made = [demo('one', 'made')];
  assert.deepEqual(planDemos(made, [kept], () => 'made').catalog, [kept]);
  assert.deepEqual(planDemos(made, [kept], () => 'made').kept, ['one']);
  const over = planDemos(made, [kept], () => 'by hand', new Set(['one']));
  assert.deepEqual([over.write, over.catalog, over.kept], [[['one', 'song.amplet', 'made']], [entry('one')], []]);
});
