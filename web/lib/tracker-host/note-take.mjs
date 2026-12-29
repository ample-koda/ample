// Notes between a tracker and the rest of a song: the notes outputs of the block and its notes input. The twin of src/Ample.Audio/Tracker/TrackerNoteTake.cs;
// both are tested with spec-tests/tracker-block/note-take.json.
import { barFraction } from '../meter.mjs';
import { curveAt, formatCurve, MAX_MICRO, MAX_POINTS, MAX_TEXT, parseCurve } from '../note-curves.mjs';
import { tieContinues } from '../note-frames.mjs';
import { emptyCell, trackerCell, TrackerEffect, trackerNoteIsNote, VolumeCommand } from '../tracker/model/cell.mjs';
import { TrackerFormat } from '../tracker/model/enums.mjs';
import { notesReach } from './tempo-map.mjs';

/** The most ticks in a quarter note that every reader of notes takes, and the ticks where an exact count would be more. */
export const MOST_PPQ = 1_000_000;
export const ROUND_PPQ = 960_000;
/** The channels of the core for notes from outside. */
export const OUTSIDE_CHANNELS = 64;
const MOST_NOTES = 200_000, MOST_BENDS = 400_000, BEND_STEP = 512;
const MICRO = 1_000_000n;
const clamp = (v, min, max) => Math.max(min, Math.min(max, v));
/** a x b / c rounded half up, exact: the product may be over 2^53. */
const scaled = (a, b, c) => Number(((BigInt(a) * BigInt(b)) + (BigInt(c) / 2n)) / BigInt(c));

/** The grid of a bar: the ticks of a quarter note, and how a frame becomes a tick (TrackerNoteTake.Grid). */
export function noteGrid(samplesPerBar, beatsPerBar, ppq = null) {
  const { quarters, over } = barFraction(beatsPerBar);
  const exact = samplesPerBar * over, own = ppq ?? (exact > MOST_PPQ ? ROUND_PPQ : exact);
  return {
    ppq: own, quarters, over, samplesPerBar,
    tick: (frame) => (exact === own ? frame * quarters : scaled(frame, quarters * own, exact)),
    frame: (tick) => scaled(tick, over * samplesPerBar, quarters * own),
  };
}

/** The pieces of the core as notes: a slide or a vibrato is one note with the pitches of its pieces. */
function joined(events) {
  const notes = [], open = new Map();
  for (const e of events) {
    const at = open.get(e.channel), before = at === undefined ? null : notes[at];
    if (e.tied && before && tieContinues(before.frame + before.frames, e.frame)) {
      before.pitches.push([e.frame - before.frame, (e.pitch - before.first.pitch) * 100 + e.cents - before.first.cents]);
      before.frames = e.frame + e.frames - before.frame;
      continue;
    }
    open.set(e.channel, notes.length);
    notes.push({ frame: e.frame, frames: Math.max(1, e.frames), first: e, pitches: [[0, 0]] });
  }
  return notes;
}

/**
 * The notes a block plays, in its own time. events: { frame, frames, channel, instrument, pitch, cents, velocity, pan, tied }, or what gives those of a placement;
 * places: trackerPlaces of run.mjs.
 */
export function notesOf(events, places) {
  const placed = [];
  let whole = typeof events === 'function' ? [] : joined(events);
  for (const [part, { start, end }] of places.parts.entries()) {
    if (typeof events === 'function') whole = joined(events(part));
    const origin = places.restart ? start : 0;
    for (const note of whole) {
      const from = note.frame + origin;
      if (from < start || from >= end) continue;   // a note that began before the placement is not struck in its middle
      placed.push({ ...note, frame: from, frames: Math.min(from + note.frames, end) - from });
    }
  }
  return placed.sort((a, b) => a.frame - b.frame || a.first.channel - b.first.channel || a.first.pitch - b.first.pitch);
}

function thin(points) {
  for (;;) {
    let least = -1, error = Number.MAX_VALUE;
    for (let i = 1; i < points.length - 1; i++) {
      const [a, va] = points[i - 1], [b, vb] = points[i + 1];
      const off = Math.abs(points[i][1] - (va + ((vb - va) * (points[i][0] - a)) / (b - a)));
      if (off < error) { least = i; error = off; }
    }
    const tooMany = points.length > MAX_POINTS || formatCurve(points).length > MAX_TEXT;
    if (least < 0 || (!tooMany && error > 0.5)) return;
    points.splice(least, 1);
  }
}

function curveOf(note, grid, song) {
  const points = [], bar = grid.samplesPerBar * grid.over;
  for (const [at, cents] of note.pitches) {
    const micro = song ? evenRound((song.quartersAt(note.frame + at) - song.quartersAt(note.frame)) * 1e6) : scaled(at, BigInt(grid.quarters) * MICRO, bar);
    const place = Math.min(micro, MAX_MICRO), value = clamp(cents, -2400, 2400);
    if (points.length && points[points.length - 1][0] === place) points[points.length - 1] = [place, value];
    else points.push([place, value]);
  }
  if (points.every((p) => p[1] === 0)) return null;
  thin(points);
  return formatCurve(points);
}

const beatsOf = (ticks, ppq) => scaled(ticks, MICRO, ppq) / 1_000_000;

/** The take of a notes output, as the object a midi-clip take holds: { ppq, notes }. midiChannel gives 1 to 16 for an instrument. */
export function encodeNotes(notes, clock, midiChannel) {
  // in a song with later tempos or meters a tick is a millionth of a quarter note on its clock: every frame has its own
  const { song = null } = clock, grid = song ? { ppq: 1_000_000 } : noteGrid(clock.samplesPerBar, clock.beatsPerBar), pieces = [], bar = grid.samplesPerBar;
  for (const note of notes) {
    const end = note.frame + note.frames;
    for (let from = note.frame; from < end;) {
      if (song) {
        const { bar: at, microbeats: tick } = song.placeOf(from), next = song.barStart(at + 1), to = Math.min(end, next);
        const last = to === next ? evenRound(song.beatsInBar(at) * 1e6) : song.placeOf(to).microbeats;
        pieces.push({ bar: at, tick, ticks: Math.max(1, last - tick), tie: from !== note.frame, note });
        from = to;
        continue;
      }
      const n = Math.trunc(from / bar), to = Math.min(end, (n + 1) * bar), tick = grid.tick(from - n * bar), last = grid.tick(to - n * bar);
      pieces.push({ bar: n + 1, tick, ticks: Math.max(1, last - tick), tie: from !== note.frame, note });
      from = to;
    }
  }
  pieces.sort((a, b) => a.bar - b.bar || a.tick - b.tick || a.note.first.pitch - b.note.first.pitch || a.note.first.channel - b.note.first.channel);
  return {
    ppq: grid.ppq,
    notes: pieces.map(({ bar: at, tick, ticks, tie, note }) => {
      const e = note.first;
      const out = {
        bar: at, pitch: e.pitch, beat: beatsOf(tick, grid.ppq), beats: beatsOf(ticks, grid.ppq), velocity: e.velocity,
        tick, ticks, ppq: grid.ppq, channel: midiChannel(e.instrument) - 1,
      };
      if (tie) out.tie = true;
      if (e.pan !== 0) out.pan = e.pan;
      if (e.cents !== 0) out.fine = e.cents;
      const curve = !tie && note.pitches.length > 1 ? curveOf(note, grid, song) : null;
      if (curve) out.curves = { pitch: curve };
      return out;
    }),
  };
}

const evenRound = (v) => { const f = Math.floor(v), d = v - f; return d > 0.5 || (d === 0.5 && f % 2 !== 0) ? f + 1 : f; };   // Math.Round of .NET

function read(take, clock) {
  const notes = [], pieces = [], perBeat = clock.samplesPerBar / clock.beatsPerBar;
  let other = 0;
  for (const n of (take.notes ?? []).slice(0, MOST_NOTES)) {
    const line = (n.bar - 1) * clock.samplesPerBar;
    let start, end;
    if (n.tick !== undefined && n.ticks !== undefined && n.ppq !== undefined) {
      const grid = noteGrid(clock.samplesPerBar, clock.beatsPerBar, Math.max(1, n.ppq));
      start = line + grid.frame(n.tick); end = line + grid.frame(n.tick + n.ticks);
    } else {
      const beat = n.beat ?? 0, beats = n.beats ?? clock.beatsPerBar;
      start = line + evenRound(beat * perBeat); end = line + evenRound((beat + beats) * perBeat);
    }
    const tied = n.tie === true;
    if (!tied && n.curves && Object.keys(n.curves).some((lane) => lane !== 'pitch')) other++;
    if (start < 0) continue;
    pieces.push({
      start, end: Math.max(start + 1, end), pitch: clamp(n.pitch, 0, 127), velocity: clamp(n.velocity ?? 96, 1, 127),
      channel: n.channel === undefined ? 0 : clamp(n.channel + 1, 0, 16), tied, fine: clamp(n.fine ?? 0, -2400, 2400), pan: clamp(n.pan ?? 0, -100, 100),
      curves: [{ at: start, points: parseCurve(n.curves?.pitch ?? '', -2400, 2400) ?? [] }],   // of every piece that has one; the first is always there
    });
  }
  const last = new Map();
  for (const p of pieces.sort((a, b) => a.start - b.start || a.pitch - b.pitch || a.channel - b.channel)) {
    const key = p.pitch * 32 + p.channel, at = last.get(key);
    if (p.tied && at !== undefined && tieContinues(notes[at].end, p.start)) {
      notes[at].end = p.end;
      if (p.curves[0].points.length > 0) notes[at].curves.push(p.curves[0]);   // a piece without a curve of its own goes on with the one before it
      continue;
    }
    last.set(key, notes.length);
    const { tied, ...note } = p;
    notes.push(note);
  }
  return { notes, other };
}

/** -100 to 100 as the module's own effect counts it. */
const panOf = (pan, format) => (format === TrackerFormat.S3m ? Math.trunc(((pan + 100) * 128 + 100) / 200) : Math.min(255, Math.trunc(((pan + 100) * 256 + 100) / 200)));
const centsAt = (curve, frame, perBeat, fine) => fine + Math.floor(curveAt(curve.points, Math.trunc(((frame - curve.at) * 1e6) / perBeat)) + 0.5);

/** The pitch curve in steps: the core takes a bend at its next tick, which is longer. off: the release of the note. */
function bend(bends, { curves, end, fine }, first, off, perBeat) {
  let now = first.cents;
  curves.forEach(({ at, points }, i) => {
    if (points.length === 0) return;
    const to = Math.min(end, curves[i + 1]?.at ?? end), done = at + Math.trunc((points.at(-1)[0] * perBeat) / 1e6) + BEND_STEP;
    for (let frame = i === 0 ? at + BEND_STEP : at; frame < to; frame += BEND_STEP) {
      const cents = centsAt(curves[i], frame, perBeat, fine);
      if (cents !== now) bends.push({ bend: { ...first, frame, cents }, off });
      now = cents;
      if (frame >= done) break;
    }
  });
}

/**
 * The notes input as notes of the core: [{ frame, channel, cell, off, cents }]; a pitch curve is an empty cell with a new bend for every step of it. take: { ppq, notes };
 * settings: of readTrackerSettings; format: of the module (S3M counts a pan to 128, the others to 256); warnings takes the texts of what is lost.
 */
export function decodeNotes(take, settings, places, clock, format, warnings) {
  // bends: a bend and the release of its note; one that is cut short bends no further
  const { notes, other } = read(take, clock), played = [], bends = [], perBeat = clock.samplesPerBar / clock.beatsPerBar;
  const busyUntil = new Array(OUTSIDE_CHANNELS + 1).fill(0), since = new Array(OUTSIDE_CHANNELS + 1).fill(0), last = new Array(OUTSIDE_CHANNELS + 1).fill(0);
  const reach = places.restart ? notesReach(clock.song, places) : 0;
  let cut = 0, outside = 0, straight = 0;
  for (const given of notes) {
    const { start, end, pitch, velocity, channel, pan, fine, curves } = given;
    if (!(places.restart ? start < reach : places.parts.some((p) => start >= p.start && start < p.end))) continue;
    const note = pitch + 1;
    if (!trackerNoteIsNote(note)) { outside++; continue; }
    let free = 0;
    for (let c = 1; c <= OUTSIDE_CHANNELS && free === 0; c++) if (busyUntil[c] <= start) free = c;
    if (free === 0) {
      free = 1;
      for (let c = 2; c <= OUTSIDE_CHANNELS; c++) if (since[c] < since[free]) free = c;
      played[last[free]].frame = start;
      cut++;
    }
    const instrument = clamp(channel > 0 ? settings.routing.instrumentOf(channel, settings.instrument) : settings.instrument, 1, 255);
    const [effect, param] = pan === 0 ? [TrackerEffect.None, 0] : [TrackerEffect.Panning8, panOf(pan, format)], cents = centsAt(curves[0], start, perBeat, fine);
    played.push({ frame: start, channel: free, cell: trackerCell(note, instrument, VolumeCommand.Volume, Math.trunc((velocity * 128 + 127) / 254), effect, param), off: false, cents });
    const off = { frame: end, channel: free, cell: emptyCell, off: true, cents: 0 };
    last[free] = played.length;
    played.push(off);
    if (bends.length < MOST_BENDS) bend(bends, given, { frame: start, channel: free, cell: emptyCell, off: false, cents }, off, perBeat);
    else if (curves.some((c) => c.points.length > 1)) straight++;
    busyUntil[free] = end; since[free] = start;
  }
  for (const one of bends) if (one.bend.frame < one.off.frame) played.push(one.bend);
  if (cut > 0) warnings.push(`More than ${OUTSIDE_CHANNELS} notes sound at once: ${cut} were cut short by newer ones. (AMP7124)`);
  if (outside > 0) warnings.push(`${outside} notes are higher than a tracker can play (B-9) and are left out. (AMP7124)`);
  if (straight > 0) warnings.push(`There are too many pitch curves: ${straight} notes keep the pitch they start with. (AMP7124)`);
  if (other > 0) warnings.push(`${other} notes have a curve that is not of the pitch; a tracker plays only that of the pitch. (AMP7124)`);
  return played.sort((a, b) => a.frame - b.frame || a.channel - b.channel || (a.off ? 0 : 1) - (b.off ? 0 : 1));
}

/** What the notes output cannot say, as sentences for the warnings. */
export const lossSentences = (losses) => losses.map((l) => `The notes output leaves out ${l.what}: ${l.count} times. (AMP7124)`);
