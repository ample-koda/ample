import { modDelayAudio } from './clientside-mod-delay.mjs';
import { barBeats } from './meter.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { serverDb } from './server-int.mjs';
import { chorusWithSections } from './clientside-chorus-two.mjs';
import { refuseRange } from './effect-sections.mjs';

const number = serverDb;   // the server keeps the decimals

/** AMPLE chorus: 20 ms base, 1–15 ms triangle modulation, no feedback. */
export async function chorusAudio(audio, params, signal, tempo = 120, firstBar = 1, options = {}) {
  if (params.enabled === 'off') return audio;
  if (params.$sections !== undefined || options.sections) return chorusWithSections(audio, params, signal, tempo, firstBar, options);
  refuseRange(options.name ?? 'chorus', 'depth', params.depth, 1, 15, 'without sections (version 2.0)');
  // a mono source gets the stereo chorus, as on the server (chorus 3): the second voice sweeps a quarter period ahead
  const source = audio.channels.length === 1 ? { ...audio, channels: [audio.channels[0], audio.channels[0]] } : audio;
  // curves on depth and period (ms): the lfo adds up its rate from the start of the render
  const length = audio.channels[0]?.length ?? 0, samplesPerBar = Math.floor(audio.sampleRate * (barBeats() * 60) / (Number(tempo) || 120));
  const sr = audio.sampleRate, depthCurve = curvePerSample(params.depth, samplesPerBar, sr, firstBar, length, 1, 15);
  const periodCurve = curvePerSample(params.period, samplesPerBar, sr, firstBar, length, 100, 10000);
  return modDelayAudio(source, {
    baseMs: 20,
    depthMs: Math.max(1, Math.min(15, number(params.depth, 5))),
    periodMs: Math.max(100, Math.min(10000, number(params.period, 1500))),
    feedback: 0,
    mix: Math.max(0, Math.min(100, number(params.mix, 50))),
    stereoQuarter: true,   // the right channel a quarter period ahead, as on the server (chorus 2 and 3)
    depthCurve, periodCurve,
  }, signal);
}
