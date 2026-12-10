import assert from 'node:assert/strict';
import test from 'node:test';
import { findClips, notesText, tempoOf, withNotes } from '../lite-roll-source.mjs';
import { collapse } from '../../lib/note-lines.mjs';

const SONG = [
  'composition "x" { ample 1  tempo 96  master-seed 1 }',
  '',
  'midi-clip riff at 1 for 4 {',
  '  bars 4',
  '  notes 1:0:1:60:100 1:1:1:64:100',
  '}',
  '',
  'midi-clip chordy at 1 for 4 {',
  '  chords Am F C G',
  '  bars 4',
  '}',
  '',
  'midi-clip expanded at 1 for 1 {',
  '  notes {',
  '    note { bar 1 }',
  '  }',
  '}',
  '',
].join('\n');

test('the clips of a song, with the value of the notes line', () => {
  const clips = findClips(SONG);
  assert.deepEqual(clips.map((c) => c.name), ['riff', 'chordy', 'expanded']);
  const riff = clips[0];
  assert.equal(riff.rollable, true);
  assert.equal(riff.value, '1:0:1:60:100 1:1:1:64:100');
  assert.equal(SONG.slice(riff.from, riff.to), riff.value);
  assert.equal(riff.bars, 4);
  assert.equal(clips[1].rollable, false);
  assert.match(clips[1].why, /chords or a melody/);
  assert.equal(clips[2].rollable, false);
});

test('replacing the value changes that line only', () => {
  const [riff] = findClips(SONG);
  const next = withNotes(SONG, riff, '1:0:1:62:90');
  assert.equal(next, SONG.replace('1:0:1:60:100 1:1:1:64:100', '1:0:1:62:90'));
});

test('the tempo comes from the project line', () => {
  assert.equal(tempoOf(SONG), 96);
  assert.equal(tempoOf('midi-clip a {\n}'), 120);
});

test('notes one to a line (ample 2) are edited on the roll and stay one to a line: only the moved note changes', () => {
  const song = [
    'composition "x" { ample 2  tempo 96  master-seed 1 }',
    'midi-clip lead {',
    '  notes {',
    '    note A2   at 1:0  len 1  vel 100',
    '    note C#4  at 1:2  len 1  vel 90',
    '  }',
    '  bars 1',
    '}',
    '',
  ].join('\r\n');
  const [lead] = findClips(song);
  assert.equal(lead.rollable, true);
  assert.equal(lead.value, '1:0:1:45:100 1:2:1:61:90');
  assert.equal(lead.bars, 1);
  assert.equal(song.slice(lead.from, lead.to), song.split('\r\n').slice(2, 6).join('\r\n'));
  const moved = withNotes(song, lead, '1:0:1:45:100 1:3:1:61:90');
  assert.equal(moved, song.replace('note C#4  at 1:2  len 1  vel 90', 'note C#4  at 1:3  len 1  vel 90'));   // line ends kept (CRLF)
  assert.equal(collapse(moved.split(/\r?\n/).slice(2, 6)), '  notes 1:0:1:45:100 1:3:1:61:90');
  // the roll's next edit starts from the block it wrote
  const [again] = findClips(moved);
  assert.equal(notesText(again, '1:0:1:45:100'), '  notes {\r\n    note A2   at 1:0  len 1  vel 100\r\n  }');
});

test('notes { } with note { } blocks or a comment stay text, with the reason', () => {
  const clip = findClips('midi-clip a {\n  notes {\n    # one\n    note A2  at 1:0  len 1  vel 100\n  }\n}\n')[0];
  assert.equal(clip.rollable, false);
  assert.match(clip.why, /expanded form/);
});
