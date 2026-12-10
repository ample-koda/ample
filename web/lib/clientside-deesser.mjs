import { pause } from './yield-slice.mjs';
import { DeesserCore } from './dynamics-core.mjs';
import { curvePerSample } from './curve-reader.mjs';

/** Attenuates the high band with AMPLE's linked detector timings; float math is an approximation (the core, dynamics-core.mjs, is the one the live worklet runs). */
export async function deesserAudio(audio, params, signal, timing = null) {
  if (params.enabled === 'off') return audio;
  const rate = audio.sampleRate, frames = audio.channels[0]?.length || 0, core = new DeesserCore(rate, audio.channels.length);
  core.configure(params);
  // curves step 5: a frequency written as a curve (auto, lfo, env) moves the split; needs the song time ({ tempo, beatsPerBar, firstBar })
  if (timing && !core.mda) {   // the model mda takes fixed values only (the build refuses a curve)
    const samplesPerBar = Math.round(rate * 60 / (Number(timing.tempo) || 120) * (Number(timing.beatsPerBar) || 4)), firstBar = Number(timing.firstBar) || 1;
    const read = (value, min, max) => curvePerSample(value, samplesPerBar, rate, firstBar, frames, min, max);
    if (/^\s*"?\s*(auto|lfo|env)\(/.test(String(params.frequency ?? ''))) core.setCurve(read(params.frequency, 2000, 12000));
    // threshold (dB) and ratio as curves, per sample (twin of DeEssCurved in Effects.cs)
    core.setLevelCurves(read(params.threshold, -60, 0), read(params.ratio, 1, 20));
  }
  const output = audio.channels.map(() => new Float32Array(frames));
  for (let start = 0; start < frames; start += 65536) {
    signal?.throwIfAborted();
    core.process(audio.channels, output, start, Math.min(frames, start + 65536));
    await pause();
  }
  return { sampleRate: rate, channels: output };
}
