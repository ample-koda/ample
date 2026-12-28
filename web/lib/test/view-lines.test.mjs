import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { parseView, trackOf, withoutViewText } from '../view-lines.mjs';

// how the block is written is a rule of the language: tests/Ample.Language.Tests/ViewLinesTests.cs and the cases of spec-tests/song-edits/view.json
const song = 'composition "x" { ample 1  tempo 100  master-seed 1 }\ndrums a at 1 for 2 {\n}\nlayout a 10 20\n';
const groups = { g1: { id: 'g1', title: 'Group "1"', members: ['a', 'b c'], x: 5, y: 6, labels: { 'a:0': 'Beat' } } };
const block = `${song}
view {
  # my note
  colour red
  section "Drop" at 33 for 32
  line kick "Kick stack"
  line "b c" "Two words"
  order kick "b c" snare
  group g1 {
    title "Group \\"1\\""
    member a
    member "b c"
    x 5
    y 6
    label "a:0" "Beat"
  }
  size a 0.8
  size "my block" 1.25
  pin "a b"
  pin kick
}
`;

test('the view block is read: groups, sizes, pins, sections, line names, the order and the lines it does not know', () => {
  assert.deepEqual(parseView(block), {
    found: true, groups, sizes: { a: 0.8, 'my block': 1.25 }, pins: ['a b', 'kick'], sections: [{ name: 'Drop', at: 33, length: 32 }],
    lineNames: { kick: 'Kick stack', 'b c': 'Two words' }, order: ['kick', 'b c', 'snare'], unread: ['# my note', 'colour red'],
  });
  assert.equal(parseView(song).found, false);
});

test('a line that was edited by hand is skipped', () => {
  const back = parseView(`${song}\nview {\n  group g {\n    member a\n    x nope\n  }\n  size a nope\n  size b 0.5\n  group broken\n}\n`);
  assert.deepEqual(back.groups.g.members, ['a']);
  assert.deepEqual(back.sizes, { b: 0.5 });
});

test('the older comment lines are still read', () => {
  const back = parseView(`${song}\n# view: kept by AMPLE\n# view group ${JSON.stringify(groups.g1)}\n# view size my block 1.25\n# view pin kick\n# view group {broken\n`);
  assert.deepEqual(back.groups, groups);
  assert.deepEqual(back.sizes, { 'my block': 1.25 });
  assert.deepEqual(back.pins, ['kick']);
});

test('two songs that differ only in their view are the same without it', () => {
  assert.equal(withoutViewText(block), song.trimEnd());
  assert.equal(withoutViewText(`${song}\n# view pin kick\n`), song.trimEnd());
  assert.notEqual(withoutViewText(block), withoutViewText(block.replace('tempo 100', 'tempo 101')));
});

// the shared corpus: the C# reader (src/Ample.Language/ViewLines.cs) gives the same (tests/Ample.Language.Tests/ViewLinesTests.cs)
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/view-lines/cases.json', import.meta.url), 'utf8'));

test('every case of the shared view corpus is read as the corpus says', () => {
  for (const c of corpus.cases) assert.deepEqual(JSON.parse(JSON.stringify(parseView(c.text))), c.parsed, c.name);
  for (const c of corpus.cases) assert.equal(withoutViewText(c.text), c.without, c.name);
});

test('a clip lies on the track of its own line, and else on that of its block', () => {
  const places = [{ track: 2, block: 'bass', at: 5 }, { track: 1, block: 'bass' }, { track: 3, block: 'lead', at: 9 }];
  assert.equal(trackOf(places, 'bass', 5), 2);
  assert.equal(trackOf(places, 'bass', 1), 1);
  assert.equal(trackOf(places, 'lead', 9), 3);
  assert.equal(trackOf(places, 'lead', 1), null);
  assert.equal(trackOf(undefined, 'bass', 1), null);
});
