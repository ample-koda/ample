// The bars of a clip in ticks, and the roll's rules over bars of other lengths (plan/tracker, T-24): cutting at the bar lines, ties, snapping, the metronome.
import test from 'node:test';
import assert from 'node:assert/strict';
import { BarTicks } from '../bar-ticks.mjs';
import { ClipBars } from '../clip-bars.mjs';
import { setBarBeats } from '../meter.mjs';
import { absolute, format, parse, pasteNotes, resizeNote } from '../notes-model.mjs';
import { cloneRows, drawRow, mergedRows, moveRows, pieceStarts, quantizeRows } from '../lite-gestures.mjs';
import { clipEndBars, metronomeClicks, sliceNote, snapTick } from '../lite-roll-model.mjs';
import { selectRows, splitAtBars, takeBars } from '../virtual-keys.mjs';
import { clipTickAt } from '../song-follow.mjs';
import { stepsOfBlock, stepsPerBeat, beatOf } from '../stepseq-model.js';
import { findClips } from '../../remix/lite-roll-source.mjs';

// 4/4, from bar 3 on 7/8, from bar 5 on 3/4; 480 ticks in a quarter note: bars of 1920, 1920, 1680, 1680, 1440 ...
const PPQ = 480;
const project = { beatsPerBar: 4, timeline: [{ kind: 'meter', bar: 3, top: 7, bottom: 8 }, { kind: 'meter', bar: 5, top: 3, bottom: 4 }] };
// in a text with another ppq than 1,000,000 the times are ticks
const time = new BarTicks(ClipBars.of(project, 1), PPQ);
const STARTS = [0, 1920, 3840, 5520, 7200, 8640];

test('T-24 a bar starts where the bars before it end, and a tick has one bar', () => {
  setBarBeats(4);
  assert.deepEqual([1, 2, 3, 4, 5, 6].map((bar) => time.start(bar)), STARTS);
  assert.deepEqual([1, 3, 5].map((bar) => time.length(bar)), [1920, 1680, 1440]);
  assert.equal(time.even, false);
  STARTS.forEach((at, i) => {
    assert.deepEqual(time.place(at), { bar: i + 1, start: 0 });
    if (at) assert.equal(time.bar(at - 1), i);
  });
  assert.equal(time.tickAt(3.5), 3840 + 840);
  assert.equal(time.barsAt(3840 + 840), 3.5);
  assert.deepEqual([0, 1, 1920, 1921, 3840, 5520, 5521].map((tick) => time.count(tick)), [0, 1, 1, 2, 2, 3, 4]);
});

test('T-24 a clip that starts later counts from the bar it starts in', () => {
  const later = new BarTicks(ClipBars.of(project, 4), PPQ);   // bar 1 of the clip is bar 4 of the song (7/8), its bar 2 is bar 5 (3/4)
  assert.deepEqual([later.length(1), later.length(2), later.start(3)], [1680, 1440, 3120]);
});

test('bars of one length are plain arithmetic, also with a fraction of a beat', () => {
  const even = BarTicks.ofBeats(3.5, PPQ);
  assert.equal(even.even, true);
  for (const tick of [0, 1, 1679, 1680, 5000]) {
    assert.deepEqual(even.place(tick), { bar: Math.floor(tick / 1680) + 1, start: tick % 1680 });
    assert.equal(even.count(tick), Math.ceil(tick / 1680));
  }
  assert.equal(even.snap(250, 120), 240);
});

test('T-24 the notes of a clip stand by its bars, and a note past a bar line of another length is not a note', () => {
  const model = parse('"2:0:480:60:100 3:1440:240:62:100 4:480:480:64:100"', PPQ, time);
  assert.equal(model.representable, true);
  assert.deepEqual(absolute(model).map((n) => n.at), [1920, 3840 + 1440, 5520 + 480]);
  assert.equal(parse('"3:1440:480:62:100"', PPQ, time).representable, false, 'a bar of 7/8 ends after 3.5 beats');
  assert.equal(parse('"3:1440:480:62:100"', PPQ).representable, true, 'and a bar of 4/4 does not');
});

test('T-24 a long note is cut at every bar line and tied', () => {
  const model = resizeNote(parse('"2:1440:480:60:100"', PPQ, time), 0, 480 + 1680 + 100);
  assert.deepEqual(model.notes.map(({ note }) => [note.bar, note.start, note.length]), [[2, 1440, 480], [3, 0, 1680], [4, 0, 100]]);
  assert.equal(new Set(model.notes.map(({ note }) => note.tie)).size, 1);
  assert.equal(mergedRows(model)[0].length, 2260);
  assert.deepEqual(pieceStarts(3360, 2260, time), [3360, 3840, 5520]);
  assert.deepEqual(splitAtBars(3360, 2260, 60, 100, PPQ, {}, time).map((p) => [p.at, p.length]), [[3360, 480], [3840, 1680], [5520, 100]]);
});

test('T-24 moving, copying, pasting, slicing and drawing keep to the bars', () => {
  const end = STARTS[5], one = parse('"1:0:480:60:100"', PPQ, time), row = () => mergedRows(one)[0];
  const place = (model) => model.notes.map(({ note }) => [note.bar, note.start, note.length]);
  assert.deepEqual(place(moveRows(one, [row()], 5400, 0, end)), [[3, 1560, 120], [4, 0, 360]]);
  assert.deepEqual(place(cloneRows(one, [row()], 5520, 0, end)), [[1, 0, 480], [4, 0, 480]]);
  assert.deepEqual(place(pasteNotes(one, [{ at: 0, length: 480, pitch: 64, velocity: 90 }], 7200)), [[1, 0, 480], [5, 0, 480]]);
  assert.deepEqual(place(drawRow(parse('', PPQ, time), 5400, 60, 480, end)), [[3, 1560, 120], [4, 0, 360]]);
  const long = resizeNote(one, 0, 1920);
  assert.deepEqual(place(sliceNote(long, mergedRows(long)[0], 960)), [[1, 0, 960], [1, 960, 960]]);
  assert.equal(format(moveRows(one, [row()], 5520, 0, end)), '"4:0:480:60:100"');
});

test('T-24 the grid starts again at every bar', () => {
  // a grid of one beat in bar 4 (7/8, from 5520): 5520, 6000, 6480, 6960, and then the bar line at 7200
  assert.equal(time.snap(6010, 480), 6000);
  assert.equal(time.snap(7100, 480), 6960);
  assert.equal(time.snap(7201, 480), 7200);
  assert.equal(snapTick(6010, 1, PPQ, false, time), 6000);
  assert.equal(snapTick(6010.4, 1, PPQ, true, time), 6010);
  const model = parse('"4:490:240:60:100"', PPQ, time);
  assert.equal(quantizeRows(model, mergedRows(model), 480, STARTS[5]).notes[0].note.start, 480);
});

test('T-24 the length of a clip, a take and its bars', () => {
  assert.equal(clipEndBars(0, [{ at: 5400, length: 200 }], PPQ, 0, time), 4);
  assert.equal(takeBars([{ at: 5400, length: 200 }], PPQ, time), 4);
  const cut = selectRows([{ at: 100, length: 10 }, { at: 3840, length: 5000 }, { at: 7200, length: 10 }], 2, 4, PPQ, time);
  assert.deepEqual(cut, { rows: [{ at: 0, length: 3360 }], bars: 2 });
  assert.equal(clipTickAt([{ at: 1, length: 8 }], 4.5, time), 5520 + 840);
});

test('T-24 the metronome gives the first beat of every bar its accent', () => {
  const clicks = metronomeClicks(3840, 3600, PPQ, 0, 0, time).map((c) => [3840 + c.offset, c.accent]);
  assert.deepEqual(clicks, [[3840, true], [4320, false], [4800, false], [5280, false], [5520, true], [6000, false], [6480, false], [6960, false], [7200, true]]);
  const even = BarTicks.ofBeats(4, PPQ);
  assert.deepEqual(metronomeClicks(100, 4000, PPQ, 0, 0, even), metronomeClicks(100, 4000, PPQ, 0, 0, 4));
});

test('T-24 the step editor has the steps of the bar where the block starts', () => {
  assert.equal(stepsOfBlock('', 3.5), 14);
  assert.equal(stepsOfBlock('16', 3.5), 16);
  assert.equal(stepsPerBeat(12, 3), 4);
  assert.equal(beatOf(4, 12, 3), 'beat');
});

test('T-24 the roll of the Lite page gets the bars and the clock of the place where a clip starts', () => {
  const song = ['composition "x" { ample 4 tempo 120 meter 4/4 meter 3/4 at 5 tempo 60 at 5 }', 'midi-clip a at 5 for 2 {', '  notes "1:0:1:60:100"', '}', ''].join('\n');
  const [clip] = findClips(song);
  assert.equal(clip.at, 5);
  assert.equal(clip.clipBars.beats(1), 3);
  assert.equal(clip.places.secondsAt(2), 3);
  assert.equal(findClips(song.replace(' meter 3/4 at 5 tempo 60 at 5', ''))[0].clipBars, undefined);
  setBarBeats(4);
});
