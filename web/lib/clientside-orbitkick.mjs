import { pause } from './yield-slice.mjs';
import { OrbitKickCore, orbitkickSettings, grid16, to16 } from './orbitkick-core.mjs';

/** The orbitkick block in the browser: the engine's kick synth sample for sample, the output on the 16-bit grid of the build (a mono source stays mono). */
export async function orbitkickAudio(audio, params, signal) {
  if (params.enabled === 'off') return audio;
  const left = audio.channels[0], right = audio.channels[1] ?? left, length = left.length, stereo = audio.channels.length > 1;
  const core = new OrbitKickCore(audio.sampleRate, orbitkickSettings(params));
  const outLeft = new Float32Array(length), outRight = stereo ? new Float32Array(length) : null;
  for (let i = 0; i < length; i++) {
    if ((i & 0xFFFF) === 0 && i > 0) { signal?.throwIfAborted(); await pause(); }
    core.next(grid16(left[i]), grid16(right[i]));
    outLeft[i] = to16(core.outLeft);
    if (outRight) outRight[i] = to16(core.outRight);
  }

  return { sampleRate: audio.sampleRate, channels: outRight ? [outLeft, outRight] : [outLeft] };
}
