// The later tempos of the song for a tracker block with "tempo song": the twin of src/Ample.Audio/Tracker/TrackerTempoMap.cs. The clock is a SongClock (web/lib/song-clock.mjs)
// from the first bar of the block. A point { steady, frame } says where a place of the first tempo is played.
const STEPS_IN_A_RAMP = 128;

// Math.Round of .NET for a value from 0
const evenRound = (v) => { const f = Math.floor(v), d = v - f; return d > 0.5 || (d === 0.5 && f % 2 !== 0) ? f + 1 : f; };

/** The frame after which the tempo of a clock does not change any more; 0 with one tempo. */
export const steadyFrom = (song) => (!song || song.isConstant ? 0 : Math.max(0, Math.ceil(song.stretches[song.stretches.length - 1].frame) - song.zero));

/** The points of a clock; none when the tempo stays what it is where the block starts. */
export function tempoMapOf(song) {
  const steady = steadyFrom(song);
  if (steady <= 0) return [];
  const quarter = song.framesPerQuarterAt(0), points = [{ steady: 0, frame: 0 }];
  const add = (frame) => {
    const next = { steady: evenRound(song.quartersAt(frame) * quarter), frame }, last = points[points.length - 1];
    if (next.steady > last.steady && next.frame > last.frame) points.push(next);
  };
  let start = 0;
  for (let bar = 1; start < steady; bar++) {
    const end = song.barStart(bar + 1), middle = Math.trunc((start + end) / 2), half = (song.quartersAt(start) + song.quartersAt(end)) / 2;
    const moves = Math.abs(song.quartersAt(middle) - half) * quarter > 0.6;   // more than the half frame of a bar with an odd length
    for (let i = 1; moves && i < STEPS_IN_A_RAMP; i++) add(start + Math.trunc(((end - start) * i) / STEPS_IN_A_RAMP));
    add(end);
    start = end;
  }
  // the last tempo goes on: long enough that its slope is exact over hours, and not longer than the core takes
  const slowest = Math.max(1, song.framesPerQuarterAt(start) / quarter);
  add(start + Math.trunc(Math.min(2 ** 24, 2 ** 26 * Math.min(1, 1 / slowest))));
  return points;
}

// a place of one of the two times in the other; behind the last point its slope goes on
function between(points, at, x, y) {
  if (points.length === 0) return at;
  let low = 0, high = points.length - 2;
  while (low < high) {
    const middle = Math.trunc((low + high + 1) / 2);
    if (points[middle][x] <= at) low = middle; else high = middle - 1;
  }
  const a = points[low], b = points[low + 1];
  return a[y] + ((at - a[x]) * (b[y] - a[y])) / (b[x] - a[x]);
}

/** The notes of the first placement at another place of the song: every one keeps its beat. from, to: the clocks of the two placements. */
export function notesMoved(notes, from, to) {
  if (notes.length === 0) return notes;
  const a = tempoMapOf(from), b = tempoMapOf(to), tempo = to.framesPerQuarterAt(0) / from.framesPerQuarterAt(0);
  return notes.map((n) => ({ ...n, frame: evenRound(between(b, between(a, n.frame, 'frame', 'steady') * tempo, 'steady', 'frame')) }))
    .sort((p, q) => p.frame - q.frame || p.channel - q.channel || (p.off ? 0 : 1) - (q.off ? 0 : 1));
}

/** How far the notes of the first placement are needed when each placement begins the module again: as many beats as the one with the most has. */
export function notesReach(song, places) {
  if (steadyFrom(song) <= 0 || places.parts.length < 2) return places.longest;
  const quarters = Math.max(...places.parts.map((p) => song.quartersAt(p.end) - song.quartersAt(p.start)));
  return Math.ceil(between(tempoMapOf(song), quarters * song.framesPerQuarterAt(0), 'steady', 'frame'));
}
