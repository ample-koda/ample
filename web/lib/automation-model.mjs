// The pure part of the automation editor (plan X06): reading and writing auto(bar:value, ...) texts. Twin of Automation.cs in Ample.Core.
// @ample:automation
import { channelOf, channelOwn, channelText } from './mix-channels.mjs';
import { parseShape, expandShape } from './automation-shapes.mjs';
import { splitAutoPoints } from './auto-points.mjs';
import { normalizeUnit } from './unit-values.mjs';

/**
 * The automatable parameters by block type, with their range, unit and whether the value axis is logarithmic. The templates say which parameters follow a curve (`follows` or `automatable`):
 * learnCurveTargets adds them when the page has the templates. What stands here is what a page without templates knows, and the unit or the axis a template cannot say.
 */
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
    cutoff: { min: 40, max: 20000, unit: 'Hz', log: true }, gain: { min: -36, max: 48, unit: 'dB' },
  },
  sampler: { release: { min: 1, max: 2000, unit: 'ms', log: true } },
  duck: { release: { min: 10, max: 2000, unit: 'ms', log: true } },
  limiter: { release: { min: 1, max: 4000, unit: 'ms', log: true } },
  ringmod: { ratio: { min: 0.125, max: 8, unit: '', log: true } },
  deesser: { threshold: { min: -60, max: 0, unit: 'dB' }, ratio: { min: 1, max: 20, unit: '' } },
  'delay-llama': { vowel: { min: 0, max: 100, unit: '%' }, voice: { min: 0, max: 100, unit: '%' }, mouth: { min: 0, max: 100, unit: '%' } },
  'midi-clip': { bend: { min: -100, max: 100, unit: '%', decimals: 2 } },   // a value of the curve can have two decimals (a recorded wheel)
};

/** What the table held before the templates were read: the lanes of the piano roll offer these and what follows a curve already, not every value of every block. */
export const FIRST_CURVES = Object.freeze(Object.fromEntries(Object.entries(AUTOMATABLE).map(([type, names]) => [type, Object.freeze(Object.keys(names))])));

/** The decimals a value of a curve can have: the build reads every curve of a parameter in hundredths (the Studio: CurveTargets.Decimals). */
export const CURVE_DECIMALS = 2;
const UNITS = { 'pitch.semitones': 'st', 'synth.detune': 'cents', 'delay-llama.vowel': '%', 'delay-llama.voice': '%', 'delay-llama.mouth': '%' };
const LOG_WITHOUT_UNIT = new Set(['ringmod.ratio']);
const EXTRA = { 'midi-clip.bend': { min: -100, max: 100, unit: '%', decimals: 2, reads: 'sample' } };

// the options inside a section that the engine reads as a curve, by kind (filter 1 and filter 2 are both filter). Twin of CurveTargets.InSections;
// spec-tests/nectar/section-curves.json holds both to it
const IN_SECTIONS = {
  'peq.band.hz': { min: 20, max: 20000, unit: 'Hz', log: true },
  'peq.band.gain': { min: -24, max: 24, unit: 'dB' },
  'peq.band.q': { min: 0.1, max: 18, unit: '', log: true },
  'eq.low.gain': { min: -12, max: 12, unit: 'dB' },
  'eq.low.hz': { min: 40, max: 2000, unit: 'Hz', log: true },
  'eq.low.q': { min: 0.1, max: 18, unit: '', log: true },
  'eq.mid.gain': { min: -12, max: 12, unit: 'dB' },
  'eq.mid.hz': { min: 20, max: 20000, unit: 'Hz', log: true },
  'eq.mid.q': { min: 0.1, max: 18, unit: '', log: true },
  'eq.high.gain': { min: -12, max: 12, unit: 'dB' },
  'eq.high.hz': { min: 1000, max: 12000, unit: 'Hz', log: true },
  'eq.high.q': { min: 0.1, max: 18, unit: '', log: true },
  'compressor.output.mix': { min: 0, max: 100, unit: '%' },
  'gate.output.mix': { min: 0, max: 100, unit: '%' },
  'limiter.output.mix': { min: 0, max: 100, unit: '%' },
  'limiter.input.gain': { min: -12, max: 36, unit: 'dB' },
  'width.image.width': { min: 0, max: 1000, unit: '%' },
  'synth.filter.cutoff': { min: 20, max: 20000, unit: 'Hz', log: true },
  'synth.filter.resonance': { min: 0, max: 100, unit: '%' },
  'sampler.filter.cutoff': { min: 20, max: 20000, unit: 'Hz', log: true },
  'sampler.filter.resonance': { min: 0, max: 100, unit: '%' },
};
/** The range of an option inside a section (`filter1.cutoff`) that can follow a curve, or null. */
export function sectionCurve(type, path) {
  const m = /^([a-z][a-z-]*)\d*\.([a-z][a-z-]*)$/.exec(String(path ?? '')), found = m && IN_SECTIONS[`${type}.${m[1]}.${m[2]}`];
  return found ? { ...found, decimals: CURVE_DECIMALS } : null;
}
// what holds when a section does not write an option: its default, else the flat value of the same band
function optionNow(template, params, path) {
  const [section, option] = path.split('.'), unit = sectionCurve(template?.id, path)?.unit, written = params?.[path];
  if (String(written ?? '').trim() !== '') return plainNumber(written, unit);
  const standard = template?.sections?.find((s) => s.kind === section.replace(/\d+$/, ''))?.options?.find((o) => o.name === option)?.default;
  if (standard) return plainNumber(standard, unit);
  const flat = template?.id === 'eq' && option === 'gain' ? section : `${section}_${option}`;
  return template?.parameters?.some((p) => p.name === flat) ? valueNow(template, params, flat) : null;
}

/** The parameters of a template that can get a curve: [{ name, min, max, unit, log?, decimals, reads }]; those that are read at each note (reads: 'note' or 'phrase') come last. */
export function curveTargets(template) {
  const found = [];
  for (const p of template?.parameters ?? []) {
    const key = `${template.id}.${p.name}`;
    if (EXTRA[key]) { found.push({ name: p.name, ...EXTRA[key] }); continue; }
    if ((!p.follows && !p.automatable) || !Number.isFinite(p.min) || !Number.isFinite(p.max)) continue;
    const unit = p.unit || UNITS[key] || '';
    const log = p.min > 0 && ((['Hz', 'ms'].includes(unit) && p.max / p.min >= 100) || LOG_WITHOUT_UNIT.has(key));
    found.push({ name: p.name, min: p.min, max: p.max, unit, ...(log ? { log: true } : {}), decimals: CURVE_DECIMALS, reads: p.follows || 'sample' });
  }
  const late = (t) => (t.reads === 'note' || t.reads === 'phrase' ? 1 : 0);
  return found.sort((a, b) => late(a) - late(b));
}

/** Why a parameter can get no curve, in a sentence for the person; null when it can. */
export function whyNoCurve(template, name) {
  if (curveTargets(template).some((t) => t.name === name) || sectionCurve(template?.id, name)) return null;
  if (String(name).includes('.') && template?.sections?.some((s) => s.kind === 'mod')) return `${name} cannot follow a curve: it is read once for every note. Move it with a modulation slot (mod).`;
  return `${name} cannot follow a curve: the block reads it once, when the song is built.`;
}

/** Fills AUTOMATABLE from the templates of the server: every parameter that follows a curve gets one. What stands in the table already keeps its place. */
export function learnCurveTargets(templates) {
  for (const template of templates ?? []) {
    const targets = curveTargets(template);
    if (!targets.length) continue;
    const known = Object.hasOwn(AUTOMATABLE, template.id) ? AUTOMATABLE[template.id] : (AUTOMATABLE[template.id] = {});
    for (const { name, min, max, unit, log, decimals } of targets) known[name] = { min, max, unit: known[name]?.unit || unit, ...(log ? { log } : {}), decimals };
  }
}

/** A value as a gesture writes it: whole numbers on a wide range, and on a small one (a Q, a ratio, 0 to 1) the decimals the engine reads, so that a curve is no staircase. */
export function rounded(value, range) {
  const span = range.max - range.min, steps = !range.decimals || span >= 200 ? 1 : range.decimals === 1 || span >= 20 ? 10 : 100;
  return Math.max(Math.ceil(range.min * steps) / steps, Math.min(Math.floor(range.max * steps) / steps, Math.floor(value * steps + 0.5) / steps));
}

/** The number of a plain value in the unit of its parameter ("1.5 s" is 1500 on a value in ms; l, c and r are the places of a pan); null for a curve or any other text. */
export function plainNumber(written, unit) {
  const text = String(written ?? '').replace(/\s#.*$/, '').trim().replace(/^"(.*)"$/s, '$1').trim();
  if (['l', 'c', 'r'].includes(text)) return text === 'l' ? -32 : text === 'r' ? 32 : 0;
  const m = /^\s*([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*[A-Za-z%/]*\s*$/.exec(normalizeUnit(text, unit));
  return m ? Number(m[1]) : null;
}

/** The value that holds now when it is a plain one: what the block says, else the default of its template; null for a curve or a text without a number. */
export function valueNow(template, params, name) {
  if (String(name).includes('.')) return optionNow(template, params, name);   // params: with the option under its path (web/app/section-values.js)
  const channel = channelOf(name);
  // the item of the list holds
  if (channel && (template?.id === 'mixer' || template?.id === 'bus') && !channelOwn(params, channel.kind, channel.input)) return plainNumber(channelText(params,
    channel.kind, channel.input), channel.kind === 'gain' ? 'dB' : '');
  const spec = template?.parameters?.find((p) => p.name === name), written = params?.[name];
  return plainNumber(written, spec?.unit) ?? (String(written ?? '').trim() === '' ? plainNumber(spec?.default, spec?.unit) : null);
}

/** The range of an automatable parameter for a block with these parameters: a pitch curve with a range set is drawn in percent of that range (-100 to 100). */
export function automationRange(type, name, params = {}) {
  const range = AUTOMATABLE[type]?.[name] ?? sectionCurve(type, name);
  if (!range) return null;
  if (type === 'pitch' && name === 'semitones' && Math.round(Number.parseFloat(String(params.range ?? '').replace(/^[\s"]+/, '')) * 100) > 0) return { min: -100, max: 100, unit: '%' };
  return range;
}

export const isAutomation = (text) => /^\s*(auto|lfo|env|fadein|fadeout)\(/.test(String(text ?? ''));

// the engine keeps a point's value in 32 bits
const isWholeValue = (v) => v >= -(2 ** 31) && v < 2 ** 31;
// a whole number the engine can keep; with decimals a number in the steps the engine reads (half away from zero)
const STEPS = [1, 10, 100];
function valueOf(text, decimals) {
  const value = Number(text);
  if (!text.includes('.')) return isWholeValue(value) ? value : null;
  if (!decimals || Math.abs(value) >= 1000000) return null;
  const k = STEPS[decimals];
  return (Math.sign(value) * Math.floor(Math.abs(value) * k + 0.5 + 1e-9)) / k || 0;
}

/**
 * The points of an auto(...) text as [{ bar, value }] sorted by bar; null when the text is something else (a number, an lfo, a malformed text).
 * A bar may have decimals (4.5 is half way through bar 4) and a value a sign (+3), as the server reads them (Automation.cs ParseSamples).
 * A point in seconds (12s) cannot be placed on the bars here: such a curve is null too, and `unreadableAuto` says so.
 * `decimals`: the decimals a value can have (the range of the parameter says it); without them a value with decimals is null as well.
 */
export function parseAuto(text, decimals = 0) {
  const parts = splitAutoPoints(String(text ?? ''), true);
  if (!parts) return null;
  const points = [];
  for (const part of parts) {
    const pm = /^(\d+(?:\.\d+)?)\s*$/.exec(part.position.trim());
    const vm = /^\s*([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*(?:dB|Hz|%)?(?:\s+((?:linear|hold|exp|s|sine|square|saw|pulse|stairs)\b.*))?$/i.exec(part.value);
    const value = vm && valueOf(vm[1], decimals);
    if (!pm || !vm || Number(pm[1]) < 1 || value === null) return null;
    const words = (vm[2] ?? '').trim().split(/\s+/).filter(Boolean).join(' '), parsed = parseShape(words);   // the segment to the next point (plan ID13)
    if (parsed.error) return null;
    const point = { bar: Number(pm[1]), value };
    if (words && parsed.shape.kind !== 'linear') point.shape = words;
    points.push(point);
  }
  return points.length ? points.sort((a, b) => a.bar - b.bar) : null;
}

/** True for an auto(...) curve the editor cannot show (a point in seconds, or a text it does not read): it must be edited as text, never replaced by a flat line. */
export const unreadableAuto = (text, decimals = 0) => /^\s*auto\(/.test(String(text ?? '')) && parseAuto(text, decimals) === null;

/** Writes points back: one point per bar position (a later point on the same place wins); a bar with decimals keeps them (up to 4), a value up to 2. */
export function formatAuto(points) {
  const byBar = new Map();
  for (const p of points) byBar.set(Math.max(1, Math.round(p.bar * 10000) / 10000), { value: Math.round(p.value * 100) / 100, shape: p.shape ?? '' });
  return `auto(${[...byBar].sort((a, b) => a[0] - b[0]).map(([bar, { value, shape }]) => `${bar}:${value}${shape ? ` ${shape}` : ''}`).join(', ')})`;
}

/** The starting points for a parameter that is still a plain value: its leading number, with the decimals a point can hold, held from bar 1 to the end of the shown bars. */
export function startingPoints(valueText, fallback, bars, decimals = 0) {
  const value = Number.parseFloat(String(valueText ?? '').replace(/^[\s"]+/, ''));
  const steps = Number(`1e${decimals}`), v = Math.floor((Number.isFinite(value) ? value : fallback) * steps + 0.5) / steps;
  return [{ bar: 1, value: v }, { bar: Math.max(2, bars), value: v }];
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
    // the engine works a shape out in whole numbers: in hundredths when a value has decimals
    const k = Number.isInteger(a.value) && Number.isInteger(b.value) ? 1 : 100, from = Math.round(a.value * k), to = Math.round(b.value * k);
    if (!parsed.error) {
      path.push(...expandShape(Math.round(a.bar * 1000), from, Math.round(b.bar * 1000), to, parsed.shape).map((p) => ({ bar: p.sample / 1000, value: p.value / k })));
    }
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
