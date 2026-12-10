import { pause } from './yield-slice.mjs';
import { GalacticCore, galacticSettings, grid16, to16 } from './galactic-core.mjs';

/** The galactic block in the browser: the engine's reverb sample for sample, in stereo (a mono source gets a stereo room), the output on the 16-bit grid of the build. */
export async function galacticAudio(audio, params, signal) {
  if (params.enabled === 'off') return audio;
  const left = audio.channels[0], right = audio.channels[1] ?? left, length = left.length;
  const core = new GalacticCore(audio.sampleRate, galacticSettings(params));
  const outLeft = new Float32Array(length), outRight = new Float32Array(length);
  for (let i = 0; i < length; i++) {
    if ((i & 0xFFFF) === 0 && i > 0) { signal?.throwIfAborted(); await pause(); }
    const [l, r] = core.next(grid16(left[i]), grid16(right[i]));
    outLeft[i] = to16(l);
    outRight[i] = to16(r);
  }

  return { sampleRate: audio.sampleRate, channels: [outLeft, outRight] };
}
