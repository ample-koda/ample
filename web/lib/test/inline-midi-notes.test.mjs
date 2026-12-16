import test from 'node:test';
import assert from 'node:assert/strict';
import { hasValidInlineNotesIn, inlineNoteLines, noteLinesOf } from '../inline-midi-notes.mjs';

const song = [
  'ample 1',
  'midi-clip lead at 1 for 4 {',            // 1
  '  ppq 480',
  '  notes 1:0:480:60:96 2:0:480:62:96',    // 3: one-line notes, opens in the editor
  '}',
  'midi-clip "pad two" at 1 for 4 {',       // 5: a quoted name
  '  ppq 480',
  '  notes "1:0:960:48:80"',                // 7
  '}',
  'midi-clip bass at 1 for 4 {',            // 9
  '  ppq 480',
  '  notes {',                              // 11: expanded notes have their own editor
  '    note {',
  '      bar 1',
  '      start 0',
  '      length 480',
  '      pitch 36',
  '      velocity 96',
  '    }',
  '  }',
  '}',
  'midi-clip broken at 1 for 4 {',          // 21
  '  ppq 480',
  '  notes 1:0:-5:60:96',                   // 23: not valid notes
  '}',
  'synth s {',
  '  notes 1:0:480:60:96',                  // 26: notes outside a midi-clip
  '}',
].join('\n');

test('the gutter finds the one-line notes of every midi-clip and nothing else', () => {
  assert.deepEqual(inlineNoteLines(song), [3, 7]);
});

test('the scan of the whole song gives what the check per line gives', () => {
  const lines = noteLinesOf(song);
  const perLine = lines.map((_, i) => i).filter((i) => hasValidInlineNotesIn(lines, i));
  assert.deepEqual(inlineNoteLines(song), perLine);
});

test('CRLF text gives the same lines as LF text', () => {
  assert.deepEqual(inlineNoteLines(song.replace(/\n/g, '\r\n')), [3, 7]);
});

test('a second notes line in a clip is not the one the editor opens', () => {
  const twice = 'midi-clip a at 1 for 1 {\n  ppq 480\n  notes 1:0:480:60:96\n  notes 1:0:480:64:96\n}';
  assert.deepEqual(inlineNoteLines(twice), [3]);
});

test('the scan of a long song splits it once (no time per line that grows with the song)', () => {
  const clip = (i) => `midi-clip c${i} at 1 for 1 {\n  ppq 480\n  notes 1:0:480:60:96\n}\n` + '# filler\n'.repeat(20);
  const big = Array.from({ length: 300 }, (_, i) => clip(i)).join('');
  const t0 = performance.now();
  const found = inlineNoteLines(big);
  const ms = performance.now() - t0;
  assert.equal(found.length, 300);
  // test-pattern-ok: quadratic scan is seconds for 300 clips, this takes about 5 ms alone: 1 s is a 200x margin, a bound on a hang
  assert.ok(ms < 1000, `took ${ms.toFixed(1)} ms for ${noteLinesOf(big).length} lines`);
});
