// The way of a text that is too wide for its place on a device screen: it stands still at its start, goes left until its end is seen, stands still, and goes back.
// Only the time says where it is, so every screen shows the same and nothing has to run for it. The twin of Marquee (src/Ample.Serendipity/Screens/Marquee.cs).

/** How long a new text stands still, how long its end is shown, and how long its start is shown when it came back (ms). */
export const START_MS = 2000, END_MS = 1000, AGAIN_MS = 3000;
/** The time of a pixel to the left (20 pixels a second, one for each frame of a screen) and on the way back (40 a second). */
export const STEP_MS = 50, BACK_MS = 25;

/** over: the pixels the text is too wide; elapsed: how long it is shown. Returns [the pixels it went to the left, after how many milliseconds that changes or -1 for never]. */
export function marqueeAt(over, elapsed) {
  if (over <= 0) return [0, -1];
  let t = Math.trunc(elapsed) - START_MS;
  const there = over * STEP_MS, back = over * BACK_MS;
  if (t < 0) return [0, Math.min(-t, START_MS)];
  t %= there + END_MS + back + AGAIN_MS;
  if (t < there) return [Math.trunc(t / STEP_MS), STEP_MS - (t % STEP_MS)];
  t -= there;
  if (t < END_MS) return [over, END_MS - t];
  t -= END_MS;
  if (t < back) return [over - Math.trunc(t / BACK_MS), BACK_MS - (t % BACK_MS)];
  return [0, AGAIN_MS - (t - back)];
}
/** How long it takes until the whole text was seen once; 0 for a text that fits. */
export const firstPassMs = (over) => (over <= 0 ? 0 : START_MS + over * STEP_MS + END_MS);
