import { pause } from './yield-slice.mjs';
import { floatAll } from './float-all.mjs';
import { serverDb } from './server-int.mjs';
import { barBeats } from './meter.mjs';
import { curvePerSample } from './curve-reader.mjs';
// a whole number as the server reads it (Effects.cs Read): "187.5 ms" is 187 and "37.5%" is 37 there, so the preview reads them the same way
const number = (text, fallback) => serverDb(text, fallback);

/** AMPLE phaser: cascaded first-order all-pass stages driven by its triangle sweep. */
export async function phaserAudio(audio, params, signal, tempo = 120, firstBar = 1) {
  if (params.enabled === 'off') return audio;
  const stages = Math.max(2, Math.min(8, Math.trunc(number(params.stages, 4))));
  const period = Math.max(2, Math.trunc(Math.max(100, Math.min(10000, number(params.period, 2500))) * audio.sampleRate / 1000));
  const mix = Math.max(0, Math.min(100, number(params.mix, 50))) / 100, mixHundredths = Math.round(Math.max(0, Math.min(100, number(params.mix, 50))) * 100);
  // a curve on the period (ms): the sweep adds up 1 / period per sample from the start of the render
  const samplesPerBar = Math.floor(audio.sampleRate * (barBeats() * 60) / (Number(tempo) || 120));
  const periodCurve = curvePerSample(params.period, samplesPerBar, audio.sampleRate, firstBar, audio.channels[0]?.length ?? 0, 100, 10000);
  const channels = [];
  for (const input of audio.channels) {
    let cycles = 0;
    const output = new Float32Array(input.length), previousInput = new Float64Array(stages), previousOutput = new Float64Array(stages);
    for (let start = 0; start < input.length; start += 65536) {
      signal?.throwIfAborted();
      const end = Math.min(input.length, start + 65536);
      for (let i = start; i < end; i++) {
        let triangle;
        if (periodCurve) {
          const frac = cycles - Math.floor(cycles);
          triangle = Math.trunc(frac < 0.5 ? frac * 2 * 32767 : (1 - frac) * 2 * 32767);
          cycles += 1 / Math.max(2, Math.floor(periodCurve[i] * audio.sampleRate / 1000));
        } else {
          const phase = i % period, half = Math.max(1, Math.floor(period / 2));
          triangle = Math.trunc(phase < half ? phase * 32767 / half : (period - phase) * 32767 / half);
        }
        const coefficient = (3277 + Math.trunc(triangle * 26000 / 32768)) / 32768;
        let value = input[i];
        for (let stage = 0; stage < stages; stage++) {
          const filtered = -coefficient * value + previousInput[stage] + coefficient * previousOutput[stage];
          previousInput[stage] = value;
          previousOutput[stage] = filtered;
          value = filtered;
        }
        // float mode (ample 3): the build's order, input * (10000 - mix) / 10000 + value * mix / 10000 with the mix in hundredths of a percent
        output[i] = floatAll() ? input[i] * (10000 - mixHundredths) / 10000 + value * mixHundredths / 10000 : input[i] * (1 - mix) + value * mix;
      }
      await pause();
    }
    channels.push(output);
  }
  return { sampleRate: audio.sampleRate, channels };
}
