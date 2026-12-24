/** Converts the server's bounded, paired SMF note data into song-timeline events for local instruments. */
import { barBeats } from './meter.mjs';

// the stretches of the file that are heard: { at: the bar of the song, from: the bar of the file from 0, bars }. A second placement goes on in the file (bar 9 plays its bar 9), as the engine's
// midi block does; with `placements restart` every placement begins with the first bar
function stretchesOf(parts, again) {
  const sorted = [...parts].sort((a, b) => a.at - b.at), origin = sorted[0].at, made = [];
  for (const part of sorted) {
    const last = made.at(-1);
    if (!again && last && last.at + last.bars === part.at) last.bars += part.length;   // two that touch are one: a note goes on over the seam
    else made.push({ at: part.at, from: again ? 0 : part.at - origin, bars: part.length });
  }
  return made;
}

// beatsPerBar: the quarters of a bar of the midi block's notes (nodeBarBeats of midi-meter.mjs: the song's meter from ample 3 on, 4 in an older block); again: the block says placements restart
export function midiSourceEvents(data, parts, fallbackBars, beatsPerBar = barBeats(), again = false) {
  const ppq = Number(data?.ppq);
  if (!Number.isInteger(ppq) || ppq < 1 || data?.truncated || !Array.isArray(data?.notes)) return null;
  const placements = (parts?.length ? parts : [{ at: 1, length: fallbackBars }]).map((part) => ({ at: Number(part.at), length: Number(part.length) }));
  if (placements.some(({ at, length }) => !Number.isInteger(at) || at < 1 || !Number.isInteger(length) || length < 1)) return null;
  const events = [], ticksPerBar = ppq * beatsPerBar;
  for (const { at, from, bars } of stretchesOf(placements, again)) {
    const first = from * ticksPerBar, limit = first + ticksPerBar * bars;
    for (const note of data.notes) {
      const start = Number(note.start), end = Number(note.end), pitch = Number(note.pitch), velocity = Number(note.velocity);
      if (![start, end, pitch, velocity].every(Number.isFinite) || start < 0 || end <= start || pitch < 0 || pitch > 127) return null;
      if (start >= limit || end <= first) continue;
      // a note that began before this stretch goes on in it: a piece that is not struck again, as the engine marks it
      const begin = Math.max(start, first), own = begin - first, localBar = Math.floor(own / ticksPerBar);
      events.push({
        bar: at + localBar, beat: (own % ticksPerBar) / ppq, beats: (Math.min(end, limit) - begin) / ppq, pitch, velocity, pan: 0, ...(start < first ? { tie: true } : {}),
      });
    }
  }
  events.sort((a, b) => a.bar - b.bar || a.beat - b.beat || a.pitch - b.pitch);
  return events;
}
