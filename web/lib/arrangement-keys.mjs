// What the arrow keys do in the arrangement: a clip moves or grows by a bar, the chosen bars on the ruler too. Pure rules, no DOM.
// The twin of src/Ample.Serendipity/ArrangementKeys.cs; both are held to spec-tests/twins/arrangement-keys.json.
import { LAST_BAR } from './part-editing.mjs';

const clamp = (value, low, high) => Math.max(low, Math.min(high, value));

// a clip of a longer song that is past the last bar already stays where it is and never jumps back
const lastBar = (clip) => Math.max(LAST_BAR, clip.at + clip.length - 1);

/** A clip `{ at, length }` some bars later or earlier; it stays from bar 1 to the last bar. */
export const movedClip = (clip, delta) => ({ ...clip, at: clamp(clip.at + delta, 1, lastBar(clip) - clip.length + 1) });

/** A clip some bars longer or shorter; it keeps at least one bar and ends at the last bar at most. */
export const resizedClip = (clip, delta) => ({ ...clip, length: clamp(clip.length + delta, 1, lastBar(clip) - clip.at + 1) });

/** The bars chosen on the ruler after an arrow key: the first press chooses bar 1, then the bars move, and with Shift their number changes. */
export function rulerStep(range, step, shift, songEnd) {
  if (!range) return { firstBar: 1, bars: 1 };
  const last = Math.max(1, songEnd), { firstBar, bars } = range;
  return shift
    ? { firstBar, bars: clamp(bars + step, 1, Math.max(1, last - firstBar + 1)) }
    : { firstBar: clamp(firstBar + step, 1, Math.max(1, last - bars + 1)), bars };
}
