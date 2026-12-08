// The measured reverb `room { model nectar }` in the browser: twin of ReverbNectar.Wet (src/Ample.Audio/Engine/ReverbNectar.cs), sample for sample. Pre-delay, a
// size-scaled onset with a negative first tap, four input diffusers, a feedback delay network of eight lines with a decay per band (the lows ring longer),
// damping and colour inside the loop, a low cut and a high cut outside it. The law is plan/flp-import/reverb-nectar-spec.md. @ample:reverb-nectar
import { exp10, log, pow, sinCos, tan, roundEven } from './engine-math.mjs';

const N = 8, LOG10_E = 0.4342944819032518;
// the lines against the base length of the size, the signs into and out of the network, per side (left, right); fixed, so every render is the same
const LINES = [[1, 1.137, 1.271, 1.389, 1.523, 1.657, 1.781, 1.913], [1.021, 1.163, 1.297, 1.421, 1.549, 1.684, 1.811, 1.949]];
const IN_SIGNS = [[1, -1, 1, 1, -1, 1, -1, -1], [-1, 1, 1, -1, 1, -1, -1, 1]];
const OUT_SIGNS = [[1, 1, -1, 1, -1, -1, 1, -1], [1, -1, -1, 1, 1, 1, -1, -1]];
// the input diffusers: their lengths against the onset, and their gains at diffusion 1
const DIFFUSERS = [[0.40, 0.53, 0.67, 0.83], [0.43, 0.57, 0.71, 0.89]];
const DIFFUSER_GAINS = [0.75, 0.72, 0.70, 0.68];
// the early fill above size 0.402: taps of the diffused input between the first sound and the first pass of the shortest line, their places
// (against that pass) and signs per side; fixed, so every render is the same
const FILL = [[0.07, 0.13, 0.19, 0.24, 0.31, 0.36, 0.43, 0.48, 0.55, 0.61, 0.66, 0.73, 0.78, 0.85, 0.9, 0.96],
  [0.04, 0.1, 0.16, 0.22, 0.27, 0.34, 0.39, 0.46, 0.51, 0.58, 0.63, 0.7, 0.75, 0.82, 0.87, 0.94]];
const FILL_SIGNS = [[1, -1, -1, 1, -1, 1, 1, -1, 1, 1, -1, -1, 1, -1, 1, -1], [-1, 1, 1, -1, 1, -1, 1, 1, -1, 1, -1, 1, -1, -1, 1, -1]];
// damping: knob, extra decay A (dB/s) at the highs, its half point fd (Hz), the -3 dB point of the low pass on the starting spectrum (Hz)
const DAMPING = [[0, 58.6, 1202, 673], [0.1, 50.1, 5229, 3756], [0.166, 43.4, 6850, 5499], [0.3, 37.8, 10851, 8486], [0.5, 28.2, 14215, 11867], [1, 0, 14215, 0]];

const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

/** The pole a of a one-pole low pass y += (1 - a)(x - y) with -3 dB at hz; 0 (no filter) at or above 0.49 of the rate. */
// the high cut is off from 0.49 x 44.1 kHz up (knob 0.98) at every rate, as measured at 44.1 kHz (ReverbNectar.HighCutPole)
const HIGH_CUT_OFF_HZ = 0.49 * 44100;
export function highCutPole(knob, rate) {
  const hz = 450 + 21600 * knob;
  return hz >= HIGH_CUT_OFF_HZ ? 0 : lowPassPole(hz, rate);
}

export function lowPassPole(hz, rate) {
  if (!(hz > 0) || hz >= 0.49 * rate) return 0;
  const t = 2 - sinCos(2 * Math.PI * hz / rate)[1];
  return t - Math.sqrt(t * t - 1);
}

/** The pole a of the first-order high pass (1 + a) / 2 (1 - 1/z) / (1 - a/z) with -3 dB at hz. */
export function highPassPole(hz, rate) {
  const [s, c] = sinCos(2 * Math.PI * Math.min(hz, 0.45 * rate) / rate);
  return (1 - s) / c;
}

/**
 * A first-order shelf: gain g0 at 0 Hz, gInf at the top, the geometric mean of the two at hz. A half point above a fifth of the rate is not
 * warped to it: the shelf then has the analog shape at a fifth of the rate (where the measured damping matters) and reaches gInf at the top.
 * [b0, b1, a1] or null when flat.
 */
export function shelf(g0, gInf, hz, rate) {
  if (g0 === gInf) return null;
  const at = Math.min(hz, 0.2 * rate), part = at * at / (at * at + hz * hz), w = tan(Math.PI * at / rate);
  const k = Math.sqrt(w * w * (1 - part) / part) * Math.sqrt(gInf / g0);
  return [(gInf + g0 * k) / (1 + k), (g0 * k - gInf) / (1 + k), (k - 1) / (1 + k)];
}

/**
 * A second-order shelf (a Butterworth pair of poles): gain g0 at 0 Hz, gInf at the top, the geometric mean of the two at hz; its |H|^2 goes as
 * (g0^2 W^4 + gInf^2 f^4) / (W^4 + f^4), so it moves from one gain to the other within about an octave. [b0, b1, b2, a1, a2] or null when flat.
 */
export function shelf2(g0, gInf, hz, rate) {
  if (g0 === gInf) return null;
  const k = tan(Math.PI * Math.min(hz, 0.45 * rate) / rate) * Math.sqrt(Math.sqrt(gInf / g0)), kk = k * k;
  const mid = k * Math.sqrt(2 * g0 * gInf), root2 = Math.sqrt(2), a0 = 1 + root2 * k + kk;
  return [(gInf + mid + g0 * kk) / a0, (2 * g0 * kk - 2 * gInf) / a0, (gInf - mid + g0 * kk) / a0, (2 * kk - 2) / a0, (1 - root2 * k + kk) / a0];
}

/** What the knobs (all 0..1) set, for one side. */
export function nectarDesign(k, rate, right) {
  const side = right ? 1 : 0, s = k.size, d = k.diffusion, sized = Math.max(s, 0.01) / 0.402;
  // decay: T60 at mid frequencies, and longer below 141 Hz and between 141 and 283 Hz
  const a0 = 29.4 * pow(k.decay + 0.006, 1.02) * pow(sized, -0.07), b0 = 0.36 * s;
  const t0 = Math.sqrt(a0 * a0 + b0 * b0), r0 = 60 / t0;
  const delta1 = r0 - 60 / Math.sqrt(t0 * t0 + 2.56), delta2 = r0 - 60 / Math.sqrt(t0 * t0 + 0.64);
  // the extra low decay goes as lowDelta W^4 / (W^4 + f^4): through delta1 at 100 Hz and delta2 at 200 Hz
  const rho = clamp(delta2 / delta1, 0.07, 0.95), lowHz4 = (rho * 16e8 - 1e8) / (1 - rho);
  const lowDelta = Math.min(delta1 * (1e8 + lowHz4) / lowHz4, 0.9 * r0), near = 0.06 * r0;
  // at 400 Hz the shelf may slow the decay by 6 % at most (the measured T60 holds from 400 Hz up): a shorter decay pulls its corner down
  const lowHz = Math.sqrt(Math.sqrt(lowDelta * lowHz4 / (lowHz4 + 256e8) > near ? near * 256e8 / (lowDelta - near) : lowHz4));
  // damping, interpolated in the knob
  const m = clamp(k.damping, 0, 1);
  let row = 0;
  while (row < DAMPING.length - 2 && m > DAMPING[row + 1][0]) row++;
  const [m0, dampA0, fd0, lp0] = DAMPING[row], [m1, dampA1, fd1, lp1] = DAMPING[row + 1], f = (m - m0) / (m1 - m0);
  const dampA = dampA0 + (dampA1 - dampA0) * f, dampHz = fd0 + (fd1 - fd0) * f;
  // the low pass on the starting spectrum: its frequency up to 0.5, then its pole down to none at 1
  // above size 0.402 the low pass on the starting spectrum fades out with the share of the size above 0.402 (measured at size 0.8, damping 0.5: the
  // tail at 8-16 kHz starts as loud as at 4 kHz)
  const startPole = (m <= 0.5 ? lowPassPole(lp0 + (lp1 - lp0) * f, rate) : lowPassPole(DAMPING[4][3], rate) * (1 - m) / 0.5)
    * (s > 0.402 ? 1 - clamp((s - 0.402) / 0.398, 0, 1) : 1);
  const tilt = k.colour < 0.5 ? (0.5 - k.colour) / 0.5 : 0;
  const onsetMs = 1.72 + 11.57 * s + (right ? 0.571 + 3.779 * s : 0);
  const pre = roundEven((250 * k.predelay + onsetMs) * rate / 1000);
  const diffusers = DIFFUSERS[side].map((x, j) => [Math.max(1, roundEven(x * onsetMs * rate / 1000)), DIFFUSER_GAINS[j] * d]);
  // the shortest line: diffusion 0 answers first at 49.6 ms at size 0.402 (onset, the four diffusers as plain delays, then the line)
  // above size 0.402 the damping is a loss per pass of the line, so its rate per second falls with the line length (measured at size 0.8: 8, 12
  // and 16 kHz decay 14.4, 17.0 and 19.3 dB/s at damping 0.5); at 0.402 and below the rates are as measured
  const dampPass = s > 0.402 ? (9.47 + 45.4 * 0.402) / (9.47 + 45.4 * s) : 1;
  const baseMs = 9.47 + 45.4 * s, lengths = LINES[side].map((x) => Math.max(1, roundEven(x * baseMs * rate / 1000)));
  // the output gain gives the measured starting power: the network holds its energy evenly over all its samples, and a sample is read one pass
  // of its line after it was written, so it is louder by that pass than the decay line drawn back to the start
  let total = 0, held = 0;
  for (const length of lengths) {
    const g = exp10(-r0 * length / rate / 20);
    total += length;
    held += 1 / (g * g);
  }
  // above size 0.402 the lines start later than the measured room fills up: the tail is raised by the decay over that gap (at most 4.5 dB), so the
  // energy follows the T60 as measured; the start is 0.5 dB under the measured -32.3 dB, which the early part and the diffusers add back
  const gapDb = Math.min(4.5, r0 * Math.max(0, s - 0.402) * 0.1);
  const startDb = -32.8 - 4.9 * log(sized) * LOG10_E + gapDb, outGain = Math.sqrt(exp10(startDb / 10) * total / held);
  let product = 1;
  for (const g of DIFFUSER_GAINS) product *= g;
  // the first tap is measured at 0.402 and 1; below 0.402 it stays at 0.214, so the early part never holds more energy than at 0.402
  const firstTap = 0.214 * pow(Math.max(sized, 1), -1.84), early = firstTap / product * pow(d, 2.16);
  // above size 0.402 the shortest line answers late (45.8 ms at size 0.8) while the measured room is already full: taps fill the gap with the
  // starting power of the tail times 1.5 x the share, decaying with the tail and fading out towards that pass (none at or below 0.402); measured at
  // size 0.8: 40-80 ms after the first sound -1.4 dB re 300-600 ms
  const share = s > 0.402 ? clamp((s - 0.402) / 0.398, 0, 1) : 0, span = lengths[0];
  const fill = share > 0 ? FILL[side].map((at, j) => {
    const delay = Math.max(1, roundEven(at * span));
    return [delay, FILL_SIGNS[side][j] * Math.sqrt(exp10(startDb / 10) * 1.5 * share * span / FILL[side].length) * exp10(r0 * (span - delay) / rate / 20) * (1 - at)];
  }) : [];
  const loops = lengths.map((length) => {
    const seconds = length / rate;
    return {
      length,
      gain: exp10(-r0 * seconds / 20),
      low: lowDelta > 0 ? shelf2(exp10(lowDelta * seconds / 20), 1, lowHz, rate) : null,
      shelves: [
        dampA > 0 ? shelf(1, exp10(-dampA * dampPass * seconds / 20), dampHz, rate) : null,
        tilt > 0 ? shelf(exp10(-tilt * 27.4 * seconds / 20), 1, 1776, rate) : null,
      ].filter((x) => x !== null),
    };
  });
  return {
    pre, diffusers, loops, outGain, early, fill, startPole, t0,
    colourStart: tilt > 0 ? shelf(exp10(tilt * 2.8 / 20), 1, 2000, rate) : null,
    highCut: highCutPole(k.highCut, rate), lowCut: highPassPole(20 + 2969 * k.lowCut, rate),
    inSigns: IN_SIGNS[side], outSigns: OUT_SIGNS[side],
  };
}

/** The room's answer to one channel (wet only, before the wet level). k: the knobs, 0..1. */
export function nectarWet(k, x, rate, right) {
  const z = nectarDesign(k, rate, right), length = x.length, wet = new Float64Array(length);
  const aps = z.diffusers.map(([n, g]) => ({ ring: new Float64Array(n), at: 0, g }));
  const lines = z.loops.map((l) => ({
    ring: new Float64Array(l.length), at: 0, gain: l.gain, low: l.low, lx1: 0, lx2: 0, ly1: 0, ly2: 0,
    shelves: l.shelves, x1: new Float64Array(l.shelves.length), y1: new Float64Array(l.shelves.length),
  }));
  const scale = Math.sqrt(1 / N), o = new Float64Array(N), v = new Float64Array(N);
  const fillRing = z.fill.length > 0 ? new Float64Array(z.loops[0].length) : null;
  let fillAt = 0;
  const startA = z.startPole, cs = z.colourStart, hc = z.highCut, lc = z.lowCut, lcGain = (1 + lc) / 2;
  let lp = 0, cx = 0, cy = 0, hcy = 0, lcx = 0, lcy = 0;
  for (let n = 0; n < length; n++) {
    let u = n >= z.pre ? x[n - z.pre] : 0;
    if (startA > 0) { lp += (1 - startA) * (u - lp); u = lp; }
    if (cs !== null) { const y = cs[0] * u + cs[1] * cx - cs[2] * cy; cx = u; cy = y; u = y; }
    for (const ap of aps) {
      const delayed = ap.ring[ap.at], w = u + ap.g * delayed;
      u = delayed - ap.g * w;
      ap.ring[ap.at] = w;
      ap.at = ap.at + 1 === ap.ring.length ? 0 : ap.at + 1;
    }
    let out = 0;
    for (let i = 0; i < N; i++) {
      const line = lines[i], read = line.ring[line.at];
      out += z.outSigns[i] * read;
      let y = read * line.gain;
      if (line.low !== null) {
        const q = line.low, next = q[0] * y + q[1] * line.lx1 + q[2] * line.lx2 - q[3] * line.ly1 - q[4] * line.ly2;
        line.lx2 = line.lx1; line.lx1 = y; line.ly2 = line.ly1; line.ly1 = next; y = next;
      }
      for (let j = 0; j < line.shelves.length; j++) {
        const sh = line.shelves[j], next = sh[0] * y + sh[1] * line.x1[j] - sh[2] * line.y1[j];
        line.x1[j] = y; line.y1[j] = next; y = next;
      }
      o[i] = y;
    }
    // the Hadamard matrix of eight, in three rounds of butterflies
    for (let h = 1; h < N; h *= 2) {
      for (let i = 0; i < N; i += 2 * h) {
        for (let j = i; j < i + h; j++) { const a = o[j], b = o[j + h]; o[j] = a + b; o[j + h] = a - b; }
      }
    }
    const into = u * scale;
    for (let i = 0; i < N; i++) {
      const line = lines[i];
      v[i] = o[i] * scale + z.inSigns[i] * into;
      line.ring[line.at] = v[i];
      line.at = line.at + 1 === line.ring.length ? 0 : line.at + 1;
    }
    let s = out * z.outGain - z.early * u;
    if (fillRing !== null) {
      // the ring holds the diffused input of the last pass of the shortest line; a tap of delay d reads the sample of d steps ago
      fillRing[fillAt] = u;
      for (const [d, g] of z.fill) s += g * fillRing[(fillAt - d + fillRing.length) % fillRing.length];
      fillAt = fillAt + 1 === fillRing.length ? 0 : fillAt + 1;
    }
    if (hc > 0) { hcy += (1 - hc) * (s - hcy); s = hcy; }
    const y = lcGain * (s - lcx) + lc * lcy;
    lcx = s; lcy = y;
    wet[n] = y;
  }
  return wet;
}
