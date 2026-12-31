// The one reader of the lists of a tracker block (lanes, note-lanes, controls, mute, solo, outside, note-channels): the twin of src/Ample.Language/TrackerRouting.cs,
// tested with the same corpus (spec-tests/tracker-block/routing.json). Without the names of a module it reads the form only.
import { escapesFrom4 } from '../quotes.mjs';

export const MOST_CHANNELS = 128;
/** Whether the cells of a module name instruments; they name samples in a module that plays samples, and in one that could have instruments and has none. */
export const byInstruments = (module) => module?.profile?.instrumentMode === true && module.instruments.length > 0;

export const MOST_INSTRUMENTS = 999;
export const LANES = 8;
export const SMALL_OUTPUTS = 4;
export const ROUTING_PARAMETERS = ['lanes', 'note-lanes', 'controls', 'mute', 'solo', 'outside', 'note-channels'];

const GRAMMAR = 'Write numbers (3), ranges (3..6), instruments (ins:4), names in quotes, all or rest, joined with +.';
const isWordChar = (c) => /[\p{L}\p{Nd}]/u.test(c);

/** The value without the comment at the end of its line (twin of Comments.WithoutTrailing). */
export function withoutTrailing(text) {
  let quoted = false;
  for (let k = 0; k < text.length; k++) {
    if (escapesFrom4(text, k, quoted)) { k++; continue; }
    if (text[k] === '"') quoted = !quoted;
    else if (!quoted && text[k] === '#' && !(k > 0 && isWordChar(text[k - 1]))) return text.slice(0, k).trimEnd();
  }
  return text;
}

/** A whole number written in digits only, inside its range, or null. */
export function digits(text, most, lowest = 1) {
  if (!/^[0-9]{1,10}$/.test(text)) return null;
  const n = Number(text);
  return n >= lowest && n <= most && n <= 2147483647 ? n : null;
}

// splits outside quotes; a tab is a space
function split(text, at) {
  const pieces = [];
  let start = 0, quoted = false;
  for (let i = 0; i <= text.length; i++) {
    // quotes-ok: a list of a tracker block has no escape: a name with a quote in it is never written
    if (i < text.length && text[i] === '"') quoted = !quoted;
    if (i < text.length && (quoted || (text[i] !== at && !(at === ' ' && text[i] === '\t')))) continue;
    pieces.push(text.slice(start, i).trim());
    start = i + 1;
  }
  return pieces;
}
const words = (text) => split(text, ' ').filter((p) => p.length > 0);

export const isInstrument = (item) => item.kind === 'instruments' || item.kind === 'instrument-name';

function readItem(piece) {
  const low = piece.toLowerCase();
  if (low === 'all') return { kind: 'all', from: 0, to: 0, name: '' };
  if (low === 'rest') return { kind: 'rest', from: 0, to: 0, name: '' };
  const instrument = low.startsWith('ins:');
  const what = instrument ? piece.slice(4) : piece;
  if (what.length > 2 && what[0] === '"' && what[what.length - 1] === '"') {
    return { kind: instrument ? 'instrument-name' : 'channel-name', from: 0, to: 0, name: what.slice(1, -1) };
  }
  const dots = what.indexOf('..'), most = instrument ? MOST_INSTRUMENTS : MOST_CHANNELS;
  const from = digits(dots < 0 ? what : what.slice(0, dots), most);
  if (from === null) return null;
  const to = dots < 0 ? from : digits(what.slice(dots + 2), most);
  return to === null || to < from ? null : { kind: instrument ? 'instruments' : 'channels', from, to, name: '' };
}

class Reader {
  constructor(names, problems) { this.names = names; this.problems = problems; }

  say(code, parameter, text, message) { this.problems.push({ code, parameter, text, message }); }

  bad(parameter, text, message) { this.say('AMP7105', parameter, text, `${message} ${GRAMMAR}`); }

  missing(parameter, piece, what, number, count) {
    this.say('AMP7106', parameter, piece, `There is no ${what} ${number}: the module has ${count}.`);
  }

  // "lane1=1+2 lane2=rest" as [number, list]
  lines(parameter, port, count, text) {
    const found = [];
    for (const piece of words(text)) {
      const equals = piece.indexOf('=');
      const number = equals > port.length && piece.toLowerCase().startsWith(port) ? digits(piece.slice(port.length, equals), count) : null;
      if (number !== null) found.push([number, piece.slice(equals + 1)]);
      else this.bad(parameter, piece, `"${piece}" does not say what ${port}1 to ${port}${count} carry (${port}1=1+2).`);
    }
    return found;
  }

  known(parameter, piece, item) {
    if (item.kind === 'all' || item.kind === 'rest') return true;
    const what = isInstrument(item) ? 'instrument' : 'channel';
    const list = isInstrument(item) ? this.names.instruments : this.names.channels;
    if (item.name === '') {
      if (item.to <= list.length) return true;
      this.missing(parameter, piece, what, item.to, list.length);
      return false;
    }
    const found = list.filter((n) => n === item.name).length;
    if (found === 1) return true;
    if (found === 0) this.say('AMP7106', parameter, piece, `There is no ${what} called "${item.name}" in the module.`);
    else this.say('AMP7107', parameter, piece, `${found} ${what}s are called "${item.name}": use the number.`);
    return false;
  }

  // null: it could not be read, and a problem says why
  list(parameter, text, instrumentsOnly, rest) {
    const items = [];
    for (const piece of split(text, '+')) {
      const item = readItem(piece);
      if (item === null) {
        this.bad(parameter, piece, piece === '' ? 'An item is missing.' : `"${piece}" is no channel or instrument.`);
        return null;
      }
      if (item.kind === 'rest' && (!rest || items.some((i) => i.kind === 'rest'))) {
        this.bad(parameter, piece, rest ? 'rest is there twice.' : `${parameter} has no rest: name the channels.`);
        return null;
      }
      if (instrumentsOnly && !isInstrument(item)) {
        this.bad(parameter, piece, `${parameter} takes instruments (ins:4), not channels.`);
        return null;
      }
      if (this.names && !this.known(parameter, piece, item)) return null;
      items.push(item);
    }
    return items;
  }

  outputs(parameter, port, count, text, oneEach) {
    const outputs = new Map();
    for (const [number, source] of this.lines(parameter, port, count, text)) {
      if (outputs.has(number)) { this.bad(parameter, `${port}${number}`, `${port}${number} is there twice.`); continue; }
      const items = this.list(parameter, source, false, true);
      if (items && items.length > 0) outputs.set(number, items);
    }
    if ([...outputs.values()].filter((o) => o.some((i) => i.kind === 'rest')).length > 1) this.bad(parameter, 'rest', 'rest is there twice.');
    if (oneEach) this.overlap(parameter, port, outputs);
    return outputs;
  }

  // a channel or an instrument sounds on one lane; a lane with all is the whole sound and takes nothing away from another
  overlap(parameter, port, outputs) {
    const taken = new Map();
    for (const number of [...outputs.keys()].sort((a, b) => a - b)) {
      const items = outputs.get(number);
      if (items.some((i) => i.kind === 'all')) continue;
      for (const item of items.filter((i) => i.kind !== 'rest')) {
        const from = Math.max(1, item.from), to = Math.max(from, item.to);
        for (let n = from; n <= to; n++) {
          const key = `${isInstrument(item)}|${item.name ? 0 : n}|${item.name}`;
          if (!taken.has(key)) { taken.set(key, number); continue; }
          if (taken.get(key) === number) continue;
          const what = (isInstrument(item) ? 'instrument ' : 'channel ') + (item.name ? `"${item.name}"` : n);
          this.bad(parameter, `${port}${number}`, `${what} is in ${port}${taken.get(key)} and in ${port}${number}; it can sound on one lane.`);
          break;
        }
      }
    }
  }

  controls(text) {
    const controls = new Map();
    for (const [number, source] of this.lines('controls', 'control', SMALL_OUTPUTS, text)) {
      const parts = source.split(':'), kind = parts[0].toLowerCase();
      let a = 0, b = 0, ok = false;
      if (kind === 'row' || kind === 'beat' || kind === 'global') ok = parts.length === 1;
      else if (kind === 'volume' || kind === 'pan' || kind === 'macro') ok = parts.length === 2 && (a = digits(parts[1], MOST_CHANNELS)) !== null;
      else if (kind === 'plugin') ok = parts.length === 3 && (a = digits(parts[1], 250)) !== null && (b = digits(parts[2], 65535, 0)) !== null;
      if (!ok) {
        const forms = 'A control follows volume:3, pan:3, macro:3 (a channel), row, beat, global or plugin:1:12 (a slot and a parameter).';
        this.say('AMP7105', 'controls', source, `"${source}" is no source of a control. ${forms}`);
      } else if (controls.has(number)) {
        this.say('AMP7105', 'controls', `control${number}`, `control${number} is there twice.`);
      } else {
        controls.set(number, { kind, a, b });
        if (['volume', 'pan', 'macro'].includes(kind) && this.names && a > this.names.channels.length) {
          this.say('AMP7106', 'controls', source, `There is no channel ${a}: the module has ${this.names.channels.length}.`);
        }
      }
    }
    return controls;
  }

  channels(text) {
    const channels = new Map();
    for (const piece of words(text)) {
      const equals = piece.indexOf('=');
      const instrument = equals > 3 && piece.toLowerCase().startsWith('ins') ? digits(piece.slice(3, equals).replace(/^:+/, ''), MOST_INSTRUMENTS) : null;
      const channel = instrument === null ? null : digits(piece.slice(equals + 1), 16);
      if (channel === null || channels.has(instrument)) {
        this.say('AMP7105', 'note-channels', piece, `"${piece}" gives no instrument a MIDI channel. Write ins2=10, each instrument once and a channel from 1 to 16.`);
        continue;
      }
      channels.set(instrument, channel);
      if (this.names && instrument > this.names.instruments.length) this.missing('note-channels', piece, 'instrument', instrument, this.names.instruments.length);
    }
    return channels;
  }

  // one list without an output before it; quotes around the whole value are gone in an ample 2 song, so a value that is no list is one name
  plain(parameter, text, instrumentsOnly) {
    if (text === '') return [];
    let tried = [];
    let items = new Reader(this.names, tried).list(parameter, text, instrumentsOnly, false);
    if (items === null && !instrumentsOnly && !/[+":=]/.test(text) && !/^[0-9]/.test(text)) {
      tried = [];
      items = new Reader(this.names, tried).list(parameter, `"${text}"`, instrumentsOnly, false);
    }
    this.problems.push(...tried);
    return items ?? [];
  }
}

/** What the lists of a tracker block say. `value(name)` gives the text of a parameter or null; `names` is { channels, instruments } of the module, or null. */
export function parseRouting(value, names, problems) {
  const read = new Reader(names ?? null, problems);
  const text = (name) => withoutTrailing(value(name) ?? '').trim();
  const routing = new TrackerRouting(names ?? null);
  routing.lanes = read.outputs('lanes', 'lane', LANES, text('lanes'), true);
  routing.noteLanes = read.outputs('note-lanes', 'notes', SMALL_OUTPUTS, text('note-lanes'), false);
  routing.controls = read.controls(text('controls'));
  routing.mute = read.plain('mute', text('mute'), false);
  routing.solo = read.plain('solo', text('solo'), false);
  routing.outside = read.plain('outside', text('outside'), true);
  routing.noteChannels = read.channels(text('note-channels'));
  if (routing.solo.some(isInstrument) && routing.solo.some((i) => i.kind === 'channels' || i.kind === 'channel-name')) {
    problems.push({ code: 'AMP7105', parameter: 'solo', text: text('solo'), message: 'solo takes channels or instruments, not both.' });
    routing.solo = [];
  }
  return routing;
}

const range = (from, to, count) => Array.from({ length: Math.max(0, Math.min(to, count) - from + 1) }, (_, i) => from + i);

export class TrackerRouting {
  constructor(names) {
    this.names = names;
    this.lanes = new Map(); this.noteLanes = new Map(); this.controls = new Map(); this.noteChannels = new Map();
    this.mute = []; this.solo = []; this.outside = [];
  }

  #named(list, name, count) {
    const at = (list ?? []).indexOf(name);
    return at >= 0 && at < count ? [at + 1] : [];
  }

  #channelsOf(item, count) {
    if (item.kind === 'all') return range(1, count, count);
    if (item.kind === 'channels') return range(item.from, item.to, count);
    return item.kind === 'channel-name' ? this.#named(this.names?.channels, item.name, count) : [];
  }

  #instrumentsOf(item, count) {
    if (item.kind === 'instruments') return range(item.from, item.to, count);
    return item.kind === 'instrument-name' ? this.#named(this.names?.instruments, item.name, count) : [];
  }

  #numbered() { return [...this.lanes].filter(([n]) => !this.isWhole(n)).sort((a, b) => a[0] - b[0]); }

  /** Whether a lane has everything (lane6=all): the same sound as the audio output. */
  isWhole(lane) { return (this.lanes.get(lane) ?? []).some((i) => i.kind === 'all'); }

  /** The lane of every channel: 0 when no lane has it. */
  laneOfChannel(channels) {
    const lane = new Array(channels).fill(0);
    for (const [number, items] of this.#numbered()) for (const i of items) for (const c of this.#channelsOf(i, channels)) lane[c - 1] = number;
    const rest = [...this.lanes].find(([, items]) => items.some((i) => i.kind === 'rest'))?.[0] ?? 0;
    return lane.map((l) => (l === 0 ? rest : l));
  }

  /** The lane of every instrument: 0 when it goes with its channel. */
  laneOfInstrument(instruments) {
    const lane = new Array(instruments).fill(0);
    for (const [number, items] of this.#numbered()) for (const i of items) for (const n of this.#instrumentsOf(i, instruments)) lane[n - 1] = number;
    return lane;
  }

  #holds(item, channel, instrument) {
    if (item.kind === 'channels') return channel >= item.from && channel <= item.to;
    if (item.kind === 'instruments') return instrument >= item.from && instrument <= item.to;
    if (item.kind === 'channel-name') return this.#channelsOf(item, MOST_CHANNELS).includes(channel);
    return item.kind === 'instrument-name' && this.#instrumentsOf(item, MOST_INSTRUMENTS).includes(instrument);
  }

  /** Whether a note goes to one of the outputs notes1 to notes4. */
  takesNote(output, channel, instrument) {
    const items = this.noteLanes.get(output);
    if (!items) return false;
    if (items.some((i) => i.kind === 'all' || this.#holds(i, channel, instrument))) return true;
    return items.some((i) => i.kind === 'rest')
      && ![...this.noteLanes].some(([n, other]) => n !== output && other.some((i) => this.#holds(i, channel, instrument)));
  }

  /** The numbers of the channels of a list, sorted and once each. */
  channelNumbers(items, channels) { return [...new Set(items.flatMap((i) => this.#channelsOf(i, channels)))].sort((a, b) => a - b); }

  /** The numbers of the instruments of a list. */
  instrumentNumbers(items, instruments) { return [...new Set(items.flatMap((i) => this.#instrumentsOf(i, instruments)))].sort((a, b) => a - b); }

  /** The MIDI channel (1 to 16) an instrument has on the notes outputs. */
  midiChannelOf(instrument) { return this.noteChannels.get(instrument) ?? ((Math.max(1, instrument) - 1) % 16) + 1; }

  /** The instrument that plays the notes of a MIDI channel on the notes input. */
  instrumentOf(channel, otherwise) {
    const own = [...this.noteChannels].filter(([, c]) => c === channel).map(([i]) => i);
    return own.length > 0 ? Math.min(...own) : otherwise;
  }
}
