import { pause } from './yield-slice.mjs';
import { CompressorCore, gainQ15 } from './dynamics-core.mjs';
import { panPoints } from './live-pan-auto.mjs';
import { curveAt } from './clientside-control-curves.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { barBeats } from './meter.mjs';
import { compressorWithSections } from './clientside-compressor-two.mjs';
import { refuseRange } from './effect-sections.mjs';
import { usesCompressorLaw, compressorLawAudio } from './clientside-compressor-law.mjs';

/**
 * The threshold of every sample when it is automated (auto(...), lfo, env, or the points of a control), as the server (Effects.cs thresholdAutomated): the curve joins its points
 * in straight lines per sample, is held between -60 and 0 and each point is turned into the limit (table gain * 32767 >> 15) before the lines are drawn. Null for a plain threshold.
 */
export function thresholdLimits(value, samplesPerBar, rate, firstBar, length) {
  const points = panPoints(value, samplesPerBar, rate, true);
  if (!points) return null;
  // the points are turned into limits first and the straight lines join the limits (a line in amplitude, not in dB), as the server does (valueOf of Automation.CurveAt)
  return curveAt(points, Math.max(1, firstBar), samplesPerBar, length, (v) => Math.floor(gainQ15(Math.max(-60, Math.min(0, v))) * 32767 / 32768));
}

/** AMPLE-linked compressor. Float envelope/gain math approximates the server Q15 path. The maths is CompressorCore (dynamics-core.mjs), also run by the live AudioWorklet. */
export async function compressorAudio(audio, params, keyAudio, signal, limits = null, tempo = 120, firstBar = 1, options = {}) {
  if (params.enabled === 'off') return audio;
  if (params.$sections !== undefined || options.sections) return compressorWithSections(audio, params, keyAudio, signal, tempo, firstBar, options);
  const old = 'without sections (version 2.0)', name = options.name ?? 'compressor';
  refuseRange(name, 'ratio', params.ratio, 1, 20, old); refuseRange(name, 'attack', params.attack, 1, 500, old);
  refuseRange(name, 'release', params.release, 5, 2000, old); refuseRange(name, 'makeup', params.makeup, 0, 12, old);
  // mode nectar, reduction db and knee: the follower of the power or the peak with the reduction in dB (server: Effects.CompressLaw)
  const rate = audio.sampleRate, length = audio.channels[0].length, channels = audio.channels;
  const samplesPerBar = Math.floor(rate * (barBeats() * 60) / (Number(tempo) || 120));
  const kneeCurve = curvePerSample(params.knee, samplesPerBar, rate, firstBar, length, 0, 24);
  // curves on ratio, attack (ms), release (ms) and makeup (dB): per sample, on the plain path and on the law path
  const curves = {
    ratio: curvePerSample(params.ratio, samplesPerBar, rate, firstBar, length, 1, 20), attack: curvePerSample(params.attack, samplesPerBar, rate, firstBar, length, 1, 500),
    release: curvePerSample(params.release, samplesPerBar, rate, firstBar, length, 5, 2000), makeup: curvePerSample(params.makeup, samplesPerBar, rate, firstBar, length, 0, 12),
  };
  const anyCurve = curves.ratio || curves.attack || curves.release || curves.makeup;
  if (usesCompressorLaw(params, kneeCurve)) return compressorLawAudio(audio, params, keyAudio, signal, limits, kneeCurve, anyCurve ? curves : null);
  const core = new CompressorCore(rate);
  if (keyAudio?.sampleRate && keyAudio.sampleRate !== rate) core.setKeyRate(keyAudio.sampleRate);
  core.configure(params);
  core.curves = anyCurve ? curves : null;
  const output = channels.map(() => new Float32Array(length));
  for (let from = 0; from < length; from += 0x10000) {
    signal?.throwIfAborted(); await pause();
    core.process(channels, output, from, Math.min(length, from + 0x10000), keyAudio?.channels || null, limits);
  }
  return { sampleRate: rate, channels: output };
}
