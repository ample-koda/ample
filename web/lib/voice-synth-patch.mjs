// Reads the sections of a synth block into a patch for renderSynth (plan instrument-depth ID06): the JavaScript twin of Ample.Audio.Voice.SynthPatchReader.
// The template (spec/templates/synth.json, made by tools/gen-synth-sections.mjs) says what each option is: kind, unit, range and default. A value outside its
// range, a word a choice does not take or a number that is not one is an error (AMP5351). Shared corpus: spec-tests/voice-synth/cases.json. @ample:voice-synth
import { normalizeUnit } from './unit-values.mjs';
import { syncedSeconds, MAX_ENVELOPE_POINTS } from './voice-modulators.mjs';
import { takes } from './voice-filters.mjs';
import { nectarVolume } from './voice-core.mjs';
import { modMatrixProblems } from './voice-modmatrix.mjs';
import { DX_ALGORITHMS, DX_OPERATORS } from './voice-dx-algorithms.mjs';
import { readShaper } from './voice-shaper.mjs';
import { PLATFORM, requireMath } from './sample-math.mjs';
import { voiceRulesOf, voiceRulesProblem } from './voice-rules.mjs';

export const MAX_PRODUCT = 1 << 16;

/**
 * The work of one note (Oscillators.NoteWork and SynthPatchReader.NoteWork): the unison voices of every oscillator (1 to 64) times its oversampling
 * (4 for quality high), plus the FM operators (times 4 when one has quality high).
 */
export function noteWork(oscillators, fm) {
  let work = 0;
  for (const o of oscillators) work += Math.min(64, Math.max(1, o.unison?.voices ?? 1)) * (o.quality === 'high' ? 4 : 1);
  if (fm) work += fm.operators.length * (fm.operators.some((o) => o?.quality === 'high') ? 4 : 1);
  return work;
}
const NUMBER = /^([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*([A-Za-z%/]*)$/;
const GLIDES = ['off', 'always', 'legato'];
const CURVE_WORDS = { lin: 'linear', exp: 'exponential', log: 'logarithmic', s: 's-curve' };
const ENVELOPE_CURVES = ['linear', 'exponential', 'logarithmic', 's-curve'];

export class AmpleError extends Error {
  constructor(message) { super(message); this.code = 'AMP5351'; }
}

function reader(block, node, spec, where) {
  const option = (name) => spec.options?.find((o) => o.name === name) ?? (() => { throw new Error(`${where}: the template has no option ${name}`); })();
  const fail = (message) => new AmpleError(`${block}: ${where}: ${message}`);
  const r = {
    fail,
    written: (name) => !!node?.params.some((p) => p.name === name),
    text(name) {
      const found = node ? [...node.params].reverse().find((p) => p.name === name) : null;
      return String(found?.value ?? option(name).default ?? '').trim().replace(/^"|"$/g, '').trim();
    },
    choice(name) {
      const value = r.text(name), o = option(name);
      if (o.options && !o.options.includes(value)) throw fail(`${name} ${value} is not one of ${o.options.join(', ')}`);
      return value;
    },
    flag: (name) => r.choice(name) === 'on',
    num(name) {
      const o = option(name), text = vowelNumber(name, normalizeUnit(r.text(name), o.unit).trim()), m = NUMBER.exec(text);
      const suffix = m ? m[2] : '';
      const unitOk = suffix.length === 0 || (o.unit != null && suffix.toLowerCase() === o.unit.toLowerCase());
      const v = m ? Number(m[1]) : NaN;
      if (!m || !unitOk || !Number.isFinite(v)) throw fail(`${name} ${text} is not a number${o.unit ? ' of ' + o.unit : ''}`);
      if ((o.min != null && v < o.min) || (o.max != null && v > o.max)) throw fail(`${name} ${text} is outside ${o.min} to ${o.max}${o.unit ? ' ' + o.unit : ''}`);
      return v;
    },
  };
  return r;
}

// a vowel written as its letter: a, e, i, o, u are 0 to 4 (SynthPatchReader.VowelNumber)
function vowelNumber(option, text) {
  const place = option === 'vowel' && text.length === 1 ? 'aeiou'.indexOf(text.toLowerCase()) : -1;
  return place >= 0 ? String(place) : text;
}

export const specOf = (specs, kind) => specs.find((s) => s.kind === kind);
export const one = (sections, kind) => sections.find((s) => s.kind === kind) ?? null;
export const forKind = (block, specs, kind, node, at) => reader(block, node, specOf(specs, kind), at ?? (node ? (node.label != null ? `${kind} ${node.label}` : kind) : kind));

export function indexOf(block, s, max, kind) {
  const n = /^[0-9]+$/.test(s.label ?? '') ? Number(s.label) : NaN;
  if (!(n >= 1 && n <= max)) throw new AmpleError(`${block}: ${kind} ${s.label}: the number must be from 1 to ${max}`);
  return n;
}

export const percent = (r, name) => r.num(name) / 100;

function reference(r, name, own) {
  const t = r.text(name);
  if (t.toLowerCase() === 'off' || t.length === 0) return -1;
  const n = /^[0-9]+$/.test(t) ? Number(t) : NaN;
  if (!(n >= 1 && n < own + 1)) throw r.fail(`${name} ${t} must be off or the number of an earlier oscillator (1 to ${own})`);
  return n - 1;
}

export const adsr = (r, amp = false) => ({
  delay: r.num('delay'), attack: r.num('attack'), hold: r.num('hold'), decay: r.num('decay'), sustain: percent(r, 'sustain'), release: r.num('release'),
  attackCurve: r.choice('attack-curve'), decayCurve: r.choice('decay-curve'), releaseCurve: r.choice('release-curve'), tension: percent(r, 'tension'),
  retrigger: r.choice('retrigger'), velocityAmount: percent(r, 'velocity'), velocityAttack: percent(r, 'velocity-attack'), keyScaling: percent(r, 'key-scaling'),
  velocityCurve: amp ? r.choice('velocity-curve') : 'linear',
  noteEnd: amp ? r.choice('note-end') : 'release',
});

export function points(r, text) {
  const list = [];
  for (const token of text.split(/\s+/).filter(Boolean)) {
    const part = token.split(':');
    if (part.length < 2 || part.length > 4) throw r.fail(`the point ${token} is time:level[:curve[:tension]]`);
    const number = (written, what) => {
      const t = what === 'time' ? normalizeUnit(written, 'ms').replace(/ /g, '') : written;   // 1s is 1000 ms
      const bare = /ms$/i.test(t) ? t.slice(0, -2) : t.endsWith('%') ? t.slice(0, -1) : t, v = /^[+-]?(\d+(\.\d+)?|\.\d+)([eE][+-]?\d+)?$/.test(bare) ? Number(bare) : NaN;
      if (!Number.isFinite(v)) throw r.fail(`the ${what} of the point ${token} is not a number`);
      return t.endsWith('%') ? v / 100 : v;
    };
    const ms = number(part[0], 'time'), level = number(part[1], 'level'), curve = part.length > 2 ? (CURVE_WORDS[part[2]] ?? part[2]) : 'linear';
    if (!ENVELOPE_CURVES.includes(curve)) throw r.fail(`the curve ${part[2]} of the point ${token} is not one of lin, exp, log, s`);
    const tension = part.length > 3 ? number(part[3], 'tension') : 0.5;
    if (ms < 0 || level < 0 || level > 1 || tension < 0 || tension > 1) throw r.fail(`the point ${token} needs a time of 0 or more, a level from 0 to 1 and a tension from 0 to 1`);
    list.push({ ms, level, curve, tension });
  }
  if (list.length < 1 || list.length > MAX_ENVELOPE_POINTS) throw r.fail(`a multi-point envelope has 1 to ${MAX_ENVELOPE_POINTS} points (found ${list.length})`);
  const loopStart = Math.trunc(r.num('loop-start')) - 1, loopEnd = Math.trunc(r.num('loop-end')) - 1, sustainPoint = Math.trunc(r.num('sustain-point')) - 1;
  if (loopEnd >= list.length || sustainPoint >= list.length || loopStart >= list.length) throw r.fail(`loop-start, loop-end and sustain-point are point numbers from 1 to ${list.length} (0: none)`);
  if (loopEnd >= 0 && loopEnd <= loopStart) throw r.fail('loop-end must come after loop-start');
  return { points: list, loopStart: loopEnd >= 0 ? loopStart : -1, loopEnd, sustainPoint };
}

export function lfo(r) {
  const shape = r.choice('shape'), pointsText = r.text('points');
  let list = null;
  if (shape === 'custom') {
    list = [];
    for (const token of pointsText.split(/\s+/).filter(Boolean)) {
      const xy = token.split(':'), num = (t) => (/^[+-]?(\d+(\.\d+)?|\.\d+)([eE][+-]?\d+)?$/.test(t) ? Number(t) : NaN);
      const x = xy.length === 2 ? num(xy[0]) : NaN, y = xy.length === 2 ? num(xy[1]) : NaN;
      if (!(x >= 0 && x <= 1 && y >= -1 && y <= 1)) throw r.fail(`the point ${token} is x:y with x from 0 to 1 and y from -1 to 1`);
      list.push([x, y]);
    }
    if (list.length < 2) throw r.fail('a custom shape needs at least two points (x:y)');
  }
  const sync = r.text('sync');
  if (sync.length > 0) { try { syncedSeconds(sync, 120); } catch (e) { throw r.fail(e.message); } }
  return {
    shape, rateHz: r.num('rate'), sync, width: percent(r, 'width'), phase: r.num('phase') / 360, delayMs: r.num('delay'), fadeInMs: r.num('fade'),
    retrigger: r.choice('retrigger'), output: r.choice('output'), points: list, seed: r.num('seed'),
  };
}

/** What a new note does to the notes before it (twin of SynthPatchReader.Rules): r is the reader of the voice section, mode the mode of the block (a sampler is poly). */
export function readVoiceRules(block, r, mode) {
  const newNote = r.choice('new-note'), duplicate = r.choice('duplicate'), action = r.choice('duplicate-action'), fadeOut = r.num('fade-out');
  const problem = voiceRulesProblem(mode, duplicate, ['new-note', 'duplicate'].filter((name) => r.written(name)));
  if (problem) throw new AmpleError(`${block}: ${problem}`);
  return voiceRulesOf(newNote, duplicate, action, fadeOut);
}

/**
 * Reads a patch (twin of SynthPatchReader.Read). sections are the nodes of web/lib/sections.mjs (kind, label, params, sections), specs the "sections" of the
 * template. Returns { patch, files: { tables, samples } }.
 */
export function readSynthPatch(block, sections, specs, rate, gainDb = -6, allowFollow = false, maths = undefined, centred = false) {
  // the block's maths (#2515): kept on the patch for the voice (renderSynth) and on every filter. A reader that only wants names or costs leaves it out: what it
  // reads is worked out in the platform's maths, and renderSynth refuses its patch (#2707)
  const M = requireMath(maths ?? PLATFORM);
  for (const once of ['voice', 'accent', 'filters', 'amp', 'shaper']) if (sections.filter((s) => s.kind === once).length > 1) throw new AmpleError(`${block}: there is more than one ${once} section`);
  const v = forKind(block, specs, 'voice', one(sections, 'voice'));
  const glide = v.text('glide').split(/\s+/).filter(Boolean), glideMode = glide.length ? glide[0] : 'off';
  if (!GLIDES.includes(glideMode)) throw v.fail(`glide ${v.text('glide')}: the mode is off, always or legato`);
  let glideMs = 0;
  if (glide.length > 1) {
    const time = normalizeUnit(glide.slice(1).join(' '), 'ms').trim(), m = NUMBER.exec(time);
    glideMs = m ? Number(m[1]) : NaN;
    if (!m || !(m[2].length === 0 || m[2].toLowerCase() === 'ms') || !(glideMs >= 0 && glideMs <= 10000)) throw v.fail(`glide ${v.text('glide')}: the time is 0 to 10000 ms`);
  }
  const voice = {
    polyphony: Math.trunc(v.num('voices')), mode: v.choice('mode'), priority: v.choice('priority'), steal: v.choice('steal'), glide: glideMode,
    glideFrames: Math.round(glideMs * rate / 1000), glideCurve: v.choice('glide-curve'), rules: readVoiceRules(block, v, v.choice('mode')),
  };
  const a = forKind(block, specs, 'accent', one(sections, 'accent'));
  const accent = { threshold: Math.trunc(a.num('threshold')), amount: percent(a, 'amount') };

  const oscNodes = sections.filter((s) => s.kind === 'osc').sort((x, y) => indexOf(block, x, 64, 'osc') - indexOf(block, y, 64, 'osc'));
  const oscillators = [], oscillatorFilter = [], tables = {}, samples = {};
  oscNodes.forEach((s, i) => {
    if (indexOf(block, s, 64, 'osc') !== i + 1) throw new AmpleError(`${block}: osc ${s.label}: the oscillators are numbered 1, 2, 3 without gaps (expected osc ${i + 1})`);
    const r = forKind(block, specs, 'osc', s), uSpec = specOf(specOf(specs, 'osc').sections, 'unison');
    const u = reader(block, s.sections.find((c) => c.kind === 'unison') ?? null, uSpec, `osc ${s.label} unison`);
    const wave = r.choice('wave'), table = r.text('table'), sample = r.text('sample');
    if (wave === 'wavetable' && !['basic', 'pwm'].includes(table)) tables[i] = table;
    if (wave === 'sample') {
      if (!sample.length) throw r.fail('a sample oscillator needs a sample (a WAV of the project)');
      samples[i] = sample;
    }
    const filter = r.text('filter');
    if (!['1', '2'].includes(filter)) throw r.fail(`filter ${filter} must be 1 or 2`);
    oscillatorFilter.push(Number(filter));
    const unison = { voices: Math.trunc(u.num('voices')), detune: u.num('detune'), curve: u.choice('curve'), spread: u.num('spread'),
        blend: u.num('blend'), pitchSpread: u.num('pitch-spread'), phase: u.choice('phase') };
    oscillators.push({
      wave, pulseWidth: r.num('pulse-width'), octave: Math.trunc(r.num('octave')), semitones: r.num('tune'), cents: r.num('fine'), keyTracking: r.num('key-tracking'), fixedHz: r.num('fixed'),
      ratio: r.num('ratio'), levelDb: r.num('level'), pan: r.num('pan'), invert: r.flag('invert'), phase: r.num('phase'), phaseMode: r.choice('phase-mode'),
      syncTo: reference(r, 'sync', i), ringWith: reference(r, 'ring', i), ringMix: r.num('ring-mix'), amWith: reference(r, 'am', i), amDepth: r.num('am-depth'),
      quality: r.choice('quality'), table, tablePosition: r.num('position') / 100, rootNote: Math.trunc(r.num('root')), unison,
      rightPhase: r.num('right-phase'), rightDetune: r.num('right-detune'), rightRandom: r.num('right-random'), amMode: r.choice('am-mode'), mute: r.flag('mute'), centred,
    });
  });
  const operatorTables = {}, operatorSamples = {}, fm = readFm(block, sections, specs, operatorTables, operatorSamples, M, centred);
  if (!oscillators.length && !fm) { oscillators.push({}); oscillatorFilter.push(1); }
  // the work of the patch: the voices times the work of one note (noteWork), as SynthPatchReader.NoteWork
  if (voice.polyphony * noteWork(oscillators, fm) > MAX_PRODUCT) {
    throw new AmpleError(`${block}: the voices times the oscillator voices of one note (unison and quality high counted) are more than ${MAX_PRODUCT}: `
      + 'lower voices, the unison voices or the quality');
  }

  const fr = forKind(block, specs, 'filters', one(sections, 'filters')), filterRouting = fr.choice('routing'), filterMix = fr.num('mix'), filters = [];
  const filterNodes = sections.filter((s) => s.kind === 'filter').sort((x, y) => indexOf(block, x, 3, 'filter') - indexOf(block, y, 3, 'filter'));
  filterNodes.forEach((s, i) => {
    if (indexOf(block, s, 3, 'filter') !== i + 1) throw new AmpleError(`${block}: filter ${s.label}: the filters are numbered 1, 2, 3 without gaps (expected filter ${i + 1})`);
    const r = forKind(block, specs, 'filter', s), type = r.choice('type'), model = r.choice('model');
    if (!takes(model, type)) throw r.fail(`a ${model} filter has no ${type}`);
    const env = r.written('env') ? Math.trunc(r.num('env')) : Math.min(8, i + 1);
    // a curve on the cutoff or the resonance is read over the song; the number of the spec is then not used
    const curve = (name) => (/^\s*(auto|lfo|env)\(/.test(r.text(name)) ? r.text(name) : null), cutoffCurve = curve('cutoff'), resonanceCurve = curve('resonance');
    filters.push({
      cutoffCurve, resonanceCurve,
      spec: {
        type, model, slope: Number(r.choice('slope')), cutoff: cutoffCurve === null ? r.num('cutoff') : 1000,
        resonance: resonanceCurve === null ? r.num('resonance') : 0, drive: r.num('drive'), gainDb: r.num('gain'),
        keyTracking: r.num('key-tracking'), velocity: r.num('velocity'), envelopeAmount: r.num('env-amount'), vowel: r.num('vowel'),
        envelopeLaw: r.choice('env-law'), maths,
      }, env,
    });
  });

  const ampReader = forKind(block, specs, 'amp', one(sections, 'amp')), amp = adsr(ampReader, true);
  let volume = percent(ampReader, 'volume');
  if (ampReader.choice('volume-curve') === 'nectar') volume = nectarVolume(volume, M);
  const envelopes = new Array(8).fill(null);
  for (const s of sections.filter((x) => x.kind === 'env')) {
    const n = indexOf(block, s, 8, 'env');
    if (envelopes[n - 1]) throw new AmpleError(`${block}: env ${n} is written twice`);
    const r = forKind(block, specs, 'env', s), text = r.text('points'), bipolar = r.choice('output') === 'bipolar', invert = r.flag('invert');
    envelopes[n - 1] = text.length ? { adsr: null, multi: points(r, text), bipolar, invert } : { adsr: adsr(r), multi: null, bipolar, invert };
  }
  const lfos = new Array(8).fill(null);
  for (const s of sections.filter((x) => x.kind === 'lfo')) {
    const n = indexOf(block, s, 8, 'lfo');
    if (lfos[n - 1]) throw new AmpleError(`${block}: lfo ${n} is written twice`);
    lfos[n - 1] = lfo(forKind(block, specs, 'lfo', s));
  }
  const macros = Array.from({ length: 8 }, () => ({ name: '', value: 0 }));
  for (const s of sections.filter((x) => x.kind === 'macro')) {
    const n = indexOf(block, s, 8, 'macro'), r = forKind(block, specs, 'macro', s);
    macros[n - 1] = { name: r.text('name'), value: percent(r, 'value') };
  }
  const mods = [];
  const ceiling = 256;
  for (const s of sections.filter((x) => x.kind === 'mod').sort((x, y) => indexOf(block, x, ceiling, 'mod') - indexOf(block, y, ceiling, 'mod'))) {
    const r = forKind(block, specs, 'mod', s);
    mods.push({ source: r.text('from'), destination: r.text('to'), amount: percent(r, 'amount'), curve: r.choice('curve'), via: r.text('via'), smoothMs: r.num('smooth') });
  }
  const last = (list) => list.reduce((m, e, i) => (e ? i + 1 : m), 0);
  if (!allowFollow && mods.some((m) => m.source === 'follow' || m.via === 'follow'))
      throw new AmpleError(`${block}: the source follow listens to the key input: connect a sound to key (from kick.audio -> key)`);
  const highestLink = Math.max(0, ...(fm?.links ?? []).map((l) => l.number));
  const shaper = readShaper(block, sections, specs);
  const counts = { oscillators: oscillators.length, filters: filters.length, envelopes: last(envelopes), lfos: last(lfos), operators: fm?.operators.length ?? 0, links: highestLink, shaper: !!shaper };
  const problems = modMatrixProblems(mods, counts);
  if (problems.length) throw new AmpleError(`${block}: ${problems[0]}`);
  return {
    patch: { voice, accent, oscillators, oscillatorFilter, filters, filterRouting, filterMix, amp, envelopes, lfos, mods, macros, gainDb,
        followAttackMs: v.num('follow-attack'), followReleaseMs: v.num('follow-release'), fm,
        dcBlockHz: v.num('dc-block'), startOffset: Math.trunc(v.num('start-offset')), startNearest: v.choice('start-rounding') === 'nearest', volume, shaper, maths },
    files: { tables, samples, operatorTables, operatorSamples, tuning: v.text('tuning'), tuningRoot: Math.trunc(v.num('tuning-root')) },
  };
}

/** Reads the top-level sections of a text (a block body or a patch file) with the section reader: { sections, problems } (the reader's problems as sentences). */
export function readSectionText(text, readSection, sectionStart) {
  const lines = String(text).split(/\r?\n/), sections = [], problems = [];
  for (let i = 0; i < lines.length; i++) {
    const trimmed = lines[i].trimStart();
    if (!sectionStart(trimmed)) continue;
    const read = readSection(lines, i, lines[i].length - trimmed.length);
    sections.push(read.section);
    for (const p of read.problems) problems.push(`line ${p.line + 1}: ${p.message}`);
    i = read.endLine;
  }
  return { sections, problems };
}

const MAX_OPERATORS = 8;
const NOISE = ['white', 'pink', 'brown'];
const noise = (wave) => NOISE.includes(wave);

// a drawn cycle: 2 to 2048 values from -100 to 100, as fractions of 1 (twin of SynthPatchReader.DrawnCycle)
function drawnCycle(r) {
  const parts = r.text('points').split(/[ ,;]+/).filter(Boolean);
  if (parts.length < 2) throw r.fail('points: a drawn wave needs at least 2 values');
  if (parts.length > 2048) throw r.fail('points: at most 2048 values');
  return parts.map((part) => {
    const bare = part.replace(/%+$/, ''), v = /^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$/.test(bare) ? Number(bare) : NaN;
    if (!(v >= -100 && v <= 100)) throw r.fail(`points: ${part} is not a value from -100 to 100`);
    return v / 100;
  });
}

// ratio or coarse and fine (DX7 style), or a fixed frequency, then moved by detune in cents (twin of SynthPatchReader.OperatorFrequency)
function operatorFrequency(r, M) {
  let ratio = r.num('ratio');
  const fixedHz = r.num('fixed'), coarse = r.written('coarse');
  if (r.written('fine') && !coarse) throw r.fail('fine goes with coarse');
  if (coarse) {
    if (r.written('ratio') || r.written('fixed')) throw r.fail('coarse takes the place of ratio and fixed: write one of them');
    const c = r.num('coarse');
    if (c !== Math.floor(c)) throw r.fail('coarse is a whole number');
    ratio = (c === 0 ? 0.5 : c) * (1 + r.num('fine') / 100);
  }
  const move = r.num('detune') === 0 ? 1 : M.exp2(r.num('detune') / 1200);
  return [ratio * move, fixedHz * move];
}

// a DX7 algorithm: the connections between operators 1 to 6, the carriers heard (unless the operator says its own output), and a feedback from another operator
function applyAlgorithm(a, ops, heardWritten, links) {
  const number = a.num('number');
  if (number !== Math.floor(number)) throw a.fail('number is a whole number');
  if (ops.length < DX_OPERATORS) throw a.fail(`an algorithm connects operators 1 to ${DX_OPERATORS}: write op 1 to op ${DX_OPERATORS}`);
  const algorithm = DX_ALGORITHMS[number - 1], index = a.num('index');
  for (const [from, to] of algorithm.links) {
    if (noise(ops[to - 1].wave)) throw a.fail(`op ${to} is noise and takes no phase modulation`);
    links.push({ from: from - 1, to: to - 1, amount: index, type: 'phase', number: 0 });
  }
  for (const carrier of algorithm.carriers) if (!heardWritten[carrier - 1]) ops[carrier - 1] = { ...ops[carrier - 1], output: 1 };
  if (algorithm.feedbackFrom !== algorithm.feedbackTo && ops[algorithm.feedbackTo - 1].feedback > 0) {
    // the feedback of this algorithm comes from another operator: the operator's own feedback value is the depth of that connection
    links.push({ from: algorithm.feedbackFrom - 1, to: algorithm.feedbackTo - 1, amount: ops[algorithm.feedbackTo - 1].feedback, type: 'phase', number: 0 });
    ops[algorithm.feedbackTo - 1] = { ...ops[algorithm.feedbackTo - 1], feedback: 0 };
  }
}

/** The FM operators (op N) and their matrix (link N, algorithm); null when the block writes neither (twin of SynthPatchReader.ReadFm). */
export function readFm(block, sections, specs, operatorTables, operatorSamples, M, centred = false) {
  requireMath(M);
  const wrong = (message) => new AmpleError(`${block}: ${message}`);
  const opNodes = sections.filter((s) => s.kind === 'op'), linkNodes = sections.filter((s) => s.kind === 'link');
  if (!opNodes.length && !linkNodes.length) return null;
  if (opNodes.length < 1 || opNodes.length > MAX_OPERATORS) throw wrong(`FM takes 1 to ${MAX_OPERATORS} operators (op 1, op 2, ...), found ${opNodes.length}`);
  const maxLinks = MAX_OPERATORS * MAX_OPERATORS;
  if (linkNodes.length > maxLinks) throw wrong(`more than ${maxLinks} link sections`);
  const ops = new Array(opNodes.length).fill(null), heardWritten = new Array(opNodes.length).fill(false);
  for (const s of opNodes) {
    const n = indexOf(block, s, ops.length, 'op');
    if (ops[n - 1]) throw wrong(`op ${n} is written twice`);
    const r = forKind(block, specs, 'op', s);
    const env = {
      delay: r.num('delay'), attack: r.num('attack'), hold: r.num('hold'), decay: r.num('decay'), sustain: percent(r, 'sustain'), release: r.num('release'),
      attackCurve: r.choice('attack-curve'), decayCurve: r.choice('decay-curve'), releaseCurve: r.choice('release-curve'), tension: percent(r, 'tension'),
      velocityAmount: percent(r, 'velocity'), velocityAttack: percent(r, 'velocity-attack'), keyScaling: percent(r, 'key-scaling'),
    };
    const output = percent(r, 'output');
    heardWritten[n - 1] = r.written('output');
    if (output === 0 && r.written('filter')) throw r.fail('filter says where an operator is heard: give it an output');
    let wave = r.choice('wave');
    const table = r.text('table'), sample = r.text('sample');
    let drawn = null;
    if (wave === 'drawn') { drawn = drawnCycle(r); wave = 'wavetable'; } else if (r.written('points')) throw r.fail('points goes with wave drawn');
    if (wave === 'wavetable' && !['basic', 'pwm'].includes(table)) operatorTables[n - 1] = table;
    if (wave === 'sample') {
      if (!sample.length) throw r.fail('a sample operator needs a sample (a WAV of the project)');
      operatorSamples[n - 1] = sample;
    }
    if (noise(wave)) for (const name of ['ratio', 'fixed', 'coarse', 'fine', 'detune', 'feedback', 'phase', 'phase-mode']) if (r.written(name)) throw r.fail(`noise has no ${name}`);
    const [ratio, fixedHz] = operatorFrequency(r, M);
    ops[n - 1] = {
      ratio, fixedHz, level: percent(r, 'level'), feedback: r.num('feedback'), env, output, filter: r.choice('filter'), wave, pulseWidth: r.num('pulse-width'), table,
      tablePosition: r.num('position') / 100, rootNote: Math.trunc(r.num('root')), quality: r.choice('quality'), phase: r.num('phase'), phaseMode: r.choice('phase-mode'),
      keyBreak: Math.trunc(r.num('key-break')), keyLow: r.num('key-low'), keyHigh: r.num('key-high'), keyLowCurve: r.choice('key-low-curve'), keyHighCurve: r.choice('key-high-curve'),
      drawn, centred,
    };
  }
  const links = [], algorithms = sections.filter((s) => s.kind === 'algorithm');
  if (algorithms.length) {
    if (algorithms.length > 1) throw wrong('there is more than one algorithm section');
    applyAlgorithm(forKind(block, specs, 'algorithm', algorithms[0]), ops, heardWritten, links);
  }
  if (ops.every((o) => o.output === 0 || o.level === 0)) throw wrong('no operator is heard: give one an output, as in op 1 { output 100 % }');
  for (const s of [...linkNodes].sort((x, y) => indexOf(block, x, maxLinks, 'link') - indexOf(block, y, maxLinks, 'link'))) {
    const r = forKind(block, specs, 'link', s);
    const operator = (name) => {
      const v = r.num(name);
      if (!(v === Math.floor(v) && v >= 1 && v <= ops.length)) throw r.fail(`${name} is the number of an operator, 1 to ${ops.length}`);
      return v - 1;
    };
    const from = operator('from'), to = operator('to');
    if (from === to) throw r.fail('from and to are the same operator: use its feedback');
    if (links.some((l) => l.from === from && l.to === to)) throw r.fail(`the connection from ${from + 1} to ${to + 1} is written twice`);
    const type = r.choice('type'), depth = type === 'ring' || type === 'amplitude';
    if (!depth && noise(ops[to].wave)) throw r.fail(`noise has no ${type} to modulate: use ring or amplitude`);
    if (r.written(depth ? 'index' : 'depth')) throw r.fail(`a ${type} connection takes ${depth ? 'depth' : 'index'}, not ${depth ? 'index' : 'depth'}`);
    links.push({ from, to, amount: depth ? percent(r, 'depth') : r.num('index'), type, number: indexOf(block, s, maxLinks, 'link') });
  }
  return { operators: ops, links };
}
