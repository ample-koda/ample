import { pause } from './yield-slice.mjs';
import { GateCore } from './dynamics-core.mjs';
import { listensToKey } from './sound-words.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { barBeats } from './meter.mjs';
import { AmpleError } from './voice-synth-patch.mjs';
import { refuseRange } from './effect-sections.mjs';
import { gateWithSections } from './clientside-gate-two.mjs';

/** AMPLE linked-channel gate with its peak envelope, hold counter and attack/release ramp (the core, dynamics-core.mjs, is the one the live worklet runs). */
export async function gateAudio(audio, params, signal, keyAudio = null, tempo = 120, firstBar = 1, options = {}) {
  if (params.enabled === 'off') return audio;
  if (params.$sections !== undefined || options.sections) return gateWithSections(audio, params, keyAudio, signal, tempo, firstBar, options);
  const old = 'without sections (version 2.0)', name = options.name ?? 'gate';
  const isCurve = (v) => /^\s*(auto|lfo|env)\(/.test(v ?? '');
  if (!isCurve(params.attack)) refuseRange(name, 'attack', params.attack, 1, 200, old);
  if (!isCurve(params.hold)) refuseRange(name, 'hold', params.hold, 0, 1000, old);
  if (!isCurve(params.release)) refuseRange(name, 'release', params.release, 5, 2000, old);
  const rate = audio.sampleRate, length = audio.channels[0].length, core = new GateCore(rate);
  core.configure(params);
  // curves on threshold (dB), attack, hold and release (ms): per sample
  const samplesPerBar = Math.floor(rate * (barBeats() * 60) / (Number(tempo) || 120));
  const per = (value, min, max) => curvePerSample(value, samplesPerBar, rate, firstBar, length, min, max);
  const curves = { threshold: per(params.threshold, -80, 0), attack: per(params.attack, 1, 200), hold: per(params.hold, 0, 1000), release: per(params.release, 5, 2000) };
  core.curves = curves.threshold || curves.attack || curves.hold || curves.release ? curves : null;
  const output = audio.channels.map(() => new Float32Array(length));
  for (let start = 0; start < length; start += 0x10000) {
    signal?.throwIfAborted(); await pause();
    core.process(audio.channels, output, start, Math.min(length, start + 0x10000), listensToKey(params) ? keyAudio?.channels ?? null : null);
  }
  return { sampleRate: rate, channels: output };
}
