// The part of an audio file chosen in the clipper, and the part of the file its waveform shows. Pure rules, no DOM.
// The twin of ClipRegion in src/Ample.Serendipity/ClipperWindow.cs; both are held to spec-tests/twins/clip-range.json.

/** The shortest part, in seconds. */
export const MIN_PART = 0.02;
const MIN_VIEW = 0.05;

const clamp = (value, low, high) => Math.max(low, Math.min(high, value));

/** A number of seconds as written ("1.5s", "1.5"); 0 when it is no number. */
export function secondsOf(text) {
  const n = Number(String(text ?? '').replace(/[^0-9.]/g, ''));
  return Number.isFinite(n) ? n : 0;
}

/** The state of the clipper: `{ total, start, end, viewStart, viewEnd }`. An end that is empty or not after the start is the whole file. */
export function clipRange(total, from, to) {
  total = Math.max(MIN_PART, total);
  let start = Math.min(total, secondsOf(from)), end = secondsOf(to) > 0 ? Math.min(total, secondsOf(to)) : total;
  if (end <= start) { start = 0; end = total; }
  return { total, start, end, viewStart: 0, viewEnd: total };
}

/** Whether the part is the whole file. */
export const isWhole = (r) => r.start <= 0.005 && r.end >= r.total - 0.005;

export const withStart = (r, time) => ({ ...r, start: clamp(time, 0, Math.max(0, r.end - MIN_PART)) });
export const withEnd = (r, time) => ({ ...r, end: clamp(time, Math.min(r.total, r.start + MIN_PART), r.total) });

/** A part dragged from one time to another, either way. */
export function withSpan(r, anchor, here) {
  const a = clamp(anchor, 0, r.total), b = clamp(here, 0, r.total);
  const start = Math.min(a, b, Math.max(0, r.total - MIN_PART));
  return { ...r, start, end: Math.min(r.total, Math.max(a, b, start + MIN_PART)) };
}

/** The view zoomed around a time that stays where it is; a factor below 1 zooms in. */
export function zoomed(r, focus, factor) {
  const span = r.viewEnd - r.viewStart, next = clamp(span * factor, Math.min(MIN_VIEW, r.total), r.total);
  const viewStart = clamp(focus - (focus - r.viewStart) * (next / span), 0, r.total - next);
  return { ...r, viewStart, viewEnd: viewStart + next };
}

/** The view moved along the file by a part of its width (negative: back). */
export function panned(r, part) {
  const span = r.viewEnd - r.viewStart, viewStart = clamp(r.viewStart + part * span, 0, r.total - span);
  return { ...r, viewStart, viewEnd: viewStart + span };
}

/** The view on just the part, with a tenth of it around it. */
export function zoomedToPart(r) {
  const pad = (r.end - r.start) * 0.1, viewStart = clamp(r.start - pad, 0, r.total);
  return { ...r, viewStart, viewEnd: clamp(r.end + pad, Math.min(r.total, viewStart + MIN_VIEW), r.total) };
}
