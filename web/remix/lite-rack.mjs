// The channel rack of Remix, the part without a page: the drums blocks of a song text with a cell per step, the smallest change for a step, and a first beat for a song
// that has none. Every change is { from, to, text } on the song text, so the editor writes it and its Undo takes it back. Tests: web/remix/test/lite-rack.test.mjs.
import { HEADER_TAIL } from '../lib/block-header.mjs';
import { levelOf, parseGrid } from '../lib/drum-grid.mjs';
import { collapsePattern, expandPattern, hasComment, isOpener, withoutComment } from '../lib/drum-pattern-block.mjs';
import { NAMED, formatDrums, parseDrums, stepsOfBlock, stepsPerBeat, toggleSolo } from '../lib/stepseq-model.js';
import { barBeats, compositionFact, setBarBeatsFromText } from '../lib/meter.mjs';
import { parseSong } from '../lib/pattern-model.mjs';
import { spreadSong } from '../lib/one-line-block.mjs';

const NAME = String.raw`("[^"]*"|[A-Za-z_][\w-]*)`;
const header = (type) => new RegExp(String.raw`^\s*${type}\s+${NAME}` + HEADER_TAIL);
const DRUMS = header('drums'), MIXER = header('mixer'), MASTER = header('master');
const ANY = new RegExp(String.raw`^\s*[A-Za-z][\w.-]*\s+${NAME}` + HEADER_TAIL);
const bare = (name) => name.replace(/^"|"$/g, '');

/** The version of the language the song asks for on its composition line (1 when it says none). */
export const versionOf = (text) => Number(compositionFact(text, /\bample\s+(\d+)/g) ?? /^[ \t]*ample\s+(\d+)/m.exec(text)?.[1] ?? 1);

function linesOf(text) {
  const lines = [];
  let from = 0;
  for (const raw of text.split('\n')) { lines.push({ from, text: raw.replace(/\r$/, '') }); from += raw.length + 1; }
  return lines;
}

/** The blocks of a kind: { name, head, end } with the line numbers (from 0) of the opening line and the closing brace. */
function blocksOf(lines, pattern) {
  const found = [];
  for (let i = 0; i < lines.length; i++) {
    const match = pattern.exec(lines[i].text);
    if (!match) continue;
    let depth = 0, end = i;
    for (let j = i; j < lines.length; j++) {
      const code = withoutComment(lines[j].text);
      for (const c of code.replace(/"[^"]*"/g, '')) { if (c === '{') depth++; else if (c === '}') depth--; }
      end = j;
      if (depth <= 0) break;
    }
    found.push({ name: bare(match[1]), head: i, end });
    i = end;
  }
  return found;
}

/**
 * The drums blocks of a song as the rack shows them: one rack per pattern, so a beat with several patterns (`patterns "verse=... / fill=..."`) gives several.
 * @returns {{ name: string, pattern: string, order: string, line: number, from: number, to: number, value: string, width: number, beat: number, voices: object[], why: string }[]}
 * from and to are the offsets of the value of the pattern (or of the whole pattern { } block); pattern is the name of a named one, order says what plays after what;
 * why says why the steps cannot be changed here.
 */
export function rackOf(text) {
  const spread = spreadSong(text);
  if (spread) {   // a drums block on one line: read as the block over several lines, each value at its place in the text
    return rackOf(spread.text).map((rack) => {
      const line = spread.line(rack.line), endLine = spread.line(rack.endLine);
      return rack.to > rack.from ? { ...rack, line, endLine, from: spread.offset(rack.from), to: spread.offset(rack.to) } : { ...rack, line, endLine };
    });
  }
  setBarBeatsFromText(text);
  const lines = linesOf(text), version = versionOf(text);
  return blocksOf(lines, DRUMS).flatMap((block) => racksOfBlock(lines, block, version));
}

function racksOfBlock(lines, block, version) {
  const inside = lines.slice(block.head + 1, block.end), valueOf = (name) => inside.map((l) => new RegExp(`^\\s*${name}\\s+(.*)$`).exec(withoutComment(l.text))?.[1]).find((v) => v);
  const width = stepsOfBlock(valueOf('steps') ?? '');
  const order = parseSong(valueOf('song') ?? '').entries.map((e) => (e.bars > 1 ? `${e.name} ${e.bars} times` : e.name)).join(', ');
  const base = {
    name: block.name, pattern: '', order, line: block.head, endLine: block.end, from: 0, to: 0, value: '', width, beat: stepsPerBeat(width), voices: [], why: '', block: false, version,
  };
  const racks = [];
  for (let i = block.head + 1; i < block.end; i++) {
    const line = lines[i].text;
    if (isOpener(line)) {
      let close = i + 1;
      while (close < block.end && withoutComment(lines[close].text).trim() !== '}') close++;
      const inner = lines.slice(i + 1, close).map((l) => l.text), value = collapsePattern(inner);
      if (value === null) { racks.push({ ...base, why: 'This pattern cannot be read: change it in the code.' }); i = close; continue; }
      const why = inner.some(hasComment) ? 'This pattern has comments between its lines: change it in the code.' : '';
      racks.push(read({ ...base, from: lines[i].from, to: lines[close].from + lines[close].text.length, value, block: true, indent: /^\s*/.exec(line)[0], why }));
      i = close;
      continue;
    }
    const flat = /^(\s*pattern\s+)(.*)$/.exec(line);
    if (flat) {
      const value = withoutComment(flat[2]).trimEnd(), from = lines[i].from + flat[1].length;
      if (value) racks.push(read({ ...base, from, to: from + value.length, value }));
      continue;
    }
    const several = /^(\s*patterns\s+)(.*)$/.exec(line);
    if (several) racks.push(...namedRacks(base, withoutComment(several[2]).trimEnd(), lines[i].from + several[1].length));
  }
  return racks.length ? racks : [{ ...base, why: 'This beat has no pattern line yet: write one in the code.' }];
}

// the patterns of `"verse=kick:x... / fill=..."`, each with its own place in the text; the names are read as the engine reads them (pattern-model.mjs)
function namedRacks(base, value, start) {
  const racks = [];
  let at = 0;
  for (const part of value.split('/')) {
    const named = /^(["\s]*)([A-Za-z0-9_-]+)(\s*=\s*)(?!\s)([^"]*)["\s]*$/.exec(part), grid = named?.[4].trimEnd();
    if (grid) {
      const from = start + at + named[1].length + named[2].length + named[3].length;
      racks.push(read({ ...base, pattern: named[2], from, to: from + grid.length, value: grid }));
    }
    at += part.length + 1;
  }
  return racks;
}

function read(rack) {
  const found = parseDrums(rack.value, rack.width, rack.version);
  return { ...rack, voices: found.voices, named: found.named, why: found.error ? `This pattern cannot be read: ${found.error}.` : rack.why };
}

// the whole value written again from its voices: for a mute, a named pattern, the lines form and a grid that has to grow
function whole(rack, voices) {
  const value = formatDrums(voices, rack.width, rack.version);
  if (!rack.block) return { from: rack.from, to: rack.to, text: rack.value.startsWith('"') ? `"${value}"` : value };
  const lines = expandPattern(value, rack.width, barBeats(), rack.indent);
  return lines ? { from: rack.from, to: rack.to, text: lines.join('\n') } : null;
}

const same = (a, b, but) => a.length === b.length && a.every((token, i) => i === but || token === b[i]);

/**
 * The change for a click on a step: a rest becomes a hit, a hit becomes a rest. In a pattern line it is one character whenever the step is one character, and every
 * other step stays as it is written. Null when the pattern cannot be changed here.
 */
export function stepEdit(rack, voice, step) {
  const row = rack.voices[voice];
  if (!row || rack.why || step < 0 || step >= rack.width) return null;
  const to = row.steps[step] === '.' ? 'x' : '.';
  if (!rack.block && !rack.named) {
    const span = gridSpan(rack, voice), grid = rack.value.slice(span.from, span.to), read = parseGrid(grid, rack.version);
    if (!read.error && step < read.steps.length) {
      const tokens = read.steps.map((s) => s.text), at = tokens.slice(0, step).join('').length;
      const now = grid.slice(0, at) + to + grid.slice(at + tokens[step].length), check = parseGrid(now, rack.version);
      // a digit after x is its strength: then the next step would change with it, and the grid is written whole
      if (!check.error && same(check.steps.map((s) => s.text), tokens, step) && levelOf(check.steps[step]) === to) {
        return { from: rack.from + span.from + at, to: rack.from + span.from + at + tokens[step].length, text: to };
      }
    }
  }
  const length = Math.max(row.length, step + 1) > row.length ? rack.width : row.length;   // a short grid repeats: it is written out before one of its repeats changes
  const cells = [...row.steps];
  cells[step] = to;
  return whole(rack, rack.voices.map((v, i) => (i === voice ? { ...v, steps: cells.join(''), length } : v)));
}

// where the steps of a voice stand in the value of the pattern line
function gridSpan(rack, voice) {
  let index = -1;
  for (const part of rack.value.matchAll(/[^\s|;"]+/g)) {
    if (++index !== voice) continue;
    const from = part.index + part[0].indexOf(':') + 1, options = part[0].indexOf('@');
    return { from, to: options >= 0 ? part.index + options : part.index + part[0].length };
  }
  return { from: 0, to: 0 };
}

/** The change for M: the voice is muted, or sounds again. */
export function muteEdit(rack, voice) {
  if (!rack.voices[voice] || rack.why) return null;
  return whole(rack, rack.voices.map((v, i) => (i === voice ? { ...v, mute: !v.mute } : v)));
}

/** The change for S: only this voice sounds; once more and they all do. */
export const soloEdit = (rack, voice) => (rack.voices[voice] && !rack.why ? whole(rack, toggleSolo(rack.voices, voice)) : null);

/** Whether this voice is the only one that sounds. */
export const isSolo = (rack, voice) => rack.voices.length > 1 && rack.voices.every((v, i) => (i === voice ? !v.mute : v.mute));

export const withEdit = (text, edit) => text.slice(0, edit.from) + edit.text + text.slice(edit.to);

const free = (base, taken) => { if (!taken.has(base)) return base; for (let i = 2; ; i++) if (!taken.has(base + i)) return base + i; };

/** The four channels of a first beat: one kick, so that it can be heard at once, and empty steps to click. */
export const FIRST_BEAT = 'kick:x............... clap:................ hat:................ snare:................';

/**
 * The change that gives a song without drums a beat: a drums block in front of the mixer and its line in the mixer, as one edit. Uses a free input, else one more input.
 * Null with a reason when the song has no mixer to connect it to.
 */
export function addBeat(text) {
  const spread = spreadSong(text);
  if (spread) {   // the mixer gets a line, so one that is on one line is written over several lines
    const made = addBeat(spread.text);
    return made.edit ? { ...made, edit: { from: 0, to: text.length, text: spread.back(withEdit(spread.text, made.edit)) } } : made;
  }
  setBarBeatsFromText(text);
  const lines = linesOf(text), version = versionOf(text);
  const taken = new Set(blocksOf(lines, ANY).map((b) => b.name)), mixer = blocksOf(lines, MIXER)[0];
  if (version < 2) return { edit: null, why: 'This song is written for an earlier AMPLE. Make a new song for a beat, or write a drums block in the code.' };
  if (!mixer || mixer.end === mixer.head) {
    const master = blocksOf(lines, MASTER)[0];
    return { edit: null, why: master ? 'This song has no mixer to connect a beat to. Add one in the code first.'
      : 'This song has no mixer and no master yet. Make a new song, or add them in the code.' };
  }
  const name = free('beat', taken), eol = text.includes('\r\n') ? '\r\n' : '\n';
  const body = lines.slice(mixer.head, mixer.end + 1).map((l) => l.text);
  const used = new Set(body.flatMap((l) => [...withoutComment(l).matchAll(/->\s*audio(\d+)\b/g)].map((m) => Number(m[1]))));
  const count = body.findIndex((l) => /^\s*inputs\s+\d+/.test(l));
  let inputs = count < 0 ? 0 : Number(/\d+/.exec(body[count])[0]), input = 1;
  while (used.has(input)) input++;
  if (input > inputs) {
    if (count < 0) return { edit: null, why: 'The mixer of this song says no number of inputs. Connect a beat in the code.' };
    inputs = input;
    body[count] = body[count].replace(/\d+/, String(inputs));
    const gains = body.findIndex((l) => /^\s*gains\s+"[^"]*"/.test(l));
    if (gains >= 0) {
      const all = /"([^"]*)"/.exec(body[gains])[1].trim().split(/\s+/).filter(Boolean);
      while (all.length < inputs) all.push('0');
      body[gains] = body[gains].replace(/"[^"]*"/, `"${all.join(' ')}"`);
    }
  }
  const indent = /^\s*/.exec(body.slice(1, -1).find((l) => l.trim()) ?? '  ')[0] || '  ';
  body.splice(body.length - 1, 0, `${indent}from ${name}.audio -> audio${input}`);
  const kit = '  kit ample-circuit' + eol;
  const width = stepsOfBlock(''), pattern = FIRST_BEAT.replace(/:(x?)\.+/g, (_, hit) => ':' + hit + '.'.repeat(width - hit.length));
  const bars = Math.max(1, ...lines.map((l) => { const at = /\bat\s+(\d+)\s+for\s+(\d+)/.exec(withoutComment(l.text)); return at ? Number(at[1]) + Number(at[2]) - 1 : 1; }));
  const block = `drums ${name} at 1 for ${bars} {${eol}${kit}  pattern ${pattern}${eol}}${eol}${eol}`;
  const from = lines[mixer.head].from, to = lines[mixer.end].from + lines[mixer.end].text.length;
  return { edit: { from, to, text: block + body.join(eol) }, name, why: '' };
}
