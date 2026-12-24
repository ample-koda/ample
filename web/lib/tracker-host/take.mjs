// Patterns and instruments of one module for another: the commands that add them, with new numbers, and the sample files that come along.
// The twin of src/Ample.Serendipity/Tracker/TrackerTake.cs and of WavOf and Ranges in src/Ample.Engine/Tracker/TrackerSongActions.cs.
import { trackerInstrument } from '../tracker/model/instrument.mjs';
import { LoopKind, SampleEncoding, trackerSample } from '../tracker/model/sample.mjs';
import { cellCodec } from '../tracker/text/facade.mjs';
import { panelOf } from './command-table.mjs';
import { setPanelValue } from './commands.mjs';
import { panelValues } from './panel-values.mjs';
import { safeStem } from './paths.mjs';
import { byInstruments } from './routing.mjs';

/** A sample as a WAV of 16 bits at its own rate. */
export function wavOf(sample) {
  const scale = sample.encoding === SampleEncoding.Pcm8 ? 256 : 1;   // a sample of 8 bits holds -128 to 127
  const channels = Math.max(1, sample.channels), bytes = new Uint8Array(44 + sample.frames * channels * 2), view = new DataView(bytes.buffer);
  const word = (at, text) => { for (let i = 0; i < text.length; i++) bytes[at + i] = text.charCodeAt(i); };
  word(0, 'RIFF'); view.setUint32(4, bytes.length - 8, true); word(8, 'WAVEfmt '); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, channels, true);
  view.setUint32(24, sample.c5Rate, true); view.setUint32(28, sample.c5Rate * channels * 2, true); view.setUint16(32, channels * 2, true); view.setUint16(34, 16, true);
  word(36, 'data'); view.setUint32(40, bytes.length - 44, true);
  for (let i = 0; i < sample.frames * channels; i++) view.setInt16(44 + i * 2, sample.data[i] * scale, true);
  return bytes;
}

/** The ranges of keys that play one sample with one shift: [{ from, to, sample, shift }]. */
export function keyRanges(map) {
  const all = [];
  (map ?? []).forEach(({ note, sample }, i) => {
    const key = i + 1, shift = note - key, last = all.at(-1);
    if (sample === 0 || note < 1 || note > 120) return;
    if (last && last.to === key - 1 && last.sample === sample && last.shift === shift) last.to = key;
    else all.push({ from: key, to: key, sample, shift });
  });
  return all;
}

/** An envelope as the tracker text writes it. */
export function envelopeText(e) {
  const range = (name, r) => (r ? [`${name} ${r.start}..${r.end}`] : []);
  return [...(e.on ? ['on'] : []), ...(e.carry ? ['carry'] : []), ...range('loop', e.loop), ...range('sustain', e.sustain),
    ...(e.releaseNode === null || e.releaseNode === undefined ? [] : [`release ${e.releaseNode}`]), `{${e.points.map((p) => ` ${p.tick}:${p.value}`).join('')} }`].join(' ');
}

// the values that are not what a new one has
function fields(from, into, place, number, without) {
  const fresh = place === 'sample' ? { ...into, samples: [trackerSample()] } : { ...into, instruments: [trackerInstrument()] };
  const usual = panelValues(fresh, place, 1), theirs = panelValues(from, place, number), all = [];
  for (const { name } of panelOf(place).fields) {
    const value = theirs[name] ?? '';
    if (without.includes(name) || value === usual[name]) continue;
    const { command } = setPanelValue(from, place, number, name, value);
    if (command && !all.some((c) => c.field === command.field)) all.push({ field: command.field, value: command.value });
  }
  return all;
}

/**
 * Plans the take: patterns from 0, instruments from 1 (samples when the other module has no instruments). `path(wanted)` gives a free path for a file, or null, and
 * `written(path)` the path as the text names it. Gives { commands, files: [{ path, bytes }], notes }.
 */
export async function planTake(into, from, patterns, instruments, folder, path, written) {
  const commands = [], files = [], notes = [], theirs = byInstruments(from), ours = byInstruments(into);
  if (theirs && !ours) {
    commands.push({ op: 'modulate-to-instruments' });
    notes.push('This module gets instruments, one per sample, because the other one has them.');
  }
  const wanted = new Set(instruments);
  for (const p of patterns) for (const cell of from.patterns[p].cells) if (cell.instrument > 0) wanted.add(cell.instrument);
  const most = theirs ? from.instruments.length : from.samples.length, used = [...wanted].filter((i) => i <= most).sort((a, b) => a - b), needed = new Set();
  for (const i of used) {
    if (!theirs) needed.add(i);
    else for (const e of from.instruments[i - 1].map) if (e.sample > 0 && e.sample <= from.samples.length) needed.add(e.sample);
  }
  const sampleNumbers = new Map(), sounds = new Map();
  let nextSample = into.samples.length, nextInstrument = ours ? into.instruments.length : theirs ? into.samples.length : 0;
  for (const number of [...needed].sort((a, b) => a - b)) {
    const s = from.samples[number - 1];
    sampleNumbers.set(number, ++nextSample);
    if (s.opl) notes.push(`Sample ${number} is an FM sound: load its patch in the new place.`);
    const file = await path(`${folder}/${String(nextSample).padStart(2, '0')}-${safeStem(s.name || 'sample')}.wav`);
    if (!file) continue;
    files.push({ path: file, bytes: wavOf(s.frames > 0 ? s : { ...s, data: new Int16Array(1), frames: 1, channels: 1 }) });
    commands.push({ op: 'sample-add', path: written(file), name: s.name, at: nextSample });
    for (const { field, value } of fields(from, into, 'sample', number, ['name', 'stored'])) commands.push({ op: 'sample-set', sample: nextSample, field, value });
    const loop = (l, sustain) => commands.push({ op: 'loop-set', sample: nextSample, start: l.start, end: l.end, pingPong: l.kind === LoopKind.PingPong, sustain,
      firstWhole: !sustain && Boolean(l.oneShotFirst) });
    if (s.loop) loop(s.loop, false);
    if (s.sustain) loop(s.sustain, true);
    if (s.cues?.length > 0) commands.push({ op: 'cues-set', sample: nextSample, cues: [...s.cues] });
  }
  for (const number of used) {
    if (!ours && !theirs) { sounds.set(number, sampleNumbers.get(number)); continue; }
    const now = ++nextInstrument, i = theirs ? from.instruments[number - 1] : trackerInstrument();
    sounds.set(number, now);
    commands.push({ op: 'instrument-add', name: theirs ? i.name : from.samples[number - 1].name, sample: theirs ? 0 : sampleNumbers.get(number), at: now });
    if (!theirs) continue;
    for (const range of keyRanges(i.map)) {
      const there = sampleNumbers.get(range.sample), a = cellCodec.noteName(range.from), b = cellCodec.noteName(range.to);
      if (there === undefined) continue;
      commands.push({ op: 'map-set', instrument: now, from: a, to: b, sample: there, note: '' });
      if (range.shift !== 0) commands.push({ op: 'map-transpose', instrument: now, steps: range.shift, from: a, to: b });
    }
    for (const { field, value } of fields(from, into, 'instrument', number, ['name', 'plugin', 'tuning'])) commands.push({ op: 'instrument-set', instrument: now, field, value });
    if (i.plugin > 0) notes.push(`Instrument ${number} plays a plugin; that did not come along.`);
    if (i.tuning !== null && i.tuning !== undefined) notes.push(`Instrument ${number} has a tuning; that did not come along.`);
    for (const [envelope, e] of [['volume', i.volumeEnvelope], ['pan', i.panEnvelope], [i.pitchEnvelope.isFilter ? 'filter' : 'pitch', i.pitchEnvelope]]) {
      if (e.points.length > 0) commands.push({ op: 'envelope-set', instrument: now, envelope, value: envelopeText(e) });
    }
  }
  const channels = patterns.length === 0 ? 0 : from.channels.length;
  for (let c = into.channels.length; c < channels; c++) commands.push({ op: 'channel-add', name: from.channels[c].name });
  let nextPattern = into.patterns.length;
  for (const number of patterns) {
    const p = from.patterns[number], cells = p.cells.map((c) => (c.instrument > 0 && sounds.has(c.instrument) ? { ...c, instrument: Math.min(255, sounds.get(c.instrument)) } : c));
    const other = { ...from, patterns: from.patterns.map((old, i) => (i === number ? { ...p, cells } : old)) };
    commands.push({ op: 'pattern-add', rows: p.rows, name: p.name, at: nextPattern });
    const block = cellCodec.writeBlock(other, { pattern: number, row1: 0, channel1: 1, column1: 0, row2: p.rows - 1, channel2: p.channels, column2: 4 });
    commands.push({ op: 'paste', pattern: nextPattern++, row: 0, channel: 1, block });
  }
  if (nextInstrument > 255) notes.push('A cell can name 255 instruments; the ones above that are not reached.');
  return { commands, files, notes };
}

/** Numbers as a person writes them: 0+2..4; null when they are no numbers or outside the range. */
export function readNumbers(text, low, high) {
  const all = new Set();
  for (const part of text.split(/[+,]/).map((p) => p.trim()).filter(Boolean)) {
    const range = /^(\d{1,9})(?:\.\.(\d{1,9}))?$/.exec(part), a = Number(range?.[1]), b = Number(range?.[2] ?? range?.[1]);
    if (!range || a < low || b > high || a > b) return null;
    for (let i = a; i <= b; i++) all.add(i);
  }
  return [...all].sort((x, y) => x - y);
}
