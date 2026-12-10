// The seek gesture of the sound strip on a phone (no DOM): how many seconds the band shows at a height, where that window lies, and the bars in it.
// At its own height the band shows the whole song; pulled up to its full height it shows a few bars around the thumb. In between it is interpolated on a log scale,
// so every pixel of pulling narrows the view by the same factor.
import { songFacts } from './studio.mjs';

/** The full height of the band, in CSS pixels, and the bars it shows there. */
export const SEEK_MAX = 200;
export const SEEK_BARS = 8;

/** Seconds of one bar of a song: its tempo and meter from the composition line (120 BPM and 4/4 when it writes none). */
export const barSeconds = (songText) => {
  const facts = songFacts(songText);
  const tempo = Number(facts.tempo) > 0 ? Number(facts.tempo) : 120;
  const [count, unit] = (facts.meter ?? '4/4').split('/').map(Number);
  const quarters = count > 0 && unit > 0 ? count * (4 / unit) : 4;
  return quarters * (60 / tempo);
};

/** 0 at the band's own height, 1 at its full height. */
export const zoomOf = (height, base, max = SEEK_MAX) => (max > base ? Math.max(0, Math.min(1, (height - base) / (max - base))) : 0);

/** The seconds the band shows at a height: the whole song at its own height, SEEK_BARS bars at full height. */
export const seekSpan = ({ height, base, duration, bar, max = SEEK_MAX, bars = SEEK_BARS }) => {
  if (!(duration > 0)) return 0;
  const target = Math.min(duration, Math.max(bar > 0 ? bar * bars : duration, 1e-3));
  return duration * (target / duration) ** zoomOf(height, base, max);
};

/** The window of the sound the band shows: the time under the thumb (x of width) stays under it, and the window stays inside the song. */
export const seekWindow = ({ time, span, duration, x, width }) => {
  if (!(duration > 0) || span >= duration) return { from: 0, to: Math.max(0, duration) };
  const share = width > 0 ? Math.max(0, Math.min(1, x / width)) : 0.5;
  const from = Math.max(0, Math.min(duration - span, time - span * share));
  return { from, to: from + span };
};

/** The bar a time is in (1 is the first) and how many bars the song has. */
export const barAt = (time, bar) => (bar > 0 ? Math.floor(Math.max(0, time) / bar + 1e-9) + 1 : 1);
/** The bars of a sound: a short tail after the last bar (a release, a reverb) is not a bar of its own. */
export const barCount = (duration, bar) => (bar > 0 && duration > 0 ? Math.max(1, Math.floor(duration / bar + 0.1)) : 0);

/** The new time after the thumb moved dx pixels over a band of width pixels that shows span seconds (kept inside the song). */
export const moveTime = ({ time, dx, span, width, duration }) => Math.max(0, Math.min(duration, time + (width > 0 ? (dx * span) / width : 0)));
