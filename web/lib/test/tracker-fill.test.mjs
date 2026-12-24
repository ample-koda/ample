// The fill lines of a tracker text, against the corpus the C# side has too (tests/Ample.Language.Tests/TrackerFillTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { bakeFill, expandFill, fillsTouching, melodyEvents, renumberFills, sourceColumn } from '../tracker-host/fill.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/tracker-block/fill.json', import.meta.url), 'utf8'));

for (const c of cases) {
  for (const newLine of ['\n', '\r\n']) {
    test(`${/^L-/.test(c.name) ? '' : 'L-20 '}${c.name}${newLine === '\n' ? '' : ' (CRLF)'}`, () => {
      const song = c.song || c.beatsPerBar ? () => ({ beatsPerBar: c.beatsPerBar }) : null;
      const result = (c.bake ? bakeFill : expandFill)(c.text.join(newLine), song);
      assert.equal(result.text, c.expect.join(newLine));
      assert.deepEqual(result.lines.map((l) => l.line), c.lines);
      assert.deepEqual(result.issues.map((i) => [i.code, i.line]), c.issues);
    });
  }
}

test('L-20 a column behind a filled cell is the column in the text', () => {
  const row = '   0  1 C-5 01 | 6 E-5 01';
  const result = expandFill(`pattern 0 rows 4 {\n${row}\n}\nfill pattern 0 channel 4 rows 0..3 instrument 1 = "C4:1/4"`), made = result.text.split('\n')[1];
  assert.equal(sourceColumn(result.lines[1], made.indexOf('E-5')), row.indexOf('E-5'));
  assert.equal(sourceColumn(result.lines[1], made.indexOf('4 C-5') + 3), row.indexOf('6'));
});

test('fill lines follow a pattern or a channel that gets another number', () => {
  const text = 'fill pattern 3 channel 2 rows 0..7 instrument 1 = "C4"\nfill pattern 4 channel 5 rows 0..7 instrument 1 = "C4"\ntitle "x"';
  assert.equal(renumberFills(text, (p) => (p === 3 ? 0 : p), (c) => (c === 5 ? 6 : c)),
    'fill pattern 0 channel 2 rows 0..7 instrument 1 = "C4"\nfill pattern 4 channel 6 rows 0..7 instrument 1 = "C4"\ntitle "x"');
  assert.equal(renumberFills(text, (p) => (p === 3 ? null : p), (c) => c), 'fill pattern 4 channel 5 rows 0..7 instrument 1 = "C4"\ntitle "x"');
  assert.deepEqual([...fillsTouching(text, 4, [7, 9], [4, 6])], [1]);
});

test('L-19 a melody is cut at the bar line and ramps as the clip does', () => {
  assert.deepEqual(melodyEvents('r:3 c4:2 d4:1/2:20', 4).map((n) => [n.at, n.len, n.pitch, n.vel]), [[3000000, 1000000, 60, 96], [5000000, 2000000, 62, 20]]);
  assert.deepEqual(melodyEvents('p < c4 d4 e4 f4 ff', 4).map((n) => n.vel), [48, 64, 80, 96]);
});
