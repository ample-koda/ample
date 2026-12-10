// The pure part of the automation editor (plan X06): reading and writing auto(bar:value, ...) texts. Twin of Automation.cs in Ample.Core.
// @ample:automation
import { parseShape, expandShape } from './automation-shapes.mjs';

/** The automatable parameters by block type, with their range, unit and whether the value axis is logarithmic. */
import { splitAutoPoints } from './auto-points.mjs';

export const AUTOMATABLE = {
  volume: { gain: { min: -60, max: 48, unit: 'dB' }, fader: { min: 0, max: 100, unit: '%' } },
  pan: { pan: { min: -32, max: 32, unit: '' } },
  filter: { cutoff: { min: 20, max: 20000, unit: 'Hz', log: true }, resonance: { min: 0, max: 100, unit: '%' } },
  compressor: { threshold: { min: -60, max: 0, unit: 'dB' }, knee: { min: 0, max: 24, unit: 'dB' } },
  delay: { mix: { min: 0, max: 100, unit: '%' } },
  reverb: { mix: { min: 0, max: 100, unit: '%' } },
  chorus: { mix: { min: 0, max: 100, unit: '%' } },
  flanger: { mix: { min: 0, max: 100, unit: '%' }, feedback: { min: 0, max: 90, unit: '%' } },
  phaser: { mix: { min: 0, max: 100, unit: '%' } },
  bitcrusher: { mix: { min: 0, max: 100, unit: '%' }, bits: { min: 2, max: 16, unit: '' }, downsample: { min: 1, max: 64, unit: '' } },
  pitch: { semitones: { min: -24, max: 24, unit: 'st' } },
  // the curves of 2026-12-07 (groups 1 to 4): the ranges of the templates
  bus: { gain: { min: -60, max: 48, unit: 'dB' }, fader: { min: 0, max: 100, unit: '%' } },
  mixer: { fader: { min: 0, max: 100, unit: '%' } },
  'midi-render': { gain: { min: -24, max: 48, unit: 'dB' } },
  synth: {
    detune: { min: 0, max: 50, unit: 'cents' }, attack: { min: 1, max: 5000, unit: 'ms', log: true }, decay: { min: 1, max: 5000, unit: 'ms', log: true },
    sustain: { min: 0, max: 100, unit: '%' }, release: { min: 1, max: 8000, unit: 'ms', log: true },
  },
  sampler: { release: { min: 1, max: 2000, unit: 'ms', log: true } },
  duck: { release: { min: 10, max: 2000, unit: 'ms', log: true } },
  limiter: { release: { min: 1, max: 4000, unit: 'ms', log: true } },
  ringmod: { ratio: { min: 0.125, max: 8, unit: '', log: true } },
  deesser: { threshold: { min: -60, max: 0, unit: 'dB' }, ratio: { min: 1, max: 20, unit: '' } },
  'delay-llama': { vowel: { min: 0, max: 100, unit: '%' }, voice: { min: 0, max: 100, unit: '%' }, mouth: { min: 0, max: 100, unit: '%' } },
  'midi-clip': { bend: { min: -100, max: 100, unit: '%' } },
};

/** The range of an automatable parameter for a block with these parameters: a pitch curve with a range set is drawn in percent of that range (-100 to 100). */
export function automationRange(type, name, params = {}) {
  const range = AUTOMATABLE[type]?.[name];
  if (!range) return null;
  if (type === 'pitch' && name === 'semitones' && Number.parseFloat(String(params.range ?? '').replace(/^"|"$/g, '')) > 0) return { min: -100, max: 100, unit: '%' };
  return range;
}

export const isAutomation = (text) => /^\s*(auto|lfo|env|fadein|fadeout)\(/.test(String(text ?? ''));

/**
 * The points of an auto(...) text as [{ bar, value }] sorted by bar; null when the text is something else (a number, an lfo, a malformed text).
 * A bar may have decimals (4.5 is half way through bar 4) and a value a sign (+3), as the server reads them (Automation.cs ParseSamples).
 * A point in seconds (12s) cannot be placed on the bars here: such a curve is null too, and `unreadableAuto` says so.
 */
export function parseAuto(text) {
  const parts = splitAutoPoints(String(text ?? ''), true);
  if (!parts) return null;
  const points = [];
  for (const part of parts) {
    const pm = /^(\d+(?:\.\d+)?)\s*$/.exec(part.position.trim()), vm = /^\s*([+-]?\d+)\s*(?:dB|Hz|%)?(?:\s+((?:linear|hold|exp|s|sine|square|saw|pulse|stairs)\b.*))?$/i.exec(part.value);
    if (!pm || !vm || Number(pm[1]) < 1) return null;
    const words = (vm[2] ?? '').trim().split(/\s+/).filter(Boolean).join(' '), parsed = parseShape(words);   // the segment to the next point (plan ID13)
    if (parsed.error) return null;
    const point = { bar: Number(pm[1]), value: Number(vm[1]) };
    if (words && parsed.shape.kind !== 'linear') point.shape = words;
    points.push(point);
  }
  return points.length ? points.sort((a, b) => a.bar - b.bar) : null;
}

/** True for an auto(...) curve the editor cannot show (a point in seconds, or a text it does not read): it must be edited as text, never replaced by a flat line. */
export const unreadableAuto = (text) => /^\s*auto\(/.test(String(text ?? '')) && parseAuto(text) === null;

/** Writes points back: one point per bar position (a later point on the same place wins); a bar with decimals keeps them (up to 4). */
export function formatAuto(points) {
  const byBar = new Map();
  for (const p of points) byBar.set(Math.max(1, Math.round(p.bar * 10000) / 10000), { value: Math.round(p.value), shape: p.shape ?? '' });
  return `auto(${[...byBar].sort((a, b) => a[0] - b[0]).map(([bar, { value, shape }]) => `${bar}:${value}${shape ? ` ${shape}` : ''}`).join(', ')})`;
}

/** The starting points for a parameter that is still a plain value: the value held from bar 1 to the end of the shown bars. */
export function startingPoints(valueText, fallback, bars) {
  const value = Number.parseFloat(String(valueText ?? '').replace(/[a-z %]/gi, ''));
  const v = Number.isFinite(value) ? value : fallback;
  return [{ bar: 1, value: v }, { bar: bars, value: v }];
}

/** The parameters the browser can run live on the sound that feeds the block (liveEffectGraph in app/studio/preview/audio.js): the rest is heard through a draft build. */
const LIVE = { volume: ['gain'], pan: ['pan'], filter: ['cutoff', 'resonance'], compressor: ['threshold'], delay: ['mix'], reverb: ['mix'], chorus: ['mix'], flanger: ['mix'], phaser: ['mix'] };
/** A sentence naming what Live can follow, built from the list above so it cannot drift. */
export const liveSupportedText = () => Object.entries(LIVE).map(([type, names]) => names.map((name) => `${type} ${name}`).join(', ')).join('; ');
export const liveSupported = (type, name) => Boolean(LIVE[type]?.includes(name));

/** The points of one segment as the server joins them: the two ends and, for a shaped segment, the points the shape is written out as (thousandths of a bar). */
export function segmentPath(a, b) {
  const path = [{ bar: a.bar, value: a.value }];
  if (a.shape) {
    const parsed = parseShape(a.shape);
    if (!parsed.error) path.push(...expandShape(Math.round(a.bar * 1000), a.value, Math.round(b.bar * 1000), b.value, parsed.shape).map((p) => ({ bar: p.sample / 1000, value: p.value })));
  }
  path.push({ bar: b.bar, value: b.value });
  return path;
}

/** The whole curve as it is drawn: every point and, in a shaped segment, the points the shape is written out as (twin of AutomationModel.DrawnPath). */
export function drawnPath(points) {
  if (!points?.length) return [];
  const path = [{ bar: points[0].bar, value: points[0].value }];
  for (let i = 0; i + 1 < points.length; i++) path.push(...segmentPath(points[i], points[i + 1]).slice(1));
  return path;
}

/**
 * The value of a curve at a song position in bars (1-based, fractional): straight lines between the points, the first value before the first point and the last after the last one.
 * A logarithmic axis (a cutoff in Hz) is joined in the log domain, as the plot draws it. This is the picture's curve, close to but not the engine's integer maths: Live is approximate.
 */
export function automationValueAt(points, bar, range = {}) {
  if (!points?.length) return null;
  const list = [...points].sort((a, b) => a.bar - b.bar);
  if (bar <= list[0].bar) return list[0].value;
  const last = list[list.length - 1];
  if (bar >= last.bar) return last.value;
  let i = 0;
  while (list[i + 1].bar <= bar) i++;
  const a = list[i], b = list[i + 1], f = (bar - a.bar) / Math.max(1e-9, b.bar - a.bar);
  if (a.shape) {
    const path = segmentPath(a, b);
    let k = 0;
    while (k + 2 < path.length && path[k + 1].bar <= bar) k++;
    const g = Math.max(0, Math.min(1, (bar - path[k].bar) / Math.max(1e-9, path[k + 1].bar - path[k].bar)));
    return path[k].value + (path[k + 1].value - path[k].value) * g;
  }
  if (range.log && a.value > 0 && b.value > 0) return Math.exp(Math.log(a.value) + (Math.log(b.value) - Math.log(a.value)) * f);
  return a.value + (b.value - a.value) * f;
}

/** The window of bars a preview plays around a bar: `size` bars centred on it, kept inside 1 to `totalBars` (when that is known). */
export function previewWindow(centerBar, totalBars, size = 8) {
  const total = Number(totalBars) > 0 ? Number(totalBars) : Infinity;
  const bars = Math.max(1, Math.min(size, total));
  let first = Math.round(centerBar - bars / 2);
  first = Math.max(1, Math.min(first, total - bars + 1));
  return { firstBar: first, bars };
}
