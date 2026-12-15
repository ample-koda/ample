import { unitNumber } from './unit-values.mjs';
import { pause } from './yield-slice.mjs';
import { serverDb } from './server-int.mjs';
import { barBeats, stepsPerBar } from './meter.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { exp10 } from './engine-math.mjs';
// the floor of a dip in exact maths in every song version (the duck has no math word); the build's floor is its Q15 (FixedAudio.GainFromCentiDb), which
// this float twin does not take: measured, the Q15 floor alone put the twin 0.02 dB further from the build
const floorOf = (centi) => exp10(-centi / 2000);
const number = (value, fallback, min, max, unit = '') => Math.max(min, Math.min(max, unitNumber(String(value ?? '').replace(/dBFS|dB|%/gi, '').trim(), unit, fallback)));

/** Applies AMPLE's pattern-triggered duck envelope using the project tempo. */
export async function duckAudio(audio, params, tempo, signal, firstBar = 1) {
  if (params.enabled === 'off') return audio;
  const rate = audio.sampleRate, depth = Math.max(0, Math.min(40, serverDb(params.depth, 10))), release = Math.max(1, Math.floor(number(params.release, 160, 10, 2000, 'ms') * rate / 1000));
  const pattern = String(params.pattern || 'x...x...x...x...').replace(/[|\s]/g, '') || 'x...x...x...x...';
  const samplesPerBar = Math.floor(barBeats() * 60 * rate / Math.max(1, Number(tempo) || 120)), stepLength = Math.max(1, Math.floor(samplesPerBar / stepsPerBar()));
  const attack = Math.max(1, Math.floor(rate * 4 / 1000)), tail = Math.max(release, attack + 1), floor = floorOf(Math.round(depth * 100));
  const channels = audio.channels.map(() => new Float32Array(audio.channels[0]?.length || 0));
  // curves step 8: a depth curve (dB) gives the floor of the dip at every sample
  const depthCurve = curvePerSample(params.depth, samplesPerBar, rate, firstBar, channels[0].length, 0, 40);
  // a release curve is read where each dip starts (twin of Duck.Curve in Effects.cs); the look-back covers the longest release
  const releaseCurve = curvePerSample(params.release, samplesPerBar, rate, firstBar, channels[0].length, 10, 2000);
  const tailOf = (step) => (releaseCurve
    ? Math.max(Math.max(1, Math.trunc(Math.max(1000, Math.min(200000, Math.round(releaseCurve[step * stepLength] * 100))) * rate / 100000)), attack + 1) : tail);
  const longest = releaseCurve ? Math.max(tail, Math.trunc(200000 * rate / 100000)) : tail;
  const floorAt = (i) => (depthCurve ? floorOf(Math.max(0, Math.min(4000, Math.round(depthCurve[i] * 100)))) : floor);
  for (let start = 0; start < channels[0].length; start += 65536) {
    signal?.throwIfAborted();
    const end = Math.min(channels[0].length, start + 65536);
    for (let i = start; i < end; i++) {
      let gain = 1;
      const low = floorAt(i), latest = Math.floor(i / stepLength), checks = Math.ceil(longest / stepLength) + 1;
      for (let back = 0; back < checks; back++) {
        const step = latest - back;
        if (step < 0 || pattern[step % pattern.length] !== 'x') continue;
        const elapsed = i - step * stepLength, dip = tailOf(step);
        if (elapsed >= dip) continue;
        const hitGain = elapsed < attack ? 1 - (1 - low) * elapsed / attack : low + (1 - low) * (elapsed - attack) / Math.max(1, dip - attack);
        gain = Math.min(gain, hitGain);
      }
      for (let c = 0; c < audio.channels.length; c++) channels[c][i] = audio.channels[c][i] * gain;
    }
    await pause();
  }
  return { sampleRate: rate, channels };
}
