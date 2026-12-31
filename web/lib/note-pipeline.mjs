// The JavaScript evaluator of the note pipelines (docs/language/12-note-pipelines.md): `melody.notes |> bars(2..3) |> transpose(+12)` as a pure function from sources and a tempo to compact notes text.
// It must agree byte for byte with the C# evaluator (src/Ample.Language/NotePipeline.cs); both run spec-tests/note-pipelines/*.json.
// Exact maths only: decimals are BigInt rationals, time is an integer
// number of micro-beats (1 beat = 1_000_000, 1 bar = 4 beats), seconds convert with the song tempo and round half to even. @ample:note-pipeline

import { typed } from './note-typed.mjs';
import { CURRENT_AMPLE } from './drum-kit-names.mjs';
import { CURVE_LANES, isCurveKey, parseCurve, scaleCurveExt } from './note-curves.mjs';
import { noteSwing, noteValue } from './swing.mjs';
import { chordDrop, chordInversion, chordVoicing } from './chord-voicings.mjs';
import { buildHelperTable, limitsFrom, needsLang, runLang } from './note-lang.mjs';
import { SCALES, UNIT_DENOMINATOR, below, chanceHit, drawBits, snapDelta, stepPitch, explicitKey, forkKey, hex, stableKey, chordTones, tryRoot, unitNumerator } from './note-random.mjs';
import { unquoteLiteral } from './string-literal.mjs';

export const BEAT = 1_000_000, MAX_EVENTS = 1_000_000;

// ---------- exact numbers

const gcd = (a, b) => { a = a < 0n ? -a : a; b = b < 0n ? -b : b; while (b) [a, b] = [b, a % b]; return a || 1n; };
const rat = (n, d = 1n) => { if (d < 0n) { n = -n; d = -d; } const g = gcd(n, d); return { n: n / g, d: d / g }; };
const mul = (a, b) => rat(a.n * b.n, a.d * b.d);
const add = (a, b) => rat(a.n * b.d + b.n * a.d, a.d * b.d);
const div = (a, b) => rat(a.n * b.d, a.d * b.n);
const sub = (a, b) => rat(a.n * b.d - b.n * a.d, a.d * b.d);
const isInt = (a) => a.d === 1n;
const cmp = (a, b) => { const x = a.n * b.d, y = b.n * a.d; return x < y ? -1 : x > y ? 1 : 0; };

/** Rounds a rational to the nearest integer, ties to the even one. */
function roundHalfEven(q) {
  let whole = q.n / q.d, rest = q.n % q.d;
  if (rest < 0n) { whole -= 1n; rest += q.d; }
  const twice = rest * 2n;
  if (twice > q.d || (twice === q.d && whole % 2n !== 0n)) whole += 1n;
  return whole;
}

function parseDecimal(text) {
  const m = /^([+-]?)(\d+)(?:\.(\d+))?$/.exec(text);
  if (!m) return null;
  const frac = m[3] || '';
  const n = BigInt(m[2] + frac) * (m[1] === '-' ? -1n : 1n);
  return rat(n, 10n ** BigInt(frac.length));
}

/** Micro-beats in one bar: 4 beats, or the beats of the song's meter during an evaluate() call with beatsPerBar (the twin of NotePipeline.UseMeter). */
export let BAR = 4 * BEAT;

/** The most repeats one note can be split into by ratchet (twin of NotePipeline.MaxRatchet). */
export const MAX_RATCHET = 32;
const MAX_NESTING = 64;
const MAX_TREE_DEPTH = 200;
const TOO_DEEP = `This is chained or nested too deeply (more than ${MAX_TREE_DEPTH} levels)`;
/** The most clips that may read each other in a row (the twin of NoteFlow.MaxChain). */
export const MAX_CHAIN = 256;
/**
 * The one rule of a ratchet (twin of NotePipeline.Ratchet): a note is split into count even repeats inside its length; piece i starts at
 * at + floor(len*i/count), has velocity vel + i*velocityStep (1..127) and no tie. A note shorter than count micro-beats stays as it is.
 */
export const ratchetNote = (note, count, velocityStep) => {
  if (count <= 1 || note.len < count) return [note];
  const ext = copyMarks(note.ext);
  const pieces = [];
  for (let i = 0; i < count; i++) {
    const from = Math.floor((note.len * i) / count), to = Math.floor((note.len * (i + 1)) / count);
    // the curves of the note are squeezed into the repeat: a position x becomes x * length / note.len (rounded half up)
    const length = to - from, pieceExt = scaleCurveExt(ext, (x) => Number((BigInt(x) * BigInt(length) * 2n + BigInt(note.len)) / (2n * BigInt(note.len))));
    pieces.push({ ...note, step: `ratchet ${i + 1}/${count}`, at: note.at + from, len: length, vel: Math.max(1, Math.min(127, note.vel + i * velocityStep)), ext: pieceExt });
  }
  return pieces;
};
/**
 * The one rule of a strum (twin of NotePipeline.StrumDelays): how late each note of a chord starts, by rank of pitch (lowest first).
 * The first note of the strum is not delayed, the last one is delayed by spread, the others evenly in between (rounded down). With a key
 * every note but the first moves by a seeded amount of up to a quarter of the gap either way, never before the first note.
 */
export const strumDelays = (count, spread, lowFirst, key, address) => {
  const delays = new Array(count).fill(0);
  if (count < 2 || spread <= 0) return delays;
  const gap = Math.floor(spread / (count - 1));
  for (let p = 1; p < count; p++) {
    let delay = Math.floor((spread * p) / (count - 1));
    if (key !== null && key !== undefined) delay += Number(drawBits(key, 'strum', `${address}:${p}`) % BigInt(Math.floor(gap / 2) + 1)) - Math.floor(gap / 4);
    delays[lowFirst ? p : count - 1 - p] = Math.max(0, delay);
  }
  return delays;
};
/**
 * The one rule of unique (twin of NotePipeline.Unique): notes with the same start, pitch and length are one note; the loudest stays (the first of them when equally
 * loud) with its own marks, the others go, and the survivors keep their order.
 */
export const uniqueNotes = (notes) => {
  const best = new Map();
  notes.forEach((n, i) => {
    const key = `${n.at}:${n.pitch}:${n.len}`, at = best.get(key);
    if (at === undefined || n.vel > notes[at].vel) best.set(key, i);
  });
  return notes.filter((n, i) => best.get(`${n.at}:${n.pitch}:${n.len}`) === i);
};
/**
 * The one rule for two notes of a chord that land on the same pitch (twin of NotePipeline.ResolveCollisions): keep leaves them, drop keeps the loudest (the first of
 * the equally loud), next moves a later note (by original pitch) up to the next free tone of the scale, and drops it when there is none (past 127).
 */
export const resolveCollisions = (before, after, root, degrees, mode) => {
  if (mode === 'keep') return [...after];
  const gone = new Array(after.length).fill(false), result = [...after], chords = new Map();
  after.forEach((n, i) => { if (!chords.has(groupKey(n))) chords.set(groupKey(n), []); chords.get(groupKey(n)).push(i); });
  for (const members of chords.values()) {
    const order = [...members].sort((a, b) => before[a].pitch - before[b].pitch || a - b), taken = new Set();
    for (const i of order) {
      let pitch = after[i].pitch;
      if (mode === 'drop') {
        const best = order.filter((j) => after[j].pitch === pitch).reduce((a, b) => (after[b].vel > after[a].vel ? b : a));
        if (best !== i) gone[i] = true;
        continue;
      }
      while (taken.has(pitch) && pitch <= 127) pitch += 1 + snapDelta(pitch + 1, root, degrees, 'up');
      if (pitch > 127) gone[i] = true;
      else { taken.add(pitch); result[i] = { ...after[i], pitch }; }
    }
  }
  return result.filter((n, i) => !gone[i]);
};
/** A whole number with its sign (+2, -1, +0), as the step texts of the note provenance write it. */
const signed = (n) => (n < 0 ? String(n) : `+${n}`);
/**
 * The marks of a note: the ;key=value pairs after a note entry (twin of NoteMarks in src/Ample.Language/NoteMarks.cs). One table says which marks are known, in which order they are written and what
 * a copy of a note (an echo repeat, a ratchet piece, a repeat lap) does with them: keep, drop (a tie) or renumber (a chord). A mark that is not in the table survives every step that only moves
 * or changes notes and goes with a copy.
 */
export const NOTE_MARKS = [['pan', 'keep'], ['fine', 'keep'], ['rel', 'keep'], ['cut', 'keep'], ['slide', 'keep'], ['port', 'keep'], ['bend', 'keep'], ['x', 'keep'], ['y', 'keep'], ['pressure', 'keep'], ['timbre', 'keep'], ['gain', 'keep'],
  ['pitchcurve', 'keep'], ['xcurve', 'keep'], ['ycurve', 'keep'], ['pressurecurve', 'keep'], ['timbrecurve', 'keep'], ['chord', 'renumber'], ['tie', 'drop']];
export const markOrder = (key) => { const i = NOTE_MARKS.findIndex(([k]) => k === key); return i < 0 ? Infinity : i; };
export const markPairs = (ext) => ext.split(';').filter(Boolean).map((x) => { const eq = x.indexOf('='); return eq < 0 ? [x, ''] : [x.slice(0, eq), x.slice(eq + 1)]; });
const markText = (pairs) => pairs.map(([k, v]) => `;${k}=${v}`).join('');
/** Sets or removes a mark (value null removes it); the other marks stay as they were, a new one goes to its place in the written order. */
export const withMark = (ext, key, value) => {
  const pairs = markPairs(ext).filter(([k]) => k !== key);
  if (value !== null) {
    const at = pairs.findIndex(([k]) => markOrder(k) > markOrder(key));
    pairs.splice(at < 0 ? pairs.length : at, 0, [key, String(value)]);
  }
  return markText(pairs);
};
/** The marks of a copy of a note: the ones that do not go with a copy (a tie) are taken away. */
export const copyMarks = (ext) => markText(markPairs(ext).filter(([k]) => !NOTE_MARKS.some(([n, c]) => n === k && c === 'drop')));
/** The chord a note belongs to (1 or more), or 0 when it has no chord mark. */
export const chordOf = (note) => { const found = markPairs(note.ext).find(([k]) => k === 'chord'); return found && /^[0-9]+$/.test(found[1]) && Number(found[1]) > 0 ? Number(found[1]) : 0; };
/** The key that says which notes belong together for a step that works on chords: the chord mark, or the start when there is none. */
export const groupKey = (note) => (chordOf(note) > 0 ? `c${chordOf(note)}` : `t${note.at}`);
const tieOf = (note) => markPairs(note.ext).find(([k]) => k === 'tie')?.[1];
/**
 * The indexes of the pieces of a tied note that continue an earlier piece (the same ;tie= id and pitch, ending where the piece starts); from ample 2,
 * strum and humanize with ties join leave such a piece where it is (twin of TiedPieces in NotePipeline.cs).
 */
export function tiedPieces(events) {
  const pieces = new Set();
  const ends = new Set(events.filter((e) => tieOf(e) !== undefined).map((e) => `${tieOf(e)}|${e.pitch}|${e.at + e.len}`));
  events.forEach((e, i) => { if (tieOf(e) !== undefined && ends.has(`${tieOf(e)}|${e.pitch}|${e.at}`)) pieces.add(i); });
  return pieces;
}
export const maxChord = (notes) => notes.reduce((m, n) => Math.max(m, chordOf(n)), 0);
/** The entry rule: notes without a chord mark that start together (two or more) become a chord, numbered in the order of their start after the highest number there is. */
export const assignChords = (notes) => {
  const result = [...notes], groups = new Map();
  let next = maxChord(notes) + 1;
  notes.forEach((n, i) => { if (chordOf(n) === 0) { if (!groups.has(n.at)) groups.set(n.at, []); groups.get(n.at).push(i); } });
  for (const at of [...groups.keys()].sort((a, b) => a - b)) {
    if (groups.get(at).length < 2) continue;
    for (const i of groups.get(at)) result[i] = { ...notes[i], ext: withMark(notes[i].ext, 'chord', next) };
    next++;
  }
  return result;
};
/** Moves the chord numbers of notes up, so that two sources never share a chord (merge, concat, replace, the laps of a repeat). */
export const shiftChords = (notes, offset) => notes.map((n) => (chordOf(n) > 0 && offset !== 0 ? { ...n, ext: withMark(n.ext, 'chord', chordOf(n) + offset) } : n));
const tieNumber = (note) => { const tie = tieOf(note); return tie !== undefined && /^[0-9]+$/.test(tie) && Number(tie) <= 2147483647 ? Number(tie) : 0; };
/** The notes of each pass of a repeat with tie numbers of their own (twin of NoteMarks.TiesPerPass): counted on from the highest, or the lowest free numbers when that goes too high. */
export function tiesPerPass(notes, times) {
  const ids = [...new Set(notes.map(tieNumber).filter((id) => id > 0))].sort((x, y) => x - y);
  if (!ids.length) return () => notes;
  const renumber = (pass, to) => (pass === 0 ? notes : notes.map((n) => { const id = tieNumber(n); return id > 0 ? { ...n, ext: withMark(n.ext, 'tie', to(id)) } : n; }));
  const highest = ids.at(-1);
  if (highest * times < 1000000) return (pass) => renumber(pass, (id) => id + pass * highest);
  const places = new Map(ids.map((id, place) => [id, place])), free = [];
  for (let id = 1; free.length < ids.length * (times - 1); id++) if (!places.has(id)) free.push(id);
  return (pass) => renumber(pass, (id) => free[(pass - 1) * ids.length + places.get(id)]);
}
export const chordIds = (notes) => [...new Set(notes.map(chordOf).filter((id) => id > 0))].sort((a, b) => a - b);
/** The chord number of copy number copy (1 or more) of a chord: the copies of all chords come after the highest number there was, copy by copy, each copy in the order of the chords. */
export const copyChordId = (ids, id, copy) => (ids.length ? ids[ids.length - 1] : 0) + (copy - 1) * ids.length + ids.indexOf(id) + 1;
/**
 * The chord steps (inversion, drop, voicing; twin of ChordVoicings.Apply): voice gets the pitches of a chord from low to high (a doubled pitch in the
 * order of the list) and gives the new pitches in that order, or null; a chord of one tone is left; a tied piece takes the move of the first note of
 * its tie; a tone moved outside 0..127 stays where it was.
 */
export const voiceChords = (notes, voice) => {
  const delta = notes.map(() => 0), order = notes.map((_, i) => i).sort((a, b) => notes[a].at - notes[b].at || a - b);
  const headOfTie = new Map(), follows = notes.map(() => -1);
  for (const i of order) {
    const tie = markPairs(notes[i].ext).find(([k]) => k === 'tie');
    if (!tie) continue;
    if (headOfTie.has(tie[1])) follows[i] = headOfTie.get(tie[1]);
    else headOfTie.set(tie[1], i);
  }
  const chords = new Map();
  for (const i of order) {
    if (follows[i] >= 0) continue;
    const key = groupKey(notes[i]);
    if (!chords.has(key)) chords.set(key, []);
    chords.get(key).push(i);
  }
  for (const members of chords.values()) {
    if (members.length < 2) continue;
    const tones = [...members].sort((a, b) => notes[a].pitch - notes[b].pitch || a - b), pitches = tones.map((i) => notes[i].pitch);
    const moved = voice([...pitches]);
    if (!moved || moved.length !== pitches.length) continue;
    tones.forEach((i, k) => { delta[i] = moved[k] >= 0 && moved[k] <= 127 ? moved[k] - pitches[k] : 0; });
  }
  for (const i of order) if (follows[i] >= 0) delta[i] = delta[follows[i]];
  return notes.map((n, i) => (delta[i] === 0 || n.pitch + delta[i] < 0 || n.pitch + delta[i] > 127 ? n : { ...n, pitch: n.pitch + delta[i] }));
};
export const withoutChord = (note) => (chordOf(note) > 0 ? { ...note, ext: withMark(note.ext, 'chord', null) } : note);
/** The most repeats echo adds after a note (twin of NotePipeline.MaxEchoCount). */
export const MAX_ECHO_COUNT = 64;
/**
 * The one rule of a note echo (twin of NotePipeline.Echo): the repeats of a note, not the note itself. Repeat k (1 to count) starts k * time later,
 * lasts at most one time, has the velocity of the one before times decay (a fraction num/den, rounded half up, never below 1) and sounds
 * k * transposeStep semitones higher (0..127).
 */
export const echoNotes = (note, time, count, decayNum, decayDen, transposeStep, scale = null) => {
  const repeats = [];
  let vel = BigInt(note.vel);
  for (let k = 1; k <= count; k++) {
    vel = (vel * BigInt(decayNum) * 2n + BigInt(decayDen)) / (2n * BigInt(decayDen));
    const shown = vel < 1n ? 1n : vel > 127n ? 127n : vel;
    repeats.push({
      ...note,
      step: `echo#${k}`,
      at: note.at + k * time,
      len: Math.min(note.len, time),
      vel: Number(shown),
      pitch: Math.max(0, Math.min(127, scale ? stepPitch(note.pitch, scale.root, scale.degrees, k * transposeStep) : note.pitch + k * transposeStep)),
      ext: copyMarks(note.ext),
    });
    if (vel < 1n) vel = 1n;
  }
  return repeats;
};
/** Whether a ratchet pattern picks the note with this place (twin of NotePipeline.RatchetPicks). */
export const ratchetPicks = (pattern, rank) => !pattern || pattern[rank % pattern.length] === 'x' || pattern[rank % pattern.length] === 'X';

/** The longest length or latest place in micro-beats (long.MaxValue / 4 of the build). */
const MAX_MICRO = 2305843009213693951n;

/** A quantity in micro-beats (a whole number, rounded half to even), or null for an unknown unit and for a length past the limit. */
function toMicro(q, unit, tempo) {
  const per = { bar: rat(BigInt(BAR)), bars: rat(BigInt(BAR)), beat: rat(BigInt(BEAT)), beats: rat(BigInt(BEAT)), ticks: rat(1n), tick: rat(1n) };
  let micro;
  if (per[unit]) micro = mul(q, per[unit]);
  else if (unit === 's') micro = mul(mul(q, tempo), rat(BigInt(BEAT), 60n));
  else if (unit === 'ms') micro = mul(mul(q, tempo), rat(BigInt(BEAT), 60000n));
  else return null;
  const whole = roundHalfEven(micro);
  return whole > MAX_MICRO || whole < -MAX_MICRO ? null : Number(whole);
}

// ---------- the expression parser

/** Replaces a comment (a # up to the end of the line, outside a string) with spaces, so that offsets stay the same. */
export function stripComments(text) {
  let out = '', inString = false, inComment = false;
  for (const c of String(text)) {
    if (inComment) { if (c === '\n') { inComment = false; out += c; } else out += ' '; continue; }
    // quotes-ok: the note language has no escape: a text ends at the next quote
    if (c === '"') inString = !inString;
    if (c === '#' && !inString && !(out.length && /[A-Za-z0-9]/.test(out[out.length - 1]))) { inComment = true; out += ' '; continue; }
    out += c;
  }
  return out;
}

/** Whether the value of a notes parameter is an expression (it starts with a word or a parenthesis) and not a plain note literal. */
export const isExpression = (value) => { const v = stripComments(value).trim().replace(/^"|"$/g, '').trim(); return /^([A-Za-z(]|__c_|[^"]*"\.[A-Za-z_])/.test(v); };

const ENTRY = /\d+:\d+(?:\.\d+)?:\d+(?:\.\d+)?:\d+:\d+(?::\d+){0,4}(?:;[a-z]+=(?:-?\d+|auto\([-0-9.:,]{1,250}\)))*/y;
const NUMBER = /[+-]?\d+(?:\.\d+)?/y;
const UNIT = /[A-Za-z]+/y;
const IDENT = /[A-Za-z_][A-Za-z0-9_-]*(?:#[A-Za-z0-9_-]*)?/y;

function tokenize(text, errors) {
  const tokens = [];
  let i = 0;
  const at = (re) => { re.lastIndex = i; const m = re.exec(text); return m && m.index === i ? m[0] : null; };
  while (i < text.length) {
    const c = text[i];
    if (/\s/.test(c)) { i++; continue; }
    if (text.startsWith('|>', i)) { tokens.push({ t: '|>', start: i, end: i + 2 }); i += 2; continue; }
    if (text.startsWith('..=', i)) { tokens.push({ t: '..=', start: i, end: i + 3 }); i += 3; continue; }
    if (text.startsWith('..', i)) { tokens.push({ t: '..', start: i, end: i + 2 }); i += 2; continue; }
    // quotes-ok: the note language has no escape: a text ends at the next quote
    if (c === '"') { const close = text.indexOf('"', i + 1); if (close < 0) { errors.push({ id: 'syntax', message: 'A string is not closed', start: i, end: text.length }); return null; } tokens.push({ t: 'string', v: text.slice(i + 1, close), start: i, end: close + 1 }); i = close + 1; continue; }
    const two = text.slice(i, i + 2);
    if (['->', '==', '!=', '<=', '>=', '&&', '||'].includes(two)) { tokens.push({ t: two, start: i, end: i + 2 }); i += 2; continue; }
    if ('(),.{}='.includes(c)) { tokens.push({ t: c, start: i, end: i + 1 }); i++; continue; }
    const signed = (c === '+' || c === '-') && /\d/.test(text[i + 1] || '');
    if ('<>!*/%[];|?:'.includes(c) || ((c === '+' || c === '-') && !signed)) { tokens.push({ t: c, start: i, end: i + 1 }); i++; continue; }
    if (c === '@') { let h = i + 1; while (h < text.length && /[0-9a-fA-F]/.test(text[h])) h++; if (h > i + 1) { tokens.push({ t: 'hash', v: text.slice(i + 1, h), start: i, end: h }); i = h; continue; } }
    const entry = /\d/.test(c) ? at(ENTRY) : null;
    if (entry) { tokens.push({ t: 'entry', v: entry, start: i, end: i + entry.length }); i += entry.length; continue; }
    const number = at(NUMBER);
    if (number) {
      let end = i + number.length, unit = null;
      const u = (UNIT.lastIndex = end, UNIT.exec(text));
      if (u && u.index === end) { unit = u[0]; end += unit.length; }
      else if (text[end] === '%' && !/[A-Za-z0-9(]/.test(text[end + 1] || '')) { unit = '%'; end++; }
      tokens.push({ t: 'number', v: number, unit, start: i, end });
      i = end; continue;
    }
    const ident = at(IDENT);
    if (ident) { tokens.push({ t: 'ident', v: ident, start: i, end: i + ident.length }); i += ident.length; continue; }
    errors.push({ id: 'syntax', message: `Unexpected "${c}"`, start: i, end: i + 1 });
    return null;
  }
  return tokens;
}

/**
 * The syntax features that are on in a shipped build (plan/diagnostics/PLAN.md, D17). The C# twin is SyntaxGate.Shipped; spec-tests/note-lang/feature-gate.json holds the shared set and both
 * runtimes compare themselves with it. A word of a feature that is off is recognized and reported (AMP6020), never ignored.
 */
export const SYNTAX_FEATURES = ['Observe', 'Record', 'Fail', 'Require', 'Throw', 'TryCatch', 'ErrorDecl', 'Assert', 'Sections'];

const STATEMENT_WORDS = { log: 'Observe', debug: 'Observe', trace: 'Observe', warn: 'Observe', assert: 'Assert', require: 'Require', throw: 'Throw', fail: 'Fail' };

/** Parses the text of an expression into { ast, errors }. */
export function parseExpression(source, options = {}) {
  const errors = [];
  const features = options.syntaxFeatures ?? SYNTAX_FEATURES;
  const text = stripComments(source);
  const tokens = tokenize(text, errors);
  if (!tokens) return { ast: null, errors };
  let p = 0;
  const peek = (k = 0) => tokens[p + k];
  const fail = (message, token = peek() || tokens[tokens.length - 1], id = 'syntax') => { errors.push({ id, message, start: token?.start ?? 0, end: token?.end ?? text.length }); throw errors; };
  const expect = (t) => { const k = peek(); if (!k || k.t !== t) fail(`Expected "${t}"`, k); p++; return k; };
  const quotedReference = () => peek()?.t === 'string' && peek(1)?.t === '.' && peek(2)?.t === 'ident' && peek(3)?.t !== '(';   // "my riff".notes

  const quantity = () => {
    const k = expect('number');
    return { kind: 'quantity', value: parseDecimal(k.v), unit: k.unit, start: k.start, end: k.end, text: k.v + (k.unit || '') };
  };
  const range = () => {
    const from = quantity(), op = peek();
    if (!op || (op.t !== '..' && op.t !== '..=')) fail('Expected ".." in a range', op);
    p++;
    if (!peek()) expect('number');
    const to = binary(0);
    if (to.kind === 'quantity') return { kind: 'range', from, to, inclusive: op.t === '..=', start: from.start, end: to.end };
    return { kind: 'rangeexpr', from, to, inclusive: op.t === '..=', start: from.start, end: to.end };
  };
  const call = () => {
    const name = expect('ident');
    expect('(');
    const args = [];
    if (peek()?.t !== ')') {
      for (;;) {
        args.push(arg());
        if (peek()?.t === ',') { p++; continue; }
        break;
      }
    }
    const close = expect(')');
    return { kind: 'call', name: name.v, args, start: name.start, end: close.end, nameEnd: name.end };
  };
  const arg = () => {
    const k = peek();
    if (k?.t === 'ident' && peek(1)?.t === '=') { p += 2; const value = link(arg); return { kind: 'named', name: k.v, value, start: k.start, end: value.end }; }
    if (k?.t === 'string' && !quotedReference()) { p++; return argTail({ kind: 'string', value: k.v, start: k.start, end: k.end }); }
    if (k?.t === 'ident' && !['true', 'false', 'bake'].includes(k.v) && peek(1)?.t !== '.' && peek(1)?.t !== '(' && peek(1)?.t !== '{') { p++; return argTail({ kind: 'word', text: k.v, start: k.start, end: k.end }); }
    if (k?.t === 'number') {
      const after = peek(1);
      if (after && (after.t === '..' || after.t === '..=')) return range();
      return argTail(quantity());
    }
    return pipeline();
  };
  const bake = () => {
    const word = expect('ident'), name = expect('ident');
    const stage = { name: name.v, hasBody: false, strict: false, notes: null, file: null, span: null };
    let end = name.end;
    if (peek()?.t === '{') {
      const open = peek();
      let depth = 1, q = p + 1;
      while (q < tokens.length && depth > 0) { if (tokens[q].t === '{') depth++; else if (tokens[q].t === '}') depth--; q++; }
      if (depth !== 0) fail('The bake body is not closed', open);
      const close = tokens[q - 1];
      p = q; end = close.end; stage.hasBody = true;
      let inNotes = false;
      const notes = [];
      for (const raw of text.slice(open.end, close.start).split('\n')) {
        const line = raw.trim();
        if (!line) continue;
        const m = /^([A-Za-z][A-Za-z-]*)\s*(.*)$/.exec(line), key = m ? m[1] : '', rest = m ? m[2].trim() : '';
        if (key === 'strict') { stage.strict = true; inNotes = false; }
        else if (key === 'input-hash' || key === 'notes-hash') inNotes = false;
        else if (key === 'span') { stage.span = rest; inNotes = false; }
        else if (key === 'file') { stage.file = rest.replace(/^"|"$/g, ''); inNotes = false; }
        else if (key === 'notes') { notes.push(rest); inNotes = true; }
        else if (inNotes) notes.push(line);
      }
      if (notes.length) stage.notes = notes.join(' ').trim();
    }
    return { kind: 'bake', stage, start: word.start, end };
  };
  const parseArgs = () => {
    expect('(');
    const args = [];
    if (peek()?.t !== ')') { for (;;) { args.push(arg()); if (peek()?.t === ',') { p++; continue; } break; } }
    return { args, close: expect(')') };
  };
  const postfix = (node) => {
    while (peek()?.t === '.' && peek(1)?.t === 'ident') {
      p++;
      const name = expect('ident');
      if (peek()?.t === '(') { const { args, close } = parseArgs(); node = { kind: 'method', target: node, name: name.v, args, start: node.start, end: close.end }; }
      else node = { kind: 'field', target: node, name: name.v, start: node.start, end: name.end };
    }
    return node;
  };
  const isRecordStart = () => peek()?.t === '{' && ((['ident', 'string'].includes(peek(1)?.t) && peek(2)?.t === ':') || peek(1)?.t === '}');
  const recordLiteral = () => {
    const open = expect('{');
    if (!features.includes('Record')) fail('Record literals are not supported yet in this AMPLE version', open, 'feature-off');
    const fields = [];
    while (peek()?.t !== '}') {
      const key = peek();
      if (!key) fail('The record is not closed', open);
      if (!['ident', 'string'].includes(key.t)) fail('Expected the name of a field', key);
      p++;
      expect(':');
      const value = pipeline();
      if (fields.some((f) => f.name === key.v)) fail(`The field "${key.v}" is given twice`, key);
      fields.push({ name: key.v, value, start: key.start, end: key.end });
      if (peek()?.t === ',') { p++; continue; }
      if (peek()?.t !== '}') fail('Expected "," or "}" in the record', peek() ?? key);
    }
    const close = expect('}');
    return { kind: 'record', fields, start: open.start, end: close.end };
  };

  // text from outside must not make the parser recurse until the stack is gone (the same limit as the C# parser: 64 levels inside each other)
  let nesting = 0;
  // one more link of a chain without brackets (a=b=c, x ? y : z ? ..., List<List<...): it is as deep as the tree it makes (the twin of Link in NotePipeline.cs)
  let links = 0;
  const link = (read) => {
    if (++links > MAX_TREE_DEPTH) fail(TOO_DEEP);
    try { return read(); } finally { links--; }
  };
  const atom = () => {
    if (++nesting > MAX_NESTING) fail(`This is nested too deeply (at most ${MAX_NESTING} levels inside each other)`);
    try { return atomCore(); } finally { nesting--; }
  };
  const atomCore = () => {
    const k = peek();
    if (!k) fail('An expression is empty');
    if (k.t === 'entry') {
      const first = k;
      let last = k;
      const entries = [];
      while (peek()?.t === 'entry') { last = peek(); entries.push(last.v); p++; }
      return { kind: 'literal', entries, start: first.start, end: last.end };
    }
    if (k.t === 'number') return quantity();
    if (quotedReference()) {
      // "my riff".notes: a name with a space or another mark, in quotes as in a cable; never a variable
      const port = peek(2);
      p += 3;
      return postfix({ kind: 'reference', block: unquoteLiteral(text.slice(k.start, k.end)), port: port.v, start: k.start, end: port.end, escaped: true });
    }
    if (k.t === 'string') { p++; return { kind: 'string', value: k.v, start: k.start, end: k.end }; }
    if (k.t === '[') return listLiteral();
    if (k.t === '{' && isRecordStart()) return postfix(recordLiteral());
    if (k.t === 'ident' && (k.v === 'true' || k.v === 'false')) { p++; return postfix({ kind: 'bool', value: k.v === 'true', start: k.start, end: k.end }); }
    if (k.t === 'ident' && k.v === 'bake') return bakeValue();
    if (k.t === '(' && peek(1)?.t === 'ident' && peek(1).v.includes('-') && peek(2)?.t === ')') {
      const parts = peek(1).v.split('-');
      if (parts.length >= 2 && parts.every((x) => x.length)) {
        const token = peek(1);
        p += 3;
        let at = token.start, result = null;
        for (const part of parts) {
          const operand = /^\d+$/.test(part) ? { kind: 'quantity', value: parseDecimal(part), unit: null, start: at, end: at + part.length, text: part } : { kind: 'word', text: part, start: at, end: at + part.length };
          result = result ? { kind: 'binary', op: '-', left: result, right: operand, start: result.start, end: operand.end } : operand;
          at += part.length + 1;
        }
        return result;
      }
    }
    if (k.t === '(') { p++; const inner = pipeline(); expect(')'); return postfix(inner); }
    if (k.t === 'ident' && k.v === 'editable' && peek(1)?.t === '{') {
      const open = peek(1);
      let depth = 1, q = p + 2;
      while (q < tokens.length && depth > 0) { if (tokens[q].t === '{') depth++; else if (tokens[q].t === '}') depth--; q++; }
      if (depth !== 0) fail('The editable body is not closed', k);
      const close = tokens[q - 1];
      p = q;
      const body = text.slice(open.end, close.start).replace(/^\s*notes\b/, '');
      return { kind: 'literal', entries: body.split(/\s+/).filter(Boolean), editable: true, start: k.start, end: close.end };
    }
    if (k.t === 'ident') {
      if (peek(1)?.t === '.') {
        const block = k; p += 2;
        const port = expect('ident');
        if (peek()?.t === '(') { const { args, close } = parseArgs(); return postfix({ kind: 'method', target: { kind: 'word', text: block.v, start: block.start, end: block.end }, name: port.v, args, start: block.start, end: close.end }); }
        return postfix({ kind: 'reference', block: block.v, port: port.v, start: block.start, end: port.end });   // r.inner.a: a field of a field
      }
      if (peek(1)?.t === '(') return postfix(call());
      p++;
      return postfix({ kind: 'word', text: k.v, start: k.start, end: k.end });
    }
    fail('Expected notes (block.port, a literal or a call)', k);
  };
  const PREC = { '||': 1, '&&': 2, '==': 3, '!=': 3, '<': 3, '<=': 3, '>': 3, '>=': 3, '+': 4, '-': 4, '*': 5, '/': 5, '%': 5 };
  const unary = () => {
    const k = peek();
    if (k && (k.t === '!' || k.t === '-')) { p++; const operand = unary(); return { kind: 'unary', op: k.t, operand, start: k.start, end: operand.end }; }
    return atom();
  };
  const climb = (left, min) => {
    for (;;) {
      const t = peek();
      if (!t) break;
      const signedNumber = t.t === 'number' && t.v.length > 1 && (t.v[0] === '+' || t.v[0] === '-');
      const isWord = t.t === 'ident' && t.v === 'is';
      const prec = signedNumber ? 4 : isWord ? 3 : (PREC[t.t] || 0);
      if (!prec || prec < min) break;
      if (signedNumber) {
        p++;
        const quant = { kind: 'quantity', value: parseDecimal(t.v.slice(1)), unit: t.unit, start: t.start + 1, end: t.end, text: t.v.slice(1) + (t.unit || '') };
        const right = climb(quant, prec + 1);
        left = { kind: 'binary', op: t.v[0], left, right, start: left.start, end: right.end };
        continue;
      }
      p++;
      const right = binary(prec + 1);
      left = { kind: 'binary', op: isWord ? 'is' : t.t, left, right, start: left.start, end: right.end };
    }
    return left;
  };
  const binary = (min) => climb(unary(), min);
  const argTail = (first) => {
    const e = ternaryTail(climb(first, 0));
    if ((peek()?.t === '..' || peek()?.t === '..=') && e.kind !== 'quantity') { const inclusive = peek().t === '..='; p++; const to = binary(0); return { kind: 'rangeexpr', from: e, to, inclusive, start: e.start, end: to.end }; }
    return pipeTail(e);
  };
  const listLiteral = () => {
    if (peek(1)?.t === 'ident' && peek(2)?.t === ']') {
      // [name] is the symbol itself; a one-element list of a name is written [name,]
      const open1 = peek(), sym = peek(1), close1 = peek(2);
      p += 3;
      if (peek()?.t === '.' && peek(1)?.t === 'ident' && peek(2)?.t !== '(') { const port = peek(1); p += 2; return { kind: 'reference', block: sym.v, port: port.v, start: open1.start, end: port.end, escaped: true }; }
      return { kind: 'word', text: sym.v, start: open1.start, end: close1.end, escaped: true };
    }
    const open = expect('[');
    const items = [];
    if (peek()?.t !== ']') { for (;;) { items.push(arg()); if (peek()?.t === ',') { p++; if (peek()?.t === ']') break; continue; } break; } }
    const close = expect(']');
    return { kind: 'list', items, start: open.start, end: close.end };
  };
  const bakeValue = () => {
    const word = expect('ident');
    const expr = binary(0);
    const as = expect('ident');
    if (as.v !== 'as') fail('Expected "as" and the value: bake <expression> as <value>', as);
    const value = binary(0);
    let hash = null, end = value.end, over = false;
    if (peek()?.t === 'hash') { hash = peek().v; end = peek().end; p++; }
    if (peek()?.t === 'ident' && peek().v === 'override') { over = true; end = peek().end; p++; }
    return { kind: 'bakevalue', expr, value, hash, override: over, asStart: as.start, start: word.start, end };
  };

  const KEYWORDS = new Set(['let', 'var', 'if', 'else', 'for', 'in', 'repeat', 'while', 'max', 'stop', 'return', 'emit', 'true', 'false', 'helper', 'dynamic', 'bake', 'as', 'override', 'type', 'is']);
  const typeText = () => {
    const name = expect('ident');
    if (peek()?.t !== '<') return name.v;
    p++;
    const inner = link(typeText);
    expect('>');
    return name.v + '<' + inner + '>';
  };
  const blockOf = () => {
    const open = expect('{');
    const statements = [];
    let previous = null;
    for (;;) {
      let separated = false;
      while (peek()?.t === ';') { p++; separated = true; }
      const k = peek();
      if (!k) fail('The block is not closed', open);
      if (k.t === '}') { p++; return { kind: 'block', statements, start: open.start, end: k.end }; }
      // two statements on one line need a ";" between them (a statement that ends with a block, like if or for, ends there by itself): "re turn 3" is a typo, not three statements
      if (previous && !['if', 'for', 'repeat', 'while',
          'try'].includes(previous.kind) && !separated && previous.end <= k.start && !text.slice(previous.end,
          k.start).includes('\n')) fail('Statements on one line are separated by ";": write ";" before "' + (k.v ?? k.text ?? '') + '", or put it on a new line', k);
      previous = statement();
      statements.push(previous);
    }
  };
  const ifStatement = () => {
    const start = peek();
    const branches = [];
    let otherwise = null, end = start.end;
    for (;;) {
      p++;
      const cond = binary(0), body = blockOf();
      branches.push({ cond, body });
      end = body.end;
      if (!(peek()?.t === 'ident' && peek().v === 'else')) break;
      p++;
      if (peek()?.t === 'ident' && peek().v === 'if') continue;
      otherwise = blockOf();
      end = otherwise.end;
      break;
    }
    return { kind: 'if', branches, otherwise, start: start.start, end };
  };
  const observation = (word) => {
    p++;
    const endsStatement = (previous, next) =>
      !next || ['}', ';'].includes(next.t) || text.slice(previous.end, next.start).includes('\n');
    let call = false;
    if (peek()?.t === '(') {
      let depth = 1, close = p + 1;
      while (close < tokens.length && depth > 0) {
        if (tokens[close].t === '(') depth++;
        if (tokens[close].t === ')') depth--;
        if (depth > 0) close++;
      }
      if (depth !== 0) fail('This "(" is never closed', peek());
      call = endsStatement(tokens[close], tokens[close + 1]);
    }
    if (call) p++;
    else if (endsStatement(word, peek())) fail(word.v + ' needs a message after it', word);
    const positional = [];
    const named = [];
    while (!call || peek()?.t !== ')') {
      if (peek()?.t === 'ident' && peek(1)?.t === '=') {
        const key = peek();
        const allowed = ['fail', 'require'].includes(word.v) ? ['hint'] : word.v === 'throw' ? [] : ['code', 'hint', 'context'];
        if (!allowed.includes(key.v)) fail(word.v + ' has no argument "' + key.v + '" (it has: ' + (allowed.join(', ') || 'none: put code, hint and context in Error(...)') + ')', key);
        if (named.some((arg) => arg.name === key.v)) fail('"' + key.v + '" is given twice', key);
        p += 2;
        const value = pipeline();
        named.push({ kind: 'named', name: key.v, value, start: key.start, end: value.end });
      } else {
        if (named.length) fail('The named arguments come after the message', peek());
        positional.push(pipeline());
      }
      if (peek()?.t !== ',') break;
      p++;
    }
    const end = call ? expect(')').end : tokens[p - 1].end;
    const conditional = word.v === 'assert' || word.v === 'require';
    if (conditional ? positional.length < 1 || positional.length > 2 : positional.length !== 1) fail(conditional ? word.v
        + ' takes a condition and an optional message' : word.v + ' takes one message or value', { start: word.start, end });
    const node = { kind: 'observe', name: word.v, positional, named, start: word.start, end };
    if (word.v === 'require' || word.v === 'assert') node.conditionText = text.slice(positional[0].start, positional[0].end).replace(/\s+/g, ' ').trim();
    return node;
  };
  const tryStatement = () => {
    const word = peek();
    p++;
    const body = blockOf();
    const catches = [];
    let last = null;
    let end = body.end;
    while (peek()?.t === 'ident' && peek().v === 'catch') {
      const keyword = peek();
      p++;
      expect('(');
      const first = expect('ident');
      let type = null;
      let name = first;
      if (peek()?.t === 'ident') { type = first.v; name = expect('ident'); }
      expect(')');
      const handler = blockOf();
      catches.push({ kind: 'catch', type, name: name.v, body: handler, start: keyword.start, end: handler.end });
      end = handler.end;
    }
    if (peek()?.t === 'ident' && peek().v === 'finally') {
      p++;
      last = blockOf();
      end = last.end;
      const walk = (n) => {
        if (!n || typeof n !== 'object') return;
        const outcome = n.kind === 'return' || n.kind === 'emit' || (n.kind === 'observe' && n.name === 'throw');
        if (outcome) {
          fail('A finally block cannot return, emit or throw: it can only observe, check and clean up, '
            + 'so it can never replace the outcome of the try', n, 'finally-flow');
        }
        for (const value of Object.values(n)) { if (Array.isArray(value)) value.forEach(walk); else if (value && typeof value === 'object' && value.kind) walk(value); }
      };
      walk(last);
    }
    if (!catches.length && !last) fail('try needs a catch or a finally', word);
    return { kind: 'try', body, catches, finally: last, start: word.start, end };
  };
  const statement = () => {
    const k = peek();
    if (k.t === 'ident' && k.v === 'try' && peek(1)?.t === '{' && features.includes('TryCatch')) return tryStatement();
    const isWord = k.t === 'ident' && (STATEMENT_WORDS[k.v] || (k.v === 'try' && peek(1)?.t === '{')) && !['=', '.', ':'].includes(peek(1)?.t);
    if (isWord && features.includes(STATEMENT_WORDS[k.v])) return observation(k);
    if (isWord) fail(`"${k.v}" is not supported yet in this AMPLE version`, k, 'feature-off');
    if (k.t === 'ident') {
      switch (k.v) {
        case 'let': case 'var': {
          p++;
          let type = null;
          if (peek()?.t === 'ident' && peek(1)?.t === 'ident' && peek(2)?.t === '=') type = typeText();
          const name = expect('ident');
          expect('=');
          const value = pipeline();
          return { kind: 'let', name: name.v, type, value, mutable: k.v === 'var', start: k.start, end: value.end };
        }
        case 'if': return ifStatement();
        case 'for': {
          p++;
          const name = expect('ident'), inWord = expect('ident');
          if (inWord.v !== 'in') fail('Expected "in"', inWord);
          const from = binary(0);
          let to = null, inclusive = false;
          if (peek()?.t === '..' || peek()?.t === '..=') { inclusive = peek().t === '..='; p++; to = binary(0); }
          const body = blockOf();
          return { kind: 'for', var: name.v, from, to, inclusive, body, start: k.start, end: body.end };
        }
        case 'repeat': { p++; const count = binary(0), body = blockOf(); return { kind: 'repeat', count, body, start: k.start, end: body.end }; }
        case 'while': {
          p++;
          const cond = binary(0);
          let max = null, stop = false;
          if (peek()?.t === 'ident' && peek().v === 'max') { p++; max = binary(0); if (peek()?.t === 'ident' && peek().v === 'stop') { p++; stop = true; } }
          const body = blockOf();
          return { kind: 'while', cond, max, stop, body, start: k.start, end: body.end };
        }
        case 'return': {
          p++;
          const after = peek();
          if (!after || after.t === '}' || after.t === ';') return { kind: 'return', value: null, start: k.start, end: k.end };
          const value = pipeline();
          return { kind: 'return', value, start: k.start, end: value.end };
        }
        case 'emit': { p++; const value = pipeline(); return { kind: 'emit', value, start: k.start, end: value.end }; }
        default: break;
      }
      if (peek(1)?.t === '=' && !KEYWORDS.has(k.v)) { p += 2; const value = pipeline(); return { kind: 'assign', name: k.v, value, start: k.start, end: value.end }; }
      if (peek(1)?.t === 'ident' && peek(2)?.t === '=' && !KEYWORDS.has(k.v) && !KEYWORDS.has(peek(1).v)) {
        const type = typeText(), name = expect('ident');
        expect('=');
        const value = pipeline();
        return { kind: 'let', name: name.v, type, value, mutable: false, start: k.start, end: value.end };
      }
    }
    const expression = pipeline();
    return { kind: 'exprstmt', value: expression, start: expression.start, end: expression.end };
  };
  const declaration = () => {
    const first = peek();
    if (!first) fail('The declaration is empty');
    let dynamic = false;
    if (first.t === 'ident' && first.v === 'dynamic') { p++; dynamic = true; }
    const kw = expect('ident');
    let result;
    if (kw.v === 'helper') {
      const name = expect('ident');
      expect('(');
      const params = [];
      if (peek()?.t !== ')') {
        for (;;) {
          const type = typeText(), pn = expect('ident');
          let def = null;
          if (peek()?.t === '=') { p++; def = arg(); }
          params.push({ name: pn.v, type, default: def, start: pn.start, end: pn.end });
          if (peek()?.t === ',') { p++; continue; }
          break;
        }
      }
      expect(')');
      let returns = null, baked = null;
      if (peek()?.t === '->') { p++; returns = typeText(); }
      if (peek()?.t === 'ident' && peek().v === 'bake') { p++; const as = expect('ident'); if (as.v !== 'as') fail('Expected: bake as <value>', as); baked = arg(); }
      const body = blockOf();
      result = { kind: 'helper', name: name.v, dynamic, params, returns, baked, body, start: first.start, end: body.end, nameStart: name.start, nameEnd: name.end };
    } else if (kw.v === 'type' && !dynamic) {
      const name = expect('ident');
      expect('=');
      const members = [typeText()];
      while (peek()?.t === '|' || (peek()?.t === 'ident' && peek().v === 'or')) { p++; members.push(typeText()); }
      result = { kind: 'typedecl', name: name.v, members, start: first.start, end: tokens[p - 1].end };
    } else if (kw.v === 'let' && !dynamic) {
      let type = null;
      if (peek()?.t === 'ident' && peek(1)?.t === 'ident' && peek(2)?.t === '=') type = typeText();
      const name = expect('ident');
      expect('=');
      const value = pipeline();
      result = { kind: 'constdecl', name: name.v, type, value, start: first.start, end: value.end, nameStart: name.start, nameEnd: name.end };
    } else if (kw.v === 'error' && !dynamic) {
      if (!features.includes('ErrorDecl')) fail('"error" is not supported yet in this AMPLE version', kw, 'feature-off');
      const name = expect('ident');
      let parent = null;
      if (peek()?.t === 'ident' && peek().v === 'extends') { p++; parent = expect('ident').v; }
      const open = expect('{');
      const fields = [];
      while (peek()?.t !== '}') {
        if (!peek()) fail('The error declaration is not closed', open);
        const begin = peek();
        let isDynamic = false;
        if (begin.t === 'ident' && begin.v === 'dynamic' && peek(1)?.t === 'ident' && (peek(2)?.t === 'ident' || peek(2)?.t === '<')) { p++; isDynamic = true; }
        const type = typeText();
        const field = expect('ident');
        if (fields.some((f) => f.name === field.v)) fail(`The field "${field.v}" is declared twice`, field);
        fields.push({ dynamic: isDynamic, type, name: field.v, start: begin.start, end: field.end });
        if (peek()?.t === ',') p++;
      }
      const close = expect('}');
      result = { kind: 'errordecl', name: name.v, parent, fields, start: first.start, end: close.end };
    } else fail('Expected helper, dynamic helper, type, error or let', kw);
    if (p < tokens.length) fail('Unexpected input after the declaration', peek());
    return result;
  };
  const pipeline = () => pipeTail(ternaryTail(binary(0)));
  /** The rest of a conditional expression after its condition: ? then : otherwise (right associative; both branches are whole pipelines). The twin of TernaryTail in NotePipeline.cs. */
  const ternaryTail = (cond) => {
    if (peek()?.t !== '?') return cond;
    p++;
    const then = link(pipeline);
    expect(':');
    const otherwise = link(pipeline);
    return { kind: 'ternary', cond, then, otherwise, start: cond.start, end: otherwise.end };
  };
  const pipeTail = (node) => {
    const steps = [];
    while (peek()?.t === '|>') { p++; steps.push(peek()?.t === 'ident' && peek().v === 'bake' ? bake() : link(call)); }
    return steps.length ? { kind: 'pipeline', source: node, steps, start: node.start, end: steps[steps.length - 1].end } : node;
  };
  try {
    if (options.declaration) return { ast: declaration(), errors };
    const ast = pipeline();
    if (p < tokens.length) fail('Unexpected input after the expression', peek());
    return { ast: typed(ast, options.isHelper), errors };
  } catch (e) {
    if (e === errors) return { ast: null, errors };
    // a long chain can still run the native stack out before the nesting limit: the same refusal as the C# tree-depth check
    if (e instanceof RangeError) return { ast: null, errors: [...errors, { id: 'syntax', message: TOO_DEEP, start: 0, end: text.length }] };
    throw e;
  }
}

/** Parses one declaration of a file (a helper, a type alias or a constant): { ast, errors }. */
export const parseDeclaration = (text) => parseExpression(text, { declaration: true });

/** The helpers, type aliases and constants of a file as a table for evaluate(): sources is [{ text, line }]. */
export const helperTableFrom = (sources, syntaxFeatures) => buildHelperTable(
  sources, (text) => parseExpression(text, { declaration: true, syntaxFeatures }),
);

// ---------- the values

const SELECT = new Set(['bars', 'beats', 'time']);
const names = [
  'bars', 'beats', 'time', 'mask', 'remove', 'cut', 'replace', 'transpose', 'shift', 'concat', 'merge',
  'reverse', 'stretch', 'legato', 'quantize', 'humanize', 'repeat', 'arp', 'ratchet', 'echo', 'strum', 'unique', 'swing', 'where', 'euclid',
  'randomize', 'thin', 'chance', 'scramble', 'clamp', 'fold', 'snap', 'keep', 'avoid', 'walk', 'chords',
  'scale', 'set', 'inversion', 'drop', 'voicing',
];

function nearest(word, list) {
  const dist = (a, b) => { const row = Array.from({ length: b.length + 1 }, (_, i) => i); for (let i = 1; i <= a.length; i++) { let prev = row[0]; row[0] = i; for (let j = 1; j <= b.length; j++) { const keep = row[j]; row[j] = Math.min(row[j] + 1, row[j - 1] + 1, prev + (a[i - 1] === b[j - 1] ? 0 : 1)); prev = keep; } } return row[b.length]; };
  let best = null, bestD = 3;
  for (const w of list) { const d = dist(word, w); if (d < bestD) { best = w; bestD = d; } }
  return best;
}

const entryOf = /^(\d+):(\d+(?:\.\d+)?):(\d+(?:\.\d+)?):(\d+):(\d+)((?::\d+){0,4})((?:;[a-z]+=(?:-?\d+|auto\([-0-9.:,]{1,250}\)))*)$/;

/** The fields of one note entry as written ({ bar, beat, length, pitch, velocity, tail, ext }, all text), or null when it is not a note. The one reading
 * of an entry: readNotes and the hover of a note (value-hover.mjs) call it. Twin of NotePipeline.ReadEntry. */
export function readEntry(word) {
  const m = entryOf.exec(String(word));
  return m ? { bar: m[1], beat: m[2], length: m[3], pitch: m[4], velocity: m[5], tail: m[6], ext: m[7] } : null;
}

/** The most pieces the notes of a clip may be cut into (one per bar a note crosses). Twin of NotePipeline.MaxPieces. */
const MAX_PIECES = 1_000_000;
const PIECES_MESSAGE = `The notes are too long: together they cross more than ${MAX_PIECES} bars`;
const tooManyPieces = (events) => {
  let pieces = 0;
  for (const e of events) if (e.len > BAR && (pieces += Math.floor(e.len / BAR)) > MAX_PIECES) return true;
  return false;
};

/** Compact notes text -> events (exact micro-beats); the routing fields and the `;key=value` suffixes ride along untouched. Entries it cannot read are errors. */
export function readNotes(text, errors, where = null) {
  const events = [];
  for (const word of String(text || '').trim().split(/\s+/).filter(Boolean)) {
    const e = readEntry(word);
    if (!e) { errors.push({ id: 'bad-notes', message: `Not a note: ${word}`, ...(where || {}) }); continue; }
    const bar = Number(e.bar), beat = parseDecimal(e.beat), len = parseDecimal(e.length);
    if (bar < 1) { errors.push({ id: 'bad-notes', message: `Bar must be 1 or more: ${word}`, ...(where || {}) }); continue; }
    const at = (bar - 1) * BAR + Number(roundHalfEven(mul(beat, rat(BigInt(BEAT)))));
    events.push({ at, len: Math.max(1, Number(roundHalfEven(mul(len, rat(BigInt(BEAT)))))), pitch: Number(e.pitch), vel: Number(e.velocity), tail: e.tail, ext: e.ext });
  }
  if (tooManyPieces(events)) { errors.push({ id: 'cap-events', message: PIECES_MESSAGE, ...(where || {}) }); return []; }
  return events;
}

/** A value is never shorter than its notes: the span grows (in whole bars) to cover the furthest note end. */
const grown = (value) => { const end = value.events.reduce((m, e) => Math.max(m, e.at + e.len), 0); value.span = Math.max(value.span, Math.ceil(end / BAR) * BAR); return value; };
const spanOfEvents = (events) => Math.max(1, Math.ceil(events.reduce((end, e) => Math.max(end, e.at + e.len), 0) / BAR)) * BAR;

function formatMicro(micro) {
  const whole = Math.floor(micro / BEAT), frac = micro % BEAT;
  return frac ? `${whole}.${String(frac).padStart(6, '0').replace(/0+$/, '')}` : String(whole);
}

const TIE_BASE = 1000000, MAX_TIE = 2000000;
const hasTie = (e) => e.ext.includes(';tie=') || (e.tail.match(/:/g) || []).length >= 4;
const EXT_DEFAULT = { pan: 0, fine: 0, rel: -1, cut: 100, slide: 0, port: 0, bend: 0, x: 0, y: 0, pressure: 0, timbre: 50, gain: 0 };
const SET_RANGE = {
  pitch: [0, 127], velocity: [1, 127], pan: [-100, 100], fine: [-100, 100], rel: [-1, 5000], cut: [0, 100], slide: [0, 1], port: [0, 2000], bend: [-2400, 2400],
  x: [0, 100], y: [0, 100], pressure: [0, 100], timbre: [0, 100], gain: [-240, 120],
  channel: [-1, 15], bank: [0, 16383], program: [0, 127],
};
const setTail = (tail, key, value) => {
  // channel -1 takes the routing away (the note plays with the channel, bank and program of the block)
  if (key === 'channel' && value < 0) return '';
  const parts = tail.split(':').filter(Boolean);
  while (parts.length < 3) parts.push('0');
  parts[key === 'channel' ? 0 : key === 'bank' ? 1 : 2] = String(value);
  return ':' + parts.join(':');
};
const setCurveExt = (ext, key, text) => {
  const pairs = ext.split(';').filter(Boolean).map((x) => { const eq = x.indexOf('='); return [x.slice(0, eq), x.slice(eq + 1)]; }).filter((x) => x[0] !== key);
  if (text !== 'off') pairs.push([key, text]);
  return pairs.map((x, i) => ({ x, i, at: markOrder(x[0]) })).sort((a, b) => (a.at === b.at ? a.i - b.i : a.at - b.at)).map((y) => `;${y.x[0]}=${y.x[1]}`).join('');
};
const setExt = (ext, key, value) => {
  let pairs = ext.split(';').filter(Boolean).map((x) => { const eq = x.indexOf('='); return [x.slice(0, eq), x.slice(eq + 1)]; }).filter((x) => x[0] !== key);
  if (!(key in EXT_DEFAULT) || EXT_DEFAULT[key] !== value) pairs.push([key, String(value)]);
  // known keys in a fixed order, so that the same settings always give the same text
  pairs = pairs.map((x, i) => ({ x, i, at: markOrder(x[0]) })).sort((a, b) => (a.at === b.at ? a.i - b.i : a.at - b.at)).map((y) => y.x);
  return pairs.map((x) => `;${x[0]}=${x[1]}`).join('');
};

/** Events -> compact text: canonical order, a note that crosses a bar line is written as consecutive pieces that share a tie id. */
export function writeNotes(events, steps = null) {
  if (tooManyPieces(events)) throw new RangeError(PIECES_MESSAGE);
  const ordered = events.map((e, i) => ({ e, i })).sort((a, b) => a.e.at - b.e.at || a.e.pitch - b.e.pitch || a.i - b.i).map((x) => x.e);
  const out = [];
  let tie = 0;
  for (const e of ordered) {
    let start = e.at, left = e.len;
    // a note over a bar line gets a tie id of its own (unless it has one), so that its pieces play as one note
    const tied = left > BAR - (start % BAR) && !hasTie(e) && TIE_BASE + tie <= MAX_TIE ? `;tie=${TIE_BASE + tie++}` : '';
    while (left > 0) {
      const take = Math.min(left, BAR - (start % BAR));
      if (steps) steps.push(e.step ?? '');
      out.push(`${Math.trunc(start / BAR) + 1}:${formatMicro(start % BAR)}:${formatMicro(take)}:${e.pitch}:${e.vel}${e.tail}${e.ext}${tied}`);
      start += take; left -= take;
    }
  }
  return out.join(' ');
}

/**
 * Evaluates an expression. `sources` maps a block name to its notes (compact text, or { events, span }); `tempo` is the song tempo (a number or a decimal string).
 * Returns { notes, span, warnings, errors, value }; on errors `notes` is null. Warnings and errors are { id, message, start, end, suggestion? }.
 */
export function evaluate(text, options = {}) {
  const previous = BAR;
  const beats = Number(options.beatsPerBar);
  BAR = Number.isFinite(beats) && beats > 0 && beats !== 4 ? Math.round(beats * BEAT) : 4 * BEAT;
  try { return evaluateCore(text, options); } finally { BAR = previous; }
}

/** Runs the work with bars of this many micro-beats. */
function withBar(micro, work) {
  const previous = BAR;
  BAR = micro;
  try { return work(); } finally { BAR = previous; }
}

function evaluateCore(text, {
  sources = {}, tempo = 120, limit = MAX_EVENTS, guard = new Set(), master = 0, streams: streamDefinitions = null, helpers = null,
  limits = null, clock = null, osRandom = null, capabilities = null, environment = null, assertions = false, version = CURRENT_AMPLE,
  exactSteps = true,   // NoteSteps: every pass of a repeat has ties of its own (the bars of a song that changes its meter are read by the server)
  helperBars = undefined, cache = new Map(),
} = {}) {
  const parsed = parseExpression(text, { isHelper: (name) => !!helpers?.helper(name) });
  const errors = [...parsed.errors], warnings = [];
  const meter = BAR, beatsPerBar = meter / BEAT;   // a clip that is read has the meter of the song too
  if (!parsed.ast) return { notes: null, span: null, warnings, errors, value: null };
  const bpm = parseDecimal(String(tempo)) || rat(120n);
  const problem = (list, id, message, node, extra = {}) => list.push({ id, message, start: node?.start ?? 0, end: node?.end ?? text.length, ...extra });
  // the notes of the clips that were read, also by the clips this one reads: each is worked out once (null: it has problems)
  const tooLong = (key, node) => {
    if (guard.size < MAX_CHAIN - 1) return false;   // the clip this text belongs to is not in the guard
    problem(errors, 'unknown-reference', `The notes of "${key}" are not read: more than ${MAX_CHAIN} clips read each other in a row`, node);
    return true;
  };
  const broken = (key, node) => { cache.set(key, null); problem(errors, 'unknown-reference', `The notes of "${key}" have problems`, node); return null; };
  const sourceValue = (node) => {
    const key = node.block;
    if (Object.prototype.hasOwnProperty.call(sources, key) && sources[key]?.needsServer) { problem(errors, 'needs-server', `"${key}" is read by the server`, node); return null; }
    if (!Object.prototype.hasOwnProperty.call(sources, key)) { problem(errors, 'unknown-reference', `There is no block "${key}"`, node); return null; }
    if (!cache.has(key)) {
      const src = sources[key];
      if (src && typeof src === 'object' && typeof src.notes === 'string' && isExpression(src.notes)) {
        if (guard.has(key)) { problem(errors, 'reference-cycle', `"${key}" reads itself through its notes`, node); return null; }
        if (tooLong(key, node)) return null;
        guard.add(key);
        const inner = evaluate(src.notes, {
          sources, tempo, limit, guard, master, streams: src.streams || null, helpers, limits, clock, osRandom, capabilities, environment, assertions, version,
          beatsPerBar, helperBars: src.helperBars, exactSteps: src.exactSteps ?? exactSteps, cache,
        });
        guard.delete(key);
        if (inner.errors.length) return broken(key, node);
        cache.set(key, { events: inner.value.events, span: inner.span });
      } else if (typeof src === 'string' && isExpression(src)) {
        if (guard.has(key)) { problem(errors, 'reference-cycle', `"${key}" reads itself through its notes`, node); return null; }
        if (tooLong(key, node)) return null;
        guard.add(key);
        const inner = evaluate(src, {
          sources, tempo, limit, guard, master, helpers, limits, clock, osRandom, capabilities, environment, assertions, version, cache, exactSteps, beatsPerBar,
        });
        guard.delete(key);
        if (inner.errors.length) return broken(key, node);
        cache.set(key, { events: inner.value.events, span: inner.span });
      } else {
        if (typeof src === 'string' && tooLong(key, node)) return null;
        cache.set(key, withBar(meter, () => {
          const events = typeof src === 'string' ? readNotes(src.trim().replace(/^"|"$/g, ''), errors, { start: node.start, end: node.end }) : src.events.map((e) => ({ ...e }));
          return { events, span: typeof src === 'string' || src.span == null ? spanOfEvents(events) : src.span };
        }));
      }
    }
    const v = cache.get(key);
    if (!v) { problem(errors, 'unknown-reference', `The notes of "${key}" have problems`, node); return null; }
    // every note of a reference knows its source note (in memory only: writeNotes never writes it); a note that has one already (the source is a chain) keeps the deeper one
    return { events: v.events.map((e, i) => ({ ...e, origin: e.origin ?? { source: key, index: i, lap: 0 } })), span: v.span };
  };

  const micro = (q, unit, node) => {
    const value = toMicro(q, unit, bpm);
    if (value === null) problem(errors, 'wrong-unit', `Unknown unit "${unit}"`, node);
    return value;
  };
  /** A range value -> [from, to) in micro-beats, or null. `how` is the coordinate system: bars, beats or time. */
  const window = (node, how) => {
    if (node.kind !== 'range') { problem(errors, 'bad-argument', 'A range like 1..5 is expected', node); return null; }
    const coord = (q, end) => {
      let value = q.value;
      if (how === 'bars') {
        if (q.unit && q.unit !== 'bars' && q.unit !== 'bar') { problem(errors, 'wrong-unit', 'Bar positions have no unit', q); return null; }
        if (!isInt(value)) problem(warnings, 'fractional-bar', 'A fractional bar position', q);
        if (end && node.inclusive && isInt(value)) value = rat(value.n + 1n);
        return micro(sub(value, rat(1n)), 'bars', q);
      }
      if (how === 'beats') {
        if (q.unit && q.unit !== 'beats' && q.unit !== 'beat') { problem(errors, 'wrong-unit', 'Beat positions have no unit', q); return null; }
        if (end && node.inclusive && isInt(value)) value = rat(value.n + 1n);
        return micro(sub(value, rat(1n)), 'beats', q);
      }
      if (!q.unit) { problem(errors, 'missing-unit', 'Seconds or milliseconds need a unit (s or ms)', q); return null; }
      return micro(value, q.unit, q);
    };
    const from = coord(node.from, false), to = coord(node.to, true);
    if (from === null || to === null) return null;
    if (to < from) { problem(errors, 'range-reversed', 'The end of the range is before its start', node); return null; }
    return [from, to];
  };
  const rangeArg = (arg) => {
    if (arg?.kind === 'range') return window(arg, 'bars');
    if (arg?.kind === 'call' && SELECT.has(arg.name) && arg.args.length === 1) return window(arg.args[0], arg.name);
    problem(errors, 'bad-argument', 'A range like bars(1..5) is expected', arg);
    return null;
  };
  const notesArg = (arg) => { const v = evalNode(arg); return v; };
  const arity = (node, count) => { if (node.args.length !== count) { problem(errors, 'bad-argument', `${node.name} takes ${count} argument${count === 1 ? '' : 's'}`, node); return false; } return true; };

  /** Positional and named arguments of an operator, by name; null (with a problem) when something is wrong. */
  const argMap = (node, list, required) => {
    const map = {};
    let position = 0;
    for (const a of node.args) {
      let key, value;
      if (a.kind === 'named') {
        if (!list.includes(a.name)) { problem(errors, 'bad-argument', `${node.name} has no argument "${a.name}" (it has: ${list.join(', ')})`, a); return null; }
        key = a.name; value = a.value;
      } else {
        if (position >= list.length) { problem(errors, 'bad-argument', `${node.name} takes at most ${list.length} arguments`, a); return null; }
        key = list[position++]; value = a;
      }
      if (key in map) { problem(errors, 'bad-argument', `"${key}" is given twice`, a); return null; }
      map[key] = value;
    }
    for (let i = 0; i < required; i++) if (!(list[i] in map)) { problem(errors, 'bad-argument', `${node.name} needs "${list[i]}"`, node); return null; }
    return map;
  };
  const whole = (n, what, min, max) => {
    if (n?.kind !== 'quantity' || n.unit || !isInt(n.value) || n.value.n < BigInt(min) || n.value.n > BigInt(max)) { problem(errors, 'bad-argument', `${what} must be a whole number from ${min} to ${max}`, n); return null; }
    return Number(n.value.n);
  };
  const lengthOf = (n) => {
    if (n?.kind !== 'quantity') { problem(errors, 'bad-argument', 'A length like 0.5beat or 20ms is expected', n); return null; }
    if (!n.unit) { problem(errors, 'missing-unit', 'A length needs a unit (bars, beats, s, ms or ticks)', n); return null; }
    return micro(n.value, n.unit, n);
  };
  const euclid = (node) => {
    const m = argMap(node, ['hits', 'steps', 'pitch', 'step', 'velocity', 'rotate'], 2);
    if (!m) return null;
    const hits = whole(m.hits, 'hits', 0, 256), steps = whole(m.steps, 'steps', 1, 256);
    if (hits === null || steps === null) return null;
    if (hits > steps) { problem(errors, 'bad-argument', 'hits cannot be more than steps', node); return null; }
    let pitch = 36, velocity = 100, rotate = 0, stepLen = BEAT;
    if (m.pitch && (pitch = whole(m.pitch, 'pitch', 0, 127)) === null) return null;
    if (m.velocity && (velocity = whole(m.velocity, 'velocity', 1, 127)) === null) return null;
    if (m.rotate && (rotate = whole(m.rotate, 'rotate', -256, 256)) === null) return null;
    if (m.step) { stepLen = lengthOf(m.step); if (stepLen === null) return null; if (stepLen <= 0) { problem(errors, 'bad-argument', 'step must be longer than zero', m.step); return null; } }
    const events = [];
    for (let i = 0; i < steps; i++) {
      const j = (((i + rotate) % steps) + steps) % steps;
      if ((j * hits) % steps < hits) events.push({ at: i * stepLen, len: stepLen, pitch, vel: velocity, tail: '', ext: '' });
    }
    return { events, span: Math.max(1, Math.ceil((steps * stepLen) / BAR)) * BAR };
  };
  // ---- seeds and random values (docs/language/13-randomness.md)
  const masterSeed = BigInt(master);
  const uses = [];
  let streamStates = null;
  const quant = (value, unit, at) => ({ kind: 'quantity', value, unit, start: at.start, end: at.end, text: '' });
  const ratText = (v) => (v.d === 1n ? String(v.n) : `${v.n}/${v.d}`);
  // a chain of forks is walked in a loop: it can be longer than the stack is deep
  const seedText = (n) => {
    const forks = [];
    for (; n.kind === 'method' && n.written === undefined; n = n.target) {
      forks.push(`.${n.name}(${n.args.map((a) => (a.kind === 'string' ? `"${a.value}"` : a.kind === 'quantity' ? ratText(a.value) : '?')).join(', ')})`);
    }
    return (n.written ?? seedStart(n)) + forks.reverse().join('');
  };
  const seedStart = (n) => {
    if (n.kind === 'quantity') return ratText(n.value);
    if (n.kind === 'call') return n.name === 'stable' && n.args.length === 1 && n.args[0].kind === 'string' ? `stable("${n.args[0].value}")` : `${n.name}()`;
    if (n.kind === 'word') return n.text;
    return '?';
  };
  const streams = () => {
    if (streamStates) return streamStates;
    streamStates = new Map();
    for (const [name, definition] of Object.entries(streamDefinitions || {})) {
      const parsedSeed = parseExpression(definition);
      if (!parsedSeed.ast) errors.push({ id: 'stream-error', message: `random-stream ${name}: ${parsedSeed.errors[0]?.message || 'not a seed'}`, start: 0, end: 1 });
      else streamStates.set(name, { name, seedText: definition.trim(), seedNode: parsedSeed.ast, use: null, cursor: 0 });
    }
    return streamStates;
  };
  const tryKey = (node) => {
    const text = seedText(node), labels = [];
    for (; node.kind === 'method' && node.name === 'fork'; node = node.target) {
      if (node.args.length !== 1) { problem(errors, 'seed-error', 'fork(...) takes one label, like .fork("chords") or .fork(3)', node); return null; }
      const a = node.args[0];
      const label = a.kind === 'string' && a.value.length > 0 ? a.value : a.kind === 'quantity' && !a.unit && isInt(a.value) && a.value.n >= 0n ? `#${a.value.n}` : null;
      if (label === null) { problem(errors, 'seed-error', 'A fork label is a name in quotes or a whole number', a); return null; }
      labels.push(label);
    }
    let key = rootKey(node);
    if (key === null) return null;
    for (let i = labels.length - 1; i >= 0; i--) key = forkKey(key, labels[i]);
    return { key, text };
  };
  const rootKey = (node) => {
    switch (node.kind) {
      case 'quantity':
        if (!node.unit && isInt(node.value) && node.value.n >= 0n && node.value.n <= (1n << 64n) - 1n) return explicitKey(node.value.n);
        break;
      case 'call':
        if (node.name === 'stable') {
          if (node.args.length === 1 && node.args[0].kind === 'string' && node.args[0].value.length > 0) return stableKey(masterSeed, node.args[0].value);
          problem(errors, 'seed-error', 'stable(...) takes one name in quotes, like stable("verse")', node);
          return null;
        }
        if (node.name === 'random-seed') { problem(errors, 'unresolved-random-seed', 'randomSeed() is not a number yet: pick one (the fix writes it into the song) so that the result can be reproduced', node); return null; }
        break;
      case 'word':
        if (streams().has(node.text)) { problem(errors, 'stream-error', `"${node.text}" is a random-stream, not a seed: read it with ${node.text}.next()`, node); return null; }
        break;
      default:
    }
    problem(errors, 'seed-error', 'A seed is a whole number, stable("name"), or one of those followed by .fork("label")', node);
    return null;
  };
  const seedArg = (m, node, op) => {
    if (!m.seed) { problem(errors, 'missing-seed', `${op} needs a seed, for example seed=stable("verse") or seed=7: the result must be the same every time`, node); return null; }
    const k = tryKey(m.seed);
    if (!k) return null;
    const use = { operator: op, seed: k.text, key: k.key, draws: 0, start: m.seed.start, end: m.seed.end };
    uses.push(use);
    return use;
  };
  const draw = (use, purpose, address) => { use.draws++; return drawBits(use.key, purpose, address); };
  const addresses = (events) => {
    const result = new Array(events.length), seen = new Map();
    events.map((e, i) => i).sort((a, b) => events[a].at - events[b].at || events[a].pitch - events[b].pitch || a - b).forEach((i) => {
      const k = `${events[i].at}:${events[i].pitch}`, dup = seen.get(k) || 0;
      seen.set(k, dup + 1);
      result[i] = `n:${events[i].at}:${events[i].pitch}:${dup}`;
    });
    return result;
  };
  const inRange = (range, bits, at) => {
    if (!range) return quant(rat(unitNumerator(bits), UNIT_DENOMINATOR), null, at);
    if (range.kind !== 'range') { problem(errors, 'bad-argument', 'A range like 0..100 is expected', range); return null; }
    if (!range.from.unit !== !range.to.unit) { problem(errors, 'missing-unit', 'Both ends of the range need the same kind of unit', range); return null; }
    if (range.from.unit) {
      const lo = micro(range.from.value, range.from.unit, range.from), hi = micro(range.to.value, range.to.unit, range.to);
      if (lo === null || hi === null) return null;
      const top = hi + (range.inclusive ? 1 : 0);
      if (top <= lo) { problem(errors, 'range-reversed', 'The end of the range is not after its start', range); return null; }
      return quant(rat(BigInt(lo + Number(below(bits, top - lo)))), 'ticks', at);
    }
    if (isInt(range.from.value) && isInt(range.to.value)) {
      const lo = range.from.value.n, top = range.to.value.n + (range.inclusive ? 1n : 0n);
      if (top <= lo) { problem(errors, 'range-reversed', 'The end of the range is not after its start', range); return null; }
      return quant(rat(lo + below(bits, top - lo)), null, at);
    }
    const low = range.from.value, high = range.to.value;
    if (high.n * low.d <= low.n * high.d) { problem(errors, 'range-reversed', 'The end of the range is not after its start', range); return null; }
    return quant(add(low, mul(sub(high, low), rat(unitNumerator(bits), UNIT_DENOMINATOR))), null, at);
  };
  const valueCall = (c) => {
    const positional = [], named = {};
    for (const a of c.args) {
      if (a.kind === 'named') {
        if (!['seed', 'round'].includes(a.name) || a.name in named) { problem(errors, 'bad-argument', `${c.name} takes seed= and round= as named arguments, each once`, a); return null; }
        named[a.name] = a.value;
      } else positional.push(a);
    }
    const use = seedArg(named, c, c.name);
    if (!use) return null;
    let round = 0;
    if (named.round && (round = whole(named.round, 'round', 0, 9007199254740991)) === null) return null;
    const address = String(round);
    if (c.name === 'random') {
      if (positional.length !== 1) { problem(errors, 'bad-argument', 'random takes one range, like random(0..100, seed=...)', c); return null; }
      return inRange(positional[0], draw(use, 'random', address), c);
    }
    if (c.name === 'choose') {
      if (positional.length < 1) { problem(errors, 'bad-argument', 'choose needs the values to choose from', c); return null; }
      return positional[Number(below(draw(use, 'choose', address), positional.length))];
    }
    const p = positional[0];
    if (positional.length !== 1 || p.kind !== 'quantity' || p.unit || p.value.n < 0n || p.value.n > p.value.d) { problem(errors, 'bad-argument', 'chance takes a probability from 0 to 1, like chance(0.25, seed=...)', c); return null; }
    use.draws++;
    const hit = chanceHit(use.key, 'chance', address, p.value.n, p.value.d);
    return quant(rat(hit ? 1n : 0n), null, c);
  };
  const streamNext = (w, m) => {
    const state = streams().get(w.text);
    if (!state) { problem(errors, 'stream-error', `There is no random-stream "${w.text}": declare it in the clip with  random-stream ${w.text} stable("name")`, m); return null; }
    if (m.args.length > 1) { problem(errors, 'bad-argument', 'next() takes no argument, or one range', m); return null; }
    if (!state.use) {
      const before = errors.length, k = tryKey(state.seedNode);
      for (let i = before; i < errors.length; i++) errors[i] = { ...errors[i], start: m.start, end: m.end, message: `random-stream ${w.text}: ${errors[i].message}` };
      if (!k) return null;
      state.use = { operator: `stream:${w.text}`, seed: k.text, key: k.key, draws: 0, start: m.start, end: m.end };
      uses.push(state.use);
    }
    const bits = draw(state.use, 'random', String(state.cursor));
    state.cursor++;
    return inRange(m.args.length === 1 ? m.args[0] : null, bits, m);
  };
  const scalar = (a) => {
    if (a.kind === 'named') { if (a.name === 'seed') return a; const v = scalar(a.value); return v ? { ...a, value: v } : null; }
    if (a.kind === 'call' && ['random', 'choose', 'chance'].includes(a.name)) return valueCall(a);
    if (a.kind === 'method' && a.name === 'next') {
      if (a.target.kind === 'word') return streamNext(a.target, a);
      problem(errors, 'stream-error', 'next() belongs to a random-stream: declare one in the clip (random-stream name <seed>) and call name.next(); a plain seed has no cursor', a);
      return null;
    }
    return a;
  };
  const resolveArgs = (node) => {
    const args = [];
    for (const a of node.args) { const r = scalar(a); if (!r) return null; args.push(r); }
    return { ...node, args };
  };
  const intRange = (n, what, min, max) => {
    if (n?.kind !== 'range' || n.from.unit || n.to.unit || !isInt(n.from.value) || !isInt(n.to.value)) { problem(errors, 'bad-argument', `${what} takes a range of whole numbers, like ${what}=48..72 (or 48..=72 to include 72)`, n); return null; }
    const lo = Number(n.from.value.n), top = Number(n.to.value.n) + (n.inclusive ? 1 : 0);
    if (top <= lo) { problem(errors, 'range-reversed', 'The end of the range is not after its start', n); return null; }
    if (lo < min || top - 1 > max) { problem(errors, 'bad-argument', `${what} must stay between ${min} and ${max}`, n); return null; }
    return { lo, top };
  };
  const wordOf = (n) => (n?.kind === 'word' ? n.text : n?.kind === 'string' ? n.value : null);
  const scaleArgs = (m) => {
    const rootText = wordOf(m.root), scaleText = wordOf(m.scale);
    const root = rootText === null ? null : tryRoot(rootText);
    if (root === null) { problem(errors, 'bad-argument', 'A root is a note name like C, Eb or "F#"', m.root); return null; }
    const degrees = scaleText === null ? undefined : SCALES[scaleText.toLowerCase()];
    if (!degrees) { problem(errors, 'bad-argument', `Unknown scale. Scales: ${Object.keys(SCALES).join(', ')}`, m.scale); return null; }
    return { root, degrees };
  };
  const degreePitch = (root, degrees, octave, index) => {
    const len = degrees.length, shift = Math.floor(index / len), within = ((index % len) + len) % len;
    return 12 * (octave + 1) + root + degrees[within] + 12 * shift;
  };
  const spanFor = (count, stepLen) => Math.max(1, Math.ceil((count * stepLen) / BAR)) * BAR;
  const randomize = (value, node) => {
    const m = argMap(node, ['velocity', 'pitch', 'seed'], 0);
    if (!m) return null;
    if (!m.velocity && !m.pitch) { problem(errors, 'bad-argument', 'randomize needs velocity=lo..hi and/or pitch=lo..hi (pitch in semitones around the note)', node); return null; }
    let v = null, p = null;
    if (m.velocity && !(v = intRange(m.velocity, 'velocity', 1, 127))) return null;
    if (m.pitch && !(p = intRange(m.pitch, 'pitch', -48, 48))) return null;
    const use = seedArg(m, node, 'randomize');
    if (!use) return null;
    const address = addresses(value.events);
    return { events: value.events.map((e, i) => {
      let r = e;
      if (v) r = { ...r, vel: v.lo + Number(below(draw(use, 'randomize.velocity', address[i]), v.top - v.lo)) };
      if (p) r = { ...r, pitch: Math.max(0, Math.min(127, r.pitch + p.lo + Number(below(draw(use, 'randomize.pitch', address[i]), p.top - p.lo)))) };
      return r;
    }), span: value.span };
  };
  /** chance(p, seed=, per=note|step|chord): keeps every note (or step, or chord) with probability p; the decision is chanceHit (twin of NoteRandom.ChanceHit). */
  const chance = (value, node) => {
    const m = argMap(node, ['p', 'seed', 'per'], 1);
    if (!m) return null;
    const p = m.p;
    if (p.kind !== 'quantity' || p.unit || p.value.n < 0n || p.value.n > p.value.d) {
      problem(errors, 'bad-argument', 'chance takes the chance to keep a note, from 0 to 1, like chance(0.8, seed=...)', p);
      return null;
    }
    let per = 'note';
    if (m.per) {
      if (m.per.kind === 'word' && ['note', 'step', 'chord'].includes(m.per.text)) per = m.per.text;
      else { problem(errors, 'bad-argument', 'per is note, step or chord', m.per); return null; }
    }
    const use = seedArg(m, node, 'chance');
    if (!use) return null;
    const address = addresses(value.events), decided = new Map(), chordStart = new Map();
    for (const e of value.events) chordStart.set(groupKey(e), Math.min(chordStart.get(groupKey(e)) ?? Infinity, e.at));
    return { events: value.events.filter((e, i) => {
      const where = per === 'step' ? `step:${Math.floor(e.at / (BEAT / 4))}` : per === 'chord' ? `chord:${chordStart.get(groupKey(e))}` : address[i];
      if (!decided.has(where)) { use.draws++; decided.set(where, chanceHit(use.key, 'chance.note', where, p.value.n, p.value.d)); }
      return decided.get(where);
    }).map((e) => ({ ...e, step: 'chance kept' })), span: value.span };
  };
  /** ratchet(n, where=, velocity=): splits the picked notes into n even repeats (see ratchetNote). */
  const ratchet = (value, node) => {
    const m = argMap(node, ['n', 'where', 'velocity'], 1);
    if (!m) return null;
    const n = whole(m.n, 'n', 1, MAX_RATCHET);
    if (n === null) return null;
    let step = 0;
    if (m.velocity) {
      const v = m.velocity;
      if (v.kind !== 'quantity' || v.unit || !isInt(v.value) || v.value.n < -126n || v.value.n > 126n) {
        problem(errors, 'bad-argument', 'velocity must be a whole number from -126 to 126', v);
        return null;
      }
      step = Number(v.value.n);
    }
    let pattern = null;
    if (m.where) {
      pattern = wordOf(m.where);
      if (pattern === null || pattern.length === 0 || pattern.length > 64 || /[^xX.-]/.test(pattern)) {
        problem(errors, 'bad-argument', 'where is a pattern of x (ratchet this note) and . (leave it), like where="x." for every second note', m.where);
        return null;
      }
    }
    const picked = value.events.filter((e, i) => ratchetPicks(pattern, i)).length;
    if (value.events.length + picked * (n - 1) > limit) {
      problem(errors, 'cap-events', `ratchet(${n}) would make more than ${limit} notes`, node);
      return null;
    }
    const events = value.events;
    const order = events.map((e, i) => i).sort((a, b) => events[a].at - events[b].at || events[a].pitch - events[b].pitch || a - b);
    const rank = new Array(order.length);
    order.forEach((index, r) => { rank[index] = r; });
    const out = [];
    const ids = chordIds(events);
    events.forEach((e, i) => {
      if (!ratchetPicks(pattern, rank[i])) { out.push(e); return; }
      const pieces = ratchetNote(e, n, step), chord = chordOf(e);
      out.push(...pieces.map((p, k) => (chord > 0 && pieces.length > 1 ? { ...p, ext: withMark(p.ext, 'chord', copyChordId(ids, chord, k + 1)) } : p)));
    });
    return grown({ events: out, span: value.span });
  };
  /** unique(): notes with the same start, pitch and length become one, the loudest (see uniqueNotes). */
  const unique = (value, node) => {
    if (!arity(node, 0)) return null;
    return { events: uniqueNotes(value.events), span: value.span };
  };
  // ties=join|restrike of strum and humanize (twin of TiesArg): without the word ample 2 joins and an older song restrikes, as before
  const tiesArg = (m) => {
    if (!m.ties) return version >= 2;
    if (m.ties.kind === 'word' && ['join', 'restrike'].includes(m.ties.text)) return m.ties.text === 'join';
    problem(errors, 'bad-argument', 'ties is join (a tied piece stays with its note) or restrike (it is moved like any other note)', m.ties);
    return null;
  };
  /** strum(spread, direction=down|up|alternate, seed=, ties=join|restrike): staggers the notes of every chord (see strumDelays). */
  const strum = (value, node) => {
    const m = argMap(node, ['spread', 'direction', 'seed', 'ties'], 1);
    if (!m) return null;
    const keep = tiesArg(m);
    if (keep === null) return null;
    const spread = lengthOf(m.spread);
    if (spread === null) return null;
    if (spread < 0 || spread > 4 * BEAT) { problem(errors, 'bad-argument', 'The spread must be from 0 to 4 beats', m.spread); return null; }
    let direction = 'down';
    if (m.direction) {
      if (m.direction.kind === 'word' && ['down', 'up', 'alternate'].includes(m.direction.text)) direction = m.direction.text;
      else { problem(errors, 'bad-argument', 'direction is down (lowest note first), up (highest first) or alternate', m.direction); return null; }
    }
    let use = null;
    if (m.seed) { use = seedArg(m, node, 'strum'); if (!use) return null; }
    const events = value.events.map((e) => ({ ...e }));
    const chords = new Map(), pieces = keep ? tiedPieces(events) : new Set();   // ties join: a tied piece is no new chord, it stays with its note
    // the piece that goes on from each note: a tied chain is one note, the attack moves into the piece the delay lands in and keeps its end
    const pieceAt = new Map(), dropped = new Set();
    for (const i of pieces) { const k = `${tieOf(events[i])}|${events[i].pitch}|${events[i].at}`; if (!pieceAt.has(k)) pieceAt.set(k, i); }
    const nextOf = (i) => (pieces.size ? pieceAt.get(`${tieOf(events[i])}|${events[i].pitch}|${events[i].at + events[i].len}`) : undefined);
    events.forEach((e, i) => { if (pieces.has(i)) return; if (!chords.has(groupKey(e))) chords.set(groupKey(e), []); chords.get(groupKey(e)).push(i); });
    const firstAt = (members) => Math.min(...members.map((i) => events[i].at));
    let chordIndex = 0;
    for (const members of [...chords.values()].sort((a, b) => firstAt(a) - firstAt(b))) {
      const at = firstAt(members), ranked = members.sort((a, b) => events[a].pitch - events[b].pitch || a - b);
      const lowFirst = direction === 'down' || (direction === 'alternate' && chordIndex % 2 === 0);
      if (use) use.draws += Math.max(0, ranked.length - 1);
      const delays = strumDelays(ranked.length, spread, lowFirst, use ? use.key : null, `c:${at}`);
      ranked.forEach((first, r) => {
        let index = first, delay = delays[r];
        for (let piece = nextOf(index); piece !== undefined && delay > 0 && delay >= events[index].len; piece = nextOf(index)) {
          delay -= events[index].len;
          dropped.add(index);
          index = piece;
        }
        const e = events[index];
        events[index] = { ...e, at: e.at + delay, len: Math.max(1, e.len - delay), step: delays[r] > 0 ? `strum +${delays[r]}µb` : e.step };
      });
      if (ranked.length > 1) chordIndex++;
    }
    return grown({ events: dropped.size ? events.filter((_, i) => !dropped.has(i)) : events, span: value.span });
  };
  /** swing(amount, grid): a note on an odd step of the grid comes later by the amount (twin of SwingStep in NotePipeline.cs; the rule is swingOffset). */
  const swing = (value, node) => {
    const m = argMap(node, ['amount', 'grid'], 1);
    if (!m) return null;
    const a = m.amount;
    if (a?.kind !== 'quantity' || a.unit || a.value.n < 0n || a.value.n * 10n > a.value.d * 6n) {
      problem(errors, 'bad-argument', 'swing takes an amount from 0 to 60%, like swing(30%, 1/16)', a);
      return null;
    }
    let stepNum = BigInt(BEAT / 4), stepDen = 1n;   // the step as a fraction of micro-beats: a 1/12 note is 4,000,000/12
    if (m.grid) {
      const g = m.grid;
      if (g.kind === 'quantity' && !g.unit && g.value.n > 0n) {
        const note = noteValue(g.value.n, g.value.d);
        if (!note) { problem(errors, 'bad-argument', 'The grid is a note value like 1/16 or 1/12', g); return null; }
        stepNum = 4n * BigInt(BEAT) * note[0];
        stepDen = note[1];
      } else { const grid = lengthOf(g); if (grid === null) return null; stepNum = BigInt(grid); }
      if (stepNum <= 0n) { problem(errors, 'bad-argument', 'The grid must be longer than zero', g); return null; }
    }
    const hundredths = Number((a.value.n * 10000n) / a.value.d);
    const events = value.events.map((e) => ({ ...e, at: e.at + noteSwing(e.at, stepNum, stepDen, hundredths) }));
    return { events, span: value.span };
  };
  /** echo(time, count, decay=, transpose=): adds count repeats after every note (see echoNotes). */
  const echo = (value, node) => {
    const m = argMap(node, ['time', 'count', 'decay', 'transpose', 'key', 'mode'], 2);
    if (!m) return null;
    const time = lengthOf(m.time);
    if (time === null) return null;
    if (time <= 0) { problem(errors, 'bad-argument', 'The time must be longer than zero', m.time); return null; }
    const count = whole(m.count, 'count', 1, MAX_ECHO_COUNT);
    if (count === null) return null;
    let decayNum = 3n, decayDen = 5n;
    if (m.decay) {
      const d = m.decay;
      if (d.kind !== 'quantity' || d.unit || d.value.n < 0n || d.value.n > d.value.d) {
        problem(errors, 'bad-argument', 'decay is the part of the velocity that is kept per repeat, from 0 to 1 (or 0% to 100%), like decay=60%', d);
        return null;
      }
      decayNum = d.value.n;
      decayDen = d.value.d;
    }
    let step = 0, scale = null;
    const t = m.transpose, inSteps = t?.kind === 'quantity' && (t.unit === 'step' || t.unit === 'steps');
    if (inSteps) {
      if (!isInt(t.value) || t.value.n < -48n || t.value.n > 48n) { problem(errors, 'bad-argument', 'transpose must be a whole number of steps from -48 to 48', t); return null; }
      step = Number(t.value.n);
      if (!m.key || !m.mode) { problem(errors, 'bad-argument', 'transpose in steps needs the scale: key=C, mode=major', node); return null; }
      scale = scaleArgs({ root: m.key, scale: m.mode });
      if (!scale) return null;
    } else {
      if (m.key || m.mode) { problem(errors, 'bad-argument', 'key and mode go with a transpose in steps, like transpose=1step', node); return null; }
      if (t) {
        if (t.kind !== 'quantity' || t.unit || !isInt(t.value) || t.value.n < -48n || t.value.n > 48n) {
          problem(errors, 'bad-argument', 'transpose must be a whole number from -48 to 48', t);
          return null;
        }
        step = Number(t.value.n);
      }
    }
    if (value.events.length * (count + 1) > limit) { problem(errors, 'cap-events', `echo(${count}) would make more than ${limit} notes`, node); return null; }
    const events = [];
    const ids = chordIds(value.events);
    for (const e of value.events) {
      const chord = chordOf(e);
      events.push(e, ...echoNotes(e, time, count, decayNum, decayDen, step, scale).map((r, k) => (chord > 0 ? { ...r, ext: withMark(r.ext, 'chord', copyChordId(ids, chord, k + 1)) } : r)));
    }
    return grown({ events, span: value.span });
  };
  const thin = (value, node) => {
    const m = argMap(node, ['p', 'seed', 'per'], 1);
    if (!m) return null;
    const p = m.p;
    if (p.kind !== 'quantity' || p.unit || p.value.n < 0n || p.value.n > p.value.d) { problem(errors, 'bad-argument', 'thin takes the chance to drop a note, from 0 to 1, like thin(0.25, seed=...)', p); return null; }
    let per = 'note';
    if (m.per) { if (m.per.kind === 'word' && ['note', 'bar'].includes(m.per.text)) per = m.per.text; else { problem(errors, 'bad-argument', 'per is note or bar', m.per); return null; } }
    const use = seedArg(m, node, 'thin');
    if (!use) return null;
    const address = addresses(value.events);
    return { events: value.events.filter((e, i) => !(use.draws++, chanceHit(use.key, 'thin', per === 'bar' ? `bar:${Math.floor(e.at / BAR)}` : address[i], p.value.n, p.value.d))), span: value.span };
  };
  /** set(pitch="38 50 45", velocity=100, pan=...): puts a value, or a cycle of values, on every note in the order of the notes (start, then pitch). */
  const setValues = (key, n) => {
    const [min, max] = SET_RANGE[key];
    let tokens;
    if (n?.kind === 'quantity' && !n.unit && isInt(n.value)) tokens = [String(n.value.n)];
    else if (wordOf(n) !== null) tokens = wordOf(n).split(/[\s,]+/).filter(Boolean);
    else { problem(errors, 'bad-argument', `${key} takes a whole number or a quoted list of them, like ${key}="1 2 3"`, n); return null; }
    if (tokens.length === 0 || tokens.length > 4096) { problem(errors, 'bad-argument', `${key} needs between 1 and 4096 values`, n); return null; }
    const found = [];
    for (const token of tokens) {
      let v = null;
      const name = key === 'pitch' ? /^([A-Ga-g][#b]?)(-?\d)$/.exec(token) : null;
      if (name) {
        const root = tryRoot(name[1][0].toUpperCase() + name[1].slice(1));
        if (root !== null) v = 12 * (Number(name[2]) + 1) + root;
      }
      if (v === null) {
        if (!/^[+-]?\d+$/.test(token)) { problem(errors, 'bad-argument', `"${token}" is not a value of ${key}${key === 'pitch' ? ' (a number or a note name like C4 or F#3)' : ''}`, n); return null; }
        v = Number(token);
      }
      if (v < min || v > max) { problem(errors, 'bad-argument', `${key} must be from ${min} to ${max} (found ${v})`, n); return null; }
      found.push(v);
    }
    return found;
  };
  const setFields = (value, node) => {
    const names = ['pitch', 'velocity', 'pan', 'fine', 'rel', 'cut', 'slide', 'port', 'bend', 'x', 'y', 'pressure', 'timbre', 'gain', 'channel', 'bank', 'program', ...CURVE_LANES.map((l) => l.key)];
    const m = argMap(node, names, 0);
    if (!m) return null;
    if (Object.keys(m).length === 0) { problem(errors, 'bad-argument', `set needs at least one of: ${names.join(', ')}`, node); return null; }
    const lists = [], curves = [];
    for (const key of names.filter((k) => k in m)) {
      if (isCurveKey(key)) {
        const lane = CURVE_LANES.find((l) => l.key === key), text = wordOf(m[key]);
        if (text === null || text === undefined || (text !== 'off' && !parseCurve(text, lane.min, lane.max))) {
          problem(errors, 'bad-argument', `${key} takes a curve like "auto(0:0,1:100)" (positions in beats from the note start, values ${lane.min} to ${lane.max}) or "off"`, m[key]);
          return null;
        }
        curves.push([key, text]);
        continue;
      }
      const values = setValues(key, m[key]);
      if (!values) return null;
      lists.push([key, values]);
    }
    const order = value.events.map((e, i) => i).sort((a, b) => value.events[a].at - value.events[b].at || value.events[a].pitch - value.events[b].pitch || a - b);
    const result = value.events.map((e) => ({ ...e }));
    order.forEach((index, rank) => {
      let e = value.events[index];
      for (const [key, values] of lists) {
        const v = values[rank % values.length];
        e = key === 'pitch' ? { ...e, pitch: v } : key === 'velocity' ? { ...e, vel: v } : key === 'channel' || key === 'bank' || key === 'program' ? { ...e, tail: setTail(e.tail, key, v) } : { ...e, ext: setExt(e.ext, key, v) };
      }
      for (const [key, text] of curves) e = { ...e, ext: setCurveExt(e.ext, key, text) };
      result[index] = e;
    });
    return { events: result, span: value.span };
  };
  const scramble = (value, node) => {
    const m = argMap(node, ['seed'], 0);
    const use = m && seedArg(m, node, 'scramble');
    if (!use) return null;
    const address = addresses(value.events);
    const canonical = value.events.map((e, i) => i).sort((a, b) => value.events[a].at - value.events[b].at || value.events[a].pitch - value.events[b].pitch || a - b);
    const keys = canonical.map((i) => draw(use, 'scramble', address[i]));
    const order = canonical.map((x, j) => j).sort((a, b) => (keys[a] < keys[b] ? -1 : keys[a] > keys[b] ? 1 : a - b));
    const result = value.events.map((e) => ({ ...e }));
    canonical.forEach((target, j) => { result[target] = { ...value.events[target], pitch: value.events[canonical[order[j]]].pitch }; });
    return { events: result, span: value.span };
  };
  const snapKeepAvoid = (value, node) => {
    const m = argMap(node, node.name === 'snap' ? ['root', 'scale', 'collide'] : ['root', 'scale'], 2);
    const found = m && scaleArgs(m);
    if (!found) return null;
    const collide = collideArg(m);
    if (collide === null) return null;
    const { root, degrees } = found, inScale = (pitch) => degrees.includes((((pitch - root) % 12) + 12) % 12);
    if (node.name === 'keep') return { events: value.events.filter((e) => inScale(e.pitch)), span: value.span };
    if (node.name === 'avoid') return { events: value.events.filter((e) => !inScale(e.pitch)), span: value.span };
    const snapped = value.events.map((e) => {
      const to = Math.max(0, Math.min(127, e.pitch + snapDelta(e.pitch, root, degrees, 'nearest')));
      return { ...e, pitch: to, step: to === e.pitch ? e.step : `snap ${signed(to - e.pitch)}` };
    });
    return { events: resolveCollisions(value.events, snapped, root, degrees, collide), span: value.span };
  };
  /** The collide= argument of snap and scale: keep, drop or next; null (with a problem) otherwise. */
  const collideArg = (m) => {
    if (!m.collide) return 'keep';
    if (m.collide.kind === 'word' && ['keep', 'drop', 'next'].includes(m.collide.text)) return m.collide.text;
    problem(errors, 'bad-argument', 'collide is keep (as it is), drop (keep the loudest) or next (move to the next free tone up)', m.collide);
    return null;
  };
  /** scale(root, mode, snap=nearest|up|down) as a step: puts every note on a tone of the scale; a note pushed out of 0..127 moves an octave back, so it stays on the scale. */
  const scaleStep = (value, node) => {
    const m = argMap(node, ['root', 'scale', 'snap', 'collide'], 2);
    const found = m && scaleArgs(m);
    if (!found) return null;
    const collide = collideArg(m);
    if (collide === null) return null;
    let direction = 'nearest';
    if (m.snap) {
      if (m.snap.kind === 'word' && ['nearest', 'up', 'down'].includes(m.snap.text)) direction = m.snap.text;
      else { problem(errors, 'bad-argument', 'snap is nearest, up or down', m.snap); return null; }
    }
    const place = (pitch) => {
      let p = pitch + snapDelta(pitch, found.root, found.degrees, direction);
      while (p > 127) p -= 12;
      while (p < 0) p += 12;
      return p;
    };
    const placed = value.events.map((e) => ({ ...e, pitch: place(e.pitch), step: place(e.pitch) === e.pitch ? e.step : `scale ${signed(place(e.pitch) - e.pitch)}` }));
    return { events: resolveCollisions(value.events, placed, found.root, found.degrees, collide), span: value.span };
  };
  const clampFold = (value, node) => {
    if (!arity(node, 1)) return null;
    const r = intRange(node.args[0], 'range', 0, 127);
    if (!r) return null;
    const lo = r.lo, hi = r.top - 1;
    if (node.name === 'clamp') return { events: value.events.map((e) => ({ ...e, pitch: Math.max(lo, Math.min(hi, e.pitch)) })), span: value.span };
    if (hi - lo < 11) { problem(errors, 'bad-argument', 'fold needs a range of at least one octave (12 semitones), like fold(48..=71)', node.args[0]); return null; }
    return { events: value.events.map((e) => { let p = e.pitch; while (p > hi) p -= 12; while (p < lo) p += 12; return { ...e, pitch: p }; }), span: value.span };
  };
  const chords = (g) => {
    const symbols = [], named = {};
    for (const a of g.args) {
      if (a.kind === 'named') {
        if (!['length', 'octave', 'velocity'].includes(a.name) || a.name in named) { problem(errors, 'bad-argument', 'chords takes length=, octave= and velocity=, each once', a); return null; }
        named[a.name] = a.value;
      } else {
        const w = wordOf(a);
        if (w === null) {
          // after the chord symbols, the next values are length, octave and velocity in that order (the ones not given by name)
          const slot = ['length', 'octave', 'velocity'].find((n) => !(n in named));
          if (symbols.length === 0 || slot === undefined) { problem(errors, 'bad-argument', 'chords takes the chord symbols first, like chords("Am F C G"), then length, octave and velocity (by name or in that order)', a); return null; }
          named[slot] = a;
          continue;
        }
        symbols.push(...w.split(/\s+/).filter(Boolean));
      }
    }
    if (symbols.length < 1 || symbols.length > 256) { problem(errors, 'bad-argument', 'chords needs between 1 and 256 chord symbols', g); return null; }
    let length = BAR, octave = 4, velocity = 90;
    if (named.length) { length = lengthOf(named.length); if (length === null) return null; if (length <= 0) { problem(errors, 'bad-argument', 'length must be longer than zero', named.length); return null; } }
    if (named.octave && (octave = whole(named.octave, 'octave', 0, 8)) === null) return null;
    if (named.velocity && (velocity = whole(named.velocity, 'velocity', 1, 127)) === null) return null;
    const events = [];
    for (let i = 0; i < symbols.length; i++) {
      const chord = chordTones(symbols[i], 12 * (octave + 1));
      if (!chord) { problem(errors, 'bad-argument', `"${symbols[i]}" is not a chord symbol (examples: C, Am, F#m7, Bbmaj7, Gsus4, E7, C/E)`, g); return null; }
      if (chord.badBass) { problem(errors, 'bad-argument', `"${symbols[i]}" has a bass note after the slash that is not a note name (examples: C/E, Am/C, D/F#)`, g); return null; }
      for (const tone of chord.tones) {
        const pitch = Math.max(0, Math.min(127, tone));
        events.push({ at: i * length, len: length, pitch, vel: velocity, tail: '', ext: `;chord=${i + 1}` });
      }
    }
    return { events, span: spanFor(symbols.length, length) };
  };
  const scaleRun = (g) => {
    const m = argMap(g, ['root', 'scale', 'steps', 'step', 'octave', 'velocity'], 2);
    const found = m && scaleArgs(m);
    if (!found) return null;
    let steps = 8, stepLen = BEAT / 2, octave = 4, velocity = 100;
    if (m.steps && (steps = whole(m.steps, 'steps', 1, 256)) === null) return null;
    if (m.step) { stepLen = lengthOf(m.step); if (stepLen === null) return null; if (stepLen <= 0) { problem(errors, 'bad-argument', 'step must be longer than zero', m.step); return null; } }
    if (m.octave && (octave = whole(m.octave, 'octave', 0, 8)) === null) return null;
    if (m.velocity && (velocity = whole(m.velocity, 'velocity', 1, 127)) === null) return null;
    const events = [];
    for (let i = 0; i < steps; i++) events.push({ at: i * stepLen, len: stepLen, pitch: Math.max(0, Math.min(127, degreePitch(found.root, found.degrees, octave, i))), vel: velocity, tail: '', ext: '' });
    return { events, span: spanFor(steps, stepLen) };
  };
  const walk = (g) => {
    const m = argMap(g, ['root', 'scale', 'steps', 'step', 'octave', 'range', 'velocity', 'seed'], 2);
    const found = m && scaleArgs(m);
    if (!found) return null;
    let steps = 16, stepLen = BEAT / 2, octave = 4, range = 2, velocity = 100;
    if (m.steps && (steps = whole(m.steps, 'steps', 1, 256)) === null) return null;
    if (m.step) { stepLen = lengthOf(m.step); if (stepLen === null) return null; if (stepLen <= 0) { problem(errors, 'bad-argument', 'step must be longer than zero', m.step); return null; } }
    if (m.octave && (octave = whole(m.octave, 'octave', 0, 8)) === null) return null;
    if (m.range && (range = whole(m.range, 'range', 1, 7)) === null) return null;
    if (m.velocity && (velocity = whole(m.velocity, 'velocity', 1, 127)) === null) return null;
    const use = seedArg(m, g, 'walk');
    if (!use) return null;
    const events = [], len = found.degrees.length;
    let index = 0;
    for (let i = 0; i < steps; i++) {
      if (i > 0) index = Math.max(-len, Math.min(2 * len, index + Number(below(draw(use, 'walk', String(i)), 2 * range + 1)) - range));
      events.push({ at: i * stepLen, len: stepLen, pitch: Math.max(0, Math.min(127, degreePitch(found.root, found.degrees, octave, index))), vel: velocity, tail: '', ext: '' });
    }
    return { events, span: spanFor(steps, stepLen) };
  };
  const generate = (node) => {
    const g = resolveArgs(node);
    if (!g) return null;
    if (g.name === 'euclid') return euclid(g);
    if (g.name === 'chords') return chords(g);
    if (g.name === 'scale') return scaleRun(g);
    return walk(g);
  };
  const humanize = (value, node) => {
    const m = argMap(node, ['timing', 'velocity', 'seed', 'ties'], 0);
    if (!m) return null;
    const keep = tiesArg(m);
    if (keep === null) return null;
    let timing = 0, velocity = 0;
    if (m.timing) { timing = lengthOf(m.timing); if (timing === null || timing < 0) return null; }
    if (m.velocity && (velocity = whole(m.velocity, 'velocity', 0, 127)) === null) return null;
    const use = seedArg(m, node, 'humanize');
    if (!use) return null;
    const address = addresses(value.events);
    // ample 2: a tied piece stays (tiedPieces) and the piece before it keeps its end, so the note is held; the draws stay the same
    const pieces = keep ? tiedPieces(value.events) : new Set();
    const continued = new Set([...pieces].map((i) => `${tieOf(value.events[i])}|${value.events[i].pitch}|${value.events[i].at}`));
    return grown({ events: value.events.map((e, i) => {
      const dt = timing > 0 ? Number(below(draw(use, 'humanize.timing', address[i]), 2 * timing + 1)) - timing : 0;
      const dv = velocity > 0 ? Number(below(draw(use, 'humanize.velocity', address[i]), 2 * velocity + 1)) - velocity : 0;
      if (pieces.has(i)) return e;
      const at = Math.max(0, e.at + dt);
      const head = continued.size > 0 && tieOf(e) !== undefined && continued.has(`${tieOf(e)}|${e.pitch}|${e.at + e.len}`);
      return { ...e, at, len: head ? Math.max(1, e.len - (at - e.at)) : e.len, vel: Math.max(1, Math.min(127, e.vel + dv)) };
    }), span: value.span });
  };
  const finish = () => {
    streams();   // streams that were declared but never read are noted too
    const seen = new Set();
    for (const u of uses.filter((x) => ['humanize', 'randomize', 'thin', 'scramble'].includes(x.operator))) {
      const id = `${u.operator}:${u.key}`;
      if (seen.has(id)) warnings.push({ id: 'same-seed', message: `${u.operator} uses the same seed as an earlier ${u.operator} in this clip, so their random results are identical`, start: u.start, end: u.end });
      seen.add(id);
    }
    for (const s of (streamStates ? [...streamStates.values()] : []).filter((x) => errors.length === 0 && x.cursor === 0 && !x.use)) warnings.push({ id: 'unused-stream', message: `The random-stream "${s.name}" is declared but never used`, start: 0, end: 1 });
  };
  const provenance = () => ({
    seeds: uses.map((u) => ({ operator: u.operator, seed: u.seed, key: hex(u.key), draws: u.draws })),
    streams: (streamStates ? [...streamStates.values()] : []).map((s) => ({ name: s.name, seed: s.seedText, key: s.use ? hex(s.use.key) : '', consumed: s.cursor })),
  });
  const step = (value, node) => {
    const name = node.name;
    if (!names.includes(name)) { problem(errors, 'unknown-operator', `Unknown operator "${name}"`, { start: node.start, end: node.nameEnd }, { suggestion: nearest(name, names) }); return null; }
    const resolved = resolveArgs(node);
    if (!resolved) return null;
    node = resolved;
    if (SELECT.has(name)) {
      if (!arity(node, 1)) return null;
      const w = window(node.args[0], name);
      return w && selectWindow(value, w, true);
    }
    if (name === 'mask') { if (!arity(node, 1)) return null; const w = rangeArg(node.args[0]); return w && selectWindow(value, w, false); }
    if (name === 'remove' || name === 'cut') {
      if (!arity(node, 1)) return null;
      const w = rangeArg(node.args[0]);
      if (!w) return null;
      const [w0, w1] = w, gap = w1 - w0;
      const events = value.events.filter((e) => e.at < w0 || e.at >= w1).map((e) => (name === 'cut' && e.at >= w1 ? { ...e, at: e.at - gap } : e));
      return { events, span: name === 'cut' ? Math.max(0, value.span - gap) : value.span };
    }
    if (name === 'replace') {
      if (!arity(node, 2)) return null;
      const w = rangeArg(node.args[0]), other = notesArg(node.args[1]);
      if (!w || !other) return null;
      const kept = value.events.filter((e) => e.at < w[0] || e.at >= w[1]);
      return grown({ events: [...kept, ...shiftChords(other.events, maxChord(kept)).map((e) => ({ ...e, at: e.at + w[0] }))], span: value.span });
    }
    if (name === 'transpose') {
      if (!arity(node, 1)) return null;
      const a = node.args[0];
      if (a.kind !== 'quantity' || !isInt(a.value) || a.unit) { problem(errors, 'bad-argument', 'transpose takes whole semitones, like +12', a); return null; }
      const semitones = Math.max(-48, Math.min(48, Number(a.value.n)));
      return { events: value.events.map((e) => ({ ...e, pitch: Math.max(0, Math.min(127, e.pitch + semitones)) })), span: value.span };
    }
    if (name === 'inversion') {
      if (!arity(node, 1)) return null;
      const times = whole(node.args[0], 'inversion', -12, 12);
      if (times === null) return null;
      return { events: voiceChords(value.events, (p) => chordInversion(p, times)), span: value.span };
    }
    if (name === 'drop') {
      if (node.args.length < 1 || node.args.length > 2) { problem(errors, 'bad-argument', 'drop takes one or two places from the top, like drop(2) or drop(2, 4)', node); return null; }
      const from = [];
      for (const arg of node.args) {
        const k = whole(arg, 'drop', 2, 8);
        if (k === null) return null;
        from.push(k);
      }
      return { events: voiceChords(value.events, (p) => chordDrop(p, from)), span: value.span };
    }
    if (name === 'voicing') {
      if (!arity(node, 1)) return null;
      const a = node.args[0];
      if (a.kind !== 'word' || (a.text !== 'close' && a.text !== 'open')) { problem(errors, 'bad-argument', 'voicing is close or open', a); return null; }
      return { events: voiceChords(value.events, (p) => chordVoicing(p, a.text)), span: value.span };
    }
    if (name === 'shift') {
      const m = argMap(node, ['by', 'of'], 1);
      if (!m) return null;
      const a = m.by;
      if (a.kind !== 'quantity') { problem(errors, 'bad-argument', 'shift takes a length like +250ms', a); return null; }
      // of=clip: the shift is the place of a clip of the Playlist (clip-spots.mjs); it moves the notes as any shift does
      if (m.of && (m.of.kind !== 'word' || !['notes', 'clip'].includes(m.of.text))) {
        problem(errors, 'bad-argument', 'of is notes (a shift of the music) or clip (the place of a clip in the Playlist)', m.of);
        return null;
      }
      if (!a.unit) { problem(errors, 'missing-unit', 'A length needs a unit (bars, beats, s, ms or ticks)', a); return null; }
      const by = micro(a.value, a.unit, a);
      if (by === null) return null;
      const moved = value.events.map((e) => ({ ...e, at: e.at + by })), before = moved.filter((e) => e.at < 0).length;
      if (before) problem(warnings, 'before-origin', `${before} note${before === 1 ? '' : 's'} start before the beginning and were dropped`, node);
      return grown({ events: moved.filter((e) => e.at >= 0), span: value.span });
    }
    if (name === 'reverse') { if (!arity(node, 0)) return null; return { events: value.events.map((e) => ({ ...e, at: Math.max(0, value.span - (e.at + e.len)) })), span: value.span }; }
    if (name === 'stretch') {
      if (!arity(node, 1)) return null;
      const q = node.args[0];
      if (q.kind !== 'quantity' || q.unit || q.value.n <= 0n || q.value.n * 64n < q.value.d || q.value.n > 64n * q.value.d) { problem(errors, 'bad-argument', 'stretch takes a factor between 1/64 and 64, like 2 (twice as slow) or 0.5', q); return null; }
      const scale = (x) => Number(roundHalfEven(mul(rat(BigInt(x)), q.value)));
      return grown({ events: value.events.map((e) => ({ ...e, at: scale(e.at), len: Math.max(1, scale(e.len)), ext: scaleCurveExt(e.ext, scale) })), span: scale(value.span) });
    }
    if (name === 'legato') {
      if (!arity(node, 0)) return null;
      const ordered = value.events.map((e, i) => ({ e, i })).sort((a, b) => a.e.at - b.e.at || a.e.pitch - b.e.pitch || a.i - b.i).map((x) => x.e);
      const starts = [...new Set(ordered.map((e) => e.at))];
      return { events: ordered.map((e) => { const at = starts.indexOf(e.at); return at + 1 < starts.length ? { ...e, len: starts[at + 1] - e.at } : e; }), span: value.span };
    }
    if (name === 'quantize') {
      if (!arity(node, 1)) return null;
      const g = node.args[0];
      if (g.kind !== 'quantity' || !g.unit) { problem(errors, 'missing-unit', 'quantize takes a grid length with a unit, like 0.25beat', g); return null; }
      const grid = micro(g.value, g.unit, g);
      if (grid === null) return null;
      if (grid <= 0) { problem(errors, 'bad-argument', 'The grid must be longer than zero', g); return null; }
      return grown({ events: value.events.map((e) => ({ ...e, at: Number(roundHalfEven(rat(BigInt(e.at), BigInt(grid)))) * grid })), span: value.span });
    }
    if (name === 'humanize') return humanize(value, node);
    if (name === 'randomize') return randomize(value, node);
    if (name === 'thin') return thin(value, node);
    if (name === 'ratchet') return ratchet(value, node);
    if (name === 'echo') return echo(value, node);
    if (name === 'strum') return strum(value, node);
    if (name === 'unique') return unique(value, node);
    if (name === 'swing') return swing(value, node);
    if (name === 'chance') return chance(value, node);
    if (name === 'scramble') return scramble(value, node);
    if (name === 'set') return setFields(value, node);
    if (name === 'clamp' || name === 'fold') return clampFold(value, node);
    if (name === 'snap' || name === 'keep' || name === 'avoid') return snapKeepAvoid(value, node);
    if (name === 'scale') return scaleStep(value, node);
    if (name === 'repeat') {
      if (!arity(node, 1)) return null;
      const times = whole(node.args[0], 'times', 1, 1024);
      if (times === null) return null;
      if (value.events.length * times > limit) { problem(errors, 'cap-events', `repeat(${times}) would make ${value.events.length * times} notes; the limit is ${limit}`, node); return null; }
      const copies = [];
      const lapSpan = 1 + value.events.reduce((m, e) => Math.max(m, e.origin?.lap ?? 0), 0);   // laps of a repeat of a repeat stay apart
      const top = maxChord(value.events);
      const tied = exactSteps ? tiesPerPass(value.events, times) : () => value.events;
      for (let k = 0; k < times; k++) {
        for (const e of shiftChords(tied(k), k * top)) {
          copies.push({ ...e, at: e.at + k * value.span, ...(e.origin ? { origin: { ...e.origin, lap: e.origin.lap + k * lapSpan } } : {}) });
        }
      }
      return { events: copies, span: value.span * times };
    }
    if (name === 'arp') {
      const m = argMap(node, ['rate'], 1);
      if (!m) return null;
      const rate = lengthOf(m.rate);
      if (rate === null) return null;
      if (rate <= 0) { problem(errors, 'bad-argument', 'The rate must be longer than zero', node); return null; }
      const groups = new Map();
      for (const e of value.events) { if (!groups.has(groupKey(e))) groups.set(groupKey(e), []); groups.get(groupKey(e)).push(e); }
      const events = [];
      for (const members of [...groups.values()].sort((a, b) => Math.min(...a.map((e) => e.at)) - Math.min(...b.map((e) => e.at)))) {
        const at = Math.min(...members.map((e) => e.at));
        const chord = members.map((e, i) => ({ e, i })).sort((a, b) => a.e.pitch - b.e.pitch || a.i - b.i).map((x) => x.e);
        if (chord.length < 2) { events.push(...chord); continue; }
        const length = Math.max(...chord.map((e) => e.len)), slots = Math.max(1, Math.floor(length / rate));
        if (events.length + slots > limit) { problem(errors, 'cap-events', `arp would make more than ${limit} notes`, node); return null; }
        for (let k = 0; k < slots; k++) events.push(withoutChord({ ...chord[k % chord.length], at: at + k * rate, len: Math.min(rate, length - k * rate) }));
      }
      return grown({ events, span: value.span });
    }
    if (name === 'where') {
      const m = argMap(node, ['pitch', 'velocity'], 0);
      if (!m) return null;
      if (!Object.keys(m).length) { problem(errors, 'bad-argument', 'where needs pitch=lo..hi and/or velocity=lo..hi', node); return null; }
      const bounds = (key) => {
        if (!m[key]) return [0, 127];
        const r = m[key];
        if (r.kind !== 'range' || r.from.unit || r.to.unit || !isInt(r.from.value) || !isInt(r.to.value)) { problem(errors, 'bad-argument', `${key} takes a range of whole numbers, like ${key}=48..72 (or 48..=72 to include 72)`, r); return null; }
        return [Number(r.from.value.n), Number(r.to.value.n) - (r.inclusive ? 0 : 1)];
      };
      const p = bounds('pitch'), v = bounds('velocity');
      if (!p || !v) return null;
      return { events: value.events.filter((e) => e.pitch >= p[0] && e.pitch <= p[1] && e.vel >= v[0] && e.vel <= v[1]), span: value.span };
    }
    if (['euclid', 'walk', 'chords'].includes(name)) { problem(errors, 'bad-argument', `${name}(...) makes notes, it does not work on notes: start a pipeline with it`, node); return null; }
    if (name === 'concat' || name === 'merge') {
      if (!arity(node, 1)) return null;
      const other = notesArg(node.args[0]);
      if (!other) return null;
      const offset = maxChord(value.events);   // the chords of the other notes get numbers of their own
      if (name === 'concat') return { events: [...value.events, ...shiftChords(other.events, offset).map((e) => ({ ...e, at: e.at + value.span }))], span: value.span + other.span };
      return grown({ events: [...value.events, ...shiftChords(other.events, offset)], span: Math.max(value.span, other.span) });
    }
    return null;
  };

  const selectWindow = (value, [w0, w1], rebase) => {
    const events = [];
    for (const e of value.events) {
      if (e.at < w0 || e.at >= w1) continue;
      events.push({ ...e, at: rebase ? e.at - w0 : e.at, len: Math.max(1, Math.min(e.len, w1 - e.at)) });
    }
    return { events, span: rebase ? w1 - w0 : value.span };
  };

  const evalNode = (node) => {
    let value = null;
    if (node.kind === 'reference') { value = sourceValue(node); if (value && node.port !== 'notes') { problem(errors, 'bad-argument', `"${node.port}" is not a notes output; use ${node.block}.notes`, node); value = null; } }
    else if (node.kind === 'value') value = { events: node.value.events.map((e) => ({ ...e })), span: node.value.span };
    else if (node.kind === 'literal') { const events = readNotes(node.entries.join(' '), errors, { start: node.start, end: node.end }); value = { events, span: spanOfEvents(events) }; }
    else if (node.kind === 'pipeline') {
      value = evalNode(node.source);
      if (value) value = { events: assignChords(value.events), span: value.span };   // notes that start together are a chord from here on
      let from = 0;
      node.steps.forEach((s, i) => { if (s.kind === 'bake' && s.stage.hasBody && (s.stage.notes !== null || s.stage.file)) from = i + 1; });
      if (value && from > 0) {
        const stored = node.steps[from - 1];
        if (stored.stage.notes === null) { problem(errors, 'needs-server', `The bake stage "${stored.stage.name}" keeps its notes in a file`, stored); value = null; }
        else {
          const events = readNotes(stored.stage.notes, errors, { start: stored.start, end: stored.end });
          let span = spanOfEvents(events);
          const sm = stored.stage.span && /^(\d+(?:\.\d+)?)\s*([a-z]*)$/.exec(stored.stage.span);
          if (sm) { const q = parseDecimal(sm[1]), micro = q && toMicro(q, sm[2] || 'bars', bpm); if (micro !== null && micro !== undefined) span = micro; }
          value = { events, span };
        }
      }
      for (let i = from; i < node.steps.length && value; i++) { if (node.steps[i].kind === 'bake') continue; value = step(value, node.steps[i]); }
    } else if (node.kind === 'call' && ['euclid', 'walk', 'chords', 'scale'].includes(node.name)) {
      value = generate(node);
    } else if (node.kind === 'call') {
      problem(errors, 'bad-argument', `${node.name}(...) needs notes to work on: write notes |> ${node.name}(...)`, node);
    } else problem(errors, 'bad-argument', 'Notes are expected here', node);
    if (value && value.events.length > limit) { problem(errors, 'cap-events', `More than ${limit} notes`, node); return null; }
    return value;
  };

  const table = helpers || buildHelperTable([], parseDeclaration);
  let lang = null, value;
  if (needsLang(parsed.ast, table, names)) {
    const kit = {
      errors, warnings, bpm, table, text, limit, BEAT, barMicro: BAR, version, helperBars,
      limits: limits || {},
      assertions: !!assertions,
      clock, osRandom, capabilities, environment,
      math: { rat, mul, add, sub, isInt, roundHalfEven, parseDecimal, toMicro },
      operatorNames: names,
      nearest: (word, list) => nearest(word, list),
      distance: (a, b) => { const row = Array.from({ length: b.length + 1 }, (_, i) => i); for (let i = 1; i <= a.length; i++) { let prev = row[0]; row[0] = i; for (let j = 1; j <= b.length; j++) { const keep = row[j]; row[j] = Math.min(row[j] + 1, row[j - 1] + 1, prev + (a[i - 1] === b[j - 1] ? 0 : 1)); prev = keep; } } return row[b.length]; },
      evalNode, step, generate, valueCall, spanOf: spanOfEvents, streamNext, streams: streamDefinitions, seedText,
      storedNotes: (stored) => {
        const events = readNotes(stored.stage.notes, errors, { start: stored.start, end: stored.end });
        let span = spanOfEvents(events);
        const sm = stored.stage.span && /^(\d+(?:\.\d+)?)\s*([a-z]*)$/.exec(stored.stage.span);
        if (sm) { const qty = parseDecimal(sm[1]), micro = qty && toMicro(qty, sm[2] || 'bars', bpm); if (micro !== null && micro !== undefined) span = micro; }
        return { events, span };
      },
    };
    // the language counts in bars of the song from ample 4; an older song, and a clip that keeps its word, has 4 beats a bar there in every meter (helper-bars.mjs)
    lang = withBar(helperBars ?? version >= 4 ? meter : 4 * BEAT, () => runLang(parsed.ast, kit));
    value = lang.value;
  } else value = evalNode(parsed.ast);
  finish();
  const langInfo = lang
    ? { dynamic: lang.dynamic, tainted: lang.tainted, bakedDynamic: lang.bakedDynamic, dynamicInputs: lang.dynamicInputs, fuel: lang.fuel }
    : { dynamic: false, tainted: false, bakedDynamic: false, dynamicInputs: [], fuel: 0 };
  if (!errors.length && value && tooManyPieces(value.events)) problem(errors, 'cap-events', PIECES_MESSAGE, null);
  if (errors.length || !value) return { notes: null, span: null, warnings, errors, value: null, ...provenance(), ...langInfo };
  const noteSteps = [];
  return { notes: writeNotes(value.events, noteSteps), noteSteps, span: value.span, warnings, errors, value, ...provenance(), ...langInfo };
}

/** The hand-written editable { } pieces of an expression in the order they stand: { start, end, entries }. */
export function editables(source) {
  const { ast } = parseExpression(source);
  const found = [];
  const walk = (node) => {
    if (!node) return;
    if (node.kind === 'literal' && node.editable) found.push({ start: node.start, end: node.end, entries: node.entries.join(' ') });
    else if (node.kind === 'pipeline') { walk(node.source); node.steps.forEach(walk); }
    else if (node.kind === 'call') node.args.forEach(walk);
    else if (node.kind === 'named') walk(node.value);
  };
  walk(ast);
  return found.sort((a, b) => a.start - b.start);
}

/** The seeds of an expression in the order they stand: [{ start, end, text, stable }] (every seed=... argument); stable is the name at the root of the seed, or null. */
export function seedSites(source) {
  const { ast } = parseExpression(source), clean = stripComments(source), found = [];
  const root = (n) => (n?.kind === 'call' && n.name === 'stable' && n.args.length === 1 && n.args[0].kind === 'string' ? n.args[0].value : n?.kind === 'method' ? root(n.target) : null);
  const walk = (node) => {
    if (!node) return;
    if (node.kind === 'named' && node.name === 'seed') found.push({ start: node.value.start, end: node.value.end, text: clean.slice(node.value.start, node.value.end), stable: root(node.value) });
    else if (node.kind === 'named') walk(node.value);
    else if (node.kind === 'pipeline') { walk(node.source); node.steps.forEach(walk); }
    else if (node.kind === 'call') node.args.forEach(walk);
    else if (node.kind === 'method') { walk(node.target); node.args.forEach(walk); }
  };
  walk(ast);
  return found.sort((a, b) => a.start - b.start);
}

/** The stable name at the root of a seed written as text (a random-stream line), or null. */
export function stableNameOf(seedText) {
  const { ast } = parseExpression(seedText);
  const root = (n) => (n?.kind === 'call' && n.name === 'stable' && n.args.length === 1 && n.args[0].kind === 'string' ? n.args[0].value : n?.kind === 'method' ? root(n.target) : null);
  return root(ast);
}

/** The origins of the notes of a result, in the shape of `/api/midi/clip-notes` with `origins: true`: [{ at, len, pitch, source, index, lap }] (source is null for a note an operator made). */
export function originList(events) {
  return events.map((e) => ({ at: e.at, len: e.len, pitch: e.pitch, source: e.origin?.source ?? null, index: e.origin?.index ?? null, lap: e.origin?.lap ?? null }));
}
