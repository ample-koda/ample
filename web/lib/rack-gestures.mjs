// What the mouse means on the steps and the clips, in both schemes (the behaviour mouse.scheme): pure rules, so the rack, the sequencer and the Playlist cannot differ. The Studio has the
// same rules in RackGestures.cs; spec-tests/nectar/rack-gestures.json holds both to one table. @ample:rack

/** Whether a step sounds: anything but a dot or a dash. */
export const isOn = (value) => !!value && value !== '.' && value !== '-';

/**
 * What a drag that begins on a step draws, or null when that button draws nothing.
 * The right button always clears. In the Nectar scheme the left one always sets; in the AMPLE scheme the first step decides: from an empty one the drag sets, from a set one it clears.
 * @param {{ button: number, first: string, scheme: string }} press button: 0 left, 2 right; first: the value of the step the drag began on
 * @returns {'x' | '.' | null}
 */
export function paintValue({ button, first, scheme }) {
  if (button === 2) return '.';
  if (button !== 0) return null;
  return scheme === 'nectar' || !isOn(first) ? 'x' : '.';
}

/**
 * What one click on a step asks for: a value, or null for the next one of the cycle (what a click has always done in the AMPLE scheme).
 * undefined: nothing happens.
 * @param {{ first: string, scheme: string, shift: boolean, key: boolean }} click key: made with Space or Enter
 */
export function clickValue({ first, scheme, shift, key }) {
  if (scheme !== 'nectar') return null;
  if (shift && isOn(first)) return strength(first, 1);
  if (key) return isOn(first) ? '.' : 'x';
  return isOn(first) ? undefined : 'x';
}

/** The next strength of a step that sounds: a hit, an accent, soft and back; never silent. */
export function strength(value, by) {
  const order = ['x', 'X', 'o'], at = Math.max(0, order.indexOf(value));
  return order[(at + (by < 0 ? order.length - 1 : 1)) % order.length];
}

/** The indexes from one step to another, in the order the drag passes them, so a quick mouse leaves no holes. */
export const stepsBetween = (from, to) => Array.from({ length: Math.abs(to - from) + 1 }, (_, i) => (to >= from ? from + i : from - i));

/** The step under a place: the one the place is in, else the nearest, so a drag that goes a little over or under the row stays in it. */
export function stepAt(x, boxes) {
  let best = -1, near = Infinity;
  boxes.forEach((box, i) => { const off = x < box.left ? box.left - x : x > box.right ? x - box.right : 0; if (off < near) { near = off; best = i; } });
  return best;
}

/** The words beside the mouse while a drag paints. */
export function paintLabel(steps, value) {
  const low = Math.min(...steps) + 1, high = Math.max(...steps) + 1;
  return `${low === high ? `step ${low}` : `steps ${low} to ${high}`} ${value === '.' ? 'off' : 'on'}`;
}

/**
 * What the right button does on a clip: in the Nectar scheme it takes the clip away; on the name of the clip, with Alt, with a finger, on a clip that cannot be changed and in the AMPLE
 * scheme it opens the menu.
 */
export const rightClick = ({ scheme, touch = false, alt = false, onName = false, locked = false }) => (scheme === 'nectar' && !touch && !alt && !onName && !locked ? 'delete' : 'menu');

/** The width of a clip where its name stands, which is where the menu stays: the first 60 pixels, or less than half of a short clip. */
export const nameWidth = (width) => Math.min(60, width * 0.4);

/** What Shift does to a drag of a clip: a copy in the Nectar scheme; in the AMPLE scheme it keeps the bar in the sequencer, so only the track changes, and does nothing in the Playlist. */
export const shiftDrag = ({ scheme, view }) => (scheme === 'nectar' ? 'copy' : view === 'playlist' ? 'move' : 'same-bar');

/** The track under a place: its number, or one more than there are when the place is under the last one (at most the highest track there can be). */
export function trackAt(y, lanes, most) {
  if (!lanes.length) return 1;
  for (const lane of lanes) if (y < lane.bottom) return lane.track;
  return Math.min(most, lanes[lanes.length - 1].track + 1);
}
