import { pause } from './yield-slice.mjs';
import { floatAll } from './float-all.mjs';
import { serverDb } from './server-int.mjs';
import { barBeats } from './meter.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { roomParams } from './room-curves.mjs';
import { delayWithSections } from './clientside-delay-two.mjs';

const CYCLES = { '1/1': 1, '1/2': 2, '1/4': 4, '1/8': 8, '1/16': 16, '1/32': 32, '1/4t': 6, '1/8t': 12, '1/16t': 24 };   // note values per bar, as the server's FilterLfoCycles
/** The `sync` of a delay: its note value, and whether it holds for a whole bar (`1/8 step`) in a song whose tempo changes (twin of AudioEffects.DelaySync). */
export function delaySync(text) {
  const t = String(text ?? 'off').trim(), step = t.endsWith(' step');
  return { note: step ? t.slice(0, -5).trimEnd() : t, step };
}

/** The echo time in samples when `sync` locks it to the tempo (a whole number of samples of the bar, as the server), or 0 when sync is off. */
export function syncSamples(params, rate, tempo = 120) {
  const cycles = CYCLES[delaySync(params?.sync).note];
  if (!cycles) return 0;
  const samplesPerBar = Math.floor(barBeats() * 60 * rate * 1000 / Math.round((Number(tempo) || 120) * 1000));
  // a note value is a part of a whole note (four beats) in any meter, as the server (delay 2): 1/8 is an eighth note in 3/4 too
  return Math.max(1, Math.round(samplesPerBar / (cycles * barBeats() / 4)));
}
// a whole number as the server reads it (Effects.cs Read): "187.5 ms" is 187 and "37.5%" is 37 there, so the preview reads them the same way
const value = (text, fallback) => serverDb(text, fallback);

/** Applies AMPLE's bounded integer-delay topology over decoded buffers; floats keep the result approximate. */
export async function delayAudio(audio, written, signal, tempo = 120, firstBar = 1, options = {}) {
  if (written.enabled === 'off') return audio;
  if (written.$sections !== undefined || options.sections) return delayWithSections(audio, written, signal, tempo, firstBar, options);
  // a float take with curves ample-legacy-v0.3.0 plays the default time and feedback, as ample 3 did (RoomCurves)
  const params = roomParams('delay', written, floatAll());
  // curves step 9: a time or a feedback written as a curve (auto, lfo, env) is read through a moving pointer (twin of AudioEffects.DelayCurved)
  const isCurve = (text) => /^\s*"?\s*(auto|lfo|env)\(/.test(String(text ?? ''));
  if (isCurve(params.time) || isCurve(params.feedback)) return delayCurved(audio, params, signal, tempo, firstBar);
  const frames = audio.channels[0]?.length || 0, length = syncSamples(params, audio.sampleRate, tempo) || Math.max(1, Math.floor(Math.max(1, Math.min(2000, value(params.time, 250))) * audio.sampleRate / 1000));
  const feedback = Math.max(0, Math.min(90, value(params.feedback, 35))) / 100, mix = Math.max(0, Math.min(100, value(params.mix, 30))) / 100, channels = [];
  const feedbackHundredths = Math.round(Math.max(0, Math.min(90, value(params.feedback, 35))) * 100), mixHundredths = Math.round(Math.max(0, Math.min(100, value(params.mix, 30))) * 100);
  for (const source of audio.channels) {
    const fl = floatAll(), echo = new (fl ? Float64Array : Float32Array)(frames), output = new Float32Array(frames);
    for (let start = 0; start < frames; start += 65536) {
      signal?.throwIfAborted();
      const end = Math.min(frames, start + 65536);
      for (let i = start; i < end; i++) {
        if (fl) {
          // float mode (ample 3): the build's order with feedback and mix in hundredths of a percent, no clip
          if (i >= length) echo[i] = source[i - length] + echo[i - length] * feedbackHundredths / 10000;
          output[i] = source[i] + echo[i] * mixHundredths / 10000;
          continue;
        }
        if (i >= length) echo[i] = source[i - length] + echo[i - length] * feedback;
        output[i] = Math.max(-1, Math.min(1, source[i] + echo[i] * mix));
      }
      await pause();
    }
    channels.push(output);
  }
  return { sampleRate: audio.sampleRate, channels };
}

/** The delay of a time in hundredths of a ms in 1/65536 of a sample (twin of AudioEffects.DelayQ16): cut to whole samples when the time does not move. */
export function delayQ16(centiMs, rate, fractional) {
  const time = Math.max(100, Math.min(200000, centiMs));
  const q16 = Math.max(65536, Math.floor(time * rate * 65536 / 100000));
  return fractional ? q16 : q16 - (q16 % 65536);
}

async function delayCurved(audio, params, signal, tempo, firstBar) {
  const rate = audio.sampleRate, frames = audio.channels[0]?.length || 0, synced = syncSamples(params, rate, tempo);
  const samplesPerBar = Math.floor(barBeats() * 60 * rate * 1000 / Math.round((Number(tempo) || 120) * 1000));
  const curveOf = (name, min, max) => curvePerSample(params[name], samplesPerBar, rate, Number(firstBar) || 1, frames, min, max);
  const times = synced ? null : curveOf('time', 1, 2000), feedbacks = curveOf('feedback', 0, 90);
  const moves = !!times && times.some((v) => v !== times[0]);
  const fixedTime = Math.round(Math.max(1, Math.min(2000, value(params.time, 250))) * 100), fixedFeedback = Math.max(0, Math.min(90, value(params.feedback, 35)));
  const mix = Math.max(0, Math.min(100, value(params.mix, 30))) / 100, channels = [];
  const mixHundredths = Math.round(Math.max(0, Math.min(100, value(params.mix, 30))) * 100);
  const at = (curve, i) => curve[Math.min(i, curve.length - 1)];
  const between = (line, a, frac) => line[a] + ((a > 0 ? line[a - 1] : 0) - line[a]) * frac / 65536;
  for (const source of audio.channels) {
    const echo = new Float64Array(frames), output = new Float32Array(frames), fl = floatAll();
    for (let start = 0; start < frames; start += 65536) {
      signal?.throwIfAborted();
      const end = Math.min(frames, start + 65536);
      for (let i = start; i < end; i++) {
        const q16 = synced ? synced * 65536 : delayQ16(times ? Math.round(at(times, i) * 100) : fixedTime, rate, moves);
        const feedback = (feedbacks ? Math.max(0, Math.min(90, at(feedbacks, i))) : fixedFeedback) / 100;
        const whole = Math.floor(q16 / 65536), frac = q16 % 65536, a = i - whole;
        if (fl) {
          // float mode (ample 3): the build's DelayD, the feedback in hundredths of a percent (a curve rounded to them), no clip
          const feedbackHundredths = feedbacks ? Math.max(0, Math.min(9000, Math.round(at(feedbacks, i) * 100))) : Math.round(fixedFeedback * 100);
          if (a >= 0) echo[i] = between(source, a, frac) + between(echo, a, frac) * feedbackHundredths / 10000;
          output[i] = source[i] + echo[i] * mixHundredths / 10000;
          continue;
        }
        if (a >= 0) echo[i] = between(source, a, frac) + between(echo, a, frac) * feedback;
        output[i] = Math.max(-1, Math.min(1, source[i] + echo[i] * mix));
      }
      await pause();
    }
    channels.push(output);
  }
  return { sampleRate: rate, channels };
}
