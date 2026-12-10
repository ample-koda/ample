// The bitcrusher 2.0 lo-fi models in the browser (twin of Effects.BitcrusherWithSections, src/Ample.Audio/Engine/AirwindowsLofi.cs): BitGlitter and the other
// lo-fi models of Airwindows (MIT). Each channel runs through the same core as the build, a frame at a time. @ample:clientside-lofi
import { LofiCore } from './lofi-core.mjs';
import { readBitcrusher, sectionsOfText } from './effect-sections.mjs';
import { pause } from './yield-slice.mjs';

/** The model of a block with sections: { model, knobs } as readBitcrusher (options: specs = the "sections" of the bitcrusher template, sections = read sections). */
export function lofiPatch(params, options = {}) {
  return readBitcrusher(options.name ?? 'bitcrusher', options.sections ?? sectionsOfText(params.$sections), options.specs);
}

/** The lo-fi model of a block whose model is not ample: audio is { sampleRate, channels: Float32Array[] }; a mono source stays mono. */
export async function lofiAudio(audio, params, signal, options = {}) {
  if (String(params.enabled ?? '').replace(/"/g, '').trim() === 'off') return audio;
  const patch = lofiPatch(params, options);
  if (!patch.knobs) return audio;
  const rate = audio.sampleRate, left = audio.channels[0], stereo = audio.channels.length > 1, right = stereo ? audio.channels[1] : left, length = left.length;
  const core = new LofiCore(patch.model, rate, patch.knobs);
  const outLeft = new Float32Array(length), outRight = stereo ? new Float32Array(length) : null;
  for (let start = 0; start < length; start += 65536) {
    signal?.throwIfAborted();
    for (let i = start, end = Math.min(length, start + 65536); i < end; i++) {
      const [l, r] = core.next(left[i], right[i]);
      outLeft[i] = Math.max(-1, Math.min(1, l));
      if (outRight) outRight[i] = Math.max(-1, Math.min(1, r));
    }
    await pause();
  }
  return { sampleRate: rate, channels: stereo ? [outLeft, outRight] : [outLeft] };
}
