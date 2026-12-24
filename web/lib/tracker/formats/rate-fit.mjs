// The twin of src/Ample.Tracker/Formats/RateFit.cs: the same names, the same order of work, the same bits.
import { trackerPlace } from '../model/enums.mjs';
import { TrackerNote, trackerNoteIsNote } from '../model/cell.mjs';

// The highest rate of a sample in an S3M.
export const rateFitMost = 65535;
const HighestNote = 108;

const halved = (rate, octaves) => (octaves === 0 ? rate : (rate + (1 << (octaves - 1))) >> octaves);

// How many times a rate is halved to fit.
export function rateFitOctaves(rate) {
  let octaves = 0;
  while (halved(rate, octaves) > rateFitMost) octaves++;
  return octaves;
}

const sampleAt = (number) => trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
  undefined, `sample ${number}`);

// Halves the rates that are too high and moves the notes that play these samples.
export function rateFitRun(d, losses) {
  let octaves = new Array(d.samples.length).fill(0), any = false;
  for (let i = 0; i < octaves.length; i++) {
    let rate = d.samples[i].c5Rate;
    octaves[i] = rateFitOctaves(rate);
    if (octaves[i] === 0) continue;
    any = true;
    let kept = halved(rate, octaves[i]);
    d.samples[i] = ({ ...d.samples[i], c5Rate: kept });
    if (d.samples[i].frames === 0 && d.samples[i].opl === null) continue;
    losses.add('Rates of samples over 65,535 Hz, which S3M does not have: they are halved until they fit, and the notes stand as many octaves higher.',
      sampleAt(i + 1), kept * (1 << octaves[i]) !== rate);
  }

  if (any) notes(d, octaves, losses);
}

// A note without a number plays the sample that the channel had last, so the patterns are walked in the order of the song.
function notes(d, octaves, losses) {
  let playing = new Array(d.channels.length).fill(0), moved = new Array(d.patterns.length).fill(null);
  for (let o of d.orders) {
    if (o < moved.length) moved[o] = pattern(d, o, moved[o], playing, octaves, losses);
  }

  for (let p = 0; p < moved.length; p++) {
    if (moved[p] !== null) continue;
    playing.fill(0);
    moved[p] = pattern(d, p, null, playing, octaves, losses);
  }
}

// Moves the notes of a pattern the first time, and looks the other times whether they are right then too. Gives how far each was moved.
function pattern(d, number, before, playing, octaves, losses) {
  let p = d.patterns[number], cells = [...p.cells], moved = before ?? new Array(cells.length).fill(0);
  for (let i = 0; i < cells.length; i++) {
    let c = cells[i], channel = i % p.channels;
    if (c.instrument > 0 && c.instrument <= octaves.length) playing[channel] = c.instrument;
    if (!trackerNoteIsNote(c.note)) continue;
    let up = playing[channel] === 0 ? 0 : octaves[playing[channel] - 1];
    let place = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, number, Math.floor(i / p.channels), channel + 1);
    if (before !== null) {
      if (up !== moved[i]) {
        losses.add('Notes without a sample that play one with such a rate at one time and another one later: they are right the first time only.',
          place, true);
      }

      continue;
    }

    moved[i] = up;
    if (up === 0) continue;
    let note = c.note + up * 12;
    if (note > HighestNote) losses.add('Notes that go above B-8 with the lower rate of their sample are left out.', place, true);
    cells[i] = note > HighestNote ? ({ ...c, note: TrackerNote.None, instrument: 0 }) : ({ ...c, note });
  }

  if (before === null) d.patterns[number] = ({ ...p, cells });
  return moved;
}
