// The peq 2.0 in the browser (twin of PeqRenderer.ProcessTwo and RunTwo in src/Ample.Audio/Engine/ExtraPeqTwo.cs, plan instrument-depth M13): slopes of 6 to 48 dB per
// octave, band-pass, tilt, bands 7 and 8, a stereo part per band, dynamic bands and an output gain. Floating-point state, rounded to 16 bit only at the end. @ample:peq-two
import { pause } from './yield-slice.mjs';
import { curvePerSample } from './curve-reader.mjs';
import { readPeq, sectionsOfText } from './effect-sections.mjs';
import { AmpleError } from './voice-synth-patch.mjs';
import { peqCoefficients, PEQ_CURVE_BLOCK } from './clientside-peq.mjs';
import { cos, exp, exp10, log, pow, sin } from './engine-math.mjs';   // EngineMath of the build (ExtraPeqTwo.cs, ExtraPeqLinear*.cs) in every song version

const DEFAULT_HZ = [80, 250, 800, 2500, 6000, 12000, 4000, 16000];
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
// the leading number of a text, as ExtraEffect.NumberOf
const numberOf = (text, fallback) => { const m = /^[+-]?[0-9.]*/.exec(String(text ?? '')); const v = m && m[0] !== '' ? Number.parseFloat(m[0]) : NaN; return Number.isFinite(v) ? v : fallback; };
const at = (curve, i, value) => (curve ? curve[Math.min(i, curve.length - 1)] : value);

/** The biquads [b0, b1, b2, a1, a2] of one band (twin of PeqRenderer.Stages). */
export function peqStages(type, slope, hz, gainDb, q, rate) {
  const w0 = 2 * Math.PI * Math.max(20, Math.min(rate * 0.45, hz)) / rate, cw = cos(w0), sw = sin(w0), stages = [];
  if (type === 'tilt') {
    stages.push(peqCoefficients('lowshelf', hz, -gainDb / 2, q, rate), peqCoefficients('highshelf', hz, gainDb / 2, q, rate));
  } else if (type === 'bandpass') {
    const alpha = sw / (2 * Math.max(0.1, q));
    for (let k = 0; k < Math.max(1, Math.floor(slope / 12)); k++) stages.push([alpha / (1 + alpha), 0, -alpha / (1 + alpha), -2 * cw / (1 + alpha), (1 - alpha) / (1 + alpha)]);
  } else if ((type === 'lowcut' || type === 'highcut') && slope !== 12) {
    const high = type === 'lowcut', order = slope / 6;
    if (order % 2 === 1) {
      const k = sw / (1 + cw);
      stages.push(high ? [1 / (1 + k), -1 / (1 + k), 0, (k - 1) / (1 + k), 0] : [k / (1 + k), k / (1 + k), 0, (k - 1) / (1 + k), 0]);
    }
    for (let s = 1; s <= Math.floor(order / 2); s++) {
      let stageQ = 1 / (2 * sin(Math.PI * (2 * s - 1) / (2 * order)));
      if (s === Math.floor(order / 2)) stageQ *= Math.max(0.1, q) / 0.70710678118654752;
      stages.push(peqCoefficients(type, hz, 0, stageQ, rate));
    }
  } else {
    stages.push(peqCoefficients(type, hz, gainDb, q, rate));
  }
  return stages;
}

function detectorStage(type, hz, q, rate) {
  if (type === 'lowshelf' || type === 'highcut') return peqCoefficients('highcut', hz, 0, 0.7071, rate);
  if (type === 'highshelf' || type === 'lowcut') return peqCoefficients('lowcut', hz, 0, 0.7071, rate);
  return peqStages('bandpass', 12, hz, 0, Math.max(0.5, q), rate)[0];
}

// one band over the given channels (Float64Array each, changed in place); twin of PeqRenderer.RunBand
async function runBand(chs, b, rate, signal) {
  const n = chs[0].length, dynamic = b.dynamic !== 'off', varying = dynamic || !!b.hzCurve || !!b.gainCurve || !!b.qCurve;
  const count = peqStages(b.type, b.slope, b.hz, b.gain, b.q, rate).length;
  const state = chs.map(() => Array.from({ length: count }, () => [0, 0, 0, 0])), det = chs.map(() => [0, 0, 0, 0]);
  let stages = [], env = 0, attack = 0, release = 0, dc = null;
  if (dynamic) {
    attack = exp(-1 / (Math.max(0.1, b.attackMs) * 0.001 * rate));
    release = exp(-1 / (Math.max(1, b.releaseMs) * 0.001 * rate));
    dc = detectorStage(b.type, clamp(b.hz, 20, 20000), b.q, rate);
  }
  for (let start = 0; start < n; start += 65536) {
    signal?.throwIfAborted();
    const end = Math.min(n, start + 65536);
    for (let i = start; i < end; i++) {
      if (i === 0 || (varying && i % PEQ_CURVE_BLOCK === 0)) {
        const hz = clamp(at(b.hzCurve, i, b.hz), 20, 20000), q = clamp(at(b.qCurve, i, b.q), 0.1, 18);
        let gain = clamp(at(b.gainCurve, i, b.gain), -24, 24);
        if (dynamic) {
          const level = 8.685889638065037 * log(Math.max(env, 1e-9));
          const over = b.dynamic === 'above' ? level - b.thresholdDb : b.thresholdDb - level;
          const move = over > 0 ? over * (1 - 1 / Math.max(1, b.ratio)) : 0;
          gain = Math.abs(gain) < 1e-9 ? 0 : gain * Math.min(1, move / Math.abs(gain));
          if (b.hzCurve || b.qCurve) dc = detectorStage(b.type, hz, q, rate);
        }
        stages = peqStages(b.type, b.slope, hz, gain, q, rate);
      }
      let peak = 0;
      for (let c = 0; c < chs.length; c++) {
        let x = chs[c][i];
        if (dynamic) {
          const ds = det[c], o = dc[0] * x + dc[1] * ds[0] + dc[2] * ds[1] - dc[3] * ds[2] - dc[4] * ds[3];
          ds[1] = ds[0]; ds[0] = x; ds[3] = ds[2]; ds[2] = o;
          peak = Math.max(peak, Math.abs(o));
        }
        for (let s = 0; s < count; s++) {
          const st = state[c][s], [b0, b1, b2, a1, a2] = stages[s], y = b0 * x + b1 * st[0] + b2 * st[1] - a1 * st[2] - a2 * st[3];
          st[1] = st[0]; st[0] = x; st[3] = st[2]; st[2] = y;
          x = y;
        }
        chs[c][i] = x;
      }
      if (dynamic) env = peak > env ? attack * env + (1 - attack) * peak : release * env + (1 - release) * peak;
    }
    await pause();
  }
}

// ---- linear phase (twin of PeqLinear in src/Ample.Audio/Engine/ExtraPeqLinear.cs) ----
const TAPS = { low: 2048, medium: 8192, high: 32768 };
export const peqLinearDelay = (quality) => (TAPS[quality] ?? 8192) / 2;

function fft(re, im, inverse) {
  const n = re.length;
  for (let i = 1, j = 0; i < n; i++) {
    let bit = n >> 1;
    for (; (j & bit) !== 0; bit >>= 1) j ^= bit;
    j ^= bit;
    if (i < j) { [re[i], re[j]] = [re[j], re[i]]; [im[i], im[j]] = [im[j], im[i]]; }
  }
  for (let len = 2; len <= n; len <<= 1) {
    const half = len / 2, wr = new Float64Array(half), wi = new Float64Array(half);
    for (let k = 0; k < half; k++) { const a = 2 * Math.PI * k / len; wr[k] = cos(a); wi[k] = inverse ? sin(a) : -sin(a); }
    for (let i = 0; i < n; i += len) {
      for (let k = 0; k < half; k++) {
        const a = i + k, b = a + half, tr = re[b] * wr[k] - im[b] * wi[k], ti = re[b] * wi[k] + im[b] * wr[k];
        re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
      }
    }
  }
  if (inverse) for (let i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
}

function magnitude(bands, frequency, rate) {
  const w = 2 * Math.PI * frequency / rate, s1 = sin(w), c1 = cos(w), s2 = sin(2 * w), c2 = cos(2 * w);
  let power = 1;
  for (const band of bands) {
    for (const [b0, b1, b2, a1, a2] of peqStages(band.type, band.slope, band.hz, band.gain, band.q, rate)) {
      const nr = b0 + b1 * c1 + b2 * c2, ni = -b1 * s1 - b2 * s2, dr = 1 + a1 * c1 + a2 * c2, di = -a1 * s1 - a2 * s2;
      power *= (nr * nr + ni * ni) / Math.max(1e-24, dr * dr + di * di);
    }
  }
  return pow(power, 0.5);   // EngineMath.Pow(power, 0.5), as ExtraPeqLinear.Magnitude
}

function kernelOf(bands, quality, rate) {
  const taps = TAPS[quality] ?? 8192;
  let size = 1;
  while (size < 2 * taps) size <<= 1;
  const re = new Float64Array(size), im = new Float64Array(size);
  for (let k = 0; k <= size / 2; k++) {
    const m = bands.length === 0 ? 1 : magnitude(bands, Math.max(1e-3, k * rate / size), rate);
    re[k] = m;
    if (k > 0 && k < size / 2) re[size - k] = m;
  }
  fft(re, im, true);
  const kernel = new Float64Array(taps + 1), middle = taps / 2;
  for (let j = 0; j <= taps; j++) {
    const window = 0.42 - 0.5 * cos(2 * Math.PI * j / taps) + 0.08 * cos(4 * Math.PI * j / taps);
    kernel[j] = re[(((j - middle) % size) + size) % size] * window;
  }
  return kernel;
}

async function filterLinear(x, kernel, signal) {
  const k = kernel.length, middle = (k - 1) / 2;
  let size = 1;
  while (size < 2 * k) size <<= 1;
  const block = size - k + 1, hr = new Float64Array(size), hi = new Float64Array(size);
  hr.set(kernel);
  fft(hr, hi, false);
  const full = new Float64Array(x.length + k - 1), re = new Float64Array(size), im = new Float64Array(size);
  for (let start = 0; start < x.length; start += block) {
    signal?.throwIfAborted();
    const count = Math.min(block, x.length - start);
    re.fill(0); im.fill(0);
    re.set(x.subarray(start, start + count));
    fft(re, im, false);
    for (let i = 0; i < size; i++) { const r = re[i] * hr[i] - im[i] * hi[i], m = re[i] * hi[i] + im[i] * hr[i]; re[i] = r; im[i] = m; }
    fft(re, im, true);
    const end = Math.min(count + k - 1, size);
    for (let i = 0; i < end; i++) full[start + i] += re[i];
    await pause();
  }
  return full.slice(middle, middle + x.length);
}


// ---- linear phase with bands that move (twin of PeqLinearMoving in src/Ample.Audio/Engine/ExtraPeqLinearMoving.cs) ----
export const PEQ_MOVING_MAX_COST = 400_000_000;
export const peqLinearGrid = (quality) => (TAPS[quality] ?? 8192) / 8;
export const peqLinearDesigns = (length, quality) => (length <= 0 ? 1 : Math.floor((length - 1) / peqLinearGrid(quality)) + 2);
export const peqLinearCost = (parts, length, quality, movingBands = 1) => parts * peqLinearDesigns(length, quality) * (TAPS[quality] ?? 8192) * Math.max(1, movingBands);

// the bands of a part at every grid point as fixed bands (curves read there; a dynamic band from its detector, the rule of runBand)
function trajectory(bands, listen, length, quality, rate) {
  const designs = peqLinearDesigns(length, quality), grid = peqLinearGrid(quality), result = Array.from({ length: designs }, () => new Array(bands.length));
  bands.forEach((b, k) => {
    const dynamic = b.dynamic !== 'off', detect = listen(b), det = detect.map(() => [0, 0, 0, 0]);
    let env = 0, attack = 0, release = 0, dc = null;
    if (dynamic) {
      attack = exp(-1 / (Math.max(0.1, b.attackMs) * 0.001 * rate));
      release = exp(-1 / (Math.max(1, b.releaseMs) * 0.001 * rate));
      dc = detectorStage(b.type, clamp(b.hz, 20, 20000), b.q, rate);
    }
    const bandAt = (i) => {
      const hz = clamp(at(b.hzCurve, i, b.hz), 20, 20000), q = clamp(at(b.qCurve, i, b.q), 0.1, 18);
      let gain = clamp(at(b.gainCurve, i, b.gain), -24, 24);
      if (dynamic) {
        const level = 8.685889638065037 * log(Math.max(env, 1e-9));
        const over = b.dynamic === 'above' ? level - b.thresholdDb : b.thresholdDb - level;
        const move = over > 0 ? over * (1 - 1 / Math.max(1, b.ratio)) : 0;
        gain = Math.abs(gain) < 1e-9 ? 0 : gain * Math.min(1, move / Math.abs(gain));
        if (b.hzCurve || b.qCurve) dc = detectorStage(b.type, hz, q, rate);
      }
      return { type: b.type, slope: b.slope, hz, gain, q };
    };
    let next = 0;
    for (let i = 0; i < length; i++) {
      if (i % grid === 0) result[next++][k] = bandAt(i);
      if (!dynamic) continue;
      let peak = 0;
      for (let c = 0; c < detect.length; c++) {
        const x = detect[c][i], ds = det[c], o = dc[0] * x + dc[1] * ds[0] + dc[2] * ds[1] - dc[3] * ds[2] - dc[4] * ds[3];
        ds[1] = ds[0]; ds[0] = x; ds[3] = ds[2]; ds[2] = o;
        peak = Math.max(peak, Math.abs(o));
      }
      env = peak > env ? attack * env + (1 - attack) * peak : release * env + (1 - release) * peak;
    }
    for (; next < designs; next++) result[next][k] = bandAt(Math.max(0, length - 1));
  });
  return result;
}

const designKey = (bands) => bands.map((b) => `${b.type}${b.slope} ${b.hz} ${b.gain} ${b.q}`).join(';');

async function filterMoving(x, bands, listen, quality, rate, signal) {
  const n = x.length, taps = TAPS[quality] ?? 8192, grid = peqLinearGrid(quality), middle = taps / 2, path = trajectory(bands, listen, n, quality, rate), keys = path.map(designKey);
  if (keys.every((k) => k === keys[0])) return filterLinear(x, kernelOf(path[0], quality, rate), signal);
  let size = 1;
  while (size < 2 * grid + taps) size <<= 1;
  const output = new Float64Array(n), re = new Float64Array(size), im = new Float64Array(size);
  let lastKey = '', hr = null, hi = null;
  for (let j = 0; j < path.length; j++) {
    signal?.throwIfAborted();
    const a = Math.max(0, (j - 1) * grid), b = Math.min(n, (j + 1) * grid);
    if (a >= b) continue;
    if (keys[j] !== lastKey) {
      hr = new Float64Array(size); hi = new Float64Array(size);
      hr.set(kernelOf(path[j], quality, rate));
      fft(hr, hi, false);
      lastKey = keys[j];
    }
    re.fill(0); im.fill(0);
    const first = a - middle, count = b - a + 2 * middle;
    for (let i = 0; i < count; i++) { const p = first + i; if (p >= 0 && p < n) re[i] = x[p]; }
    fft(re, im, false);
    for (let i = 0; i < size; i++) { const r = re[i] * hr[i] - im[i] * hi[i], m = re[i] * hi[i] + im[i] * hr[i]; re[i] = r; im[i] = m; }
    fft(re, im, true);
    for (let s = a; s < b; s++) output[s] += (grid - Math.abs(s - j * grid)) / grid * re[s - a + 2 * middle];
    await pause();
  }
  return output;
}

/** How many filters the linear mode makes at one grid point (one per part with bands). */
export function peqLinearParts(bands, stereo) {
  if (!stereo) return 1;
  return [bands.some((b) => b.stereo === 'stereo' || b.stereo === 'left'), bands.some((b) => b.stereo === 'stereo' || b.stereo === 'right'),
    bands.some((b) => b.stereo === 'mid'), bands.some((b) => b.stereo === 'side')].filter(Boolean).length;
}

// the bands of one part (twin of PeqRenderer.RunLinear)
async function runLinear(l, r, stereo, bands, quality, rate, signal, follow = false) {
  let forL = bands.filter((b) => b.stereo === 'stereo' || b.stereo === 'left'), forM = bands.filter((b) => b.stereo === 'mid'), forS = bands.filter((b) => b.stereo === 'side');
  const forR = bands.filter((b) => b.stereo === 'stereo' || b.stereo === 'right');
  if (!stereo) { forL = bands.filter((b) => b.stereo !== 'side'); forM = []; forS = []; }
  let outL, outR = r;
  if (follow) {
    const both = [l, r];
    outL = await filterMoving(l, forL, (b) => (!stereo ? [l] : b.stereo === 'stereo' ? both : [l]), quality, rate, signal);
    if (stereo) outR = await filterMoving(r, forR, (b) => (b.stereo === 'stereo' ? both : [r]), quality, rate, signal);
  } else {
    const kl = kernelOf(forL, quality, rate);
    outL = await filterLinear(l, kl, signal);
    if (stereo) outR = forR.length === forL.length && forR.every((b, i) => b === forL[i]) ? await filterLinear(r, kl, signal) : await filterLinear(r, kernelOf(forR, quality, rate), signal);
  }
  if (stereo && (forM.length || forS.length)) {
    const m = new Float64Array(outL.length), s = new Float64Array(outL.length);
    for (let i = 0; i < m.length; i++) { m[i] = (outL[i] + outR[i]) * 0.5; s[i] = (outL[i] - outR[i]) * 0.5; }
    const fm = follow ? await filterMoving(m, forM, () => [m], quality, rate, signal) : await filterLinear(m, kernelOf(forM, quality, rate), signal);
    const fs = follow ? await filterMoving(s, forS, () => [s], quality, rate, signal) : await filterLinear(s, kernelOf(forS, quality, rate), signal);
    for (let i = 0; i < m.length; i++) { outL[i] = fm[i] + fs[i]; outR[i] = fm[i] - fs[i]; }
  }
  return [outL, outR];
}

/** Runs the bands and the output gain over Float64 channels in place (twin of PeqRenderer.RunTwoD); also used by the eq 2.0. */
export async function applyBands(l, r, stereo, bands, outputGainDb, rate, signal) {
  const length = l.length;
  for (const band of bands) {
    if (!stereo) { if (band.stereo !== 'side') await runBand([l], band, rate, signal); continue; }
    if (band.stereo === 'left') await runBand([l], band, rate, signal);
    else if (band.stereo === 'right') await runBand([r], band, rate, signal);
    else if (band.stereo === 'mid' || band.stereo === 'side') {
      const m = new Float64Array(length), s = new Float64Array(length);
      for (let i = 0; i < length; i++) { m[i] = (l[i] + r[i]) * 0.5; s[i] = (l[i] - r[i]) * 0.5; }
      await runBand([band.stereo === 'mid' ? m : s], band, rate, signal);
      for (let i = 0; i < length; i++) { l[i] = m[i] + s[i]; r[i] = m[i] - s[i]; }
    } else await runBand([l, r], band, rate, signal);
  }
  if (outputGainDb !== 0) {
    const g = exp10(outputGainDb / 20);
    for (let i = 0; i < length; i++) { l[i] *= g; if (stereo) r[i] *= g; }
  }
}

/**
 * The peq of a block with sections. options: { specs (the "sections" of the peq template), sections (read sections, else params.$sections as text) }; timing as peqAudio.
 * Returns { sampleRate, channels }.
 */
export async function peqWithSections(audio, params, signal, timing, options = {}) {
  const rate = audio.sampleRate, length = audio.channels[0]?.length ?? 0, stereo = audio.channels.length > 1;
  const samplesPerBar = Math.round(rate * 60 / (Number(timing?.tempo) || 120) * (Number(timing?.beatsPerBar) || 4)), firstBar = Number(timing?.firstBar) || 1;
  const patch = readPeq('peq', options.sections ?? sectionsOfText(params.$sections), options.specs), bands = [];
  const text = (name) => String(params[name] ?? '').trim().replace(/^"|"$/g, '').trim();
  for (let n = 1; n <= 8; n++) {
    const sec = patch.bands.find((b) => b.number === n), flat = n <= 6;
    if ((flat && (params[`band${n}_enabled`] ?? 'on').toString().trim() === 'off') || sec?.off) continue;
    const defType = n === 1 ? 'lowshelf' : n === 6 ? 'highshelf' : 'peak';
    const type = sec && sec.type !== 'auto' && sec.type !== 'default' ? sec.type : flat ? (text(`band${n}_type`) || defType) : 'peak';
    const hzText = sec?.hz ? sec.hz : flat ? text(`band${n}_hz`) : '', gainText = sec?.gain ? sec.gain : flat ? text(`band${n}_gain`) : '', qText = sec?.q ? sec.q : flat ? text(`band${n}_q`) : '';
    const hzCurve = curvePerSample(hzText, samplesPerBar, rate, firstBar, length, 20, 20000), gainCurve = curvePerSample(gainText, samplesPerBar, rate, firstBar, length, -24, 24);
    const qCurve = curvePerSample(qText, samplesPerBar, rate, firstBar, length, 0.1, 18), gain = clamp(numberOf(gainText, 0), -24, 24);
    const p = sec ?? { slope: 12, stereo: 'stereo', dynamic: 'off', thresholdDb: -30, ratio: 2, attackMs: 10, releaseMs: 100 };
    if (patch.linear && !patch.followCurves && (hzCurve || gainCurve || qCurve || p.dynamic !== 'off')) {
      throw new AmpleError(`peq: linear phase takes fixed bands: band ${n} follows a curve or is dynamic (phase { follow-curves on } lets it follow)`);
    }
    if (!patch.linear && ['peak', 'lowshelf', 'highshelf', 'tilt'].includes(type) && !gainCurve && gain === 0) continue;
    bands.push({
      type, slope: p.slope, stereo: p.stereo, dynamic: p.dynamic, thresholdDb: p.thresholdDb, ratio: p.ratio, attackMs: p.attackMs, releaseMs: p.releaseMs,
      hzCurve, hz: clamp(numberOf(hzText, DEFAULT_HZ[n - 1]), 20, 20000), gainCurve, gain, qCurve, q: clamp(numberOf(qText, 1), 0.1, 18),
    });
  }
  if (!patch.linear && !bands.length && patch.outputGainDb === 0) return audio;
  let l = Float64Array.from(audio.channels[0]), r = stereo ? Float64Array.from(audio.channels[1]) : l;
  if (patch.linear) {
    if (patch.followCurves && bands.some((b) => b.hzCurve || b.gainCurve || b.qCurve || b.dynamic !== 'off')) {
      const parts = peqLinearParts(bands, stereo), cost = peqLinearCost(parts, length, patch.quality, bands.filter((b) => b.hzCurve || b.gainCurve || b.qCurve || b.dynamic !== 'off').length);
      if (cost > PEQ_MOVING_MAX_COST) {
        const made = parts * peqLinearDesigns(length, patch.quality);
        throw new AmpleError(`peq: linear phase that follows curves would design ${made} filters of ${TAPS[patch.quality] ?? 8192} points (${cost} filter points); `
          + `the limit is ${PEQ_MOVING_MAX_COST}. Use a shorter block or a lower quality.`);
      }
    }
    [l, r] = await runLinear(l, stereo ? r : l, stereo, bands, patch.quality, rate, signal, patch.followCurves);
    bands.length = 0;
  }
  await applyBands(l, r, stereo, bands, patch.outputGainDb, rate, signal);
  return { sampleRate: rate, channels: stereo ? [Float32Array.from(l), Float32Array.from(r)] : [Float32Array.from(l)] };
}
