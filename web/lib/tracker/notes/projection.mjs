// The twin of src/Ample.Tracker/Notes/Projection.cs: the same names, the same order of work, the same bits.
import { checkToken } from '../base.mjs';
import { trackerPlace } from '../model/enums.mjs';
import { TrackerLimitsK } from '../model/limits.mjs';
import { trackerNoteTrack, trackerProjection } from '../model/notes.mjs';
import { ClipGrid } from './clip-grid.mjs';
import { clipNotesJoined, clipNotesTextOf } from './clip-notes.mjs';
import { NoteLosses } from './note-losses.mjs';
import { NoteTimeline } from './note-timeline.mjs';
import { rowWalkAll } from '../playing/row-walk.mjs';
import { Score } from '../playing/score.mjs';

// Turns the notes of a plan into tracks of clip text.
export const Projection = {
  // What one clip takes.
  MostNotes: 100_000,
  MostText: 4_000_000,
};

export function projectionOf(plan, options, token) {
  if (options.ppq < 1 || options.ppq > 960_000) throw new RangeError('Ppq is outside 1 to 960000.');
  if (options.beatsPerBar < 1 || options.beatsPerBar > 64) throw new RangeError('BeatsPerBar is outside 1 to 64.');
  if (options.tempoTenThousandths < 0) throw new RangeError('TempoTenThousandths is below 0.');
  if (options.bendRange < 0 || options.bendRange > 24) throw new RangeError('BendRange is outside 0 to 24.');
  let score = plan.score ?? new Score(plan.module, plan.options, TrackerLimitsK.Default);
  let losses = new NoteLosses();
  let tempo = projectionTempoOf(plan, score, losses, token);
  let grid = new ClipGrid(options.ppq, options.beatsPerBar, options.tempoTenThousandths > 0
    ? options.tempoTenThousandths : tempo[0].tempo, score.rate);
  let notes = clipNotesJoined(NoteTimeline.of(plan, token));
  return trackerProjection(projectionTracks(plan, options, grid, notes, losses, token), projectionSteps(tempo), losses.all());
}

const projectionSteps = (tempo) => tempo.map((s) => ({ frame: s.frame, tempoTenThousandths: s.tempo, rowsPerBeat: s.rowsPerBeat }));

// Walks the rows for the tempo and for what notes leave out.
export function projectionTempoOf(plan, score, losses, token) {
  let steps = [];
  let rows = rowWalkAll(score, plan, token);
  let tempo = 0, beat = 0;
  for (let i = 0; i < rows.length; i++) {
    let row = rows[i];
    losses.row(score.module, row);
    let perBeat = score.beatOf(row.pattern);
    let now = ClipGrid.tempoOf(score.profile.tempo, row.tempoTenThousandths, row.speed, perBeat, score.options.tempoFactor);
    if (now === tempo && perBeat === beat) continue;
    steps.push(tempoStep(row.frame, now, perBeat));
    tempo = now;
    beat = perBeat;
  }

  if (steps.length === 0) steps.push(tempoStep(0, 1_250_000, 4));
  return steps;
}

export function projectionTracks(plan, options, grid, notes, losses, token) {
  let all = new Map();
  let keys = [];
  for (let i = 0; i < notes.length; i++) {
    if (i % 1024 === 0) checkToken(token);
    let note = notes[i];
    let instrument = options.splitByInstrument ? note.instrument : 0, key = note.channel * 65536 + instrument;
    if (!all.has(key)) {
      all.set(key, new TrackText(note.channel, instrument));
      keys.push(key);
    }

    let track = all.get(key);
    let place = trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
      note.channel);
    if (track.count >= Projection.MostNotes || track.length >= Projection.MostText) {
      losses.add('notes over the limit of a clip', place);
      continue;
    }

    let wide = false;
    for (let k = 0; k < note.cents.length; k++) wide = wide || Math.abs(note.cents[k]) > options.bendRange * 100;
    if (wide) losses.add('bends over the range', place);
    let text = clipNotesTextOf(note, grid, options.bendRange, i % 2_000_000 + 1);
    if (track.length + text.length >= Projection.MostText) {
      losses.add('notes over the limit of a clip', place);
      continue;
    }

    if (track.count > 0) track.text.push(' ');
    track.text.push(text);
    track.length += text.length + 1;
    track.count++;
  }

  let tracks = [];
  keys.sort((a, b) => a - b);
  for (const key of keys) {
    let track = all.get(key);
    let name = projectionNameOf(plan.module, track.channel, track.instrument);
    tracks.push(trackerNoteTrack(track.channel, track.instrument, name, track.text.join(''), options.ppq));
  }

  return tracks;
}

// What a person calls the track: the name of the instrument or the sample, or else that of the channel.
export function projectionNameOf(module, channel, instrument) {
  let name = '';
  if (instrument > 0 && instrument <= module.instruments.length) name = module.instruments[instrument - 1].name;
  else if (instrument > 0 && module.instruments.length === 0
    && instrument <= module.samples.length) name = module.samples[instrument - 1].name;
  else if (instrument === 0 && channel <= module.channels.length) name = module.channels[channel - 1].name;
  name = name.trim();
  if (name.length > 0) return name;
  return instrument > 0 ? `Channel ${channel}, instrument ${instrument}` : `Channel ${channel}`;
}

// From this frame on the song has this tempo.
export function tempoStep(frame, tempo, rowsPerBeat) {
  return { frame, tempo, rowsPerBeat };
}

// The text of a track while it grows. A note over a bar line is one note here.
export class TrackText {
  channel = 0;
  instrument = 0;
  text = [];
  count = 0;
  length = 0;

  constructor(channel, instrument) {
    this.channel = channel;
    this.instrument = instrument;
  }
}
