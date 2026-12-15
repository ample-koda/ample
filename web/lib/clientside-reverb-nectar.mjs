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
// the movement of the lines (nectar { modulation-rate, modulation-depth }): the rate of each line against the written rate, and its starting phase
// (a share of a turn); fixed, so every render is the same
const MOD_RATES = [1, 1.13, 0.87, 1.21, 0.93, 1.07, 0.79, 1.17];
const MOD_PHASES = [0, 0.375, 0.75, 0.125, 0.5, 0.875, 0.25, 0.625];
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
    law: { r0, lowDelta, lowHz, dampA, dampPass, dampHz, tilt }, startDb,
  };
}

/** The loss of one pass of a loop of length samples (twin of ReverbNectar.LoopOf). */
export function loopOf(length, rate, w) {
  const seconds = length / rate;
  return {
    length,
    gain: exp10(-w.r0 * seconds / 20),
    low: w.lowDelta > 0 ? shelf2(exp10(w.lowDelta * seconds / 20), 1, w.lowHz, rate) : null,
    shelves: [
      w.dampA > 0 ? shelf(1, exp10(-w.dampA * w.dampPass * seconds / 20), w.dampHz, rate) : null,
      w.tilt > 0 ? shelf(exp10(-w.tilt * 27.4 * seconds / 20), 1, 1776, rate) : null,
    ].filter((x) => x !== null),
  };
}

// the tank shape (twin of ReverbNectarTank.cs): the measured plate after Dattorro, the paper's lengths at 29761 Hz times 44100 / 29761 times 0.7115 at
// size 0.402, scaled with the size as measured
const TANK_FIXED = 127, TANK_SCALE = 44100.0 / 29761 * 0.7115;
const TANK_IN = [142, 107, 379, 277], TANK_IN_GAINS = [0.75, 0.75, 0.625, 0.625];
const TANK_HALVES = [[672, 4453, 1800, 3720], [908, 4217, 2656, 3163]];
const TANK_OUT = [
  [[1, 1, 264, 1], [1, 1, 2973, -1], [1, 2, 1913, -1], [1, 3, 2496, -1], [0, 1, 1689, 1], [0, 2, 186, 1], [0, 3, 1565, 1]],
  [[0, 1, 351, 1], [0, 1, 3626, 1], [0, 2, 1727, -1], [0, 3, 3173, -1], [1, 1, 1809, -1], [1, 2, 335, 1], [1, 3, 620, 1]],
];

// the lengths against the size: through the measured loops at 0.2, 0.402 and 0.8
const sizeLaw = (size) => 0.27976646 + 1.773438 * size + 0.04524307 * size * size;

// The numbers of the tank's steps go in and out through T (#2744): a double passed to or returned from a call that is not inlined is boxed, and a
// closure variable that holds a double is boxed on every write, so the live room passes none. T: [0] the delay d, [1] the value v, [2] the gain g,
// [3] what the step gives.
const T = new Float64Array(4);

function tankLine(length) { return { length, ring: new Float64Array(length + 1), at: 0 }; }

// the value v (T[1]) goes into the line
function tankWrite(line) { line.ring[line.at] = T[1]; line.at = line.at + 1 === line.ring.length ? 0 : line.at + 1; }

// the sample written d (T[0]) steps ago, read between two samples (linear), into T[3]
function tankAgo(line) {
  const ring = line.ring;
  let pos = line.at - T[0];
  while (pos < 0) pos += ring.length;
  const i0 = Math.trunc(pos), frac = pos - i0, a = ring[i0];
  if (frac === 0) { T[3] = a; return; }
  const b = ring[i0 + 1 === ring.length ? 0 : i0 + 1];
  T[3] = a + (b - a) * frac;
}

// an all-pass of v (T[1]), gain g (T[2]), delay d (T[0]); its output into T[3]
function tankAllPass(line) {
  const v = T[1], g = T[2];
  tankAgo(line);
  const delayed = T[3], w = v + g * delayed;
  T[1] = w;
  tankWrite(line);
  T[3] = delayed - g * w;
}

// the loss of a loop on y (T[1]), into T[3]
function tankPass(line, st) {
  let y = T[1] * line.gain;
  if (line.low !== null) {
    const q = line.low, next = q[0] * y + q[1] * st[0] + q[2] * st[1] - q[3] * st[2] - q[4] * st[3];
    st[1] = st[0]; st[0] = y; st[3] = st[2]; st[2] = next; y = next;
  }
  for (let j = 0; j < line.shelves.length; j++) {
    const sh = line.shelves[j], next = sh[0] * y + sh[1] * st[4 + 2 * j] - sh[2] * st[5 + 2 * j];
    st[4 + 2 * j] = y; st[5 + 2 * j] = next; y = next;
  }
  T[3] = y;
}

/** The tank room one sample at a time with its state (twin of ReverbNectar.TankRoom): returns next(x) for one side; x is the mono sum of the input. */
export function nectarRoomTank(k, rate, right, origin = 0) { return nextOf(nectarRunTank(k, rate, right, origin)); }

// a live room ({ io, run }) as next(x)
function nextOf(room) {
  const io = room.io, run = room.run;
  return (x) => { io[0] = x; run(); return io[1]; };
}

/** The tank room as { io, run }: run() takes x from io[0] and leaves the sample in io[1]; no number is passed, returned or boxed (#2744). */
export function nectarRunTank(k, rate, right, origin = 0) {
  const z = nectarDesign(k, rate, right), side = right ? 1 : 0;
  const d = clamp(k.diffusion, 0, 1), scale = TANK_SCALE * sizeLaw(k.size) / sizeLaw(0.402) * rate / 44100;
  const len = (v) => Math.max(1, roundEven(v * scale));
  const pre = roundEven(250 * k.predelay * rate / 1000 + TANK_FIXED * rate / 44100);
  const depth = clamp(k.modulationDepth ?? 0, 0, 5) * rate / 1000, modRate = clamp(k.modulationRate ?? 0, 0, 10), moving = depth > 0 && modRate > 0;
  const extra = moving ? Math.ceil(depth) + 2 : 0;
  const inAp = TANK_IN.map((v) => tankLine(len(v)));
  const ap1 = [], dl1 = [], ap2 = [], dl2 = [], loss = [], st = [];
  let loop = 0;
  for (let h = 0; h < 2; h++) {
    const [a, b, c, e] = TANK_HALVES[h];
    ap1.push(tankLine(len(a) + extra)); dl1.push(tankLine(len(b))); ap2.push(tankLine(len(c))); dl2.push(tankLine(len(e)));
    loop += len(a) + len(b) + len(c) + len(e);
  }
  for (let h = 0; h < 2; h++) {
    const [a, b, c, e] = TANK_HALVES[h];
    loss.push(loopOf(len(a) + len(b) + len(c) + len(e), rate, z.law));
    st.push(new Float64Array(4 + 2 * loss[h].shelves.length));
  }
  const tapGain = Math.sqrt(exp10(z.startDb / 10) * loop / 14), taps = TANK_OUT[side], g1 = 0.70 * d, g2 = 0.50 * d;
  const mc = new Float64Array(2), ms = new Float64Array(2), stepC = new Float64Array(2), stepS = new Float64Array(2);
  if (moving) {
    for (let i = 0; i < 2; i++) {
      const hz = modRate * MOD_RATES[i], turns = hz * origin / rate + MOD_PHASES[i];
      [ms[i], mc[i]] = sinCos(2 * Math.PI * (turns - Math.floor(turns)));
      [stepS[i], stepC[i]] = sinCos(2 * Math.PI * hz / rate);
    }
  }
  const startA = z.startPole, cs = z.colourStart, hc = z.highCut, lc = z.lowCut, lcGain = (1 + lc) / 2;
  // the filter states (lp, cx, cy, hcy, lcx, lcy) in a typed array: a closure variable that holds a double is boxed on every write
  const f = new Float64Array(6), io = new Float64Array(2);
  let preAt = 0;
  const halfOut = new Float64Array(2), into = new Float64Array(2), preRing = pre > 0 ? new Float64Array(pre) : null;
  const run = () => {
    const x = io[0];
    let u = x;
    if (preRing !== null) { u = preRing[preAt]; preRing[preAt] = x; preAt = preAt + 1 === pre ? 0 : preAt + 1; }
    if (startA > 0) { f[0] += (1 - startA) * (u - f[0]); u = f[0]; }
    if (cs !== null) { const y = cs[0] * u + cs[1] * f[1] - cs[2] * f[2]; f[1] = u; f[2] = y; u = y; }
    for (let j = 0; j < 4; j++) { T[1] = u; T[2] = TANK_IN_GAINS[j] * d; T[0] = inAp[j].length; tankAllPass(inAp[j]); u = T[3]; }
    let s = 0;
    for (let t = 0; t < taps.length; t++) {
      const tap = taps[t], half = tap[0], part = tap[1], line = part === 1 ? dl1[half] : part === 2 ? ap2[half] : dl2[half];
      T[0] = Math.min(line.length, Math.max(1, roundEven(tap[2] * scale)));
      tankAgo(line);
      s += tap[3] * T[3];
    }
    into[0] = u + halfOut[1]; into[1] = u + halfOut[0];
    for (let h = 0; h < 2; h++) {
      const move = moving ? depth * (1 - mc[h]) / 2 : 0;
      T[1] = into[h]; T[2] = -g1; T[0] = ap1[h].length - extra + move;
      tankAllPass(ap1[h]);
      const v = T[3];
      T[0] = dl1[h].length;
      tankAgo(dl1[h]);
      const a = T[3];
      T[1] = v;
      tankWrite(dl1[h]);
      T[1] = a;
      tankPass(loss[h], st[h]);
      T[1] = T[3]; T[2] = g2; T[0] = ap2[h].length;
      tankAllPass(ap2[h]);
      const b = T[3];
      T[0] = dl2[h].length;
      tankAgo(dl2[h]);
      halfOut[h] = T[3];
      T[1] = b;
      tankWrite(dl2[h]);
    }
    if (moving) {
      for (let i = 0; i < 2; i++) {
        const c = mc[i] * stepC[i] - ms[i] * stepS[i];
        ms[i] = ms[i] * stepC[i] + mc[i] * stepS[i];
        mc[i] = c;
      }
    }
    s = s * tapGain - z.early * u;
    if (hc > 0) { f[3] += (1 - hc) * (s - f[3]); s = f[3]; }
    const y = lcGain * (s - f[4]) + lc * f[5];
    f[4] = s; f[5] = y;
    io[1] = y;
  };
  return { io, run };
}

/** The room's answer with the tank shape (wet only, before the wet level); x is the mono sum of the input (twin of ReverbNectar.WetTank). */
export function nectarWetTank(k, x, rate, right, origin = 0) {
  const room = nectarRoomTank(k, rate, right, origin), wet = new Float64Array(x.length);
  for (let n = 0; n < wet.length; n++) wet[n] = room(x[n]);
  return wet;
}

/** The room's answer to one channel (wet only, before the wet level). k: the knobs, 0..1; origin: the song frame of x[0] (the lines move on the song clock). */
export function nectarWet(k, x, rate, right, origin = 0) {
  const room = nectarRoom(k, rate, right, origin), wet = new Float64Array(x.length);
  for (let n = 0; n < wet.length; n++) wet[n] = room(x[n]);
  return wet;
}

/** The room of one side one sample at a time with its state, any shape (twin of ReverbNectar.Room.Create): returns next(x); the lines move on the song clock from `origin`. */
export function nectarRoom(k, rate, right, origin = 0) { return nextOf(nectarRun(k, rate, right, origin)); }

/** nectarRoom as { io, run } (x in io[0], the sample out in io[1]): the live room passes, returns and boxes no number (#2744). */
export function nectarRun(k, rate, right, origin = 0) {
  if (k.shape === 'tank') return nectarRunTank(k, rate, right, origin);
  const z = nectarDesign(k, rate, right);
  const depth = clamp(k.modulationDepth ?? 0, 0, 5) * rate / 1000, modRate = clamp(k.modulationRate ?? 0, 0, 10), moving = depth > 0 && modRate > 0;
  // each line's delay moves between its length and its length + depth: d = length + depth (1 - cos) / 2, the cosine turned one step per sample
  const mc = new Float64Array(N), ms = new Float64Array(N), stepC = new Float64Array(N), stepS = new Float64Array(N);
  if (moving) {
    for (let i = 0; i < N; i++) {
      const hz = modRate * MOD_RATES[i], turns = hz * origin / rate + MOD_PHASES[i] + (right ? 0.0625 : 0);
      [ms[i], mc[i]] = sinCos(2 * Math.PI * (turns - Math.floor(turns)));
      [stepS[i], stepC[i]] = sinCos(2 * Math.PI * hz / rate);
    }
  }
  const aps = z.diffusers.map(([n, g]) => ({ ring: new Float64Array(n), at: 0, g }));
  const lines = z.loops.map((l) => ({
    ring: new Float64Array(l.length + (moving ? Math.ceil(depth) + 2 : 0)), at: 0, length: l.length, gain: l.gain, low: l.low, lx1: 0, lx2: 0, ly1: 0, ly2: 0,
    shelves: l.shelves, x1: new Float64Array(l.shelves.length), y1: new Float64Array(l.shelves.length),
  }));
  const scale = Math.sqrt(1 / N), o = new Float64Array(N), v = new Float64Array(N);
  const fillRing = z.fill.length > 0 ? new Float64Array(z.loops[0].length) : null;
  let fillAt = 0;
  const startA = z.startPole, cs = z.colourStart, hc = z.highCut, lc = z.lowCut, lcGain = (1 + lc) / 2;
  // the filter states (lp, cx, cy, hcy, lcx, lcy) in a typed array: a closure variable that holds a double is boxed on every write
  const f = new Float64Array(6), io = new Float64Array(2);
  let preAt = 0;
  const preRing = z.pre > 0 ? new Float64Array(z.pre) : null;
  const run = () => {
    const x = io[0];
    let u = x;
    if (preRing !== null) { u = preRing[preAt]; preRing[preAt] = x; preAt = preAt + 1 === z.pre ? 0 : preAt + 1; }
    if (startA > 0) { f[0] += (1 - startA) * (u - f[0]); u = f[0]; }
    if (cs !== null) { const y = cs[0] * u + cs[1] * f[1] - cs[2] * f[2]; f[1] = u; f[2] = y; u = y; }
    for (let a = 0; a < aps.length; a++) {
      const ap = aps[a], delayed = ap.ring[ap.at], w = u + ap.g * delayed;
      u = delayed - ap.g * w;
      ap.ring[ap.at] = w;
      ap.at = ap.at + 1 === ap.ring.length ? 0 : ap.at + 1;
    }
    let out = 0;
    for (let i = 0; i < N; i++) {
      const line = lines[i];
      let read;
      if (moving) {
        // the sample written d steps ago, read between two samples (linear)
        let pos = line.at - (line.length + depth * (1 - mc[i]) / 2);
        if (pos < 0) pos += line.ring.length;
        const i0 = Math.trunc(pos), frac = pos - i0, a = line.ring[i0], b = line.ring[i0 + 1 === line.ring.length ? 0 : i0 + 1];
        read = a + (b - a) * frac;
        const c = mc[i] * stepC[i] - ms[i] * stepS[i];
        ms[i] = ms[i] * stepC[i] + mc[i] * stepS[i];
        mc[i] = c;
      } else {
        read = line.ring[line.at];
      }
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
      for (let t = 0; t < z.fill.length; t++) s += z.fill[t][1] * fillRing[(fillAt - z.fill[t][0] + fillRing.length) % fillRing.length];
      fillAt = fillAt + 1 === fillRing.length ? 0 : fillAt + 1;
    }
    if (hc > 0) { f[3] += (1 - hc) * (s - f[3]); s = f[3]; }
    const y = lcGain * (s - f[4]) + lc * f[5];
    f[4] = s; f[5] = y;
    io[1] = y;
  };
  return { io, run };
}
