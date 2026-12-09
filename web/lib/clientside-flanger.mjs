import { modDelayAudio } from './clientside-mod-delay.mjs';
import { barBeats } from './meter.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { serverDb } from './server-int.mjs';

const number = serverDb;   // the server keeps the decimals

/** AMPLE flanger: 3 ms base, 1–3 ms triangle modulation and bounded feedback. */
export function flangerAudio(audio, params, signal, tempo = 120, firstBar = 1) {
  if (params.enabled === 'off') return Promise.resolve(audio);
  // curves on depth and period (ms): the lfo adds up its rate from the start of the render
  const length = audio.channels[0]?.length ?? 0, samplesPerBar = Math.floor(audio.sampleRate * (barBeats() * 60) / (Number(tempo) || 120));
  const sr = audio.sampleRate, depthCurve = curvePerSample(params.depth, samplesPerBar, sr, firstBar, length, 1, 3);
  const periodCurve = curvePerSample(params.period, samplesPerBar, sr, firstBar, length, 100, 10000);
  const feedbackCurve = curvePerSample(params.feedback, samplesPerBar, sr, firstBar, length, 0, 90);
  return modDelayAudio(audio, {
    baseMs: 3,
    depthMs: Math.max(1, Math.min(3, number(params.depth, 2))),
    periodMs: Math.max(100, Math.min(10000, number(params.period, 2000))),
    feedback: Math.max(0, Math.min(90, number(params.feedback, 50))),
    mix: Math.max(0, Math.min(100, number(params.mix, 50))),
    depthCurve, periodCurve, feedbackCurve,
  }, signal);
}
