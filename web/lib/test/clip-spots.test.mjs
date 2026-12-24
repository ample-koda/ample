// Clips that begin inside a bar, the same cases as ClipSpotTests (C#). Run: node --test web/lib/test/
import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import { clipLayout, cut, listOf, moved, needsSpots, patternBeatAt, placedClips, saidLength, saidSpot, sized, spotOfBar, spotsProblem, without } from '../clip-spots.mjs';
import { evaluate } from '../note-pipeline.mjs';

const { read, edits } = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/clip-places/cases.json', import.meta.url), 'utf8'));

// the blocks of a small song, as the server sends them
function blocksOf(text) {
  const blocks = new Map();
  let now = null;
  for (const line of text.split('\n')) {
    const head = /^([\w-]+) ([\w-]+)(?: at ([^{]*))? \{$/.exec(line);
    if (head) {
      now = { type: head[1], name: head[2], froms: [], parameters: [], parts: [...(head[3] ?? '').matchAll(/(\d+) for (\d+)/g)].map((m) => ({ at: Number(m[1]), length: Number(m[2]) })) };
      blocks.set(now.name, now);
    } else if (line === '}') now = null;
    else if (now) {
      const from = /^ {2}from ([\w-]+)\.\w+ -> (\w+)$/.exec(line), [, name, value] = from ? [] : /^ {2}([\w-]+) (.*)$/.exec(line);
      if (from) now.froms.push({ block: from[1], input: from[2], disabled: false }); else now.parameters.push({ name, value });
    }
  }
  return blocks;
}

for (const c of read) {
  test(`read: ${c.name}`, () => {
    const blocks = blocksOf(c.text), line = placedClips(blocks, c.player);
    assert.deepEqual(line?.clips ?? null, c.clips);
    if (line) assert.deepEqual([line.holder, line.pattern], [c.holder, c.pattern]);
    if (!c.notes) return;
    const valueOf = (name) => blocks.get(name).parameters.find((p) => p.name === 'notes').value;
    const played = evaluate(valueOf(c.holder), { sources: { [c.pattern]: valueOf(c.pattern) }, tempo: 120 });
    assert.deepEqual(played.errors, []);
    assert.deepEqual(played.notes.split(' ').map((n) => n.split(':').slice(0, 4).join(':')), c.notes);
  });
}

test('the edit has the bar, the quarter notes into it and the length', () => {
  const op = clipLayout('bass', [{ clip: 0, at: 1, length: 4, skip: 0 }, { clip: 1, at: 9.5, length: 4, skip: 0 }], 4);
  assert.deepEqual(op.clips, edits[0].clips);
  assert.deepEqual(spotOfBar(3 + 2 / 3, 3), { bar: 3, beat: 2 });
});

test('moving, sizing, cutting and taking away change the list and nothing else', () => {
  const list = listOf([{ index: 0, at: 1, length: 4 }, { index: 1, at: 9, length: 4 }]);
  assert.equal(needsSpots(moved(list, [1], 1)), false);
  assert.equal(needsSpots(moved(list, [1], 0.25)), true);
  assert.deepEqual(sized(list, 0, 2.5)[0].length, 2.5);
  assert.deepEqual(without(list, [0]).map((c) => c.clip), [1]);
  assert.deepEqual(cut(list, 0, 2.625).filter((c) => c.clip === 0), [{ clip: 0, at: 1, length: 1.625, skip: 0 }, { clip: 0, at: 2.625, length: 2.375, skip: 1.625 }]);
  assert.equal(cut(list, 0, 5), null);
  assert.match(spotsProblem(moved(list, [0], 4.5)), /overlap/);
  assert.match(spotsProblem(moved(list, [0], -0.5)), /bar 1/);
});

test('the playhead in the notes of a pattern follows the clips that a midi-clip places', () => {
  const blocks = [...blocksOf(read[0].text).values()];
  assert.equal(patternBeatAt(blocks, 'riff', 2.25, 4), 5);
  assert.equal(patternBeatAt(blocks, 'riff', 9.75, 4), 1);   // bar 9, beat 4: one beat into the clip that begins on beat 3
  assert.equal(patternBeatAt(blocks, 'riff', 9.25, 4), null);
  assert.equal(patternBeatAt([...blocksOf(read[3].text).values()], 'riff', 9, 4), undefined);
});

test('a place and a length are said in bars and beats', () => {
  assert.equal(saidSpot(9, 4), 'bar 9');
  assert.equal(saidSpot(9.5, 4), 'bar 9, beat 3');
  assert.equal(saidLength(4, 4), '4 bars');
  assert.equal(saidLength(1.5, 4), '1 bar and 2 beats');
  assert.equal(saidLength(0.25, 4), '1 beat');
});
