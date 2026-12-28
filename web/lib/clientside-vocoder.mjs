// The vocoder in the browser: the same steps as Vocoder.Process of the engine (ExtraVocoder.cs): a voice (the modulator) and a carrier are split into the same band-pass bands, the loudness of every
// band of the voice sets that of the carrier, noise that follows the highest band keeps s and t clear, and the level is matched to the carrier. Float math: an approximation of the engine. @ample:vocoder
import { floatAll } from './float-all.mjs';
import { pause } from './yield-slice.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { mathOf } from './sample-math.mjs';

/** How many samples share one tuning of the bands when low, high, width or shift follow curves (twin of Vocoder.CurveBlock). */
export const VOCODER_CURVE_BLOCK = 32;
/** How loud the noise of the s and t sounds is against the voice level above 5 kHz at sibilance 100 % (twin of Vocoder.HissGain). */
export const VOCODER_HISS_GAIN = 1;
// the unvoiced detector (twins of Vocoder.UnvoicedMs, UnvoicedFrom, UnvoicedFull): two smoothing stages of 8 ms, the noise opens from 5 % to 25 % of the power above 5 kHz
const UNVOICED_MS = 8, UNVOICED_FROM = 0.05, UNVOICED_FULL = 0.25;

const number = (value, fallback, min, max) => { const parsed = Number.parseFloat(String(value ?? '').replace(/[a-z %]/gi, '')); return Number.isFinite(parsed) ? Math.min(max, Math.max(min, parsed)) : fallback; };

/** The settings of a vocoder block (the parameter texts of the song). */
export function vocoderSettings(params) {
  return {
    bands: Math.round(number(params.bands, 20, 4, 40)), low: number(params.low, 120, 40, 2000), high: number(params.high, 7500, 1000, 16000), attack: number(params.attack, 4, 0.1, 100),
    release: number(params.release, 70, 1, 1000), width: number(params.width, 140, 50, 300) / 100, sibilance: number(params.sibilance, 35, 0, 100) / 100, shift: number(params.shift, 0, -24, 24),
    mix: number(params.mix, 100, 0, 100) / 100, gain: number(params.gain, 0, -36, 12), math: mathOf(params),
  };
}

const coefficients = (centre, q, rate, m) => {
  const w = 2 * Math.PI * Math.min(centre, rate * 0.45) / rate, alpha = m.sin(w) / (2 * q), a0 = 1 + alpha;
  return { b0: alpha / a0, a1: -2 * m.cos(w) / a0, a2: (1 - alpha) / a0 };
};

// What rings down for ever becomes so small that a processor is many times slower with it, so a number that is as good as nothing is made 0 (Vanishing.Settled of
// the engine, #3448). Here in a round over the memories every so many frames: a test at every step made ordinary sound 40 % slower.
const SETTLE_FRAMES = 256;
const settled = (value) => (value < 1e-75 && value > -1e-75 ? 0 : value);
const settle = (memory) => { for (let i = 0; i < memory.length; i++) memory[i] = settled(memory[i]); };

/** A bank of cascaded band-pass pairs: step(x, out) writes the output of every band into out; step.tune(centres, q) tunes it again and keeps its state. */
function bank(centres, q, rate, m) {
  let k = centres.map((c) => coefficients(c, q, rate, m));
  const n = centres.length;
  const state = new Float64Array(n * 8);   // per band: stage one x1 x2 y1 y2, stage two x1 x2 y1 y2 (two floats of padding are not needed: 8 slots)
  const step = (x, out) => {
    for (let b = 0; b < n; b++) {
      const { b0, a1, a2 } = k[b], o = b * 8;
      const y1 = b0 * x - b0 * state[o + 1] - a1 * state[o + 2] - a2 * state[o + 3];
      state[o + 1] = state[o]; state[o] = x; state[o + 3] = state[o + 2]; state[o + 2] = y1;
      const y2 = b0 * y1 - b0 * state[o + 5] - a1 * state[o + 6] - a2 * state[o + 7];
      state[o + 5] = state[o + 4]; state[o + 4] = y1; state[o + 7] = state[o + 6]; state[o + 6] = y2;
      out[b] = y2;
    }
  };
  step.settle = () => settle(state);
  step.tune = (newCentres, newQ) => { k = newCentres.map((c) => coefficients(c, newQ, rate, m)); };
  return step;
}

// the centres and the q of the bands for low, high, width and shift, as the constructor of the engine's Bank (and its Tune) work them out
function tuning(bands, lowHz, highHz, width, shiftSemitones, rate, m) {
  const low = Math.min(Math.max(lowHz, 40), rate * 0.2), high = Math.min(Math.max(highHz, low * 1.5), rate * 0.45), spacing = m.log2(high / low) / Math.max(1, bands - 1);
  const octaves = Math.max(0.1, spacing * Math.min(3, Math.max(0.5, width))), q = 1 / (m.pow(2, octaves / 2) - m.pow(2, -octaves / 2));
  const centres = Array.from({ length: bands }, (_, b) => low * m.pow(2, spacing * b)), factor = m.pow(2, Math.min(24, Math.max(-24, shiftSemitones)) / 12);
  return { centres, q, carrier: centres.map((c) => c * factor) };
}

/**
 * Vocodes the carrier ({ sampleRate, channels }) with the voice (modulator, any number of channels, mixed to mono). Returns { sampleRate, channels } as long as the longer of the two.
 */
/** Bends a sample above 0.95 softly towards full scale (twin of Vocoder.SoftLimit). */
export const softLimit = (x) => {
  const a = Math.abs(x);
  if (a <= 0.95) return x;
  const over = a - 0.95;
  return Math.sign(x) * (0.95 + (0.05 * over / (0.05 + over)));
};

export async function vocodeAudio(modulator, carrier, params, signal, timing = null) {
  const s = vocoderSettings(params), rate = carrier.sampleRate;
  if (params.enabled === 'off') return carrier;
  const voiceFrames = modulator.channels[0]?.length || 0, frames = Math.max(voiceFrames, ...carrier.channels.map((c) => c.length));
  const sm = s.math;   // the block's maths (#2515)
  const bands = s.bands, low = Math.min(s.low, rate * 0.2), high = Math.min(Math.max(s.high, low * 1.5), rate * 0.45), spacing = sm.log2(high / low) / Math.max(1, bands - 1);
  const octaves = Math.max(0.1, spacing * s.width), q = 1 / (sm.pow(2, octaves / 2) - sm.pow(2, -octaves / 2));
  const centres = Array.from({ length: bands }, (_, b) => low * sm.pow(2, spacing * b)), factor = sm.pow(2, s.shift / 12);
  const attack = 1 - sm.exp(-1 / (rate * Math.max(0.1, s.attack) / 1000)), release = 1 - sm.exp(-1 / (rate * Math.max(1, s.release) / 1000));
  const voiceBank = bank(centres, q, rate, sm), carrierBanks = carrier.channels.map(() => bank(centres.map((c) => c * factor), q, rate, sm));
  const envelope = new Float64Array(bands), voiceBands = new Float64Array(bands), carrierBands = new Float64Array(bands);
  const result = carrier.channels.map(() => new Float64Array(frames)), energyOut = carrier.channels.map(() => 0), energyCarrier = carrier.channels.map(() => 0);
  // the high-pass of the s and t sounds: two RBJ stages at 5 kHz (24 dB an octave), as Vocoder.Bank (HighPass, HighPassed)
  const hpW = 2 * Math.PI * Math.min(5000, rate * 0.45) / rate, hpAlpha = sm.sin(hpW) / (2 * 0.7071067811865476), hpCos = sm.cos(hpW), hpA0 = 1 + hpAlpha;
  const hpK = [(1 + hpCos) / 2 / hpA0, -(1 + hpCos) / hpA0, -2 * hpCos / hpA0, (1 - hpAlpha) / hpA0];
  const highPassed = (st, x) => {
    for (let o = 0; o < 8; o += 4) {
      const y = hpK[0] * x + hpK[1] * st[o] + hpK[0] * st[o + 1] - hpK[2] * st[o + 2] - hpK[3] * st[o + 3];
      st[o + 1] = st[o]; st[o] = x; st[o + 3] = st[o + 2]; st[o + 2] = y;
      x = y;
    }
    return x;
  };
  const voiceHigh = new Float64Array(8), noiseHigh = new Float64Array(8);
  // curves step 7: low, high, width, sibilance, shift, mix and gain written as curves follow them (needs the song time: { tempo, beatsPerBar, firstBar })
  const samplesPerBar = timing ? Math.round(rate * 60 / (Number(timing.tempo) || 120) * (Number(timing.beatsPerBar) || 4)) : 0;
  const curveOf = (name, min, max) => (timing ? curvePerSample(params[name], samplesPerBar, rate, Number(timing.firstBar) || 1, frames, min, max) : null);
  const curves = {
    low: curveOf('low', 40, 2000), high: curveOf('high', 1000, 16000), width: curveOf('width', 50, 300), sibilance: curveOf('sibilance', 0, 100), shift: curveOf('shift', -24, 24),
    mix: curveOf('mix', 0, 100), gain: curveOf('gain', -36, 12),
  };
  const at = (curve, i, value) => (curve ? curve[Math.min(i, curve.length - 1)] : value);
  const retunes = curves.low || curves.high || curves.width || curves.shift;
  const smooth = 1 - sm.exp(-1 / (rate * UNVOICED_MS / 1000));
  let highPower1 = 0, highPower = 0, fullPower1 = 0, fullPower = 0, rng = 1;
  const carrierLevel = carrier.channels.map(() => 0);
  const noise = () => { rng = (Math.imul(rng, 1103515245) + 12345) >>> 0; return (((rng >>> 16) & 0x7fff) / 16384) - 1; };
  for (let i = 0; i < frames; i++) {
    if ((i & 32767) === 0) { signal?.throwIfAborted(); await pause(); }
    if (i % SETTLE_FRAMES === 0) {
      voiceBank.settle();
      for (const b of carrierBanks) b.settle();
      for (const memory of [voiceHigh, noiseHigh, envelope, carrierLevel]) settle(memory);
      highPower1 = settled(highPower1); highPower = settled(highPower); fullPower1 = settled(fullPower1); fullPower = settled(fullPower);
    }
    if (retunes && i % VOCODER_CURVE_BLOCK === 0) {
      const t = tuning(bands, at(curves.low, i, s.low), at(curves.high, i, s.high), at(curves.width, i, s.width * 100) / 100, at(curves.shift, i, s.shift), rate, sm);
      voiceBank.tune(t.centres, t.q);
      for (const b of carrierBanks) b.tune(t.carrier, t.q);
    }
    const sibilance = curves.sibilance ? Math.min(1, Math.max(0, at(curves.sibilance, i, 0) / 100)) : s.sibilance;
    let m = 0;
    if (i < voiceFrames) { for (const c of modulator.channels) m += c[i]; m /= modulator.channels.length; }
    voiceBank(m, voiceBands);
    for (let b = 0; b < bands; b++) { const level = Math.abs(voiceBands[b]); envelope[b] += (level > envelope[b] ? attack : release) * (level - envelope[b]); }
    const hf = highPassed(voiceHigh, m);
    // the s, f and t: the noise opens where the part above 5 kHz is a large share of the voice, at the smoothed level of that part (as Vocoder.Bank.Step)
    highPower1 += smooth * (hf * hf - highPower1); highPower += smooth * (highPower1 - highPower);
    fullPower1 += smooth * (m * m - fullPower1); fullPower += smooth * (fullPower1 - fullPower);
    const unvoiced = Math.min(1, Math.max(0, (highPower / (fullPower + 1e-9 / 32768 / 32768) - UNVOICED_FROM) / (UNVOICED_FULL - UNVOICED_FROM)));
    // the hiss is a voice level and is put on the level of each carrier channel below, so it is in the units of the bands (a voice level times a carrier
    // sample), as in the engine (fixed 2026-12-02: before, the engine's hiss was too quiet to hear and the sibilance did nothing)
    const hiss = highPassed(noiseHigh, noise()) * Math.sqrt(highPower) * unvoiced * VOCODER_HISS_GAIN * sibilance;
    for (let c = 0; c < carrier.channels.length; c++) {
      const x = i < carrier.channels[c].length ? carrier.channels[c][i] : 0;
      carrierLevel[c] += release * (Math.abs(x) - carrierLevel[c]);   // slow both ways, so the hiss does not ripple with the carrier's waves
      carrierBanks[c](x, carrierBands);
      let sum = 0;
      for (let b = 0; b < bands; b++) sum += carrierBands[b] * envelope[b];
      sum += hiss * carrierLevel[c];
      result[c][i] = sum; energyOut[c] += sum * sum; energyCarrier[c] += x * x;
    }
  }
  const gain = sm.pow(10, s.gain / 20);
  const channels = result.map((out, c) => {
    const unit = energyOut[c] > 1e-18 ? Math.sqrt(energyCarrier[c] / energyOut[c]) : 0, scale = unit * gain, dry = carrier.channels[c], made = new Float32Array(frames);
    if (curves.mix || curves.gain) {
      // the mix and the gain per sample, as the engine does with curves
      for (let i = 0; i < frames; i++) {
        const mix = Math.min(1, Math.max(0, at(curves.mix, i, s.mix * 100) / 100)), g = sm.pow(10, Math.min(12, Math.max(-36, at(curves.gain, i, s.gain))) / 20);
        made[i] = (i < dry.length ? dry[i] : 0) * (1 - mix) + out[i] * unit * g * mix;
      }
      return made;
    }
    for (let i = 0; i < frames; i++) made[i] = (i < dry.length ? dry[i] : 0) * (1 - s.mix) + out[i] * scale * s.mix;
    return made;
  });
  // the soft limit above 0.95 of full scale (twin of Vocoder.SoftLimit): a sample at or below it is not touched
  // float mode (ample 3): the build's LimitedD, the limit on the 32767 scale, nothing rounded
  if (floatAll()) for (const ch of channels) for (let i = 0; i < ch.length; i++) ch[i] = softLimit(ch[i] * 32768 / 32767) * 32767 / 32768;
  else for (const ch of channels) for (let i = 0; i < ch.length; i++) ch[i] = softLimit(ch[i]);
  return { sampleRate: rate, channels };
}
