// The channels, instruments and subsongs that the block around a module names (lanes, mute, controls, subsong, channel 3 { }), after a command gave them another number or name.
// The twin of src/Ample.Engine/Tracker/TrackerBlockFollow.cs.
import { asLines } from '../one-line-block.mjs';
import { byInstruments, withoutTrailing, MOST_INSTRUMENTS } from './routing.mjs';
import { songLines } from './embedded-text.mjs';

const FOLLOWED = ['lanes', 'note-lanes', 'controls', 'mute', 'solo', 'outside', 'note-channels', 'instrument', 'subsong'];
const same = (n) => n;
const clamp = (n, low, high) => Math.min(high, Math.max(low, n));
const indentOf = (line) => line.length - line.trimStart().length;
const plain = (text) => (/^\d+$/.test(text) && Number(text) <= 2147483647 ? Number(text) : null);
const moved = (n, from, to) => (n === from ? to : from < to && n > from && n <= to ? n - 1 : from > to && n >= to && n < from ? n + 1 : n);

// what a command makes of the names: now[i] is the new name of what stood at place i, more are the names that it adds
function newNames(command, was, mode) {
  const set = (kind, at, name) => ({ kind, now: was[kind].map((old, i) => (i === at ? name : old)), more: [] });
  const add = (kind, name) => ({ kind, now: was[kind], more: [name ?? ''] });
  const isName = command.field === 'name', written = (command.name ?? null) !== null;
  switch (command.op) {
    case 'channel-add': return add('channel', command.name);
    case 'channel-duplicate': return add('channel', was.channel[command.channel - 1]);
    case 'channel-set': return written ? set('channel', command.channel - 1, command.name) : null;
    case 'sequence-add': return add('sequence', command.name);
    case 'sequence-set': return written ? set('sequence', command.sequence, command.name) : null;
    case 'instrument-add': return mode ? add('instrument', command.name) : null;
    case 'instrument-duplicate': return mode ? add('instrument', was.instrument[command.instrument - 1]) : null;
    case 'instrument-delete': return mode ? set('instrument', command.instrument - 1, '') : null;
    case 'instrument-set': return mode && isName ? set('instrument', command.instrument - 1, command.value) : null;
    case 'sample-add': return mode ? null : add('instrument', command.name);
    case 'sample-duplicate': return mode ? null : add('instrument', was.instrument[command.sample - 1]);
    case 'sample-delete': return mode ? null : set('instrument', command.sample - 1, '');
    case 'sample-set': return !mode && isName ? set('instrument', command.sample - 1, command.value) : null;
    default: return null;
  }
}

// How a list writes what it called by a name: by its new name, by its number when no name says any more which one is meant, null when it is gone, undefined when the
// module had no such name, or had it twice.
const naming = (was, now, more, number, first) => (name) => {
  const at = was.indexOf(name);
  if (at < 0 || was.lastIndexOf(name) !== at) return undefined;
  const to = number(at + first), next = now[at];
  if (to === null) return null;
  const called = [...now.filter((_, i) => number(i + first) !== null), ...more].filter((n) => n === next).length;
  return next !== '' && !/["\\]/.test(next) && called === 1 ? `"${next}"` : String(to);
};

/**
 * What a command makes of the numbers and names: { channel, instrument, plugin, sequence }, each from an old number to a new one or null when it is gone, and name, with
 * for channel, instrument and sequence how a list writes an old name now. Null when it changes none. In a module without instruments the cells name samples, so there
 * `ins:3` follows a sample. A sequence counts from 0, the others from 1.
 */
export function followNumbers(command, module) {
  const count = module.channels.length, mode = byInstruments(module), swap = (a, b) => (n) => (n === a ? b : n === b ? a : n);
  const numbers = (() => {
    switch (command.op) {
      case 'channel-add': return (command.at ?? null) !== null && command.at <= count ? { channel: (n) => (n >= command.at ? n + 1 : n) } : null;
      case 'channel-delete': return { channel: (n) => (n === command.channel ? null : n > command.channel ? n - 1 : n) };
      case 'channel-duplicate': return { channel: (n) => (n > command.channel ? n + 1 : n) };
      case 'channel-move': return command.to === command.channel ? null : { channel: (n) => moved(n, command.channel, clamp(command.to, 1, count)) };
      case 'instrument-move': return command.to === command.instrument ? null : { instrument: swap(command.instrument, command.to) };
      case 'sample-move': return command.to === command.sample || mode ? null : { instrument: swap(command.sample, command.to) };
      case 'plugin-move': return command.to === command.slot ? null : { plugin: swap(command.slot, command.to) };
      case 'plugin-delete': return { plugin: (n) => (n === command.slot ? null : n) };
      case 'sequence-delete': return { sequence: (n) => (n === command.sequence ? null : n > command.sequence ? n - 1 : n) };
      default: return null;
    }
  })();
  const names = (list) => (list ?? []).map((one) => one?.name ?? '');
  const was = { channel: names(module.channels), instrument: names(mode ? module.instruments : module.samples), sequence: names(module.sequences) };
  const other = newNames(command, was, mode);
  if (numbers === null && other === null) return null;
  const all = { channel: same, instrument: same, plugin: same, sequence: same, ...numbers };
  const name = (kind, first) => naming(was[kind], other?.kind === kind ? other.now : was[kind], other?.kind === kind ? other.more : [], all[kind], first);
  // moves: an old number or name is another one now; something that is only added leaves them alone
  return { ...all, moves: numbers !== null || other.more.length === 0, name: { channel: name('channel', 1), instrument: name('instrument', 1), sequence: name('sequence', 0) } };
}

/** The changes of the block's own lines, sorted and apart. headerLine counts from 0; numbers comes from followNumbers. */
export function followPatches(song, headerLine, numbers) {
  const patches = [], lines = songLines(song), next = (i) => (i + 1 < lines.length ? lines[i + 1].at : song.length);
  if (headerLine < 0 || headerLine >= lines.length) return patches;
  const at = asLines([lines[headerLine].text], 0);
  if (at.spread) {   // a block on one line: the same lines, each at its place in the line
    const block = at.lines.join('\n');
    return followPatches(block, 0, numbers).map((p) => {
      const before = block.slice(0, p.start), line = before.split('\n').length - 1, from = before.lastIndexOf('\n') + 1;
      const start = lines[headerLine].at + at.here(line, p.start - from).column;
      // a setting that goes away takes its line there; here it takes its own text and what stands between it and the next setting, or the closing brace. Both
      // ends are places in the line as it is written, so the indent of the block does not count
      return p.start === from ? { start, length: lines[headerLine].at + at.here(line + 1, 0).column - start, replacement: '' } : { ...p, start };
    });
  }
  const outer = indentOf(lines[headerLine].text);
  for (let i = headerLine + 1; i < lines.length; i++) {
    const { at, text: line } = lines[i], trimmed = line.trim(), indent = indentOf(line);
    if (trimmed === '}' && indent === outer) break;
    const word = trimmed.split(' ', 1)[0];
    if (trimmed.endsWith('{') || trimmed.includes(' {')) {
      let close = i;
      if (!trimmed.endsWith('}')) {
        while (close + 1 < lines.length && !(lines[close].text.trim() === '}' && indentOf(lines[close].text) === indent)) close++;
      }
      const label = trimmed.slice(word.length).trimStart().split(/[ {]/, 1)[0], number = plain(label);
      if ((word === 'channel' || word === 'plugin') && number !== null) {
        const to = numbers[word](number);
        if (to === null) patches.push({ start: at, length: next(close) - at, replacement: '' });
        else if (to !== number) patches.push({ start: at + line.indexOf(label, indent + word.length), length: label.length, replacement: String(to) });
      }
      i = close;
      continue;
    }
    if (!FOLLOWED.includes(word)) continue;
    const value = withoutTrailing(line.slice(indent + word.length)), old = value.trim(), changed = followValue(word, old, numbers);
    if (changed === old) continue;
    // a list that names nothing any more goes away with its line
    if (changed === '') patches.push({ start: at, length: next(i) - at, replacement: '' });
    else patches.push({ start: at + indent + word.length + indentOf(value), length: old.length, replacement: changed });
  }
  return patches;
}

/** One list with its new numbers and names; a lane that has nothing left is left out. */
export function followValue(word, value, numbers) {
  const { channel, instrument } = numbers;
  if (word === 'subsong') return subsongOf(value, numbers);
  if (word === 'mute' || word === 'solo') {
    // a value that is no list is one name, also without quotes
    const to = /^[^\d"+:=][^"+:=]*$/.test(value) ? numbers.name.channel(value) : undefined;
    if (to !== undefined) return to === null ? '' : to === `"${value}"` ? value : to;
  }
  if (word === 'mute' || word === 'solo' || word === 'outside') return listOf(value, numbers);
  if (word === 'instrument') {
    const one = plain(value.replace(/^"+|"+$/g, '')), other = one === null ? null : instrument(one);
    return other !== null && other !== one ? String(other) : value;
  }
  const kept = [];
  for (const piece of split(value, ' ')) {
    const equals = piece.indexOf('=');
    if (equals < 0) { kept.push(piece); continue; }
    const port = piece.slice(0, equals), what = piece.slice(equals + 1);
    if (word === 'note-channels') {
      const own = port.length > 3 ? plain(port.slice(3).replace(/^:+/, '')) : null, to = own === null ? null : instrument(own);
      if (own === null) kept.push(piece);
      else if (to !== null) kept.push(to === own ? piece : `ins${to}=${what}`);
    } else if (word === 'controls') {
      const parts = what.split(':'), own = parts.length === 2 && ['volume', 'pan', 'macro'].includes(parts[0].toLowerCase()) ? plain(parts[1]) : null;
      const to = own === null ? null : channel(own);
      if (own === null) kept.push(piece);
      else if (to !== null) kept.push(`${port}=${parts[0]}:${to}`);
    } else {
      const list = listOf(what, numbers);
      if (list !== '') kept.push(`${port}=${list}`);
    }
  }
  return kept.join(' ');
}

// a value in quotes is a name first, as the settings read it
function subsongOf(value, numbers) {
  const text = value.replace(/^"+|"+$/g, ''), number = plain(text), to = number === null || value.startsWith('"') ? numbers.name.sequence(text) : undefined;
  if (to !== undefined) return to === null ? '' : to === `"${text}"` ? value : to;
  const next = number === null ? undefined : numbers.sequence(number);
  return next === undefined || next === number ? value : next === null ? '' : String(next);
}

// "1+3..4+ins:2" with new numbers: the ranges are taken apart and put together again where the numbers follow each other
function listOf(text, numbers) {
  const done = [];
  let run = [], kind = '', changed = false;
  const flush = () => {
    run.sort((a, b) => a - b);
    for (let i = 0; i < run.length; i++) {
      const from = i;
      while (i + 1 < run.length && run[i + 1] === run[i] + 1) i++;
      done.push(kind + (i === from ? run[i] : `${run[from]}..${run[i]}`));
    }
    run = [];
  };
  for (const piece of split(text, '+')) {
    const ins = piece.slice(0, 4).toLowerCase() === 'ins:', ends = (ins ? piece.slice(4) : piece).split('..');
    const from = plain(ends[0]), to = plain(ends.at(-1));
    if (ends.length > 2 || from === null || to === null || to < from || to > MOST_INSTRUMENTS) {
      flush();
      const name = /^"([^"]+)"$/.exec(ins ? piece.slice(4) : piece), to = name ? numbers.name[ins ? 'instrument' : 'channel'](name[1]) : undefined;
      const now = to === undefined ? piece : to === null ? null : (ins ? piece.slice(0, 4) : '') + to;
      if (now !== piece) changed = true;
      if (now !== null) done.push(now);
      continue;
    }
    const own = ins ? 'ins:' : '';
    if (own !== kind) flush();
    kind = own;
    for (let n = from; n <= to; n++) {
      const next = (ins ? numbers.instrument : numbers.channel)(n);
      if (next !== n) changed = true;
      if (next !== null && !run.includes(next)) run.push(next);
    }
  }
  flush();
  return changed ? done.join('+') : text;
}

// splits outside quotes
function split(text, at) {
  const pieces = [];
  let piece = '', quoted = false;
  for (const c of text) {
    // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
    if (c === '"') quoted = !quoted;
    if (quoted || (c !== at && !(at === ' ' && c === '\t'))) { piece += c; continue; }
    if (piece !== '') pieces.push(piece.trim());
    piece = '';
  }
  if (piece !== '') pieces.push(piece.trim());
  return pieces;
}
