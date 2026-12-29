// A tracker block in a song with later tempos or meters: the clock of the song on its way to a worker, the bar lines of a window, and what the build does to the notes and
// the curves of a block there (src/Ample.Audio/Engine/RenderClock.cs, ClockNotes.cs, ClockText.cs). A song of one tempo has no clock here (clock.song is not set), so
// nothing of it comes past these functions.
import { splitAutoPoints } from '../auto-points.mjs';
import { scaleCurve } from '../note-curves.mjs';
import { onSpan, spanOf } from '../render-clock.mjs';
import { SongClock } from '../song-clock.mjs';

const MICRO = 1_000_000, LAST_BAR = 65536;
const evenRound = (v) => { const f = Math.floor(v), d = v - f; return d > 0.5 || (d === 0.5 && f % 2 !== 0) ? f + 1 : f; };   // Math.Round of .NET

/** A clock for postMessage, which drops the class of a SongClock: the song it is made from and the bar where it starts. */
export const sentClock = (clock) => (clock?.song ? { ...clock, song: { project: clock.song.project, first: clock.song.first } } : clock);

/** The clock that sentClock sent, made again. */
export const openClock = (clock) => (clock?.song ? { ...clock, song: SongClock.of(clock.song.project, clock.rate).from(clock.song.first + 1) } : clock);

/** The frame of the song where a bar begins; the clock is that of a block that starts at bar origin. */
export const songLine = (clock, origin, bar) => (clock.song ? clock.song.zero + clock.song.barStart(bar - origin + 1) : (bar - 1) * clock.samplesPerBar);

/** A window of the song as renderTracker takes it. */
export function songRange(clock, origin, firstBar, bars, outputs) {
  const from = songLine(clock, origin, firstBar);
  return { lead: songLine(clock, origin, origin), from, frames: songLine(clock, origin, firstBar + bars) - from, outputs };
}

/** The bars that a block sounds in, from 1, and how many it has. */
function barsOf(parts, bars) {
  if (!parts || parts.length === 0) return { count: Math.max(1, bars), sounds: () => true };
  const origin = Math.min(...parts.map((p) => p.at)), all = parts.map((p) => [p.at - origin + 1, p.at - origin + p.length]);
  return { count: Math.max(1, ...all.map(([, last]) => last)), sounds: (bar) => all.some(([first, last]) => bar >= first && bar <= last) };
}

const micros = (value) => (typeof value === 'number' && Math.abs(value) < MICRO ? evenRound(value * MICRO) : null);

/**
 * The notes input of a block as the build gives it to the tracker: all its bars are one long bar, and a note stands in it at the frame that the clock of the song gives
 * (ClockNotes.Rewrite). take: { ppq, notes }; parts, bars: of the block. Gives { take, clock }, the clock being that of the one bar.
 */
export function notesOnSong(take, clock, parts, bars) {
  const { song } = clock, { count, sounds } = barsOf(parts, bars), { frames, beats } = spanOf(song, count), notes = [];
  for (const note of take.notes ?? []) {
    const bar = Number.isInteger(note.bar) ? note.bar : 1;
    if (bar < 1 || bar > count || !sounds(bar)) continue;
    const at = Math.max(0, micros(note.beat) ?? 0), length = micros(note.beats) ?? Math.max(0, evenRound(song.beatsInBar(bar) * MICRO) - (micros(note.beat) ?? 0));
    const start = song.frameOf(bar, at), end = Math.max(start + 1, song.frameOf(bar, at + Math.max(0, length)));
    if (start >= frames) continue;
    // the ticks of an imported file count bars of the file; the beats say the same place on this clock
    const { tick: _tick, ticks: _ticks, ppq: _ppq, curves, ...rest } = note;
    const made = { ...rest, bar: 1, beat: onSpan(start, frames, beats) / MICRO, beats: onSpan(end - start, frames, beats) / MICRO };
    const place = (m) => onSpan(song.frameOf(bar, at + m) - start, frames, beats);
    if (curves) made.curves = Object.fromEntries(Object.entries(curves).map(([lane, text]) => [lane, typeof text === 'string' ? moved(text, place) : text]));
    notes.push(made);
  }
  return { take: { ...take, notes }, clock: { ...clock, samplesPerBar: frames, beatsPerBar: beats } };
}

// a curve in a note counts beats from its start; sixteen long places can pass the longest text of a curve, and three decimals of a beat are then exact enough
function moved(text, place) {
  const made = scaleCurve(text, place);
  return made === text ? scaleCurve(text, (m) => Math.trunc((place(m) + 500) / 1000) * 1000) : made;
}

// enough digits that the reader finds the same frame
const seconds = (frame, rate) => `${Number((frame / rate).toFixed(10))}s`;
const whole = (text, least) => (/^[0-9]+$/.test(text) && Number(text) >= least && Number(text) <= LAST_BAR ? Number(text) : null);

/** A curve with the places it counts in bars as seconds on the clock of the song (ClockText.Rewrite); any other text stays as it is, and its reader says what is wrong. */
export function curveOnSong(text, song) {
  const t = String(text ?? '').trim(), call = /^(auto|lfo|env)\((.*)\)$/s.exec(t);
  if (!song || song.isConstant || !call) return text;
  const point = (bars) => seconds(evenRound(song.frameAt(bars)), song.rate), points = [];
  if (call[1] === 'auto') {
    for (const { position, value } of splitAutoPoints(t, true) ?? []) {
      const at = position.trim();
      if (/s$/i.test(at)) { points.push(`${at}:${value.trim()}`); continue; }
      const bars = /^\+?(\d+(?:\.\d*)?|\.\d+)(e[+-]?\d+)?$/i.test(at) ? Number(at) : NaN;
      if (!(bars >= 1) || bars > LAST_BAR) return text;
      points.push(`${point(bars)}:${value.trim()}`);
    }
  } else {
    const words = call[2].split(',').map((w) => w.trim());
    if (call[1] === 'lfo') {
      const period = words.length === 3 ? whole(words[0], 2) : null;
      if (period === null || period % 2 !== 0) return text;
      for (let bar = 1, n = 0; bar <= 257; bar += period / 2, n++) points.push(`${point(bar)}:${words[n % 2 === 0 ? 1 : 2]}`);
    } else {
      const [start, rise, hold, fall] = [1, 1, 0, 1].map((least, i) => whole(words[i] ?? '', least));
      if (words.length !== 6 || [start, rise, hold, fall].includes(null) || start + rise + hold + fall > LAST_BAR) return text;
      points.push(`${point(start)}:${words[4]}`, `${point(start + rise)}:${words[5]}`);
      if (hold > 0) points.push(`${point(start + rise + hold)}:${words[5]}`);
      points.push(`${point(start + rise + hold + fall)}:${words[4]}`);
    }
  }
  return points.length === 0 ? text : `auto(${points.join(', ')})`;
}
