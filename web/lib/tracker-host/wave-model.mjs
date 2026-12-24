// The part of a sample that is on screen, and what dragging does to loops and envelope points. The twin of src/Ample.Serendipity/Tracker/TrackerWaveModel.cs.
const clamp = (n, low, high) => Math.min(high, Math.max(low, n));
const view = (frames, width, first, perPixel) => Object.freeze({ frames, width, first, perPixel });
const widest = (v) => Math.max(1, v.frames) / Math.max(1, v.width);

/** The whole sample in a drawing of a width. */
export const waveWhole = (frames, width) => view(frames, width, 0, Math.max(1, frames) / Math.max(1, width));

/** The frame at a place of the drawing: whole, from 0 to the end. */
export const waveFrameAt = (v, x) => clamp(Math.floor(v.first + x * v.perPixel + 0.5), 0, v.frames);

/** The place of a frame; outside the drawing when it is not shown. */
export const waveXOf = (v, frame) => (frame - v.first) / v.perPixel;

/** Scrolls to a frame, inside the sample. */
export const waveFrom = (v, first) => view(v.frames, v.width, clamp(first, 0, Math.max(0, v.frames - v.width * v.perPixel)), v.perPixel);

/** Zooms around a place that stays where it is; below 1 is closer, down to 16 pixels per frame. */
export function waveZoom(v, factor, x) {
  const at = v.first + x * v.perPixel, next = clamp(v.perPixel * factor, 1 / 16, widest(v));
  return waveFrom(view(v.frames, v.width, v.first, next), at - x * next);
}

/** Shows a range with some room on both sides. */
export function waveShow(v, start, end) {
  const room = Math.max(8, (end - start) * 0.1), next = clamp((end - start + 2 * room) / Math.max(1, v.width), 1 / 16, widest(v));
  return waveFrom(view(v.frames, v.width, v.first, next), start - room);
}

/** A loop after 'start', 'end' or 'both' was dragged: whole frames, the start before the end, inside the sample. */
export function dragLoop(frames, start, end, handle, frame) {
  if (handle === 'start') return { start: clamp(frame, 0, Math.max(0, end - 1)), end };
  if (handle === 'end') return { start, end: clamp(frame, Math.min(start + 1, frames), frames) };
  const to = clamp(frame, 0, Math.max(0, frames - (end - start)));
  return { start: to, end: end + to - start };
}

/** The nearest place where the wave (left channel) goes through zero; the frame itself when there is none within reach. */
export function snapToZero(data, channels, frame, within) {
  const frames = Math.floor(data.length / Math.max(1, channels));
  const crosses = (at) => at > 0 && at < frames && data[at * channels] >= 0 !== data[(at - 1) * channels] >= 0;
  for (let far = 0; far <= within; far++) {
    if (crosses(frame - far)) return frame - far;
    if (crosses(frame + far)) return frame + far;
  }
  return clamp(frame, 0, frames);
}

/** Where a dragged envelope point may stand: { tick, value }. Between its neighbours, the first one at tick 0. */
export function dragPoint(points, index, tick, value, low, high) {
  const from = index === 0 ? 0 : points[index - 1].tick + 1, to = index === 0 ? 0 : index + 1 < points.length ? points[index + 1].tick - 1 : 65535;
  return { tick: clamp(tick, from, Math.max(from, to)), value: clamp(value, low, high) };
}
