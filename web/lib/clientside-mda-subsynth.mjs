// The mda-subsynth block in the browser build preview: the engine's sub-octave generator sample for sample (mda-subsynth-core.mjs), always stereo, on
// the 16-bit grid of the build. A range is rendered from the first frame of the take it gets (the host blocks of 64 frames start there). @ample:mda-subsynth
import { pause } from './yield-slice.mjs';
import { floatAll } from './float-all.mjs';
import { SubSynthEngine, knobsOfText, toSample } from './mda-subsynth-core.mjs';

const CHUNK = 4096;

/** The block over a decoded sound { sampleRate, channels }: a new sound, or the same one when the block is off. */
export async function subsynthAudio(audio, params, signal) {
  if (params.enabled === 'off') return audio;
  const left = audio.channels[0], right = audio.channels[1] ?? left, length = left.length;
  const engine = new SubSynthEngine(knobsOfText(params, audio.sampleRate));
  const outLeft = new Float32Array(length), outRight = new Float32Array(length);
  const a = new Float32Array(CHUNK), b = new Float32Array(CHUNK), c = new Float32Array(CHUNK), d = new Float32Array(CHUNK);
  for (let at = 0; at < length; at += CHUNK) {
    if (at > 0) { signal?.throwIfAborted(); await pause(); }
    const n = Math.min(CHUNK, length - at);
    for (let i = 0; i < n; i++) { a[i] = grid(left[at + i]); b[i] = grid(right[at + i]); }
    engine.process(a, b, c, d, n, at + n === length);
    for (let i = 0; i < n; i++) { outLeft[at + i] = floatAll() ? c[i] : toSample(c[i]) / 32768; outRight[at + i] = floatAll() ? d[i] : toSample(d[i]) / 32768; }
  }

  return { sampleRate: audio.sampleRate, channels: [outLeft, outRight] };
}

// a sample of a decoded 16-bit take, back on its grid (x / 32768 is exact in float)
const grid = (x) => floatAll() ? x : Math.fround(Math.max(-32768, Math.min(32767, Math.round(x * 32768))) / 32768);
