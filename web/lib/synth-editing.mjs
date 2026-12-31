// The pure rules of the synth 2.0 editor of the web (the twin of Ample.Serendipity SynthEditing): adding, removing and replacing sections as text,
// the patch presets and the curves that the editor draws. Text stays the source: every function takes the lines of the song and gives new lines.
import { asLines, onLines } from './one-line-block.mjs';
import { readSection, sectionStart, allSections, findSection, setOption } from './sections.mjs';
import { splitStatements, songVersionOf, readAsAmple2, BRACE_ENDS_FROM } from './statements.mjs';
import { canonicalSections, curveCallsValue, curveCallsWord, CURVE_CALL_SPACE_FROM, CURVE_CALLS_LEGACY } from './curve-calls.mjs';

export const NEW_SECTIONS = {
  osc: 'osc {n} { wave saw  level -6 dB }',
  filter: 'filter {n} { type lowpass  model clean  cutoff 2000 Hz  resonance 10 % }',
  env: 'env {n} { attack 5 ms  decay 300 ms  sustain 0 %  release 200 ms }',
  lfo: 'lfo {n} { shape sine  rate 4 Hz }',
  macro: 'macro {n} { name "Macro {n}"  value 50 % }',
  mod: 'mod {n} { from lfo1  to filter1.cutoff  amount 20 % }',
  voice: 'voice { new-note continue }',
};

/** The kinds of section a sampler 2.0 block can get, with the text of a new one (twin of SynthEditing.NewSamplerSections). */
export const NEW_SAMPLER_SECTIONS = {
  play: 'play { start 0 ms }',
  loop: 'loop { mode forward  start 0 ms  end 0 ms }',
  'sustain-loop': 'sustain-loop { mode forward  start 0 ms  end 0 ms }',
  voice: 'voice { new-note continue }',
  tracking: 'tracking { pitch 100 % }',
  velocity: 'velocity { pitch 0 cents }',
  choke: 'choke { self on }',
  amp: 'amp { attack 3 ms  release 250 ms }',
  filter: 'filter {n} { type lowpass  cutoff 3000 Hz }',
  env: 'env {n} { attack 5 ms  decay 300 ms  sustain 0 %  release 200 ms }',
  lfo: 'lfo {n} { shape sine  rate 4 Hz }',
  mod: 'mod {n} { from lfo1  to filter1.cutoff  amount 20 % }',
};

// the sections of which a block has at most one (no number)
const SINGLE = new Set(['play', 'loop', 'sustain-loop', 'voice', 'tracking', 'velocity', 'choke', 'amp']);

/** The kinds of section the block on line `header` can get. */
export const newSectionsOf = (lines, header) => (/^\s*sampler\b/.test(lines[header]) ? NEW_SAMPLER_SECTIONS : NEW_SECTIONS);

export const PRESETS = {
  'Init saw': 'osc 1 { wave saw }\nfilter 1 { type lowpass  model clean  cutoff 4000 Hz }\namp { attack 5 ms  decay 300 ms  sustain 80 %  release 200 ms }',
  Pluck: 'osc 1 { wave saw }\nfilter 1 { type lowpass  model ladder  cutoff 600 Hz  resonance 15 % }\namp { attack 2 ms  decay 350 ms  sustain 0 %  release 150 ms }\n'
    + 'env 1 { attack 2 ms  decay 300 ms  sustain 0 %  release 150 ms }\nmod 1 { from env1  to filter1.cutoff  amount 60 % }',
  'Slow pad': 'osc 1 { wave saw  unison { voices 5  detune 15 cents  spread 80 % } }\nfilter 1 { type lowpass  model ladder  cutoff 900 Hz }\n'
    + 'amp { attack 600 ms  decay 400 ms  sustain 85 %  release 1500 ms }\nlfo 1 { shape sine  rate 0.2 Hz }\nmod 1 { from lfo1  to filter1.cutoff  amount 10 % }',
  'Sub bass': 'osc 1 { wave sine  level -3 dB }\nosc 2 { wave square  octave -1  level -12 dB }\nfilter 1 { type lowpass  model clean  cutoff 400 Hz }\n'
    + 'amp { attack 3 ms  decay 200 ms  sustain 90 %  release 100 ms }',
};

const indentOf = (line) => line.length - line.trimStart().length;

/** The sections of a block as the build reads their values (for a twin; an editor uses blockSections): from ample 2 on without quotes and without options written as default. */
export function blockSectionsAsRead(lines, header, version = songVersionOf(lines)) {
  const at = asLines(lines, header);
  if (at.spread) return blockSectionsAsRead(at.lines, header, version).map((s) => placed(s, at.here));
  const sections = blockSections(lines, header, version);
  const read = version >= BRACE_ENDS_FROM ? sections.map(readAsAmple2) : sections;
  // from ample 4 a curve call with a space before its bracket is the call (CurveCalls.Canonical), unless the block says curve-calls ample-legacy-v0.3.0
  return version >= CURVE_CALL_SPACE_FROM ? canonicalSections(String(lines[header] ?? '').trim().split(/\s+/)[0], read, keepsCurveCalls(lines, header)) : read;
}

// whether the block that starts on line `header` keeps the reading of ample 3: its own last curve-calls line is exactly the legacy word (curveCallsValue)
const keepsCurveCalls = (lines, header) => curveCallsWord(curveCallsValue(lines, header)) === CURVE_CALLS_LEGACY;

/**
 * The top-level sections of the block whose header is on line `header` (0-based): [{ section }] in order, as the parser reads them.
 * A section may follow a ; on its line, and from ample 2 on a } (the version comes from the composition line when it is not given).
 */
export function blockSections(lines, header, version = songVersionOf(lines)) {
  const at = asLines(lines, header);
  if (at.spread) return blockSections(at.lines, header, version).map((s) => placed(s, at.here));
  const base = indentOf(lines[header]), sections = [];
  for (let i = header + 1, from = 0; i < lines.length; i++, from = 0) {
    for (;;) {
      const line = lines[i];
      if (from === 0 && line.trimStart().startsWith('}') && indentOf(line) <= base && version < BRACE_ENDS_FROM) return sections;
      let next = -1;
      for (const s of splitStatements(line.slice(from), version)) {
        const column = from + s.column;
        if (s.text === '}' || (version < BRACE_ENDS_FROM && s.text.startsWith('}'))) return sections;   // the end of the block
        if (!sectionStart(s.text)) continue;
        const read = readSection(lines, i, column);
        sections.push(read.section);
        if (read.endLine > i) {
          i = read.endLine;
          const close = read.section.closeLine === i && lines[i][read.section.closeColumn] === '}' ? read.section.closeColumn + 1 : -1;
          next = close >= 0 && version >= BRACE_ENDS_FROM ? close : -1;   // in ample 1 the rest of the closing line is not read
          break;
        }
      }
      if (next < 0) break;
      from = next;
    }
  }
  return sections;
}

// a section that was read from a block written over several lines, at its places in the block on one line (asLines)
function placed(s, here) {
  const open = here(s.line, s.column), close = here(s.closeLine, s.closeColumn);
  const params = s.params.map((p) => { const at = here(p.line, p.valueColumn); return { ...p, line: at.line, valueColumn: at.column }; });
  return { ...s, line: open.line, column: open.column, closeLine: close.line, closeColumn: close.column, params, sections: s.sections.map((c) => placed(c, here)) };
}

/** Adds a section of a kind after the last section: { lines } or { error }. */
export function addSection(lines, header, kind) {
  if (asLines(lines, header).spread) return onLines(lines, header, (l) => addSection(l, header, kind));
  const body = newSectionsOf(lines, header)[kind];
  if (!body) return { error: `${kind} cannot be added.` };
  const sections = blockSections(lines, header);
  if (!sections.length) return { error: 'The block has no sections.' };
  if (SINGLE.has(kind) && sections.some((s) => s.kind === kind)) return { error: `The block has a ${kind} already.` };
  const number = 1 + Math.max(0, ...sections.filter((s) => s.kind === kind).map((s) => Number(s.label) || 0));
  const last = sections.reduce((a, s) => (s.closeLine > a.closeLine ? s : a));
  const text = ' '.repeat(indentOf(lines[last.line])) + body.replaceAll('{n}', String(number));
  return { lines: [...lines.slice(0, last.closeLine + 1), text, ...lines.slice(last.closeLine + 1)] };
}

/** The options of a mod slot that name a section: its source, its destination and its via source. */
export const REFERENCE_OPTIONS = ['from', 'to', 'via'];

/**
 * Whether a mod slot names a section (from lfo1, to osc1.pitch, via macro1), twin of SynthEditing.References: the values of from, to and via as the
 * patch reader reads them (trimmed, without the outer quotes), so from "lfo1" counts and a comment or another option never does; filter1 is not filter10.
 */
export function references(mod, path) {
  return allSections(mod).flatMap((m) => m.params).filter((p) => REFERENCE_OPTIONS.includes(p.name)).some((p) => {
    const value = p.value.trim().replace(/^"+|"+$/g, '');
    return value === path || value.startsWith(`${path}.`);
  });
}

/** Takes a section away when it sits on lines of its own. */
export function removeSection(lines, header, path) {
  if (asLines(lines, header).spread) return onLines(lines, header, (l) => removeSection(l, header, path));
  const s = findSection(blockSections(lines, header), path);
  if (!s) return { error: `${path} is not a section of the block.` };
  if (lines[s.line].slice(0, s.column).trim() || lines[s.closeLine].slice(s.closeColumn + 1).trim()) return { error: `${path} shares its line with other text: remove it in the source.` };
  const user = blockSections(lines, header).find((m) => m.kind === 'mod' && m !== s && references(m, path));
  if (user) return { error: `${path} is used by ${user.path}: change or remove ${user.path} first.` };
  return { lines: [...lines.slice(0, s.line), ...lines.slice(s.closeLine + 1)] };
}

/** Replaces all sections of the block with a preset. */
export function applyPreset(lines, header, name) {
  if (asLines(lines, header).spread) return onLines(lines, header, (l) => applyPreset(l, header, name));
  const body = PRESETS[name];
  if (!body) return { error: `${name} is not a preset.` };
  const sections = blockSections(lines, header);
  if (!sections.length) return { error: 'The block has no sections.' };
  const first = sections.reduce((a, s) => (s.line < a.line ? s : a)), last = sections.reduce((a, s) => (s.closeLine > a.closeLine ? s : a));
  // A section after other text on its line is not a section for this reader nor for the song parser (spec-tests/block-sections): the
  // parser reads "gain -3 dB  osc 1 { ... }" as the option gain. A preset is refused when a line before the first section has a brace,
  // so such a line is not left behind next to the new sections (stricter than SynthEditing.ApplyPreset, which keeps the line).
  const hidden = lines.slice(header + 1, first.line).some((l) => l.includes('{'));
  if (hidden || lines[first.line].slice(0, first.column).trim() || lines[last.closeLine].slice(last.closeColumn + 1).trim()) {
    return { error: 'Other text shares a line with the sections: replace them in the source.' };
  }
  for (let i = first.line; i <= last.closeLine; i++) {
    if (lines[i].trim() && !sections.some((s) => s.line <= i && i <= s.closeLine)) return { error: 'Other lines sit between the sections: replace them in the source.' };
  }
  const indent = ' '.repeat(indentOf(lines[first.line]));
  return { lines: [...lines.slice(0, first.line), ...body.split('\n').map((l) => indent + l), ...lines.slice(last.closeLine + 1)] };
}

/** The number at the start of a value ("600 ms" gives 600), or the fallback. */
/** The number of a value in Hz or ms (600 ms gives 600, 2 kHz gives 2000, 1.5 s gives 1500), or the fallback. */
export const number = (value, fallback) => {
  const m = /^\s*([-+]?\d*\.?\d+)\s*(\S*)/.exec(String(value ?? ''));
  if (!m) return fallback;
  return /^(khz|k|s)$/i.test(m[2]) && m[2] !== 'S' ? Number(m[1]) * 1000 : Number(m[1]);
};

/** The corner points of an ADSR curve: x and y in 0..1. */
export function envelopeCurve(attackMs, decayMs, sustain, releaseMs) {
  const a = Math.max(0, attackMs), d = Math.max(0, decayMs), r = Math.max(0, releaseMs), s = Math.min(1, Math.max(0, sustain));
  const hold = Math.max(1, (a + d + r) / 3), total = a + d + hold + r;
  return [[0, 0], [a / total, 1], [(a + d) / total, s], [(a + d + hold) / total, s], [1, 0]];
}

/** The level of one LFO shape at a phase, 0..1. */
export function lfoLevel(shape, phase) {
  const p = phase - Math.floor(phase);
  if (shape === 'triangle') return p < 0.5 ? 2 * p : 2 - 2 * p;
  if (shape === 'saw') return p;
  if (shape === 'square') return p < 0.5 ? 1 : 0;
  return 0.5 + 0.5 * Math.sin(2 * Math.PI * p);
}

/** The magnitude in dB of a filter at a frequency (a drawing of a 2-pole shape with a resonance peak, not the response of the engine). */
export function filterDb(type, cutoff, resonance, hz) {
  const w = hz / Math.max(1, cutoff), q = 0.5 + Math.min(1, Math.max(0, resonance)) * 9.5;
  const den = Math.sqrt((1 - w * w) ** 2 + (w / q) ** 2);
  const m = type === 'highpass' ? (w * w) / den : type === 'bandpass' ? (w / q) / den : type === 'notch' ? Math.abs(1 - w * w) / den : 1 / den;
  return 20 * Math.log10(Math.max(1e-6, m));
}

export { allSections };

/** The options of a section the mod matrix shows as columns; the others of a mod slot are offered under the table (twin of SynthWindow.MatrixColumns). */
export const MATRIX_COLUMNS = ['from', 'to', 'amount', 'via'];

/** The options of a section in the editor: the ones the song writes, then the ones its template knows and the song does not write, each once (twin of SynthEditing.OptionNames). */
export function optionNames(section, spec) {
  return [...new Set([...section.params.map((p) => p.name), ...(spec?.options ?? []).map((o) => o.name)])];
}

// the options a card shows before any is added (twin of OptionCardLogic.DefaultSets)
const DEFAULT_SETS = {
  op: ['wave', 'ratio', 'coarse', 'level', 'output', 'attack', 'decay', 'sustain', 'release'], osc: ['wave', 'level', 'pitch', 'pan'], filter: ['type', 'cutoff', 'resonance'],
  env: ['attack', 'decay', 'sustain', 'release'], lfo: ['shape', 'rate', 'depth'], amp: ['attack', 'decay', 'sustain', 'release'], link: ['from', 'to', 'index'],
  zone: ['file', 'keys', 'velocity', 'root', 'pan'], 'sustain-loop': ['mode', 'start', 'end'],
};

/**
 * The options a card shows (twin of OptionCardLogic.Shown): the written ones, the ones added with the picker, and the default set of the kind; a kind without a set and
 * with nothing written shows its first four. The others are offered by the picker. Rows in the order of the template, then the written ones it does not know.
 */
export function shownOptions(section, spec, added) {
  const written = new Set(section.params.map((p) => p.name));
  const rows = [...(spec?.options ?? []).map((o) => o.name), ...[...written].filter((n) => !(spec?.options ?? []).some((o) => o.name === n))];
  const set = DEFAULT_SETS[section.kind], any = rows.some((n) => written.has(n) || added.has(n));
  return rows.filter((n, i) => written.has(n) || added.has(n) || (set ? set.includes(n) : !any && i < 4));
}

/** Adds an empty nested section of a kind inside a section (twin of SynthEditing.AddNested): { lines } or { error }. */
export function addNested(lines, header, parentPath, kind) {
  const parent = findSection(blockSections(lines, header), parentPath);
  if (!parent) return { error: `The block has no section ${parentPath}.` };
  if (parent.sections.some((s) => s.kind === kind)) return { error: `${parentPath} has a ${kind} already.` };
  return { lines: setOption(lines, parent, kind, '{ }', undefined, header) };
}
