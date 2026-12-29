// The patterns and the notes of a tracker block on the bars of its song: what the arrangement draws. The twin of src/Ample.Engine/Tracker/TrackerArrangement.cs. The borders
// come from the walk through the module, so a break, a jump and a change of tempo stand where they are heard.
import { limits, TrackerPlayer, trackerNotes, trackerTimeline } from '../tracker/index.mjs';
import { prepareTracker } from './prepared.mjs';
import { planOf } from './run.mjs';
import { barsFor } from './tempo.mjs';

const MOST_SPANS = 20_000, MOST_NOTES = 200_000;

const patternName = (module, pattern) => module.patterns[pattern]?.name.trim() || String(pattern);
/** A channel by its number, with its name when it has one. */
export const channelName = (module, channel) => `${channel} ${module.channels[channel - 1]?.name.trim() ?? ''}`.trim();

/** How long a block without a placement is in bars: what it says itself, or as long as the module. */
export function barsOf(block, loaded, clock, signal = null) {
  if (block.parts?.length > 0) return 1;
  if (/^\d+$/.test(block.params.bars ?? '') && Number(block.params.bars) > 0) return Number(block.params.bars);
  const { end, ...own } = block.params, one = prepareTracker({ ...block, params: end === 'loop' ? own : block.params }, loaded, clock, 1, null, limits.default, signal);
  return barsFor(one.plan.lengthFrames, clock);
}

/**
 * state: { block, loaded, clock }, as trackerState gives it. Gives { spans: [{ order, pattern, name, at, bars }], channels: [{ name, notes: [{ at, bars, pitch }] }] }, at in
 * bars from the start of the block's first placement (0 is its first bar line). It throws when the block cannot play.
 */
export function trackerArrangement({ block, loaded, clock }, signal = null) {
  const prepared = prepareTracker(block, loaded, clock, barsOf(block, loaded, clock, signal), null, limits.default, signal), { places, module } = prepared;
  const { song = null, samplesPerBar: bar } = clock, spans = [], channels = new Map();
  const place = (from, to) => (song ? { at: song.barsAt(from) - 1, bars: song.barsAt(to) - song.barsAt(from) } : { at: from / bar, bars: (to - from) / bar });
  let count = 0, plan = null, rows = [], notes = [];
  for (const [part, { start, end }] of places.parts.entries()) {
    // a placement that begins again at another tempo of the song has rows and notes of its own
    if (plan !== planOf(prepared, part)) {
      plan = planOf(prepared, part);
      rows = trackerTimeline.rows(plan, signal);
      notes = trackerNotes.events(plan, signal);
    }
    const shift = places.restart ? start : 0;   // with "placements restart" the module begins at every placement, else it goes on with the song
    for (let i = 0; i < rows.length;) {
      const { order, pattern, pass, frame } = rows[i];
      let next = i + 1;
      // a pattern that jumps back to an earlier row of itself is still the same stretch; the same order again after another one is not
      while (next < rows.length && rows[next].order === order && rows[next].pattern === pattern && rows[next].pass === pass) next++;
      const from = Math.max(start, frame + shift), to = Math.min(end, (next < rows.length ? rows[next].frame : plan.lengthFrames) + shift);
      if (from < to && spans.length < MOST_SPANS) spans.push({ order, pattern, name: patternName(module, pattern), ...place(from, to) });
      i = next;
    }
    for (const note of notes) {
      const from = Math.max(start, note.frame + shift), to = Math.min(end, note.frame + note.frames + shift);
      if (from >= to || ++count > MOST_NOTES) continue;
      if (!channels.has(note.channel)) channels.set(note.channel, []);
      channels.get(note.channel).push({ ...place(from, to), pitch: note.pitch });
    }
  }
  return { spans, channels: [...channels].sort(([a], [b]) => a - b).map(([channel, list]) => ({ name: channelName(module, channel), notes: list })) };
}

/** The notes of a channel as one line for an SVG path, x in bars and y from 0 (the highest note) to 1 (the lowest); '' without notes. */
export function notesPath(notes, width, height) {
  if (notes.length === 0) return '';
  const x = typeof width === 'function' ? width : (bars) => bars * width;
  let low = Infinity, high = -Infinity;
  for (const { pitch } of notes) { low = Math.min(low, pitch); high = Math.max(high, pitch); }
  const span = Math.max(1, high - low), round = (v) => Math.round(v * 10) / 10;
  return notes.map((n) => `M${round(x(n.at))} ${round(2 + (high === low ? 0.5 : (high - n.pitch) / span) * (height - 4))}h${Math.max(1, round(x(n.at + n.bars) - x(n.at)))}`).join('');
}

/** What of a tracker can be a pad on its own: every lane that it gives and every pattern, by the name that stands on the pad. */
export function padNames({ block, loaded, clock }) {
  const { settings, module } = prepareTracker(block, loaded, clock, 1, null, limits.default), { routing, options } = settings;
  const lanes = [...routing.lanes.keys()].sort((a, b) => a - b).map((lane) => {
    const own = module.channels.map((_, i) => i + 1).filter((channel) => options.laneOfChannel[channel - 1] === lane);
    const names = own.slice(0, 3).map((channel) => module.channels[channel - 1].name.trim() || String(channel));
    return `lane${lane}${names.length > 0 ? ` ${names.join(', ')}${own.length > 3 ? ' and more' : ''}` : ''}`;
  });
  return [...lanes, ...module.patterns.map((p, i) => `${i} ${p.name.trim()}`.trim())];
}
