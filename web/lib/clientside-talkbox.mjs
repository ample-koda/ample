// The talkbox in the browser: the same steps as TalkBox.Process and TalkBoxRenderer of the engine (ExtraTalkBox.cs, a translation of mda TalkBox, MIT, Paul Kellett and Elk Audio OS):
// the voice (the modulator) is analysed by linear prediction in 50 % overlapping Hann windows and the carrier runs through the lattice filter of the result. Float math: an approximation
// of the engine (it works in 32-bit floats). The result lags the voice by about 16 ms. @ample:talkbox
import { pause } from './yield-slice.mjs';
import { mathOf } from './sample-math.mjs';

const BUF_MAX = 1600, ORD_MAX = 50, TWO_PI = 6.28318530717958647692528676655901;
/** The average level the voice is brought to by matchVoice (RMS; twin of TalkBox.TargetRms). */
export const TALKBOX_TARGET_RMS = 0.1;

const number = (value, fallback, min, max) => { const parsed = Number.parseFloat(String(value ?? '').replace(/[a-z %]/gi, '')); return Number.isFinite(parsed) ? Math.min(max, Math.max(min, parsed)) : fallback; };
const word = (value, fallback) => String(value ?? '').trim().replace(/^"|"$/g, '').toLowerCase() || fallback;

/** The settings of a talkbox block (the parameter texts of the song); every default equals leaving the option out. */
export function talkboxSettings(params) {
  return {
    wet: number(params.wet, 100, 0, 400), dry: number(params.dry, 0, 0, 400), swap: word(params.swap, 'off') === 'on', quality: number(params.quality, 100, 0, 100),
    gain: number(params.gain, 0, -36, 24), level: word(params.level, 'matched'), limit: word(params.limit, 'off') === 'on', ceiling: number(params.ceiling, 9, 0, 30),
    enabled: word(params.enabled, 'on'), math: mathOf(params),
  };
}

/** Brings the voice to a fixed average level: the median of the mean squares of the 20 ms blocks within 30 dB of the loudest (twin of TalkBox.MatchVoice). */
export function matchVoice(voice, rate) {
  const block = Math.max(1, Math.floor(rate / 50)), means = [];
  for (let from = 0; from < voice.length; from += block) {
    const end = Math.min(voice.length, from + block);
    let sum = 0;
    for (let i = from; i < end; i++) sum += voice[i] * voice[i];
    means.push(sum / (end - from));
  }
  const loudest = means.length ? Math.max(...means) : 0;
  if (loudest <= 1e-12) return Float32Array.from(voice);
  const active = means.filter((m) => m >= loudest * 1e-3).sort((a, b) => a - b);
  const gain = Math.fround(Math.min(1000, TALKBOX_TARGET_RMS / Math.sqrt(active[Math.floor(active.length / 2)])));
  return Float32Array.from(voice, (v) => v * gain);
}

/** Holds the peaks of the voice to a ceiling in dB above the target level: instant attack, 30 ms release (twin of TalkBox.LimitVoice). */
export function limitVoice(voice, rate, ceilingDb, m) {
  const ceiling = TALKBOX_TARGET_RMS * m.pow(10, ceilingDb / 20), back = 1 - m.exp(-1 / (0.03 * rate)), result = new Float32Array(voice.length);
  let gain = 1;
  for (let i = 0; i < voice.length; i++) {
    const a = Math.abs(voice[i]), want = a > ceiling ? ceiling / a : 1;
    gain = want < gain ? want : gain + (want - gain) * back;
    result[i] = voice[i] * gain;
  }
  return result;
}

// the scratch of one analysis, made once per machine (lpc runs on the audio thread of the live twin: no allocation there)
function scratch() {
  return { a: new Float64Array(ORD_MAX), at: new Float64Array(ORD_MAX), z: new Float64Array(ORD_MAX), r: new Float64Array(ORD_MAX), k: new Float64Array(ORD_MAX), g: new Float64Array(1) };
}

// the gain goes to g[0], not out as a return value: a returned double is boxed when the call is not inlined (garbage on the audio thread)
function durbin(r, p, k, a, at, g) {
  a.fill(0); at.fill(0);
  let e = r[0];
  for (let i = 1; i <= p; i++) {
    k[i] = -r[i];
    for (let j = 1; j < i; j++) { at[j] = a[j]; k[i] -= a[j] * r[i - j]; }
    if (Math.abs(e) < 1.0e-20) { e = 0; break; }
    k[i] /= e;
    a[i] = k[i];
    for (let j = 1; j < i; j++) a[j] = at[j] + k[i] * at[i - j];
    e *= 1 - k[i] * k[i];
  }
  if (e < 1.0e-20) e = 0;
  g[0] = Math.sqrt(e);
}

function lpc(buf, car, n, o, w) {
  const { z, r, k } = w;
  z.fill(0); r.fill(0); k.fill(0);
  let nn = n;
  for (let j = 0; j <= o; j++, nn--) {
    let sum = 0;
    for (let i = 0; i < nn; i++) sum += buf[i] * buf[i + j];
    r[j] = sum;
  }
  r[0] *= 1.001;
  if (r[0] < 0.00001) { buf.fill(0, 0, n); return; }
  durbin(r, o, k, w.a, w.at, w.g);
  const g = w.g[0];
  for (let i = 0; i <= o; i++) k[i] = Math.min(0.995, Math.max(-0.995, k[i]));
  for (let i = 0; i < n; i++) {
    let x = g * car[i];
    for (let j = o; j > 0; j--) { x -= k[j] * z[j - 1]; z[j] = z[j - 1] + k[j] * x; }
    buf[i] = z[0] = x;
  }
}

/**
 * The talkbox one sample at a time (twin of TalkBox.Machine): the state of the original, the two half-overlapping windows, the pre-emphasis and the lattice.
 * block() runs a stretch of samples. Every buffer is made in the constructor, so a worklet can run it.
 */
export class TalkboxMachine {
  constructor(rate, s) {
    const fs = Math.min(96000, Math.max(8000, rate));
    this.n = Math.min(Math.floor(0.01633 * fs), BUF_MAX);
    this.order = Math.min(Math.floor((0.0001 + 0.0004 * (s.quality / 100)) * fs), ORD_MAX - 1);
    this.wet = 0.125 * s.wet / 100; this.dry = 0.5 * s.dry / 100;
    this.factor = s.gain !== 0 ? s.math.pow(10, s.gain / 20) : 1;
    this.window = new Float32Array(BUF_MAX);
    const dp = TWO_PI / this.n;
    let ph = 0;
    for (let i = 0; i < this.n; i++) { this.window[i] = 0.5 - 0.5 * s.math.cos(ph); ph += dp; }
    this.buf0 = new Float32Array(BUF_MAX); this.buf1 = new Float32Array(BUF_MAX); this.car0 = new Float32Array(BUF_MAX); this.car1 = new Float32Array(BUF_MAX);
    this.work = scratch();
    this.st = new Float64Array(12);
    this.reset();
  }
  reset() {
    this.buf0.fill(0); this.buf1.fill(0); this.car0.fill(0); this.car1.fill(0);
    this.p0 = 0; this.p1 = Math.floor(this.n / 2); this.k = 0;
    this.st.fill(0);   // d0-d4, u0-u4, e, fx (doubles in a typed array: a double in a field can be a new object at each store)
  }
  /**
   * Runs `count` samples from `from`: `ones` is analysed (the voice, or the carrier with swap on), `twos` speaks (a sample past the end of either is 0);
   * the result before the gain goes to `out` at the same index. One loop with no call per sample: a double passed to or returned from a call that is
   * not inlined is a new object, and the worklet must make none.
   */
  block(ones, twos, out, from, count) {
    const h0 = 0.3, h1 = 0.77, n = this.n, st = this.st, wet = this.wet, dry = this.dry, window = this.window;
    const buf0 = this.buf0, buf1 = this.buf1, car0 = this.car0, car1 = this.car1;
    for (let i = from; i < from + count; i++) {
      const o = i < ones.length ? ones[i] : 0;
      let x = i < twos.length ? twos[i] : 0;
      let p = st[0] + h0 * x; st[0] = st[1]; st[1] = x - h0 * p;
      let q = st[2] + h1 * st[4]; st[2] = st[3]; st[3] = st[4] - h1 * q;
      st[4] = x;
      x = p + q;
      if (this.k++ !== 0) {
        this.k = 0;
        car0[this.p0] = car1[this.p1] = x;
        x = o - st[10]; st[10] = o;
        let w = window[this.p0];
        st[11] = buf0[this.p0] * w; buf0[this.p0] = x * w;
        if (++this.p0 >= n) { lpc(buf0, car0, n, this.order, this.work); this.p0 = 0; }
        w = 1 - w;
        st[11] += buf1[this.p1] * w; buf1[this.p1] = x * w;
        if (++this.p1 >= n) { lpc(buf1, car1, n, this.order, this.work); this.p1 = 0; }
      }
      const fx = st[11];
      p = st[5] + h0 * fx; st[5] = st[6]; st[6] = fx - h0 * p;
      q = st[7] + h1 * st[9]; st[7] = st[8]; st[8] = st[9] - h1 * q;
      st[9] = fx;
      out[i] = wet * (p + q) + dry * o;
    }
  }
}

/** Runs the talkbox over one carrier channel (twin of TalkBox.Process): voice and carrier are arrays of -1..1, the result is as long as the carrier. */
export async function talkboxProcess(voice, carrier, rate, s, signal = null) {
  const machine = new TalkboxMachine(rate, s);
  const inOne = s.swap ? carrier : voice, inTwo = s.swap ? voice : carrier, result = new Float32Array(carrier.length);
  for (let i = 0; i < result.length; i += 32768) {
    signal?.throwIfAborted(); await pause();
    machine.block(inOne, inTwo, result, i, Math.min(32768, result.length - i));
  }
  if (s.gain !== 0) { const factor = machine.factor; for (let i = 0; i < result.length; i++) result[i] *= factor; }
  return result;
}

/**
 * The talkbox block: the carrier ({ sampleRate, channels }) speaks with the voice (modulator, any number of channels, mixed to mono). Returns { sampleRate, channels } as long as the carrier.
 */
export async function talkboxAudio(modulator, carrier, params, signal = null) {
  const s = talkboxSettings(params), rate = carrier.sampleRate;
  if (s.enabled === 'off') return carrier;
  const frames = modulator.channels[0]?.length || 0, mono = new Float32Array(frames);
  for (let i = 0; i < frames; i++) { let m = 0; for (const c of modulator.channels) m += c[i]; mono[i] = m / modulator.channels.length; }
  let voice = s.level === 'raw' ? mono : matchVoice(mono, rate);
  if (s.limit) voice = limitVoice(voice, rate, s.ceiling, s.math);
  const channels = [];
  for (const c of carrier.channels) channels.push(await talkboxProcess(voice, c, rate, s, signal));
  return { sampleRate: rate, channels };
}
