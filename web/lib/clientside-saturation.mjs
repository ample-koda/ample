// The distortion 2.0 saturation models in the browser (twin of Effects.DistortionWithSections, src/Ample.Audio/Engine/AirwindowsSaturation.cs): Density3, PurestDrive,
// Mackity and Tube2 of Airwindows (MIT). Each channel runs through the same core as the build, a frame at a time. @ample:clientside-saturation
import { SaturationCore } from './saturation-core.mjs';
import { readDistortion, sectionsOfText } from './effect-sections.mjs';
import { pause } from './yield-slice.mjs';

/** The model of a block with sections: { model, knobs } as readDistortion (options: specs = the "sections" of the distortion template, sections = read sections). */
export function saturationPatch(params, options = {}) {
  return readDistortion(options.name ?? 'distortion', options.sections ?? sectionsOfText(params.$sections), options.specs);
}

/** The saturation of a block whose model is not ample: audio is { sampleRate, channels: Float32Array[] }; a mono source stays mono. */
export async function saturationAudio(audio, params, signal, options = {}) {
  if (String(params.enabled ?? '').replace(/"/g, '').trim() === 'off') return audio;
  const patch = saturationPatch(params, options);
  if (!patch.knobs) return audio;
  const rate = audio.sampleRate, left = audio.channels[0], stereo = audio.channels.length > 1, right = stereo ? audio.channels[1] : left, length = left.length;
  const core = new SaturationCore(patch.model, rate, patch.knobs);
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
