// The arithmetic of looped playback in the sequencer workspace (pure, tested without a browser): bars and seconds, where the playhead is, when the loop
// comes round again. A "loop" is a stretch of the take, [start, end] in seconds; without one the whole take is the loop. @ample:loop

/** The length of a bar in seconds (four beats). */
import { barBeats } from './meter.mjs';
// A `time` below is the tempo of a song with one, or the places of the song (SongPlaces) or of the block that plays; a `scale` is the pixels of a bar or a BarAxis.
export const barSeconds = (tempo) => (barBeats() * 60) / Math.max(1, Number(tempo) || 120);

/** The stretch of a take that bars `at` to `at + bars - 1` cover, in seconds, kept inside the take. */
export function rangeSeconds(range, time, duration) {
  if (!range || !(range.bars >= 1)) return null;
  const from = secondsOfBar(range.at, time), to = secondsOfBar(range.at + range.bars, time);
  const start = Math.max(0, from);
  const end = Math.min(duration || Infinity, to);
  return end - start > 0.05 ? { start, end } : null;
}

/** Seconds into the take to the bar number with a fraction (bar 1 is the start). */
export const barAt = (seconds, time) => (isPlaces(time) ? time.barsAt(Math.max(0, seconds)) : 1 + Math.max(0, seconds) / barSeconds(time));

const isPlaces = (time) => typeof time?.barsAt === 'function';
/** Where a bar starts, in seconds into the take. */
export const secondsOfBar = (bar, time) => (isPlaces(time) ? time.secondsAt(bar) : (bar - 1) * barSeconds(time));

/**
 * Where the playhead is, `elapsed` seconds after it started at `offset`, in a loop [start, end] (or none: it plays to the end of the take and stops there).
 * @returns {number} seconds into the take
 */
export function positionAt(elapsed, offset, loop, duration) {
  if (!loop) return Math.min(duration, offset + elapsed);
  const length = loop.end - loop.start;
  const from = offset >= loop.end || offset < 0 ? loop.start : offset;
  const first = loop.end - from;
  if (elapsed < first) return from + elapsed;
  return loop.start + ((elapsed - first) % length);
}

/** Seconds from now until the loop comes round again (the next time the playhead is at the end of the loop), for a swap that must not be heard. */
export function untilNextReturn(elapsed, offset, loop) {
  if (!loop) return 0;
  const length = loop.end - loop.start;
  const from = offset >= loop.end || offset < 0 ? loop.start : offset;
  const first = loop.end - from;
  if (elapsed < first) return first - elapsed;
  return length - ((elapsed - first) % length);
}

/** Turns a drag on the ruler into a bar range (at least one bar), or null when it was a click. */
export function rangeFromDrag(startX, endX, scale, minPixels = 6) {
  if (Math.abs(endX - startX) < minPixels) return null;
  const a = Math.min(startX, endX), b = Math.max(startX, endX);
  const first = Math.floor(barsIn(a, scale)) + 1, last = Math.max(first, Math.ceil(barsIn(b, scale) - 1e-9));
  return { at: first, bars: last - first + 1 };
}

/** The bar a click on the ruler points at, with a fraction of a bar kept to a quarter. */
export const barOfClick = (x, scale) => 1 + Math.round(barsIn(Math.max(0, x), scale) * 4) / 4;

const barsIn = (x, scale) => (typeof scale === 'number' ? x / scale : scale.barAt(x) - 1);

/**
 * Where a take that does not repeat stops: at the end of the chosen stretch (seconds), else null (the take plays to its own end).
 * With repeating on, the stretch repeats and nothing stops it.
 */
export function stopAtOf(loop, looping, duration) {
  if (looping || !loop || !(loop.end > loop.start)) return null;
  const end = Math.min(loop.end, duration || Infinity);
  return end - loop.start > 0.05 ? end : null;
}

/**
 * The range while a drag over the ruler goes on: the dragged bars, or, when the pointer is back where it began (no range), the range
 * that was chosen before the drag, so a drag that returns to its start changes nothing.
 */
export function rangeWhileDragging(startX, endX, scale, prior = null, minPixels = 6) {
  const dragged = rangeFromDrag(startX, endX, scale, minPixels);
  return dragged ? { range: dragged, dragging: true } : { range: prior, dragging: false };
}
