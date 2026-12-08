// A range render of an instrument is the same bars of its take from bar 1 (#1813): the build makes an instrument's take from bar 1 (an instrument is not arranged,
// BuildEngine `first = 1`) and the range is cut from it, so a note before the range that is still held or ringing at its start is heard there. The browser twins
// render from the bar returned here and cut the range from that render. @ample:pre-roll
import { beatFrames } from './note-frames.mjs';

/**
 * The bar a range render starts from: the bar of the earliest note before the range that still sounds at the range start (its start, held length and tailFrames),
 * going on with every earlier note that still sounds at that note's start. firstBar when nothing before the range sounds into it. startOf(note) gives the frame a
 * note starts at from bar 1 when the instrument moves it (an offset, rounding on the song clock); a note of an earlier bar moved into the range is rendered from
 * its bar; heldOf(note) the frames it is held when the instrument joins notes. chain false: only the notes that sound into the range themselves (an instrument whose notes do not share a voice state).
 */
export function preRollBar(notes, { firstBar, samplesPerBar, beatsPerBar = 4, tailFrames = 0, startOf = null, heldOf = null, chain = true }) {
  const spans = [], rangeStart = (firstBar - 1) * samplesPerBar;
  for (const n of notes) {
    if (!(n.bar < firstBar)) continue;
    const start = startOf ? startOf(n) : (n.bar - 1) * samplesPerBar + beatFrames(n.beat ?? 0, samplesPerBar, beatsPerBar);
    const end = start + (heldOf ? heldOf(n) : Math.max(1, beatFrames(n.beats ?? 1, samplesPerBar, beatsPerBar))) + tailFrames;
    spans.push([start < rangeStart ? start : (n.bar - 1) * samplesPerBar, end]);
  }
  // one pass from the latest start back: a span that starts at or after `from` cannot move it, and `from` only goes back (#2018 review: a pass per note before)
  spans.sort((a, b) => b[0] - a[0]);
  let from = rangeStart;
  for (const [start, end] of spans) if (start < from && end > (chain ? from : rangeStart)) from = start;
  return Math.max(1, Math.min(firstBar, Math.floor(from / samplesPerBar) + 1));
}

/** The frames a range render holds at its peak: the render from `from` and the range cut from it. */
export const preRollFrames = (from, { firstBar, bars, samplesPerBar }) => from >= firstBar ? bars * samplesPerBar : (bars + firstBar - from + bars) * samplesPerBar;

const checkBudget = (from, range, budget) => {
  if (!budget) return;
  const frames = preRollFrames(from, range);
  if (!Number.isSafeInteger(frames) || budget.bytes(frames) > budget.limit) throw new Error(`${budget.name ?? 'The preview'} exceeds its working-set limit.`);
};

/**
 * Renders a range with its pre-roll: render(firstBar, bars) gives the channels (an array of typed arrays, or { left, right }) of those bars; the result is the
 * channels of the asked bars, cut from a render that starts at `from` (see preRollBar). budget { bytes(frames), limit, name }: the working set of the render and
 * the cut range together is checked before anything is rendered, so a long pre-roll falls back to the built take instead of running out of memory.
 */
export function cutRange(from, { firstBar, bars, samplesPerBar, budget = null }, render) {
  checkBudget(from, { firstBar, bars, samplesPerBar }, budget);
  if (from >= firstBar) return render(firstBar, bars);
  const skip = (firstBar - from) * samplesPerBar, out = render(from, bars + firstBar - from);
  const cut = (channel) => channel.slice(skip, skip + bars * samplesPerBar);
  return Array.isArray(out) ? out.map(cut) : Object.fromEntries(Object.entries(out).map(([key, value]) => [key, ArrayBuffer.isView(value) ? cut(value) : value]));
}

/** An async render (a worker) with its pre-roll: the same as cutRange. */
export async function cutRangeAsync(from, { firstBar, bars, samplesPerBar, budget = null }, render) {
  checkBudget(from, { firstBar, bars, samplesPerBar }, budget);
  if (from >= firstBar) return render(firstBar, bars);
  const skip = (firstBar - from) * samplesPerBar, out = await render(from, bars + firstBar - from);
  const cut = (channel) => channel.slice(skip, skip + bars * samplesPerBar);
  return ArrayBuffer.isView(out) ? cut(out) : Array.isArray(out) ? out.map(cut) : Object.fromEntries(Object.entries(out).map(([k, v]) => [k, ArrayBuffer.isView(v) ? cut(v) : v]));
}
