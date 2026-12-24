// The pure part of the fade editor (plan fades F04): reading and writing fadein(start, length, shape) and fadeout(...), and the curve for a drawing.
// Twin of Fades.cs in Ample.Core (the engine uses integers, this draws with floating point, which is enough for a picture). @ample:fades

export const FADE_SHAPES = ['lin', 'equal', 'exp'];

export const isFade = (text) => /^\s*fade(in|out)\(/.test(String(text ?? ''));

/** Where fades make sense: the gain of a volume block and the mix of the effects that have one. */
export const FADEABLE = { volume: ['gain'], delay: ['mix'], reverb: ['mix'], chorus: ['mix'], flanger: ['mix'], phaser: ['mix'], bitcrusher: ['mix'] };
export const fadeable = (type, name) => !!FADEABLE[type]?.includes(name);

const POSITION = /^(\d{1,6})(?:\.(\d{1,6}))?\s*(?:(s)|bars?)?$/;

function position(text) {
  const m = POSITION.exec(String(text).trim());
  if (!m) return null;
  return { value: Number(`${m[1]}.${m[2] ?? '0'}`), seconds: !!m[3], text: String(text).trim() };
}

/** A fade text as { fadeIn, start: { value, seconds }, length: { value, seconds }, shape }, or null when it is not a well formed fade. */
export function parseFade(text) {
  const m = /^\s*(fadein|fadeout)\((.*)\)\s*$/s.exec(String(text ?? ''));
  if (!m) return null;
  const parts = m[2].split(',').map((p) => p.trim());
  if (parts.length < 2 || parts.length > 3) return null;
  const start = position(parts[0]), length = position(parts[1]);
  const shape = (parts[2] ?? 'lin').toLowerCase().replace(/^linear$/, 'lin');
  if (!start || !length || length.value <= 0 || (!start.seconds && start.value < 1) || !FADE_SHAPES.includes(shape)) return null;
  return { fadeIn: m[1] === 'fadein', start, length, shape };
}

/** A position with its unit: seconds with an s, bars with bar or bars (5 bars, 1 bar). */
export const positionText = (value, seconds) => `${value}${seconds ? 's' : Number(value) === 1 ? ' bar' : ' bars'}`;

/** Writes a fade: numbers as given, with their unit. */
export function formatFade({ fadeIn, start, length, shape = 'lin' }) {
  const pos = (p) => positionText(String(p.value).replace(/^(\d+)\.0+$/, '$1'), p.seconds);
  return `${fadeIn ? 'fadein' : 'fadeout'}(${pos(start)}, ${pos(length)}, ${shape})`;
}

/** The amount (0 to 1) of a shape at a position p (0 to 1) in the fade. */
export function shapeAmount(shape, p) {
  const x = Math.min(1, Math.max(0, p));
  return shape === 'equal' ? Math.sqrt(x) : shape === 'exp' ? x * x : x;
}

/** Where a fade starts and how long it takes, in seconds; `time` is the seconds of a bar, or the places of a song with later tempos or meters. */
function fadeSpan(spec, time) {
  if (typeof time === 'number') {
    const start = spec.start.seconds ? spec.start.value : (spec.start.value - 1) * time;
    return { start, span: spec.length.seconds ? spec.length.value : spec.length.value * time };
  }
  const start = spec.start.seconds ? spec.start.value : time.secondsAt(spec.start.value);
  return { start, span: spec.length.seconds ? spec.length.value : time.secondsAt(time.barsAt(start) + spec.length.value) - start };
}

/** The amount (0 to 1) of a fade at a time in seconds from the beginning of the song; `time` is the seconds of a bar, or the places of the song (SongPlaces). */
export function fadeAmountAt(spec, seconds, time) {
  const whole = fadeSpan(spec, time), start = whole.start, span = Math.max(1e-6, whole.span);
  const p = seconds <= start ? 0 : seconds >= start + span ? 1 : (seconds - start) / span;
  return spec.fadeIn ? shapeAmount(spec.shape, p) : shapeAmount(spec.shape, 1 - p);
}
