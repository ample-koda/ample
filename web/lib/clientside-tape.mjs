import { pause } from './yield-slice.mjs';
import { TapeStage } from './tape-core.mjs';

/** The tape block in the browser: the engine's ToTape9 and TapeDust sample for sample, stereo out (a mono source on both sides), on the 16-bit grid. */
export async function tapeAudio(audio, params, signal) {
  if (params.enabled === 'off') return audio;
  const left = audio.channels[0], right = audio.channels[1] ?? left, length = left.length;
  const stage = new TapeStage(audio.sampleRate, params);
  const outLeft = new Float32Array(length), outRight = new Float32Array(length);
  for (let start = 0; start < length; start += 0x10000) {
    if (start > 0) { signal?.throwIfAborted(); await pause(); }
    stage.process([left, right], [outLeft, outRight], start, Math.min(length, start + 0x10000));
  }
  return { sampleRate: audio.sampleRate, channels: [outLeft, outRight] };
}
