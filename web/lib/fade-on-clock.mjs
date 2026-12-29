// The fade block on the clock of a song with later tempos or meters (OD-11), as the build makes it there: ClockText.Place writes the start and the length as seconds of the clock
// (FadeTimes), then Fades.Amount counts them from the start of the block. In 16 bit the take is clipped integers (channel x amount / 32768), in float a float product.
// Node-safe, and not used for a song of one tempo (its fade is fadeAudio of clientside-sample-ops.mjs).
import { floatAll } from './float-all.mjs';

const ONE = 32768;
const word = (value, fallback) => { const text = String(value ?? '').trim().replace(/^"|"$/g, '').trim(); return text === '' ? fallback : text; };

/** A position of a fade: millionths and whether it is seconds; null when it is not written as the build reads it (Fades.Position). */
function position(text) {
  const match = /^(\d{1,6})(?:\.(\d{1,6}))?\s*(?:(s)|bars?)?$/.exec(text);
  if (!match) return null;
  return { micro: Number(match[1]) * 1_000_000 + (match[2] ? Number(match[2].padEnd(6, '0')) : 0), seconds: match[3] === 's' };
}

/** The spec of a fade block as the build reads it, or null: { fadeIn, start, length, shape }. The defaults of the template are out, 1 bar, 2 bars, lin. */
export function fadeSpecOf(params) {
  const start = position(word(params?.start, '1')), length = position(word(params?.length, '2')), direction = word(params?.direction, 'out'), shape = word(params?.shape, 'lin').toLowerCase();
  if (!start || !length || length.micro <= 0 || (!start.seconds && start.micro < 1_000_000)) return null;
  if (!['in', 'out'].includes(direction) || !['lin', 'linear', 'equal', 'exp'].includes(shape)) return null;
  return { fadeIn: direction === 'in', start, length, shape: shape === 'linear' ? 'lin' : shape };
}

/** Whether the fade plays on the clock: written plainly (no curve), not sectioned. */
export function fadeOnClock(params) {
  return fadeSpecOf(params) !== null && !Object.values(params ?? {}).some((value) => typeof value !== 'string' || value.includes('('));
}

const ceilDiv = (a, b) => (a + b - 1n) / b;
const isqrt = (value) => { let x = 0n; for (let bit = 1n << 30n; bit > 0n; bit >>= 1n) if ((x + bit) * (x + bit) <= value) x += bit; return Number(x); };
const shapeOf = (shape, p) => (shape === 'equal' ? isqrt(BigInt(p) << 15n) : shape === 'exp' ? Math.floor(p * p / ONE) : p);

/** The amounts (Q15) of the fade on the clock, one per frame of `frames` (ClockText.FadeTimes, then Fades.Amount from bar 1). clock: from the bar where the block starts. */
export function fadeAmounts(spec, clock, frames) {
  const rate = clock.rate, R = BigInt(rate);
  const from = spec.start.seconds ? spec.start.micro * rate / 1_000_000 : Math.floor(clock.frameAt(spec.start.micro / 1e6));
  const to = spec.length.seconds ? from + (spec.length.micro * rate / 1_000_000) : Math.floor(clock.frameAt(clock.barsAt(from) + (spec.length.micro / 1e6)));
  const startMicro = ceilDiv(BigInt(Math.trunc(from)) * 1_000_000n, R), lengthMicro = ceilDiv(BigInt(Math.max(1, Math.trunc(to) - Math.trunc(from))) * 1_000_000n, R);
  const start = Number(startMicro * R / 1_000_000n), span = Math.max(1, Number(lengthMicro * R / 1_000_000n)), end = start + span;
  const amount = new Int32Array(frames);
  for (let i = 0; i < frames; i++) {
    const p = i <= start ? 0 : i >= end ? ONE : Math.floor((i - start) * ONE / span);
    amount[i] = spec.fadeIn ? shapeOf(spec.shape, p) : shapeOf(spec.shape, ONE - p);
  }
  return amount;
}

/** The fade applied to a sound that starts where the block does; always two channels, as the block's output. Returns null when the fade is not written plainly. */
export function applyFadeOnClock(audio, params, clock) {
  const spec = fadeSpecOf(params);
  if (!spec || !fadeOnClock(params)) return null;
  const frames = audio.channels[0].length, sides = audio.channels.length > 1 ? audio.channels : [audio.channels[0], audio.channels[0]];
  if (word(params?.enabled, 'on') === 'off') return { sampleRate: audio.sampleRate, channels: [...sides] };
  const amount = fadeAmounts(spec, clock, frames), float = floatAll();
  const channels = sides.map((source) => {
    const out = new Float32Array(frames);
    for (let i = 0; i < frames; i++) {
      if (float) out[i] = Math.fround(source[i] * Math.fround(amount[i] / ONE));
      else out[i] = Math.max(-32768, Math.min(32767, Math.trunc(Math.round(source[i] * ONE) * amount[i] / ONE))) / ONE;
    }
    return out;
  });
  return { sampleRate: audio.sampleRate, channels };
}
