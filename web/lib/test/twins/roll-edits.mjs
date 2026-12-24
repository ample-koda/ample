// The note edits of the piano roll that are not a drag (native: RollEdits.cs). A note is [start, length, pitch, velocity] in beats from bar 1.
import { duplicateRows, mergedRows, quantizeRows, repeatAt, sliceRow } from '../../lite-gestures.mjs';
import { sliceNote, velocityRamp } from '../../lite-roll-model.mjs';
import { BarTicks } from '../../bar-ticks.mjs';
import { barBeats, setBarBeats } from '../../meter.mjs';
import { parse, pasteNotes } from '../../notes-model.mjs';

const PPQ = 1_000_000, END = 1000 * PPQ, ticks = (beats) => Math.round(beats * PPQ);
const row = ([start, length, pitch, velocity]) => ({ at: ticks(start), length: ticks(length), pitch, velocity });
const model = (notes) => pasteNotes(parse('', PPQ), notes.map(row));
const notesOf = (m) => mergedRows(m).map((r) => [r.at / PPQ, r.length / PPQ, r.pitch, r.velocity]);
const inMeter = (beats, run) => {
  const before = barBeats();
  setBarBeats(beats);
  try { return run(); } finally { setBarBeats(before); }
};
const first = (notes) => Math.min(...notes.map(([start]) => start));

export default {
  paste: ({ notes, at, beatsPerBar }) => inMeter(beatsPerBar, () => notesOf(pasteNotes(parse('', PPQ), notes.map(row), ticks(at) - ticks(first(notes))))),
  duplicate: ({ notes, beatsPerBar }) => inMeter(beatsPerBar, () => {
    const m = model(notes);
    return notesOf(duplicateRows(m, mergedRows(m), END)).slice(notes.length);
  }),
  quantize: ({ notes, grid, beatsPerBar }) => inMeter(beatsPerBar, () => {
    const m = model(notes);
    return notesOf(quantizeRows(m, mergedRows(m), grid * PPQ, END));
  }),
  repeatAt: ({ notes, others, grid, beatsPerBar }) => {
    const spans = (list) => list.map(([start, length]) => ({ at: ticks(start), length: ticks(length) }));
    return repeatAt(spans(notes), spans(others), ticks(grid), BarTicks.ofBeats(beatsPerBar, PPQ)) / PPQ;
  },
  split: ({ note, at }) => {
    const m = model([note]), next = sliceRow(m, mergedRows(m)[0], ticks(at), sliceNote);
    return next === m ? null : notesOf(next);
  },
  ramp: ({ starts, from, to }) => velocityRamp(starts.map((at, index) => ({ at, index })), from[0], from[1], to[0], to[1]),
};
