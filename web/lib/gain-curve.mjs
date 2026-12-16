// A curve (auto, lfo, env) on the gain of piano, sampler or sequencer in the browser twins (twin of Ample.Audio.Engine.GainCurve): the instrument renders at
// the default gain of its template and the curve scales its audio afterwards, per sample, in dB relative to that default, on the 16-bit samples. A curve
// that holds one value over the range is that value, so it gives exactly the samples of the fixed gain. Pure. @ample:gain-curve
import { roundEven } from './fixed-math.mjs';
import { exp10 } from './deterministic-math.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { gainQ15Wide } from './volume-auto.mjs';
import { serverDb } from './server-int.mjs';
import { floatAll } from './float-all.mjs';

/** The gain of each block as its template has it (spec/templates/<type>.json): default, min and max in dB. */
export const GAIN_SPECS = { piano: { defaultDb: 0, min: -24, max: 48 }, guitar: { defaultDb: 0, min: -24, max: 48 }, sampler: { defaultDb: 0, min: -36, max: 48 }, sequencer: { defaultDb: 0, min: -60, max: 12 } };

/**
 * The params to render with and the step to apply afterwards, for a block of `type` over `length` samples from bar `firstBar`.
 * A plain gain: the params as they are. A flat curve: its value as a plain number. A moving curve: the params without gain, and apply(channels) scales them.
 */
export function gainCurvePlan(type, params, { samplesPerBar, rate, firstBar = 1, length }) {
  const spec = GAIN_SPECS[type], none = { params, curve: null, apply: (channels) => channels };
  if (!spec) return none;
  const db = curvePerSample(params?.gain, samplesPerBar, rate, firstBar, Math.max(1, length), spec.min, spec.max);
  if (!db) return none;
  if (db.every((v) => v === db[0])) return { ...none, params: { ...params, gain: String(db[0]) } };
  const { gain, ...rest } = params;
  return { params: rest, curve: db, apply: (channels) => channels.map((channel) => scaleByCurve(channel, db, spec.defaultDb)) };
}

/**
 * One channel (16-bit values / 32768) scaled by the curve as the build does: the factor is 10^((dB - default)/20), the sample rounded half to even.
 * The factor is DeterministicMath.Exp10, as GainCurve has made it in every song version (#2515), never the platform's power.
 */
export function scaleByCurve(channel, db, defaultDb = 0) {
  const out = new Float32Array(channel.length);
  let last = Number.NaN, factor = 1;
  for (let i = 0; i < channel.length; i++) {
    const now = db[Math.min(i, db.length - 1)];
    if (now !== last) { last = now; factor = Math.abs(now - defaultDb) < 1e-12 ? 1 : exp10((now - defaultDb) / 20); }
    if (floatAll()) { out[i] = Math.fround(channel[i] * factor); continue; }   // ample 3: GainCurve.ScaleFloat, no rounding, no clip
    const sample = Math.round(channel[i] * 32768);
    out[i] = Math.max(-32768, Math.min(32767, roundEven(sample * factor))) / 32768;
  }
  return out;
}

/** The fixed gain of the built-in piano (Renderers.ToneGain): the Q15 factor of the dB, -24..48, applied after the sum; 0 dB leaves the take as it is. */
export function pianoToneGain(channel, gainText) {
  const db = Math.max(-24, Math.min(48, serverDbHundredths(gainText)));
  if (db === 0) return channel;
  const factor = gainQ15Wide(db) / 32768;
  if (floatAll()) return Float32Array.from(channel, (v) => Math.fround(v * factor));   // ample 3: no rounding to 16 bits, no clip
  return Float32Array.from(channel, (v) => Math.max(-1, Math.min(32767 / 32768, Math.trunc(Math.round(v * 32768) * factor) / 32768)));
}

/** The built-in piano's take with its gain: the fixed gain (or the default under a moving curve) after the sum, then the curve. timing: { samplesPerBar, rate, firstBar }. */
export function pianoWithGain(channel, params, timing) {
  const plan = gainCurvePlan('piano', params ?? {}, { ...timing, length: channel.length });
  return plan.apply([pianoToneGain(channel, plan.params.gain)])[0];
}

const serverDbHundredths = (text) => {
  const t = String(text ?? '').trim().replace(/^"|"$/g, '');
  const m = /^([+-]?\d+(?:\.\d+)?)\s*(dB)?$/i.exec(t);
  return m ? Math.round(Number(m[1]) * 100) / 100 : serverDb(t, 0);
};

