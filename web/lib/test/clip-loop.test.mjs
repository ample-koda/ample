// loop N in a clip with a pipeline, the same cases as ClipLoopCountTests (C#). Run: node --test web/lib/test/
import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import { playedParams } from '../ample-steps.mjs';
import { LOOP_COUNT_LEGACY, pipelineLoop, readLoop } from '../clip-loop.mjs';

const { cases } = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/clip-loop/cases.json', import.meta.url), 'utf8'));

for (const c of cases) {
  test(c.name, () => {
    const written = { notes: 'one.notes |> transpose(1)', loop: c.loop, ...(c.word ? { 'loop-count': c.word } : {}) }, parts = [{ at: 1, length: c.bars }];
    const params = playedParams({ tpl: 'midi-clip', params: written }, {}, c.ample);
    assert.deepEqual(pipelineLoop(c.notes.map((bar) => ({ bar, beat: 0, beats: 1, pitch: 61 })), params, parts, null).map((n) => n.bar).sort((a, b) => a - b), c.plays);
  });
}

test('the step from ample 3 writes the old word only where the two readings differ', () => {
  const word = (params) => playedParams({ tpl: 'midi-clip', params }, {}, 3)['loop-count'];
  assert.equal(word({ notes: 'one.notes', loop: '2' }), LOOP_COUNT_LEGACY);
  assert.equal(word({ notes: 'one.notes', loop: 'on' }), undefined);
  assert.equal(word({ notes: '1:0:1:60:96', loop: '2' }), undefined);
  assert.equal(word({ notes: 'one.notes', loop: '2', placements: 'restart' }), undefined);
});

test('a loop is read as the build reads it', () => {
  assert.deepEqual(readLoop('"until 4"'), { plays: Infinity, until: 4 });
  assert.equal(readLoop('0'), null);
  assert.equal(readLoop('513'), null);
  assert.equal(readLoop(undefined), null);
});
