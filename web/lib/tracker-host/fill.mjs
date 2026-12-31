// The fill lines of a tracker text (twin of src/Ample.Language/TrackerFill.cs): the notes of an AMPLE note expression become cells of a pattern before the tracker
// reads the text. Both are tested with spec-tests/tracker-block/fill.json.
import { evaluate, readEntry, readNotes } from '../note-pipeline.mjs';
import { MOST_CHANNELS, withoutTrailing } from './routing.mjs';

const BEAT = 1_000_000, MOST_DELAY = 15;
const SHAPE = 'fill pattern 3 channel 2 rows 0..63 instrument 4 = <notes>';
const NAMES = ['C-', 'C#', 'D-', 'D#', 'E-', 'F-', 'F#', 'G-', 'G#', 'A-', 'A#', 'B-'];
const SONG_WORDS = new Set(['speed', 'tempo', 'volume', 'mix', 'sample-gain', 'synth-gain', 'separation', 'rows-per-beat', 'rows-per-measure', 'tempo-mode',
  'mix-levels', 'resampling', 'swing', 'highlight', 'pitch-wheel']);
const FILL_WORD = /^[ \t]*fill[ \t]/m;
const FILL_LINE = /^(\s*fill\s+pattern\s+(\d{1,9})\s+channel\s+(\d{1,9})\s+rows\s+(\d{1,9})\.\.(\d{1,9})\s+instrument\s+(\d{1,9})\s*=\s*)(\S.*)$/;
const PATTERN_LINE = /^\s*pattern\s+(\d{1,9})(?=[\s{])/;
const ROW_LINE = /^(\s*(\d{1,9})\s+)(\S.*)$/;

/** Whether a text has a fill line. */
export const hasFill = (text) => typeof text === 'string' && text.includes('fill') && FILL_WORD.test(text);

/** The column in the text as written of a column in an expanded line ({ line, inserted: [[at, length]] }). */
export function sourceColumn(line, column) {
  let at = column;
  for (let i = line.inserted.length - 1; i >= 0; i--) {
    const [from, length] = line.inserted[i];
    if (at >= from + length) at -= length;
    else if (at >= from) at = from;
  }
  return at;
}

/**
 * Replaces every fill line by the cells it makes; the line itself stays as an empty line. `song`: null for a file on its own, else a function that gives the options
 * of `evaluate` (helpers, tempo, master, beatsPerBar, capabilities). Gives { text, lines: [{ line, inserted }], issues: [{ code, severity, line, column, endColumn, message }] }.
 */
export const expandFill = (text, song = null) => run(text, song, null, true);

/** Makes fill lines into plain rows: the lines go, their cells stay; one with an error stays as it is. `only`: a Set of 0-based lines, or null for all. */
export const bakeFill = (text, song = null, only = null) => run(text, song, only, false);

/** The fill lines of a text that can be read. */
export const fillStatements = (text) => (hasFill(text) ? readLayout(split(text).lines).fills : []);

/** The fill lines that make cells in a part of a pattern (rows and channels: [first, last]). */
export const fillsTouching = (text, pattern, rows, channels) => new Set(fillStatements(text)
  .filter((f) => f.pattern === pattern && f.from <= rows[1] && f.to >= rows[0] && f.channel >= channels[0] && f.channel <= channels[1]).map((f) => f.line));

/** Changes the numbers in the fill lines after a pattern or a channel got another one; null for one that is gone, and then its fill line goes too. */
export function renumberFills(text, pattern, channel) {
  const fills = fillStatements(text);
  if (!fills.length) return text;
  const { lines, newLine } = split(text);
  for (const fill of fills) {
    const p = pattern(fill.pattern), c = channel(fill.channel);
    lines[fill.line] = p === null || c === null ? null : lines[fill.line].replace(/^(\s*fill\s+pattern\s+)\d+(\s+channel\s+)\d+/, (_, a, b) => `${a}${p}${b}${c}`);
  }
  return lines.filter((l) => l !== null).join(newLine);
}

function split(text) {
  const at = text.indexOf('\n');
  return { newLine: at > 0 && text[at - 1] === '\r' ? '\r\n' : '\n', lines: text.split('\n').map((l) => (l.endsWith('\r') ? l.slice(0, -1) : l)) };
}

const indentOf = (line) => line.length - line.trimStart().length;
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

function valueOf(line, word) {
  const words = line.replace(/"(?:[^"\\]|\\.)*"/g, ' ').split(/[ \t{}]+/).filter(Boolean);
  for (let i = 0; i + 1 < words.length; i++) if (words[i] === word && /^\d{1,9}$/.test(words[i + 1])) return Number(words[i + 1]);
  return null;
}

// what a fill needs to know of the text: the patterns and their rows, the speed, the rows of a beat, the format
function readLayout(lines) {
  const layout = { patterns: new Map(), fills: [], unread: [], speed: 6, rowsPerBeat: 4, format: 'it' };
  let open = null, inside = false;
  lines.forEach((line, i) => {
    const code = withoutTrailing(line.replace(/\bcolor\s+#/g, (m) => m.replace('#', '0'))).trimEnd(), trimmed = code.trim();   // color #ff0000 is no comment
    if (inside) {
      if (trimmed.startsWith('}')) {
        if (open) open.closeLine = i;
        open = null;
        inside = false;
      } else if (open) readRow(open, i, code);
      return;
    }
    const word = trimmed.split(/[ \t]/, 1)[0], header = PATTERN_LINE.exec(code);
    if (word === 'fill') {
      const m = FILL_LINE.exec(code);
      if (!m) layout.unread.push({ line: i, raw: line });
      else {
        const [pattern, channel, from, to, instrument] = m.slice(2, 7).map(Number);
        layout.fills.push({ line: i, pattern, channel, from, to, instrument, expression: m[7], column: m[1].length });
      }
    } else if (word === 'pattern' && header && !layout.patterns.has(Number(header[1]))) {
      const pattern = {
        line: i, rows: valueOf(code, 'rows') ?? 64, rowsPerBeat: valueOf(code, 'rows-per-beat'), closeLine: -1, rowLines: new Map(), rowOf: new Map(), hand: new Set(), cells: new Map(),
      };
      layout.patterns.set(Number(header[1]), pattern);
      if (trimmed.endsWith('}')) pattern.closeLine = i;
      else if (trimmed.endsWith('{')) open = pattern;
    } else if (SONG_WORDS.has(word)) {
      layout.speed = clamp(valueOf(code, 'speed') ?? layout.speed, 1, 255);
      layout.rowsPerBeat = clamp(valueOf(code, 'rows-per-beat') ?? layout.rowsPerBeat, 1, 255);
    } else if (word === 'format') layout.format = trimmed.slice(6).trim();
    inside = trimmed.endsWith('{');
  });
  return layout;
}

const key = (row, channel) => `${row}:${channel}`;

function readRow(pattern, line, code) {
  const m = ROW_LINE.exec(code);
  if (!m) return;
  const number = Number(m[2]);
  pattern.rowOf.set(line, number);
  if (!pattern.rowLines.has(number)) pattern.rowLines.set(number, line);
  for (const { channel } of handCells(code)) pattern.hand.add(key(number, channel));
}

// where the cells of a row begin, with their channels
function handCells(code) {
  const m = ROW_LINE.exec(code), cells = [];
  if (!m) return cells;
  let at = m[1].length;
  for (const piece of m[3].split('|')) {
    const number = /^\d+/.exec(piece.trimStart())?.[0];
    if (number && number.length < 10) cells.push({ at: at + indentOf(piece), channel: Number(number) });
    at += piece.length + 1;
  }
  return cells;
}

const taken = (pattern, row, channel) => pattern.hand.has(key(row, channel)) || Boolean(pattern.cells.get(row)?.has(channel));
const put = (pattern, row, channel, text, line) => {
  if (!pattern.cells.has(row)) pattern.cells.set(row, new Map());
  pattern.cells.get(row).set(channel, { text, line });
};
const inOrder = (cells) => [...cells].sort((a, b) => a[0] - b[0]);

function run(text, song, only, keepLine) {
  const { lines, newLine } = split(text), issues = [];
  if (!hasFill(text)) return { text, lines: lines.map((_, line) => ({ line, inserted: [] })), issues };
  const layout = readLayout(lines), done = new Set(), wanted = (line) => only === null || only.has(line);
  for (const { line, raw } of layout.unread.filter((u) => wanted(u.line))) {
    const column = indentOf(raw);
    issues.push({ code: 'AMP7015', severity: 'error', line, column, endColumn: raw.trimEnd().length, message: `This fill line cannot be read. Write ${SHAPE}.` });
    if (keepLine) done.add(line);
  }
  for (const fill of layout.fills.filter((f) => wanted(f.line))) if (fillOne(layout, fill, issues, song, lines[fill.line]) || keepLine) done.add(fill.line);
  return write(lines, layout, done, issues, newLine, keepLine);
}

// puts the cells into the rows
function write(lines, layout, done, issues, newLine, keepLine) {
  const text = [], from = [];
  const add = (line, source, inserted = []) => { text.push(line); from.push({ line: source, inserted }); };
  const newRow = (row, cells) => {
    const all = inOrder(cells), made = `${String(row).padStart(4)}  ${all.map(([c, cell]) => `${c} ${cell.text}`).join(' | ')}`;
    add(made, all[0][1].line, [[0, made.length]]);
  };
  const starts = new Map([...layout.patterns.values()].filter((p) => p.cells.size > 0).map((p) => [p.line, p]));
  let open = null, waiting = [];
  lines.forEach((line, i) => {
    const pattern = starts.get(i);
    if (pattern) {
      open = pattern;
      waiting = [...pattern.cells.keys()].filter((r) => !pattern.rowLines.has(r)).sort((a, b) => a - b);
      if (pattern.closeLine !== i) { add(line, i); return; }
      const brace = line.lastIndexOf('{');   // "pattern 7 rows 64 { }" gets its rows between the braces
      add(line.slice(0, brace + 1), i);
      for (const row of waiting) newRow(row, pattern.cells.get(row));
      add(`}${line.slice(line.indexOf('}', brace) + 1)}`, i);
      open = null;
      return;
    }
    if (open) {
      const isRow = open.rowOf.has(i), number = open.rowOf.get(i) ?? 0, until = i === open.closeLine ? Infinity : isRow ? number : 0;
      while (waiting.length && waiting[0] < until) { const row = waiting.shift(); newRow(row, open.cells.get(row)); }
      if (isRow && open.rowLines.get(number) === i && open.cells.has(number)) {
        const merged = merge(line, open.cells.get(number));
        add(merged.line, i, merged.inserted);
        return;
      }
      if (i === open.closeLine) open = null;
    }
    if (!done.has(i)) add(line, i);
    else if (keepLine) add('', i);
  });
  return { text: text.join(newLine), lines: from, issues };
}

// the cells of a fill between the cells a row has, in the order of the channels
function merge(line, cells) {
  const code = withoutTrailing(line).trimEnd(), hand = handCells(code), inserted = [], nothing = hand.length === 0, star = code.lastIndexOf('*');
  let made = nothing ? (star < 0 ? `${code} ` : code.slice(0, star)) : '', copied = 0, first = true;
  for (const [channel, cell] of inOrder(cells)) {
    let text = `${channel} ${cell.text}`;
    const before = hand.find((h) => h.channel > channel);
    if (nothing) text = first ? text : ` | ${text}`;
    else if (before) {
      made += code.slice(copied, before.at);
      copied = before.at;
      text += ' | ';
    } else {
      made += code.slice(copied);
      copied = code.length;
      text = ` | ${text}`;
    }
    inserted.push([made.length, text.length]);
    made += text;
    first = false;
  }
  if (!nothing) made += code.slice(copied);
  return { line: made + line.slice(code.length), inserted };
}

function fillOne(layout, fill, issues, song, raw) {
  const report = (code, severity, column, endColumn, message) => issues.push({ code, severity, line: fill.line, column, endColumn, message });
  const pattern = layout.patterns.get(fill.pattern), end = fill.column + fill.expression.length;
  const wrong = !pattern || pattern.closeLine < 0 ? `There is no pattern ${fill.pattern} to fill.`
    : fill.channel < 1 || fill.channel > MOST_CHANNELS ? `There is no channel ${fill.channel}: a channel is 1 to ${MOST_CHANNELS}.`
      : fill.from > fill.to || fill.to >= pattern.rows ? `rows ${fill.from}..${fill.to} is not in pattern ${fill.pattern}, which has rows 0 to ${pattern.rows - 1}.`
        : fill.instrument < 1 || fill.instrument > 255 ? `There is no instrument ${fill.instrument}: an instrument is 1 to 255.` : null;
  if (wrong) { report('AMP7015', 'error', indentOf(raw), end, wrong); return false; }
  const notes = notesOf(fill, song, (code, start, stop, message) => {
    const from = fill.column + clamp(start, 0, fill.expression.length), to = fill.column + clamp(stop, 0, fill.expression.length);
    report(code, 'error', from, Math.max(to, from + 1), message);
  });
  if (!notes) return false;
  const counts = putCells(layout, fill, pattern, notes, pattern.rowsPerBeat > 0 ? Math.min(pattern.rowsPerBeat, 255) : layout.rowsPerBeat);
  const say = (count, what) => { if (count) report('AMP7125', 'info', fill.column, end, count === 1 ? `One note ${what}.` : `${count} notes: each ${what}.`); };
  say(counts.moved, 'stands on another tick than the notes say: a row has no finer place for it');
  say(counts.leftOut, 'is left out: a cell holds one note, from C-0 to B-9');
  return true;
}

function notesOf(fill, song, report) {
  const options = song ? song() : {}, text = fill.expression.trim(), beatsPerBar = Number(options.beatsPerBar) > 0 ? Number(options.beatsPerBar) : 4;
  // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
  if (text.length > 1 && text[0] === '"' && text.indexOf('"', 1) === text.length - 1) {
    const body = text.slice(1, -1).trim();
    if (!/^\d/.test(body)) {
      const read = melodyEvents(body, beatsPerBar);
      if (read.length || !body) return read;
      report('AMP7015', 0, text.length, `There is no note in ${text}.`);
      return null;
    }
    // written bar numbers count in bars of the song; the reader counts bars of four beats, so each note is read in bar 1 and moved to its own
    const bad = [], barLength = Math.round(beatsPerBar * BEAT);
    const read = body.split(/\s+/).flatMap((word) => {
      const bar = Number(readEntry(word)?.bar ?? 0);
      return bar < 1 ? readNotes(word, bad) : readNotes(word.replace(/^\d+/, '1'), bad).map((n) => ({ ...n, at: n.at + (bar - 1) * barLength }));
    });
    if (!bad.length) return read;
    report('AMP7015', 0, text.length, `${bad[0].message}.`);
    return null;
  }
  const result = evaluate(fill.expression, options);
  if (result.errors.length) {
    const first = result.errors[0], helper = !song && ['unknown-operator', 'unknown-helper'].includes(first.id);
    report(helper ? 'AMP7126' : 'AMP7015', first.start ?? 0, first.end ?? text.length,
      helper ? `${first.message}: a file on its own has no helpers. The song that plays it can have them.` : `The notes cannot be worked out: ${first.message}.`);
    return null;
  }
  if (result.dynamic) {
    report('AMP7015', 0, fill.expression.length, `A fill line cannot use a value that changes from one time to the next: ${(result.dynamicInputs ?? []).join(', ')}.`);
    return null;
  }
  return result.value?.events ?? [];
}

const LEVELS = { pp: 32, p: 48, mp: 64, mf: 80, f: 96, ff: 112 };
const awayFromZero = (v) => Math.sign(v) * Math.floor(Math.abs(v) + 0.5);

// a length word of a melody (ClipShorthand.LengthBeats): 1/4 is a quarter note, a plain number is beats
function lengthBeats(word) {
  const slash = word.indexOf('/');
  if (slash > 0) {
    const m = /^(\d{1,9})\/(\d{1,9})$/.exec(word), top = Number(m?.[1]), bottom = Number(m?.[2]);
    return m && top > 0 && bottom > 0 ? (4 * top) / bottom : 1;
  }
  return /^(?:\d+\.?\d*|\.\d+)$/.test(word) && Number(word) > 0 ? Number(word) : 1;
}

/** The notes of a melody as events in micro-beats: twin of ClipShorthand.MelodyWithVelocity, cut at the bar lines as the clip is. */
export function melodyEvents(text, beatsPerBar = 4) {
  const events = [], micro = (beats) => Math.round(beats * BEAT);
  let at = 0, current = 96, ramp = null;
  const resolve = (target, end) => {
    for (const i of ramp.notes) {
      const span = end - ramp.at, t = span > 0 ? clamp((events[i].start - ramp.at) / span, 0, 1) : 0;
      events[i].vel = clamp(awayFromZero(ramp.from + (target - ramp.from) * t), 1, 127);
    }
    ramp = null;
  };
  for (const token of text.split(' ').filter(Boolean)) {
    const parts = token.split(':'), name = parts[0].toLowerCase();
    if (parts.length === 1 && Object.hasOwn(LEVELS, name)) {
      if (ramp) resolve(LEVELS[name], at);
      current = LEVELS[name];
      continue;
    }
    if (parts.length === 1 && (name === '<' || name === '>')) {
      if (ramp) resolve(ramp.up ? 112 : 32, at);
      ramp = { up: name === '<', at, from: current, notes: [] };
      continue;
    }
    const beats = parts.length > 1 ? lengthBeats(parts[1]) : 1, bar = Math.trunc(at / beatsPerBar), m = /^([a-g])([#b]?)(-?\d{1,9})$/.exec(name);
    if (m) {
      const semitone = { c: 0, d: 2, e: 4, f: 5, g: 7, a: 9, b: 11 }[m[1]] + (m[2] === '#' ? 1 : m[2] === 'b' ? -1 : 0), beat = at - bar * beatsPerBar;
      const own = parts.length > 2 && /^\d{1,9}$/.test(parts[2]);
      if (ramp && !own) ramp.notes.push(events.length);
      events.push({
        start: at, at: bar * micro(beatsPerBar) + micro(beat), len: Math.max(1, micro(Math.min(beats, beatsPerBar - beat))),
        pitch: clamp(12 * (Number(m[3]) + 1) + semitone, 0, 127), vel: own ? clamp(Number(parts[2]), 1, 127) : current, tail: '', ext: '',
      });
    }
    at += beats;
  }
  if (ramp) resolve(ramp.up ? 112 : 32, at);
  return events.map(({ start, ...note }) => note);
}

function putCells(layout, fill, pattern, notes, rowsPerBeat) {
  const rows = fill.to - fill.from + 1, { speed } = layout, played = [], stand = [], counts = { moved: 0, leftOut: 0 };
  const tick = (at) => Math.floor((2 * at * rowsPerBeat * speed + BEAT) / (2 * BEAT));
  // the row and the delay of a tick; a delay is at most 15 ticks, so in a very slow row the nearest place that can be written
  const place = (t) => {
    const row = Math.floor(t / speed), delay = t % speed;
    if (delay <= MOST_DELAY) return [row, delay];
    return delay - MOST_DELAY <= speed - delay ? [row, MOST_DELAY] : [row + 1, 0];
  };
  const limit = Math.floor((rows * BEAT) / rowsPerBeat) + 1;
  const inTime = notes.map((n, i) => ({ n, i })).filter(({ n }) => n.at >= 0 && n.at < limit).sort((a, b) => a.n.at - b.n.at || b.n.pitch - a.n.pitch || a.i - b.i);
  for (const { n: note } of inTime) {
    const start = tick(note.at), end = tick(Math.min(note.at + note.len, (rows + 1) * BEAT));
    const before = note.ext.includes(';tie=') ? played.findLastIndex((p) => p.note.pitch === note.pitch && p.end === start) : -1;
    if (before >= 0) played[before].end = end;   // the piece after a bar line is the same note
    else played.push({ start, end, note });
  }
  for (const { start, end, note } of played) {
    const [row, delay] = place(start);
    if (row >= rows) continue;
    if (delay !== start % speed || row !== Math.floor(start / speed)) counts.moved++;
    const at = fill.from + row;
    if (pattern.hand.has(key(at, fill.channel))) continue;   // a cell written by hand wins
    if (taken(pattern, at, fill.channel) || note.pitch < 0 || note.pitch > 119) { counts.leftOut++; continue; }
    put(pattern, at, fill.channel, noteCell(layout, fill, note, delay), fill.line);
    stand.push({ row, start, end });
  }
  // a note that ends before the next one begins gets the end of a note in its format
  stand.forEach((note, i) => {
    if (i + 1 < stand.length && stand[i + 1].start <= note.end) return;
    let [row, delay] = place(note.end);
    if (row <= note.row) [row, delay] = [note.row + 1, 0];
    for (let r = note.row + 1; r <= row; r++) if (pattern.hand.has(key(fill.from + r, fill.channel))) return;   // a hand cell took over
    if (row < rows && !taken(pattern, fill.from + row, fill.channel)) put(pattern, fill.from + row, fill.channel, endCell(layout.format, delay), fill.line);
  });
  return counts;
}

const hex = (v) => v.toString(16).toUpperCase();

function noteCell(layout, fill, note, delay) {
  const cell = `${NAMES[note.pitch % 12]}${Math.floor(note.pitch / 12)} ${String(fill.instrument).padStart(2, '0')}`;
  const level = clamp(Math.floor((note.vel * 128 + 127) / 254), 0, 64), mod = layout.format === 'mod', volume = level === 64 || mod ? '...' : `v${String(level).padStart(2, '0')}`;
  const effect = delay > 0 ? `${mod || layout.format === 'xm' ? 'ED' : 'SD'}${hex(delay)}` : mod && level < 64 ? `C${hex(level).padStart(2, '0')}` : '';
  return effect ? `${cell} ${volume} ${effect}` : volume === '...' ? cell : `${cell} ${volume}`;
}

function endCell(format, delay) {
  if (format === 'mod') return `... .. ... ${delay > 0 ? `EC${hex(delay)}` : 'C00'}`;
  if (format === 'xm') return delay > 0 ? `... .. ... K0${hex(delay)}` : '===';
  const end = format === 's3m' ? '^^^' : '===';
  return delay > 0 ? `${end} .. ... SD${hex(delay)}` : end;
}
