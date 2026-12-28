// The one reader of the parameters of a tracker block in the browser: the twin of src/Ample.Audio/Tracker/TrackerSettings.cs, tested with the same corpus
// (spec-tests/tracker-block/settings.json).
import { TrackerPlayer, trackerTimeline } from '../tracker/index.mjs';
import { TrackerEffect } from '../tracker/model/cell.mjs';
import { TempoMode } from '../tracker/model/profile.mjs';
import { rational } from '../tracker/model/rational.mjs';
import { TrackerTicks } from '../tracker/playing/options.mjs';
import { normalizeUnit } from '../unit-values.mjs';
import { CONTROL, isCurve } from './controls.mjs';
import { byInstruments, digits, isInstrument, parseRouting, withoutTrailing } from './routing.mjs';
import { steadyFrom, tempoMapOf } from './tempo-map.mjs';
import { bpmOf, factorInRange, fitRational, showBpm, TEMPO_UNIT } from './tempo.mjs';

/** The most frames of a module that ends by itself. */
export const MOST_FRAMES = 2 ** 28;
export const LEAST_GAIN = -6000;
export const MOST_GAIN = 1200;
const INTERPOLATIONS = ['song', 'none', 'linear', 'cubic', 'sinc8', 'amiga500', 'amiga1200'];
const RAMPINGS = ['song', 'off', 'short', 'long'];
const TICKS = ['exact', 'openmpt'];
const TAIL = { Cut: 0, Ring: 1 };
const CHANNEL_VALUES = [
  ['gain', CONTROL.Gain, 'dB', LEAST_GAIN, MOST_GAIN], ['pan', CONTROL.Pan, null, -10_000, 10_000],
  ['pitch', CONTROL.Pitch, 'cents', -240_000, 240_000], ['cutoff', CONTROL.Cutoff, null, 0, 12_700],
];
const clamp = (v, min, max) => Math.max(min, Math.min(max, v));
const plain = (text) => {
  let t = withoutTrailing(String(text ?? '')).trim();
  while (t.startsWith('"')) t = t.slice(1);
  while (t.endsWith('"')) t = t.slice(0, -1);
  return t.trim();
};

/** A number with the unit of its setting in hundredths, rounded half away from zero, or null. */
export function hundredthsOf(text, unit) {
  let t = plain(normalizeUnit(plain(text), unit));
  if (unit && t.toLowerCase().endsWith(unit.toLowerCase())) t = t.slice(0, -unit.length).trim();
  const m = /^([+-]?)(\d*)(?:\.(\d*))?$/.exec(t);
  if (!m || (m[2] + (m[3] ?? '')).length === 0) return null;
  const decimals = (m[3] ?? '').padEnd(3, '0'), whole = Number(m[2] || '0') * 100 + Number(decimals.slice(0, 2)) + (decimals[2] >= '5' ? 1 : 0);
  if (Number(`${m[2] || '0'}.${m[3] ?? ''}`) > 1_000_000) return null;
  return m[1] === '-' && whole !== 0 ? -whole : whole;
}

/** The words of 64 bits that the core takes for a set of numbers from 1, as BigInt; none for an empty set. */
export function bitWords(numbers, count) {
  if (numbers.length === 0) return [];
  const words = new Array(Math.trunc((count + 63) / 64)).fill(0n);
  for (const n of numbers) words[Math.trunc((n - 1) / 64)] |= 1n << BigInt((n - 1) % 64);
  return words;
}

class Reader {
  constructor(block, loaded, clock, limits, token) {
    this.block = block; this.module = loaded.module; this.loaded = loaded; this.clock = clock; this.limits = limits; this.token = token;
    this.problems = []; this.warnings = []; this.sequenceNow = 0;
  }

  get instruments() { return byInstruments(this.module) ? this.module.instruments.length : this.module.samples.length; }
  value(name) { return plain(this.block.params?.[name]); }
  text(name, otherwise) { const v = this.value(name); return v.length === 0 ? otherwise : v; }
  wrong(code, parameter, text, message) { this.problems.push({ code, parameter, text, message }); }

  number(name, unit, otherwise, min, max) {
    const value = this.value(name);
    if (value.length === 0) return otherwise;
    const number = hundredthsOf(value, unit);
    if (number !== null) return clamp(number, min, max);
    this.wrong('AMP5371', name, value, `${name} "${value}" is not a number${unit === null ? '.' : ` of ${unit}.`}`);
    return otherwise;
  }

  choice(name, words) { return Math.max(0, words.indexOf(this.text(name, 'song').toLowerCase())); }

  sequence() {
    const text = this.value('subsong');
    if (text.length === 0) return 0;
    const count = this.module.sequences.length, quoted = String(this.block.written?.subsong ?? this.block.params.subsong).trimStart().startsWith('"');
    const named = this.module.sequences.flatMap((s, i) => (s.name === text ? [i] : []));
    const at = digits(text, 2147483647, 0);
    if (at !== null && !(quoted && named.length > 0)) {
      if (at < count) return at;
      this.wrong('AMP7106', 'subsong', text, count === 1 ? `There is no subsong ${text}: the module has only 0.` : `There is no subsong ${text}: the module has 0 to ${count - 1}.`);
      return 0;
    }
    if (named.length === 1) return named[0];
    if (named.length > 1) this.wrong('AMP7107', 'subsong', text, `The module has ${named.length} subsongs called "${text}"; write its number, 0 to ${count - 1}.`);
    else this.wrong('AMP7106', 'subsong', text, `The module has no subsong called "${text}".`);
    return 0;
  }

  place(name, otherwise) {
    const text = this.value(name);
    if (text.length === 0) return otherwise;
    const parts = text.split(':'), order = digits(parts[0], 2147483647, 0), row = parts.length === 1 ? 0 : digits(parts[1], 2147483647, 0);
    if (parts.length > 2 || order === null || row === null) {
      this.wrong('AMP7105', name, text, `${name} "${text}" is not a place: write an order (4), or an order and a row (4:32).`);
      return otherwise;
    }
    const { sequences, patterns } = this.module;
    const orders = sequences.length === 0 ? [] : sequences[Math.min(this.sequenceNow, sequences.length - 1)].orders;
    if (order >= orders.length && !(name === 'stop' && order === orders.length && row === 0)) {
      this.wrong('AMP7106', name, text, orders.length === 1 ? `${name} ${text}: the order list has only order 0.` : `${name} ${text}: the order list has the orders 0 to ${orders.length - 1}.`);
      return otherwise;
    }
    const rows = order < orders.length && orders[order] < patterns.length ? patterns[orders[order]].rows : 0;
    if (row > 0 && row >= rows) {
      this.wrong('AMP7106', name, text, `${name} ${text}: the pattern at order ${order} has ${rows === 0 ? 'no rows.' : `the rows 0 to ${rows - 1}.`}`);
      return otherwise;
    }
    return [order, row];
  }

  sections(kind) { return (this.block.sections ?? []).filter((s) => s.kind === kind); }
  static numberOf(section) { return digits(String(section.label ?? ''), 2147483647, 0) ?? 0; }
  static option(section, name) { return plain(section.params?.[name]); }

  silent(routing) {
    const count = this.instruments, off = new Set(routing.instrumentNumbers([...routing.mute, ...routing.outside], count));
    const only = routing.instrumentNumbers(routing.solo, count);
    if (only.length > 0) for (let i = 1; i <= count; i++) if (!only.includes(i)) off.add(i);
    return [...off].sort((a, b) => a - b);
  }

  noteInstrument(connected) {
    const number = Math.trunc(this.number('instrument', null, 100, 100, 99_900) / 100);
    if (connected && this.text('play', 'auto') !== 'patterns' && number > this.instruments) {
      this.wrong('AMP7106', 'instrument', this.value('instrument'), `There is no instrument ${number}: the module has ${this.instruments}.`);
    }
    return number;
  }

  firstTempo(options) {
    const { profile, sequences, patterns } = this.module;
    if (this.problems.length > 0 || sequences.length === 0) return bpmOf(profile.tempo, 125 * TEMPO_UNIT, 6, profile.rowsPerBeat);
    const plan = TrackerPlayer.prepare(this.module, { ...options, maxFrames: 1, repeats: 0, playPatterns: true }, this.limits, this.token);
    const row = trackerTimeline.rows(plan, this.token)[0] ?? null, sequence = sequences[options.sequence];
    const tempo = row ? row.tempoTenThousandths : sequence.tempo, speed = row ? row.speed : sequence.speed;
    this.tempoNow = tempo;
    const own = row && row.pattern < patterns.length ? patterns[row.pattern].rowsPerBeat : 0;
    return bpmOf(profile.tempo, Math.max(1, tempo), speed, own > 0 ? own : profile.rowsPerBeat);
  }

  changesTempo(options) {
    let first = true;
    for (const order of new Set([...this.module.sequences[options.sequence].orders].slice(options.startOrder))) {
      const pattern = this.module.patterns[order];
      if (!pattern) continue;
      const from = first ? (options.startRow + 1) * pattern.channels : 0;
      first = false;
      for (let i = from; i < pattern.cells.length; i++) if (pattern.cells[i].effect === TrackerEffect.Tempo) return true;
    }
    return false;
  }

  factors(options, clock = this.clock) {
    const tempo = this.text('tempo', 'original'), speed = this.number('speed', '%', 10_000, 2_500, 40_000);
    const [first, under] = this.rowTempo ??= this.firstTempo(options);   // the same for every placement
    let up = BigInt(speed), down = 10_000n;
    if (tempo !== 'original') {
      const bpm = tempo === 'song' ? null : hundredthsOf(tempo, 'bpm');
      if (tempo !== 'song' && bpm === null) this.wrong('AMP5371', 'tempo', tempo, `tempo "${tempo}" is not original, song or a number of bpm.`);
      else {
        up *= BigInt(tempo === 'song' ? clock.tempoMilli * 10 : clamp(bpm, 2_000, 99_900) * 100) * under;
        down *= first;
      }
    }
    if (!factorInRange(up, down)) {
      const s = BigInt(speed), low = showBpm(first * 10_000n, under * 4n * s), high = showBpm(first * 40_000n, under * s), own = showBpm(first, under);
      const percent = String(Math.round(speed) / 100);
      this.wrong('AMP5813', tempo === 'original' ? 'speed' : 'tempo', tempo, `The module plays at ${own} bpm; with speed ${percent} % its tempo can be ${low} to ${high} bpm.`);
      return own;
    }
    const factor = fitRational(up, down);
    options.tempoFactor = factor;
    const pitchToo = this.text('varispeed', 'off') === 'on';
    options.pitchFactor = pitchToo ? factor : rational(1, 1);
    options.tempoMap = tempo === 'song' ? tempoMapOf(clock.song) : [];
    options.tempoMapMovesPitch = pitchToo && options.tempoMap.length > 0;
    if (tempo !== 'original' && clock === this.clock && this.changesTempo(options)) {
      this.warnings.push({ code: 'AMP7112', parameter: 'tempo', text: tempo, message: 'The module changes its tempo while it plays; those changes move along in the same ratio.' });
    }
    if (tempo === 'song') this.runsAhead(options);
    return showBpm(first * BigInt(factor.numerator), under * BigInt(factor.denominator));
  }

  // ticks of whole frames do not keep the tempo of the song: how much the module runs ahead of it. The modern tempo loses nothing. A tick is cut at the first tempo and then
  // follows the later ones of the song (OuterClock), so this share holds for the whole placement. Said once, for the first placement that loses something.
  runsAhead(options) {
    const { tempo } = this.module.profile;
    if (options.ticks !== TrackerTicks.OpenMpt || !options.playPatterns || tempo === TempoMode.Modern || this.problems.length > 0
      || this.module.sequences.length === 0 || this.warnings.some((w) => w.code === 'AMP7117')) return;
    const over = BigInt(options.sampleRate) * (tempo === TempoMode.Alternative ? 10_000n : 25_000n) * BigInt(options.tempoFactor.denominator);
    const down = BigInt(Math.max(1, this.tempoNow)) * BigInt(options.tempoFactor.numerator), whole = over / down * down, lost = over - whole;
    if (whole === 0n || (lost === 0n && !this.changesTempo(options))) return;
    const how = lost === 0n ? 'it can run ahead from its first change of tempo on.' : `at its first tempo it runs ${showBpm(lost * 1_000_000n, whole)} % ahead.`;
    this.warnings.push({ code: 'AMP7117', parameter: 'ticks', text: 'openmpt', message: `With ticks openmpt the module does not stay with the tempo of the song: ${how}` });
  }

  add(values, channel, what, name, text, unit, min, max) {
    if (text.length === 0) return;
    if (isCurve(text)) { values.push({ channel, what, text: normalizeUnit(text, unit), value: 0, min, max }); return; }
    const number = hundredthsOf(text, unit);
    if (number === null) this.wrong('AMP5371', name, text, `${name} "${text}" is not a number${unit === null ? '.' : ` of ${unit}.`}`);
    else if (clamp(number, min, max) !== 0) values.push({ channel, what, text: null, value: clamp(number, min, max), min, max });
  }

  controls() {
    const values = [], channels = this.module.channels.length;
    this.add(values, 0, CONTROL.Pitch, 'pitch', this.value('pitch'), 'st', -2_400, 2_400);
    for (const section of this.sections('channel')) {
      const channel = Reader.numberOf(section);
      if (channel < 1 || channel > channels) {
        this.wrong('AMP7106', 'channel', String(section.label ?? ''), `There is no channel ${section.label ?? ''}: the module has ${channels}.`);
        continue;
      }
      for (const [name, what, unit, min, max] of CHANNEL_VALUES) this.add(values, channel, what, name, Reader.option(section, name), unit, min, max);
    }
    return values;
  }

  plugins() {
    const lines = [];
    for (const section of this.sections('plugin')) {
      const slot = Reader.numberOf(section);
      if (!this.module.plugins.some((p) => p.slot === slot)) {
        this.wrong('AMP7106', 'plugin', String(section.label ?? ''), `The module has no plugin in slot ${section.label ?? ''}.`);
        continue;
      }
      const mix = hundredthsOf(Reader.option(section, 'mix'), '%');
      lines.push({
        slot, id: Reader.option(section, 'id'), state: Reader.option(section, 'state'), enabled: Reader.option(section, 'enabled') !== 'off',
        mix: mix === null ? 10_000 : clamp(mix, 0, 10_000),
      });
    }
    return lines;
  }

  // the options of every placement when each begins the module again and the tempo of the song changes; none when one holds for all
  each(bare, options, places) {
    const song = this.clock.song;
    if (!places?.restart || places.parts.length < 2 || steadyFrom(song) <= 0) return [];
    return places.parts.map(({ start }, i) => {
      if (i === 0 || this.problems.length > 0) return options;
      const own = song.from(song.barAt(start)), there = { ...bare };
      this.factors(there, { ...this.clock, song: own, tempoMilli: Math.round(own.tempoAt(0) * 1000) });
      return there;
    });
  }

  read(frames, places = null) {
    const routing = parseRouting((p) => this.block.params?.[p] ?? null, this.loaded.names, this.problems), channels = this.module.channels.length;
    const sequence = this.sequence();
    this.sequenceNow = sequence;
    const loop = this.text('end', 'stop') === 'loop';
    const [startOrder, startRow] = this.place('start', [0, 0]), [endOrder, endRow] = this.place('stop', [-1, 0]);
    const tail = this.number('tail', 's', 0, 0, 3000), notes = this.block.notes === true, play = this.text('play', 'auto');
    const muted = this.sections('channel').filter((s) => Reader.option(s, 'mute') === 'on').map(Reader.numberOf).filter((n) => n > 0 && n <= channels);
    const mutedChannels = [...new Set([...routing.channelNumbers(routing.mute, channels), ...muted])].sort((a, b) => a - b);
    const soloChannels = routing.solo.some(isInstrument) ? [] : routing.channelNumbers(routing.solo, channels), silent = this.silent(routing);
    const seedText = this.text('seed', '0'), seed = /^\d+$/.test(seedText) && BigInt(seedText) <= 0xFFFFFFFFFFFFFFFFn ? BigInt(seedText) : 0n;
    const repeats = loop ? -1 : Math.trunc(this.number('repeats', null, 0, 0, 9900) / 100);
    const options = {
      sampleRate: this.clock.rate, sequence, startOrder, startRow, endOrder, endRow, repeats,
      maxFrames: loop ? clamp(frames, 1, MOST_FRAMES) : MOST_FRAMES,
      tail: tail === 0 || loop ? TAIL.Cut : TAIL.Ring, tailSeconds: loop ? 0 : Math.trunc((tail + 99) / 100),
      profile: this.text('profile', 'auto'),
      interpolation: this.choice('interpolation', INTERPOLATIONS), ramping: this.choice('ramping', RAMPINGS), ticks: this.choice('ticks', TICKS),
      stereoSeparation: Math.trunc(this.number('separation', '%', 10_000, 0, 20_000) / 100), seed,
      laneOfChannel: routing.laneOfChannel(channels), laneOfInstrument: routing.laneOfInstrument(this.instruments), notes: [],
      playPatterns: play === 'patterns' || play === 'both' || (play !== 'notes' && !notes),
      silentInstruments: bitWords(silent, this.instruments), mutedChannels: bitWords(mutedChannels, channels), soloChannels: bitWords(soloChannels, channels),
      tempoFactor: rational(1, 1), pitchFactor: rational(1, 1),
    };
    const bare = { ...options }, firstTempo = this.factors(options), each = this.each(bare, options, places), gain = this.value('gain'), moves = isCurve(gain);
    return {
      options, each, routing, clock: this.clock, gainText: moves ? normalizeUnit(gain, 'dB') : null, gain: moves ? 0 : this.number('gain', 'dB', 0, LEAST_GAIN, MOST_GAIN),
      controls: this.controls(), placement: this.text('placements', 'continue') === 'restart' ? 'restart' : 'continue', firstTempo,
      instrument: this.noteInstrument(notes), silentWhenMissing: this.text('missing', 'stop') === 'silent', pluginsOn: this.text('plugins', 'on') !== 'off',
      plugins: this.plugins(), mono: this.text('channels', 'auto') === 'mono', problems: this.problems, warnings: this.warnings,
    };
  }
}

/**
 * Reads a block. block: { params: name -> text, sections: [{ kind, label, params }], notes: whether the notes input is connected, written: the texts with their quotes };
 * loaded: { module, names: { channels, instruments } }; clock: { rate, samplesPerBar, beatsPerBar, tempoMilli, song }, song: the SongClock from the first
 * bar of the block when the song has later tempos; frames: the frames of the block, for a module that loops; places: where it sounds, for "placements restart".
 */
export const readTrackerSettings = (block, loaded, clock, frames, limits, token = null, places = null) => new Reader(block, loaded, clock, limits, token).read(frames, places);

/** The names a song may use for the channels and instruments of a module (TrackerLoaded.Names). */
export const namesOf = (module) => ({
  channels: module.channels.map((c) => c.name),
  instruments: (byInstruments(module) ? module.instruments : module.samples).map((i) => i.name),
});
