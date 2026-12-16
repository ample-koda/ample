import { pause } from './yield-slice.mjs';
import { barBeats } from './meter.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { mathOf } from './sample-math.mjs';

/** The one ring mod rule (twin of Ample.Audio.Voice.RingMod.Gain): the sound times this gain; the ringmod block and the oscillators of the voice engine use it. */
export const ringGain = (tone, mix) => 1 - mix + mix * tone;

/** What each preset sets when the block does not write the parameter itself; the same table as RingmodRenderer.Presets in the engine. */
export const RINGMOD_PRESETS = {
  robot: { frequency: '30 Hz', shape: 'sine', mix: '100 %' },
  bell: { frequency: '620 Hz', ratio: '1.41', shape: 'sine', mix: '80 %' },
  alien: { frequency: '180 Hz', shape: 'sine', mix: '100 %', wobble_rate: '3 Hz', wobble_depth: '60 %' },
  radio: { frequency: '1500 Hz', shape: 'square', mix: '30 %' },
};

const DEFAULTS = { frequency: '440 Hz', follow: 'off', ratio: '1', shape: 'sine', mix: '100 %', wobble_rate: '0 Hz', wobble_depth: '0 %' };
const plain = (value) => String(value ?? '').trim().replace(/^"|"$/g, '');

/** A parameter as the engine reads it: what the block writes, else its preset's value, else the template default. */
export function ringmodSetting(params, name) {
  const written = plain(params?.[name]);
  if (written) return written;
  const preset = RINGMOD_PRESETS[plain(params?.preset)];
  return preset?.[name] ?? DEFAULTS[name];
}

/** True when the preview cannot make the block itself (a frequency that follows notes, a curve or a control): it comes from the build then. */
export function ringmodNeedsServer(params) {
  return ringmodSetting(params, 'follow') === 'notes' || /^\s*(?:auto|lfo|env|ctl:)/i.test(ringmodSetting(params, 'frequency'))
    || Array.isArray(params?.frequency);
}

const number = (text, fallback) => { const v = Number.parseFloat(text); return Number.isFinite(v) ? v : fallback; };
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

/** Ring mod over decoded buffers: the sound times a sine or square tone, with mix and wobble, on the song clock as the engine (firstBar is 1-based). */
export async function ringmodAudio(audio, params, tempo, firstBar = 1, signal) {
  if (plain(params?.enabled) === 'off') return audio;
  if (ringmodNeedsServer(params)) throw new Error('This ring mod follows notes, a curve or a control: the preview takes it from the build.');
  const rate = audio.sampleRate, samplesPerBar = Math.floor(rate * (barBeats() * 60) / (tempo || 120));
  const shape = ringmodSetting(params, 'shape'), M = mathOf(params);   // the block's maths (#2515): EngineMath under exact, as ExtraRingmod
  if (shape !== 'sine' && shape !== 'square') throw new Error(`Unsupported ring mod shape “${shape}”.`);
  const hz = clamp(number(ringmodSetting(params, 'frequency'), 440), 0.01, 5000), square = shape === 'square';
  const mix = clamp(number(ringmodSetting(params, 'mix'), 100), 0, 100) / 100;
  const wobbleHz = clamp(number(ringmodSetting(params, 'wobble_rate'), 0), 0, 20), wobbleDepth = clamp(number(ringmodSetting(params, 'wobble_depth'), 0), 0, 100) / 100;
  // curves on mix (percent, per sample of the block), wobble_rate (Hz, the wobble phase adds up the rate from the start of the song) and wobble_depth (percent)
  const spb = samplesPerBar, n0 = audio.channels[0].length, org = (firstBar - 1) * spb;
  const mixCurve = curvePerSample(ringmodSetting(params, 'mix'), spb, rate, firstBar, n0, 0, 100);
  const wobbleRateCurve = curvePerSample(ringmodSetting(params, 'wobble_rate'), spb, rate, 1, org + n0, 0, 20);
  const wobbleDepthCurve = curvePerSample(ringmodSetting(params, 'wobble_depth'), spb, rate, 1, org + n0, 0, 100);
  let wobbleAcc = 0;
  const wobble = (wobbleHz > 0 && wobbleDepth > 0) || wobbleRateCurve || wobbleDepthCurve, origin = (firstBar - 1) * samplesPerBar, length = audio.channels[0].length;
  const channels = audio.channels.map(() => new Float32Array(length));
  let phase = 0;
  // the carrier runs on the song clock from bar 1 (as the engine): a steady tone in closed form, a wobbling one run without output over the frames before
  const hzAt = (frame) => {
    if (!wobble) return hz;
    const depthNow = wobbleDepthCurve ? wobbleDepthCurve[frame] / 100 : wobbleDepth, w = wobbleRateCurve ? wobbleAcc : frame * wobbleHz / rate;
    if (wobbleRateCurve) wobbleAcc += wobbleRateCurve[frame] / rate;
    return hz * (1 + depthNow * M.sin(2 * Math.PI * (w - Math.floor(w))));
  };
  if (!wobble) { const start = origin * hz / rate; phase = start - Math.floor(start); }
  else for (let f = 0; f < origin; f++) { phase += Math.max(0, hzAt(f)) / rate; phase -= Math.floor(phase); }
  for (let start = 0; start < length; start += 65536) {
    signal?.throwIfAborted();
    const end = Math.min(length, start + 65536);
    for (let i = start; i < end; i++) {
      const f = hzAt(origin + i);
      const tone = square ? (phase < 0.5 ? 1 : -1) : M.sin(2 * Math.PI * phase), gain = ringGain(tone, mixCurve ? mixCurve[i] / 100 : mix);
      for (let c = 0; c < channels.length; c++) channels[c][i] = audio.channels[c][i] * gain;
      phase += Math.max(0, f) / rate;
      phase -= Math.floor(phase);
    }
    await pause();
  }
  return { sampleRate: rate, channels };
}
