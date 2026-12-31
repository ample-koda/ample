// The gain of a volume block, as the server computes it (VolumeRenderer.cs, Automation.cs, Fades.cs), for the offline preview and the live graph. All of it is whole numbers on the server (Q15 gains,
// truncating divisions); here the same arithmetic, so a volume with auto(...), lfo(...), env(...), fadein(...) or fadeout(...) follows the render.
//  - a static gain is the dB of the parameter, decimals included, as the server computes it (GainFromCentiDb: 32768 * 1.12201845...^dB, rounded, -60..+48 dB);
//  - auto/lfo/env: the gains of the points joined by straight lines in the gain (not in dB), the time counted from the start of the song, the take from bar `firstBar`;
//  - fadein/fadeout(start, length[, lin|equal|exp]): the amount in Q15 per sample, equal power with an integer square root.
import { panPoints } from './live-pan-auto.mjs';
import { gainFromCentiDb } from './fixed-math.mjs';
import { exp, log } from './engine-math.mjs';   // EngineMath of the build (Envelope.NectarVolume) in every song version

/** The Q15 gain of a level in dB, -60..+48 (GainFromCentiDb of the build, its table in whole numbers: the same in every song version). */
export const gainQ15Wide = (db) => gainFromCentiDb(Math.round(Math.max(-60, Math.min(48, db)) * 100));

const FADE = /^(fadein|fadeout)\((.*)\)$/s, POSITION = /^(\d{1,6})(?:\.(\d{1,6}))?\s*(?:(s)|bars?)?$/;
const micro = (text) => { const m = POSITION.exec(text.trim()); return m ? { value: BigInt(m[1]) * 1000000n + BigInt((m[2] || '').padEnd(6, '0')), seconds: Boolean(m[3]) } : null; };

/** The fade of a text as { fadeIn, start, span (samples), shape }, or null when it is not a fade the server reads. */
function parseFade(text, samplesPerBar, rate) {
  const m = FADE.exec(String(text ?? '').trim());
  if (!m) return null;
  const parts = m[2].split(',').map((p) => p.trim());
  if (parts.length < 2 || parts.length > 3) return null;
  const start = micro(parts[0]), length = micro(parts[1]);
  if (!start || !length || length.value <= 0n || (!start.seconds && start.value < 1000000n)) return null;
  const shape = (parts[2] || 'lin').toLowerCase();
  if (!['lin', 'linear', 'equal', 'exp'].includes(shape)) return null;
  const bars = BigInt(samplesPerBar), hz = BigInt(rate);
  const at = start.seconds ? start.value * hz / 1000000n : (start.value - 1000000n) * bars / 1000000n;
  const span = length.seconds ? length.value * hz / 1000000n : length.value * bars / 1000000n;
  return { fadeIn: m[1] === 'fadein', start: Number(at), span: Math.max(1, Number(span)), shape: shape === 'linear' ? 'lin' : shape };
}
const shapeOf = (shape, p) => (shape === 'equal' ? Math.floor(Math.sqrt(p * 32768)) : shape === 'exp' ? Math.floor(p * p / 32768) : p);

/**
 * The gain (Q15 / 32768) at sample i of a take that starts at bar `firstBar` of the song, as a function cheap to call in order; null when the text is not an automation the server reads.
 * `firstBar` is 0 or less in a live loop that begins before the block does: the curve then holds its first value until the block begins.
 */
export function volumeCurve(text, samplesPerBar, rate, firstBar = 1) {
  const fade = parseFade(text, samplesPerBar, rate), origin = (firstBar - 1) * samplesPerBar;
  if (fade) {
    const end = fade.start + fade.span;
    return (i) => {
      const at = origin + i, p = at <= fade.start ? 0 : at >= end ? 32768 : Math.floor((at - fade.start) * 32768 / fade.span);
      return shapeOf(fade.shape, fade.fadeIn ? p : 32768 - p) / 32768;
    };
  }
  const points = panPoints(text, samplesPerBar, rate, true);
  if (!points) return null;
  const gains = points.map((p) => gainQ15Wide(p.value));
  let segment = 0;
  return (i) => {
    const absolute = origin + i;
    if (segment > 0 && absolute < points[segment].sample) segment = 0;
    while (segment + 1 < points.length && absolute >= points[segment + 1].sample) segment++;
    if (absolute < points[0].sample || segment + 1 >= points.length) return (absolute < points[0].sample ? gains[0] : gains[gains.length - 1]) / 32768;
    const from = points[segment].sample, to = points[segment + 1].sample;
    return (gains[segment] + Math.trunc((gains[segment + 1] - gains[segment]) * (absolute - from) / Math.max(1, to - from))) / 32768;
  };
}

/** The sample of the song where the gain first changes (a window of a test starts a little before it), 0 when there is none. */
export function automationFocus(text, samplesPerBar, rate) {
  const fade = parseFade(text, samplesPerBar, rate);
  if (fade) return fade.start;
  const points = panPoints(text, samplesPerBar, rate, true);
  if (!points) return 0;
  const index = points.findIndex((p, i) => i + 1 < points.length && points[i + 1].value !== p.value);
  return index < 0 ? 0 : points[index].sample;
}

const FULL = 10000;
let nectarTable = null;
/** The Q15 gain of a fader knob in hundredths of a percent (0..10000), linear or nectar ((11^x - 1) / 10), as Fader.Gain. */
export function faderQ15(knob, nectar) {
  const k = Math.max(0, Math.min(FULL, knob));
  if (!nectar) return Math.floor((k * 32768 + FULL / 2) / FULL);
  if (!nectarTable) {
    nectarTable = new Int32Array(FULL + 1);
    const ln11 = log(11);
    for (let i = 0; i <= FULL; i++) { const v = 32768 * (exp(ln11 * i / FULL) - 1) / 10; nectarTable[i] = Math.sign(v) * Math.round(Math.abs(v)); }
  }
  return nectarTable[k];
}

/**
 * The fader of a volume block (twin of Fader.cs): null when it is not written or sits at 100 %, a Q15 number when fixed, or a function of the sample of the take
 * (Q15) when it moves: the knob in a straight line between the points in knob space (hundredths of a percent, truncated), the curve after. A fade is refused.
 */
export function faderGain(text, curve, samplesPerBar, rate, firstBar = 1) {
  // the points of a control or an expression (clientside-control-curves.mjs, whole percents), as ControlBinding.Points with scale 100
  const steered = Array.isArray(text), t = steered ? '' : String(text ?? '').trim().replace(/^"|"$/g, '').trim(), nectar = String(curve ?? '').trim() === 'nectar';
  if (steered && !text.length) return null;
  if (!steered && !t) return null;
  if (FADE.test(t)) throw new Error(`The fader '${t}' is a knob: write a percent or auto(bar:percent, ...), not a fade.`);
  if (!steered && !/^(auto|lfo|env)\(/.test(t)) {
    const m = /^[+-]?\d*(?:\.\d*)?/.exec(t), n = m && /\d/.test(m[0]) ? Number(m[0]) : NaN;
    const knob = Number.isFinite(n) && Math.abs(n) < 1e6 ? Math.max(0, Math.min(FULL, Math.sign(n) * Math.round(Math.abs(n) * 100 + 1e-7))) : FULL;
    return knob === FULL ? null : faderQ15(knob, nectar);
  }
  const points = steered ? text : panPoints(t.replaceAll('%', ''), samplesPerBar, rate, true);
  if (!points) throw new Error(`The fader '${t}' must look like auto(1:100, 5:37.5).`);
  const samples = points.map((p) => p.sample), knobs = points.map((p) => Math.max(0, Math.min(FULL, Math.round(p.value * 100))));
  const origin = (firstBar - 1) * samplesPerBar;
  let segment = 0;
  return (i) => {
    const absolute = origin + i;
    if (segment > 0 && absolute < samples[segment]) segment = 0;
    while (segment + 1 < samples.length && absolute >= samples[segment + 1]) segment++;
    if (absolute < samples[0] || segment + 1 >= samples.length) return faderQ15(absolute < samples[0] ? knobs[0] : knobs[knobs.length - 1], nectar);
    const from = samples[segment], to = samples[segment + 1];
    return faderQ15(knobs[segment] + Math.trunc((knobs[segment + 1] - knobs[segment]) * (absolute - from) / Math.max(1, to - from)), nectar);
  };
}
