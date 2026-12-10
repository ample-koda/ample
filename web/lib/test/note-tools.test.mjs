import test from 'node:test';
import assert from 'node:assert/strict';
import { NOTE_MARKS, assignChords, chordOf, copyChordId, copyMarks, echoNotes, groupKey, ratchetNote, ratchetPicks, resolveCollisions, strumDelays, uniqueNotes, withMark } from '../note-pipeline.mjs';
import { SCALES, explicitKey, snapDelta, stepPitch } from '../note-random.mjs';

// The twins of tests/Ample.Language.Tests/NoteToolsTests.cs: the shared functions of the note tools.
const note = (at, len, vel = 100, ext = '', pitch = 60) => ({ at, len, pitch, vel, tail: '', ext });

test('ratchet splits a note into even pieces that add up to the note', () => {
  const pieces = ratchetNote(note(1000000, 10), 3, 0);
  assert.deepEqual(pieces.map((p) => p.at), [1000000, 1000003, 1000006]);
  assert.deepEqual(pieces.map((p) => p.len), [3, 3, 4]);
});

test('ratchet velocity is clamped and a tie is dropped', () => {
  const pieces = ratchetNote(note(0, 1000, 100, ';pan=5;tie=1000001'), 3, -60);
  assert.deepEqual(pieces.map((p) => p.vel), [100, 40, 1]);
  assert.ok(pieces.every((p) => p.ext === ';pan=5'));
});

test('ratchet leaves a note that is too short and a count of one alone', () => {
  const tiny = note(0, 2);
  assert.equal(ratchetNote(tiny, 4, 0)[0], tiny);
  assert.equal(ratchetNote(tiny, 1, 0)[0], tiny);
});

test('ratchetPicks cycles over the pattern', () => {
  for (const [pattern, rank, expected] of [[null, 5, true], ['x.', 0, true], ['x.', 1, false], ['x.', 2, true], ['..x', 5, true], ['..x', 4, false]]) {
    assert.equal(ratchetPicks(pattern, rank), expected);
  }
});

test('snapDelta moves a pitch to the tone chosen by the direction (C major)', () => {
  for (const [direction, pitch, expected] of [['nearest', 61, -1], ['nearest', 63, -1], ['up', 61, 1], ['down', 61, -1], ['up', 62, 0], ['down', 71, 0], ['up', 58, 1]]) {
    assert.equal(snapDelta(pitch, 0, SCALES.major, direction), expected, `${direction} ${pitch}`);
  }
});

test('echo makes softer later repeats that never overlap and stay in range', () => {
  const repeats = echoNotes(note(0, 5000000, 100, ';tie=1000001', 120), 1000000, 3, 3, 5, 5);
  assert.deepEqual(repeats.map((r) => r.at), [1000000, 2000000, 3000000]);
  assert.ok(repeats.every((r) => r.len === 1000000 && r.ext === ''));
  assert.deepEqual(repeats.map((r) => r.vel), [60, 36, 22]);
  assert.deepEqual(repeats.map((r) => r.pitch), [125, 127, 127]);
});

test('echo velocity never goes below one', () => {
  assert.ok(echoNotes(note(0, 10, 100), 10, 5, 0, 1, 0).every((r) => r.vel === 1));
});

test('strumDelays spreads a chord evenly from the first note to the last', () => {
  assert.deepEqual(strumDelays(4, 300, true, null, 'x'), [0, 100, 200, 300]);
  assert.deepEqual(strumDelays(4, 300, false, null, 'x'), [300, 200, 100, 0]);
  assert.deepEqual(strumDelays(4, 1000, true, null, 'x'), [0, 333, 666, 1000]);
  assert.deepEqual(strumDelays(1, 1000, true, null, 'x'), [0]);
  assert.deepEqual(strumDelays(2, 0, true, null, 'x'), [0, 0]);
});

test('strumDelays with a key is repeatable, stays near the even spread and never before the first note', () => {
  const key = explicitKey(5), first = strumDelays(5, 4000, true, key, 'c:0');
  assert.deepEqual(strumDelays(5, 4000, true, key, 'c:0'), first);
  assert.notDeepEqual(strumDelays(5, 4000, true, explicitKey(6), 'c:0'), first);
  assert.equal(first[0], 0);
  for (let p = 1; p < 5; p++) assert.ok(first[p] >= 1000 * p - 250 && first[p] <= 1000 * p + 250);
});

test('unique keeps the loudest, the first of equals with its marks, and the order', () => {
  const quiet = note(0, 10, 50, ';pan=1'), loud = note(0, 10, 90, ';pan=2'), alsoLoud = note(0, 10, 90, ';pan=3'), other = note(5, 10);
  assert.deepEqual(uniqueNotes([quiet, other, loud, alsoLoud]), [other, loud]);
  assert.deepEqual(uniqueNotes([]), []);
});

test('resolveCollisions decides per chord by the original pitch order', () => {
  const before = [note(0, 10, 100, '', 60), note(0, 10, 80, '', 61), note(0, 10, 100, '', 62)];
  const after = before.map((n, i) => ({ ...n, pitch: [60, 60, 62][i] }));
  const text = (mode) => resolveCollisions(before, after, 0, SCALES.major, mode).map((n) => `${n.pitch}:${n.vel}`).join(' ');
  assert.equal(text('keep'), '60:100 60:80 62:100');
  assert.equal(text('drop'), '60:100 62:100');
  assert.equal(text('next'), '60:100 62:80 64:100');
  const top = [note(0, 10, 100, '', 126), note(0, 10, 100, '', 127)];
  assert.equal(resolveCollisions(top, top.map((n) => ({ ...n, pitch: 127 })), 0, SCALES.major, 'next').length, 1);
});

test('stepPitch moves by tones of the scale from the nearest tone', () => {
  for (const [pitch, steps, expected] of [[60, 1, 62], [60, -1, 59], [60, 7, 72], [60, -7, 48], [61, 1, 62], [61, 0, 60], [64, 3, 69]]) {
    assert.equal(stepPitch(pitch, 0, SCALES.major, steps), expected, `${pitch} ${steps}`);
  }
});

test('echo in scale steps moves the repeats along the scale', () => {
  assert.deepEqual(echoNotes(note(0, 100), 100, 3, 1, 1, 2, { root: 0, degrees: SCALES.major }).map((r) => r.pitch), [64, 67, 71]);
});

test('marks are written in the order of the table and an unknown mark stays where it stood', () => {
  assert.equal(withMark(';pan=5;tie=7;foo=3', 'chord', 2), ';pan=5;chord=2;tie=7;foo=3');
  assert.equal(withMark(';pan=5;chord=2;tie=7;foo=3', 'chord', null), ';pan=5;tie=7;foo=3');
  assert.equal(copyMarks(';pan=5;tie=7;foo=3'), ';pan=5;foo=3');
  assert.equal(copyMarks(';pan=5;chord=2;tie=7;foo=3'), ';pan=5;chord=2;foo=3');
  assert.deepEqual(NOTE_MARKS.map(([k]) => k), ['pan', 'fine', 'rel', 'cut', 'slide', 'port', 'bend', 'x', 'y', 'pressure', 'timbre', 'gain', 'pitchcurve', 'xcurve', 'ycurve', 'pressurecurve', 'timbrecurve', 'chord', 'tie']);
});

test('the entry rule numbers chords by start after the highest mark and leaves lone notes alone', () => {
  const notes = [{ ...note(0, 10), ext: ';chord=7' }, note(0, 10), note(10, 10), note(10, 10), note(20, 10), note(30, 10), note(30, 10), note(30, 10)];
  assert.deepEqual(assignChords(notes).map(chordOf), [7, 0, 8, 8, 0, 9, 9, 9]);
});

test('copies of a chord get numbers after the highest one, copy by copy, in the order of the chords', () => {
  assert.deepEqual([copyChordId([1, 2], 1, 1), copyChordId([1, 2], 2, 1), copyChordId([1, 2], 1, 2), copyChordId([1, 2], 2, 2)], [3, 4, 5, 6]);
  assert.equal(groupKey({ ...note(5, 10), ext: ';chord=3' }), 'c3');
  assert.equal(groupKey(note(5, 10)), 't5');
});
