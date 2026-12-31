// What a value means, for the hover of the web editor and Remix: a note of a notes line, a lane of a drum pattern (also by its voice name or the word
// pattern), a point of auto(...), a number given to a note operator and a plain number on a parameter: the one-line text and the details (title, rows,
// what Play plays). Twin of src/Ample.Language/ValueHover.cs; the shared table spec-tests/value-hover/cases.json runs both
// (web/lib/test/value-hover.test.mjs). Every part is read by the reader the build uses. @ample:value-hover

import { readEntry } from './note-pipeline.mjs';
import { parseGridLenient, CURRENT_VERSION } from './drum-grid.mjs';
import { NAMED } from './drum-helpers.mjs';
import { splitAutoPoints } from './auto-points.mjs';
import { splitShape } from './automation-shapes.mjs';
import { callContext } from './note-typed.mjs';
import { NOTE_SIGNATURES, NOTE_TYPES } from './note-catalog.mjs';
import { hundredths } from './fixed-math.mjs';
import { escapesFrom4 } from './quotes.mjs';

const NAMES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];
const SPACE = /\s/;
const LETTER_OR_DIGIT = /[\p{L}\p{Nd}]/u;

const unitWord = (unit) => (!unit ? '' : unit === 'st' ? 'semitones' : unit);
const num = (v) => String(Math.round(v * 1000) / 1000);

/** A number with its unit as the hover writes it: 5 bars, 1 bar, 12 semitones, 100 %. Twin of ValueHover.Quantity. */
export function quantity(number, unit) {
  const word = unitWord(unit);
  if (!word) return number;
  const one = number.replace(/^\++/, '') === '1';
  return `${number} ${one && ['bars', 'beats', 'semitones'].includes(word) ? word.slice(0, -1) : word}`;
}

/**
 * The instrument that plays the notes of a block (twin of ValueHover.InstrumentOf): the block itself when it is an instrument (category Instruments with an
 * audio output), else the nearest one that reads it, directly or through note steps (category MIDI effects). blocks: [{ name, type, froms: [block names] }];
 * templateOf(type) gives { category, outputs: [{ type }] } or null. { name, type } or null.
 */
export function instrumentOf(blocks, templateOf, block) {
  const category = (type) => templateOf(type)?.category ?? null;
  const instrument = (type) => category(type) === 'Instruments' && (templateOf(type)?.outputs ?? []).some((o) => o.type === 'audio');
  if (instrument(block.type)) return { name: block.name, type: block.type };
  const seen = new Set([block.name]);
  let wave = [block.name];
  while (wave.length) {
    const next = [];
    for (const from of wave) {
      for (const reader of blocks.filter((b) => (b.froms ?? []).includes(from))) {
        if (instrument(reader.type)) return { name: reader.name, type: reader.type };
        if (category(reader.type) === 'MIDI effects' && !seen.has(reader.name)) { seen.add(reader.name); next.push(reader.name); }
      }
    }
    wave = next;
  }
  return null;
}

function commentStart(raw) {
  let inString = false;
  for (let k = 0; k < raw.length; k++) {
    if (escapesFrom4(raw, k, inString)) { k++; continue; }
    if (raw[k] === '"') inString = !inString;
    else if (!inString && raw[k] === '#' && !(k > 0 && LETTER_OR_DIGIT.test(raw[k - 1]))) return k;
  }
  return -1;
}

// the word around the index between separators; the character just before the index counts too
function wordAround(raw, index, separator) {
  const at = index < raw.length && !separator(raw[index]) ? index : index > 0 && !separator(raw[index - 1]) ? index - 1 : -1;
  if (at < 0) return null;
  let start = at, end = at;
  while (start > 0 && !separator(raw[start - 1])) start--;
  while (end < raw.length && !separator(raw[end])) end++;
  return { word: raw.slice(start, end), start };
}

const detail = (text, title, rows, play = null) => ({ text, title, rows, play });

function note(raw, index, c) {
  const hit = wordAround(raw, index, (ch) => SPACE.test(ch) || ch === '"' || ch === '{' || ch === '}');
  if (!hit) return null;
  const marks = hit.word.indexOf(';');
  if (marks >= 0 && index - hit.start > marks) return null;
  const e = readEntry(hit.word);
  if (!e) return null;
  const pitch = Number(e.pitch), midi = pitch >= 0 && pitch <= 127;
  const name = midi ? `${NAMES[pitch % 12]}${Math.floor(pitch / 12) - 1} (${e.pitch})` : e.pitch;
  const beats = e.length === '1' ? '1 beat' : `${e.length} beats`;
  const parts = [name, `vel ${e.velocity}`, `${beats} at bar ${e.bar}, beat ${e.beat}`];
  const count = Number.isFinite(Number(e.length)) ? Number(e.length) : 1;
  let length = beats;
  if (c.tempo > 0) length += ` · ${num(Math.round(count * 60000 / c.tempo))} ms at ${num(c.tempo)} bpm`;
  const rows = [['Velocity', `${e.velocity} of 127`], ['Start', `bar ${e.bar}, beat ${e.beat}`], ['Length', length]];
  const tail = e.tail.split(':').filter(Boolean), fields = ['channel', 'bank', 'program', 'tie'];
  for (let k = 0; k < tail.length && k < fields.length; k++) {
    parts.push(`${fields[k]} ${tail[k]}`);
    rows.push([fields[k][0].toUpperCase() + fields[k].slice(1), tail[k]]);
  }
  if (c.blockName) {
    const i = c.instrument;
    rows.push(['Plays on', !i ? `${c.blockName} → tone (no instrument, fallback)` : i.name === c.blockName ? `${c.blockName} (${i.type})` : `${c.blockName} → ${i.name} (${i.type})`]);
  }
  const title = midi ? `${NAMES[pitch % 12]}${Math.floor(pitch / 12) - 1} · MIDI ${e.pitch}` : e.pitch;
  const v = /^\d+$/.test(e.velocity) ? Math.min(127, Math.max(1, Number(e.velocity))) : 100;
  const play = midi ? { kind: 'note', pitch, velocity: v, beats: count, lanes: '' } : null;
  return detail(`\`${marks >= 0 ? hit.word.slice(0, marks) : hit.word}\`: ${parts.join(' · ')}`, title, rows, play);
}

// the options after @ in a lane of a drum grid: the short text and the row
function laneOption(option) {
  if (option === 'm') return { text: 'muted', row: ['Muted', 'yes'] };
  const v = option.length > 1 ? option.slice(1) : '';
  const h = v.length > 0 ? hundredths(v, null) : null, number = h !== null;
  const kind = option[0];
  if (number && kind === 'l') return { text: `level ${v} dB`, row: ['Level', `${v} dB`] };
  if (number && kind === 'p') return { text: `pan ${v}`, row: ['Pan', `${v}${h < 0 ? ' (left)' : h > 0 ? ' (right)' : ' (centre)'}`] };
  if (number && kind === 's') return { text: `swing ${v} %`, row: ['Swing', `${v} %`] };
  if (number && kind === 't') return { text: `tune ${quantity(v, 'st')}`, row: ['Tune', quantity(v, 'st')] };
  return { text: `${option}: not an option (m, l, p, s, t)`, row: [option, 'not an option (m, l, p, s, t)'] };
}

function readLane(lane, c) {
  const colon = lane.indexOf(':');
  if (colon <= 0) return null;
  const rest = lane.slice(colon + 1), at = rest.indexOf('@');
  const steps = parseGridLenient(at >= 0 ? rest.slice(0, at) : rest, c.version);
  const hits = [];
  steps.forEach((s, k) => { if (s.base !== '.') hits.push(num(k * c.beatsPerBar / Math.max(1, c.stepsPerBar) + 1)); });
  const text = hits.length === 0 ? 'no hits' : hits.length === 1 ? `beat ${hits[0]}`
    : `beats ${hits.slice(0, 16).join(', ')}${hits.length > 16 ? ` … (${hits.length} hits)` : ''}`;
  const options = at < 0 ? [] : rest.slice(at + 1).split(',').map((x) => x.trim()).filter(Boolean).map(laneOption);
  return { text: lane, voice: lane.slice(0, colon).toLowerCase(), hits: text, options, steps: steps.length };
}

const stepsText = (steps, c) => `${steps} × 1/${c.stepsPerBar} · ${quantity(num(steps / Math.max(1, c.stepsPerBar)), 'bars')}`;
const lanesBeats = (steps, c) => Math.max(c.beatsPerBar, Math.ceil(steps / Math.max(1, c.stepsPerBar)) * c.beatsPerBar);
const kitText = (c) => (c.kit ?? 'ample-circuit').trim().replace(/^"+|"+$/g, '').trim();

function laneDetail(lane, c) {
  const rows = [['Hits', lane.hits], ...lane.options.map((o) => o.row), ['Steps', stepsText(lane.steps, c)], ['Sound', `${kitText(c)} · ${lane.voice}`]];
  const text = `\`${lane.text}\`: ${[lane.voice, lane.hits, ...lane.options.map((o) => o.text)].join(' · ')}`;
  return detail(text, lane.voice, rows, { kind: 'lane', pitch: 60, velocity: 100, beats: lanesBeats(lane.steps, c), lanes: lane.text });
}

const isDrums = (c) => c.blockType === 'drums' || c.blockType === 'drum-voice';
const isPatternLine = (raw) => raw.trimStart().startsWith('pattern ');

function drumLane(raw, index, c) {
  if (!isDrums(c) || !isPatternLine(raw)) return null;
  const hit = wordAround(raw, index, (ch) => SPACE.test(ch) || ch === '"' || ch === '|' || ch === ';');
  const lane = hit && readLane(hit.word, c);
  return lane ? laneDetail(lane, c) : null;
}

function lanes(pattern, c) {
  let text = pattern.trim().replace(/^"+|"+$/g, '').trim();
  if (Object.hasOwn(NAMED, text)) text = NAMED[text];
  return text.split(/\s+/).filter(Boolean).map((w) => readLane(w, c)).filter(Boolean);
}

function pattern(raw, index, c) {
  if (!isDrums(c) || !isPatternLine(raw)) return null;
  const start = raw.length - raw.trimStart().length;
  if (index < start || index > start + 'pattern'.length) return null;
  const written = raw.trimStart().slice('pattern'.length), comment = commentStart(written);
  const all = lanes(c.pattern ?? (comment >= 0 ? written.slice(0, comment) : written), c);
  if (!all.length) return null;
  const steps = Math.max(...all.map((l) => l.steps));
  const rows = [...all.map((l) => [l.voice, [l.hits, ...l.options.map((o) => o.text)].join(' · ')]), ['Length', stepsText(steps, c)], ['Kit', kitText(c)]];
  const voices = all.length === 1 ? '1 voice' : `${all.length} voices`;
  const play = { kind: 'pattern', pitch: 60, velocity: 100, beats: lanesBeats(steps, c), lanes: all.map((l) => l.text).join(' ') };
  return detail(`\`pattern\`: ${voices} · ${stepsText(steps, c)}`, `pattern · ${voices}`, rows, play);
}

function voiceLine(raw, index, c) {
  if (!isDrums(c) || c.pattern == null) return null;
  const m = /^\s*([A-Za-z][\w-]*)\s*=/.exec(raw);
  if (!m) return null;
  const at = m[0].indexOf(m[1]);
  if (index < at || index > at + m[1].length) return null;
  const lane = lanes(c.pattern, c).find((l) => l.voice === m[1].toLowerCase());
  return lane ? laneDetail(lane, c) : null;
}

const NUMBER_AND_UNIT = /^([-+]?\d+(?:\.\d+)?)\s*([A-Za-z%]*)$/;

function defaultUnit(name, u) {
  return u.unit ?? (u.units?.length ? u.units[0] : null) ?? (['semitones', 'beats', 'bars', 'cents'].includes(name) ? name : null);
}

function firstWordUnit(raw, unitOf) {
  const first = raw.trimStart().split(' ')[0];
  const u = unitOf?.(first);
  return u ? defaultUnit(first, u) : null;
}

function autoPoint(raw, index, unitOf) {
  const open = raw.lastIndexOf('auto(', Math.min(index, raw.length - 1) - 4);
  if (open < 0) return null;
  const close = raw.indexOf(')', open);
  if (close < 0 || index > close || index < open + 5) return null;
  const points = splitAutoPoints(raw.slice(open, close + 1), false);
  if (!points) return null;
  let offset = open + 5, which = -1;
  for (let k = 0; k < points.length; k++) {
    const length = points[k].position.length + 1 + points[k].value.length;
    if (index >= offset && index <= offset + length) { which = k; break; }
    offset += length + 1;
  }
  if (which < 0) return null;
  const curve = /;([a-z]+)curve=$/.exec(raw.slice(0, open));
  const valueUnit = curve ? (curve[1] === 'pitch' ? 'cents' : '%') : firstWordUnit(raw, unitOf);
  const position = (p) => { const t = p.trim(); return t.endsWith('s') ? `${t.slice(0, -1).trim()} s` : `${curve ? 'beat ' : 'bar '}${t}`; };
  const { value, shape } = splitShape(points[which].value);
  const m = NUMBER_AND_UNIT.exec(value);
  const unit = m ? (m[2] || valueUnit) : null;
  const shown = m ? quantity(m[1], unit) : value;
  const last = which + 1 >= points.length;
  const way = shape && !last ? `, ${shape} to ${position(points[which + 1].position)}` : '';
  const where = curve ? ' from the note start' : '';
  const title = `${position(points[which].position)}${where} → ${shown}`;
  const rows = [['Next', last ? 'last point' : `${shape ? `${shape} to ` : 'to '}${position(points[which + 1].position)}`]];
  if (unitWord(unit)) rows.push(['Unit', unitWord(unit)]);
  return detail(`\`${(points[which].position + ':' + points[which].value).trim()}\`: ${title}${way}`, title, rows);
}

function callArgument(raw, begin, end, number) {
  const ctx = callContext(raw.slice(0, begin));
  const sig = ctx && NOTE_SIGNATURES[ctx.call];
  if (!sig || ctx.valueText !== '' || !/^\s*[,)]/.test(raw.slice(end))) return null;
  const p = ctx.named ? sig.params.find((x) => x.name === ctx.named) : sig.params[ctx.index];
  if (!p) return null;
  const type = NOTE_TYPES[p.type];
  const bare = type?.bare ?? (type?.of ?? []).map((o) => NOTE_TYPES[o]?.bare ?? null).find((b) => b != null) ?? null;
  const min = p.min ?? type?.min ?? null, max = p.max ?? type?.max ?? null;
  const range = min != null && max != null ? `${min} to ${max}` : min != null ? `at least ${min}` : null;
  const rows = range == null ? [] : [['Range', range]];
  if (bare != null) {
    rows.push(['Unit', unitWord(bare)]);
    return detail(`\`${number}\`: ${quantity(number, bare)}`, quantity(number, bare), rows);
  }
  return detail(`\`${number}\`: ${p.name}${range == null ? '' : ` · ${range}`}`, `${p.name} ${number}`, rows);
}

function parameter(raw, begin, number, unitOf) {
  if (!unitOf) return null;
  const before = /[A-Za-z_][\w-]*\s*$/.exec(raw.slice(0, begin));
  const first = raw.trimStart().split(' ')[0];
  const name = before && unitOf(before[0].trim()) ? before[0].trim() : unitOf(first) ? first : null;
  const u = name && unitOf(name);
  if (!u) return null;
  const unit = defaultUnit(name, u);
  if (unit == null && u.min == null) return null;
  const title = quantity(number, unit);
  let text = title;
  const rows = [];
  if (u.units?.length > 1) {
    text += ` (${u.units.join(' or ')})`;
    rows.push(['Unit', u.units.map(unitWord).join(' or ')]);
  } else if (unit != null) rows.push(['Unit', unitWord(unit)]);
  if (u.min != null && u.max != null) {
    const range = `${u.min} to ${u.max}${unit == null ? '' : ` ${unitWord(unit)}`}`;
    text += ` · ${range}`;
    rows.unshift(['Range', range]);
  }
  return detail(`\`${number}\`: ${text}`, title, rows);
}

function numberAt(raw, index, unitOf) {
  const part = (ch) => LETTER_OR_DIGIT.test(ch) || ch === '.' || ch === '_';
  const hit = wordAround(raw, index, (ch) => !part(ch));
  if (!hit || !/\d/.test(hit.word[0])) return null;
  const m = NUMBER_AND_UNIT.exec(hit.word);
  if (!m || m[2]) return null;
  const sign = hit.start > 0 && (raw[hit.start - 1] === '-' || raw[hit.start - 1] === '+') ? raw[hit.start - 1] : '';
  const number = sign + hit.word, begin = hit.start - sign.length, end = hit.start + hit.word.length;
  return callArgument(raw, begin, end, number) ?? parameter(raw, begin, number, unitOf);
}

/**
 * The hover of the value at a place in a line: { text, title, rows: [[label, value]], play: { kind, pitch, velocity, beats, lanes } | null }, or null.
 * context: { blockType, unitOf(name) → { unit, units, min, max } | null, version, blockName, tempo, beatsPerBar, stepsPerBar, instrument: { name, type } | null,
 * kit, pattern (the pattern the drums block plays, voice lines evaluated) }. Twin of ValueHover.Details.
 */
export function valueDetails(raw, index, context = {}) {
  const line = String(raw ?? '');
  const c = { blockType: null, unitOf: null, version: CURRENT_VERSION, blockName: null, tempo: null, beatsPerBar: 4, stepsPerBar: 16, instrument: null,
    kit: null, pattern: null, ...context };
  if (index < 0 || index > line.length) return null;
  const comment = commentStart(line);
  if (comment >= 0 && index >= comment) return null;
  return note(line, index, c) ?? pattern(line, index, c) ?? drumLane(line, index, c) ?? voiceLine(line, index, c)
    ?? autoPoint(line, index, c.unitOf) ?? numberAt(line, index, c.unitOf);
}

/** The one-line hover text of the value at a place in a line, or null. Twin of ValueHover.At. */
export function valueHover(raw, index, blockType = null, unitOf = null, version = CURRENT_VERSION) {
  return valueDetails(raw, index, { blockType, unitOf, version })?.text ?? null;
}
