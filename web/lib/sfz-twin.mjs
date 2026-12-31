// An SFZ file as the zones of a sampler 2.0: the JavaScript twin of Sfz.SfzDocument and the part of Sfz.SfzReader that the zones read (src/Ample.Audio/Engine/Sfz).
// Only the opcodes the sampler 2.0 plays are read: keys, velocities, root, tune, volume, pan, group, off_by, loops, one_shot, round robin, random ranges and trigger. @ample:sfz-twin
import { AmpleError } from './voice-synth-patch.mjs';
import { roundHalfEven } from './effect-sections.mjs';
import { readWav, nativeRateOf, gainOfCentiDb, centiDbGain } from './voice-sampler.mjs';
import { sfzVoice } from './sfz-voice.mjs';
import { PLATFORM, requireMath } from './sample-math.mjs';

const MAX_INCLUDE_DEPTH = 32, MAX_INCLUDES = 256, MAX_EXPANDED = 4 * 1024 * 1024, MAX_DEFINES = 2000, MAX_PATH = 4096;
const WHITE = /\s/;

/** A file the reader needs that the caller has not given: the caller loads it and reads again. maybe: it need not be there, the caller then gives null (loadAsked). */
export class MissingFile extends Error {
  constructor(path, maybe = false) { super(`'${path}' (referenced from the SFZ file) does not exist.`); this.path = path; this.maybe = maybe; }
}

const tooLarge = () => new AmpleError(`The SFZ file expands to more than ${MAX_EXPANDED / (1024 * 1024)} MB of text (#define or #include).`);
const matches = (text, at, token) => text.startsWith(token, at) && (at + token.length === text.length || WHITE.test(text[at + token.length]));

function expand(text, resolveInclude, defines, depth, budget) {
  if (depth > MAX_INCLUDE_DEPTH) throw new AmpleError('The SFZ file includes itself (or nests #include too deeply).');
  let result = '', i = 0;
  while (i < text.length) {
    const c = text[i];
    if (c === '\r') { i++; continue; }
    if (c === '/' && text[i + 1] === '/') { const end = text.indexOf('\n', i); i = end < 0 ? text.length : end; continue; }
    if (c === '#' && matches(text, i, '#define')) {
      const end = text.indexOf('\n', i), line = (end < 0 ? text.slice(i) : text.slice(i, end)).trim();
      i = end < 0 ? text.length : end;
      const m = /^(\S+)\s+(\S+)\s+([\s\S]*)$/.exec(line);
      if (m && m[2].startsWith('$')) {
        defines.set(m[2], m[3].trim());
        if (defines.size > MAX_DEFINES) throw new AmpleError(`The SFZ file has more than ${MAX_DEFINES} #define lines.`);
      }
      continue;
    }
    if (c === '#' && matches(text, i, '#include')) {
      const end = text.indexOf('\n', i), line = (end < 0 ? text.slice(i) : text.slice(i, end)).trim();
      i = end < 0 ? text.length : end;
      // quotes-ok: a line of an SFZ file, not of a song: SFZ has no escape
      const q1 = line.indexOf('"'), q2 = q1 < 0 ? -1 : line.indexOf('"', q1 + 1);
      if (q1 < 0 || q2 < 0) throw new AmpleError('A #include line must name a quoted path: #include "path.sfz".');
      const path = line.slice(q1 + 1, q2);
      if (++budget.includes > MAX_INCLUDES) throw new AmpleError(`The SFZ file expands more than ${MAX_INCLUDES} #include lines (in total).`);
      const relative = (p) => (p.includes('/') || p.includes('\\') ? p : path.slice(0, Math.max(path.lastIndexOf('/'), path.lastIndexOf('\\')) + 1) + p);
      result += expand(resolveInclude(path), (p) => resolveInclude(relative(p)), defines, depth + 1, budget) + '\n';
      if (result.length > MAX_EXPANDED) throw tooLarge();
      continue;
    }
    result += c;
    i++;
  }
  if (result.length > MAX_EXPANDED) throw tooLarge();
  for (const [name, value] of [...defines].sort((a, b) => b[0].length - a[0].length)) {
    result = result.split(name).join(value);
    if (result.length > MAX_EXPANDED) throw tooLarge();
  }
  return result;
}

const startsNextOpcode = (text, at) => {
  let i = at;
  while (i < text.length && text[i] !== '=' && !WHITE.test(text[i]) && text[i] !== '<') i++;
  return i < text.length && text[i] === '=' && i > at;
};
function valueEnd(text, from) {
  let i = from, last = from;
  while (i < text.length) {
    if (WHITE.test(text[i])) {
      let j = i;
      while (j < text.length && WHITE.test(text[j])) j++;
      if (j >= text.length || text[j] === '<' || startsNextOpcode(text, j)) return last + 1;
      i = j;
      continue;
    }
    last = i;
    i++;
  }
  return Math.min(last + 1, text.length);
}

// the 128 points of a <curve> block: the points it gives (v000 to v127), between two of them linear, before the first and after the last the nearest one (twin of SfzDocument.CurveOf)
function curveOf(block) {
  const given = new Map();
  for (const [key, value] of block) {
    const m = /^v(\d{3})$/.exec(key), v = Number(value.trim());
    if (m && Number(m[1]) <= 127 && /^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$/.test(value.trim())) given.set(Number(m[1]), Math.max(-1, Math.min(1, v)));
  }
  if (!given.size) return null;
  const at = [...given.keys()].sort((a, b) => a - b);
  return Array.from({ length: 128 }, (_, i) => {
    const after = at.findIndex((k) => k >= i);
    if (after < 0) return given.get(at[at.length - 1]);
    if (at[after] === i || after === 0) return given.get(at[after]);
    const lo = at[after - 1], hi = at[after];
    return given.get(lo) + (given.get(hi) - given.get(lo)) * (i - lo) / (hi - lo);
  });
}

// note_offset and octave_offset in semitones (twin of SfzDocument.KeyShift): a value that is no whole number moves nothing
const KEY_OFFSETS = [['note_offset', 127, 1], ['octave_offset', 10, 12]];
function keyOffsetOf(control) {
  let moved = 0;
  for (const [name, most, semitones] of KEY_OFFSETS) {
    const value = int(control, name);
    if (value !== null && value >= -2147483648 && value <= 2147483647) moved += Math.max(-most, Math.min(most, value)) * semitones;
  }
  return moved;
}
// the offsets that hold after a <control>: its own, and for one it does not write the value from before
const holding = (control, before) => new Map([...before, ...[...control].filter(([name]) => KEY_OFFSETS.some((k) => k[0] === name))]);
// what they do in a reading of the block (sfzKeyReading); a caller that names none has the written keys
const shiftIn = (region, reading) => region.shifts[reading] ?? 0;

function parseExpanded(text) {
  const regions = [], curveBlocks = [];
  let global = new Map(), master = new Map(), group = new Map(), current = null, currentHeader = null, control = new Map(), offsets = new Map(), i = 0;
  const flush = () => {
    if (currentHeader !== '<region>' || !current) return;
    const region = new Map([...global, ...master, ...group, ...current]);
    region.controlPath = control.get('default_path') ?? '';
    region.shifts = { control: keyOffsetOf(holding(control, offsets)), linuxsampler: keyOffsetOf(control) };
    regions.push(region);
  };
  while (i < text.length) {
    if (WHITE.test(text[i])) { i++; continue; }
    if (text[i] === '<') {
      const close = text.indexOf('>', i);
      if (close < 0) throw new AmpleError("An SFZ header '<' is not closed with '>'.");
      const header = text.slice(i, close + 1).toLowerCase();
      i = close + 1;
      flush();
      if (currentHeader === '<curve>' && current) curveBlocks.push(current);
      if (header === '<global>') { global = new Map(); current = global; currentHeader = header; }
      else if (header === '<master>') { master = new Map(); current = master; currentHeader = header; }
      else if (header === '<group>') { group = new Map(); current = group; currentHeader = header; }
      else if (header === '<region>' || header === '<curve>') { current = new Map(); currentHeader = header; }
      else if (header === '<control>') { offsets = holding(control, offsets); control = new Map(); current = control; currentHeader = header; }
      else { current = new Map(); currentHeader = null; }
      continue;
    }
    const start = i, eq = text.indexOf('=', i);
    if (eq < 0) break;
    const name = text.slice(start, eq).trim().toLowerCase(), end = valueEnd(text, eq + 1), value = text.slice(eq + 1, end).trim();
    i = end;
    if (current && name.length > 0) current.set(name, value);
  }
  flush();
  if (currentHeader === '<curve>' && current) curveBlocks.push(current);
  const curves = new Map();
  for (const block of curveBlocks) {
    const curve = curveOf(block), index = block.get('curve_index');
    if (curve && index !== undefined && /^\d+$/.test(index.trim())) curves.set(Number(index.trim()), curve);
  }
  regions.curves = curves;
  return regions;
}

/** The regions of an SFZ text as maps of opcode to value, with the global, master and group opcodes inherited. */
export function parseSfz(text, resolveInclude) {
  return parseExpanded(expand(text, resolveInclude, new Map(), 0, { includes: 0 }));
}

const int = (r, op) => (r.has(op) && /^[+-]?\d+$/.test(r.get(op)) ? Number(r.get(op)) : null);
const real = (r, op) => (r.has(op) && /^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$/.test(r.get(op).trim()) ? Number(r.get(op)) : null);
// the key a region writes, moved by its <control>: below 0 is no key and stays that (SfzReader.Moved)
const movedKey = (key, offset) => (key < 0 ? key : key + offset);
const onKeyboard = (key) => Math.max(0, Math.min(127, key));
const awayFromZero = (x) => Math.sign(x) * Math.round(Math.abs(x));
// Decibels.Hundredths: the leading number of a text in hundredths, or the fallback
function hundredths(text, fallback) {
  const t = String(text ?? '').trim().replace(/^"|"$/g, '').trim(), m = /^[+-]?(\d+(\.\d*)?|\.\d+)?/.exec(t);
  const v = m && m[0] !== '' && m[0] !== '+' && m[0] !== '-' ? Number(m[0]) : NaN;
  return Number.isFinite(v) && Math.abs(v) < 1000000 ? awayFromZero(v * 100) : fallback;
}

// the path of a file under the folder of the SFZ file: forward slashes, never a way out of the project. A path that is absolute, names a drive, or hides dots and
// separators in percent codes is refused as written; a path that climbs and comes back inside is the path it resolves to. The one check of every path the SFZ file writes
// (sample, default_path, #include); spec-tests/sfz-paths/cases.json is its table.
export function under(dir, relative) {
  const text = String(relative);
  const refuse = () => new AmpleError(`'${text.slice(0, 80)}' is outside the allowed folder; this is not allowed.`);
  if (/[\u0000-\u001f]/.test(text) || /^[a-zA-Z]:/.test(text) || /^[/\\]/.test(text) || /%(2e|2f|5c)/i.test(text)) throw refuse();
  const out = [];
  for (const p of (dir ? `${dir}/${text}` : text).replace(/\\/g, '/').split('/')) {
    if (p === '' || p === '.') continue;
    if (p === '..') { if (!out.length) throw refuse(); out.pop(); } else out.push(p);
  }
  return out.join('/');
}
const fileOf = (files, path) => { const b = files?.[path]; if (!b) throw new MissingFile(path); return b; };

// the path of the sample of every region, null without one (twin of SfzDocument.SamplePaths): the default_path of a <control>
// is text before the name, and a file whose samples are all found without it keeps them, as it was not read before. A file of null is known not to be there;
// one that nobody asked for yet is asked with maybe.
// Gives a function of a region: a path is made when it is asked for, as together they can be far larger than the file.
function samplePaths(regions, files, dir) {
  const controlled = (r) => r.controlPath !== '' && r.get('sample') && !r.has('default_path');
  const isThere = (path) => {
    let full;
    try { full = under(dir, path); } catch { return false; }
    if (files?.[full] === undefined) throw new MissingFile(full, true);
    return files[full] !== null;
  };
  const asBefore = [...new Set(regions.filter(controlled).map((r) => r.get('sample')))].every(isThere);
  return (r) => {
    const sample = r.get('sample'), before = (controlled(r) ? (asBefore ? '' : r.controlPath) : r.get('default_path')) ?? '';
    if (!sample) return null;
    if (before.length + sample.length > MAX_PATH) throw new AmpleError(`The path of a sample in the SFZ file is longer than ${MAX_PATH} characters.`);
    return !before || controlled(r) ? before + sample : `${before.replace(/[/\\]+$/, '')}/${sample}`;
  };
}

/** Loads what read() asks for with MissingFile into files, until it asks for nothing. load(path) => Promise<Uint8Array>;
 * its error has status 404 for a file that is not there. */
export async function loadAsked(files, load, read) {
  for (let asked = 0; asked < 700; asked++) {
    try { read(); return; } catch (error) {
      if (!(error instanceof MissingFile)) throw error;
      files[error.path] = await load(error.path).catch((e) => { if (error.maybe && e.status === 404) return null; throw e; });
    }
  }
}

/** The zones an SFZ file gives (twin of the regions ZonesOf reads): o.files has the text of the SFZ file (as bytes), its includes and its samples. A stereo sample sets
 * probe.seen (ample 2: the sampler then plays once per side). o.sfzKeys: what the offsets of a <control> do with the keys (sfzKeyReading).
 * o.maths: the block's maths (renderSampler's, #2515), required (#2707) but for a dry read, which only checks the files. */
export function sfzZones(o, sfzPath, sampleChannel, probe = null) {
  const M = o.dry && o.maths === undefined ? PLATFORM : requireMath(o.maths);
  const dir = sfzPath.includes('/') ? sfzPath.slice(0, sfzPath.lastIndexOf('/')) : '', rate = o.rate, decoder = new TextDecoder();
  const text = decoder.decode(fileOf(o.files, sfzPath));
  const regions = parseSfz(text, (p) => decoder.decode(fileOf(o.files, under(dir, p))));
  const zones = [];
  const pathOf = samplePaths(regions, o.files, dir);
  for (const r of regions) {
    const samplePath = pathOf(r);
    if (samplePath === null) continue;
    const bytes = fileOf(o.files, under(dir, samplePath)), { samples, stereo } = o.dry ? { samples: new Int16Array(0), stereo: false } : readWav(bytes, rate, sampleChannel);
    if (stereo && probe) probe.seen = true;
    const key = int(r, 'key'), offset = shiftIn(r, o.sfzKeys);
    let lokey = int(r, 'lokey') ?? key ?? -1, hikey = int(r, 'hikey') ?? key ?? lokey, root = int(r, 'pitch_keycenter') ?? key ?? lokey;
    if (lokey < 0 || root < 0) continue;
    if (offset !== 0) {
      const lo = movedKey(lokey, offset), hi = movedKey(hikey, offset);
      if (lo > 127 || (hikey >= 0 && hi < 0)) continue;   // off the keyboard
      [lokey, hikey, root] = [Math.max(lo, 0), Math.min(hi, 127), onKeyboard(movedKey(root, offset))];
    }
    const velLoQ = Math.floor(Math.max(0, Math.min(127, int(r, 'lovel') ?? 0)) * 32768 / 127), velHiQ = Math.floor(Math.max(0, Math.min(127, int(r, 'hivel') ?? 127)) * 32768 / 127);
    const velLo = Math.max(1, roundHalfEven(velLoQ * 127 / 32768)), velHi = Math.max(velLo, Math.min(127, roundHalfEven(velHiQ * 127 / 32768)));
    const tune = Math.max(-2400, Math.min(2400, Math.trunc(hundredths(r.get('tune'), 0) / 100) + hundredths(r.get('transpose'), 0)));
    const gain = centiDbGain(hundredths(r.get('volume') ?? r.get('gain') ?? '0', 0), M);
    // the loop, in frames of the project rate
    let loop = null;
    const loopMode = r.get('loop_mode') ?? 'no_loop';
    if (loopMode === 'loop_continuous' || loopMode === 'loop_sustain') {
      const native = nativeRateOf(bytes), ratio = native > 0 ? rate / native : 1, rescale = (f) => Math.max(0, Math.min(samples.length, awayFromZero(f * ratio)));
      const start = rescale(int(r, 'loop_start') ?? int(r, 'loopstart') ?? 0), nativeEnd = int(r, 'loop_end') ?? int(r, 'loopend'), end = nativeEnd !== null ? rescale(nativeEnd) : samples.length;
      const crossfade = Math.max(0, awayFromZero((real(r, 'loop_crossfade') ?? 0) * rate));
      const ms = (frames) => frames * 1000 / rate;
      if (end > start) loop = { mode: 'forward', startMs: ms(start), endMs: ms(end), crossfadeMs: ms(crossfade), release: loopMode === 'loop_continuous' ? 'loop' : 'play-on' };
    }
    const triggerValue = r.get('trigger') ?? 'attack';
    const voiceOf = sfzVoice(r, undefined, regions.curves, M);
    zones.push({
      sample: samples, root, keyLo: lokey, keyHi: hikey, velLo, velHi, tune,
      gain: voiceOf?.voice?.volumeBaseDb != null && triggerValue !== 'release' ? 32768 : gain, group: int(r, 'group') ?? 0, cuts: 0, cutBy: int(r, 'off_by') ?? 0, loop,
      oneShot: loopMode === 'one_shot', seqLength: Math.max(1, int(r, 'seq_length') ?? 1), seqPos: Math.max(1, int(r, 'seq_position') ?? 1), randLo: real(r, 'lorand') ?? 0,
      randHi: real(r, 'hirand') ?? 1, isRelease: triggerValue === 'release', trigger: triggerValue === 'first' || triggerValue === 'legato' ? triggerValue : 'attack',
      pan: Math.max(-1, Math.min(1, (real(r, 'pan') ?? 0) / 100)), sfz: voiceOf,
    });
  }
  if (!zones.length) throw new AmpleError(`The SFZ file '${sfzPath}' defines no usable (pitched) region.`);
  return zones;
}

/** GmDrumMap: the voice name of a General MIDI drum key, or null. */
export const GM_DRUM_NAMES = new Map([
  [35, 'kick'], [36, 'kick'], [37, 'rim'], [38, 'snare'], [40, 'snare'], [39, 'clap'], [41, 'tom'], [43, 'tom'], [45, 'tom'], [47, 'tom'], [48, 'tom'], [50, 'tom'],
  [42, 'hat'], [44, 'hat'], [46, 'hat-open'], [49, 'crash'], [52, 'crash'], [55, 'crash'], [57, 'crash'], [51, 'ride'], [53, 'ride'], [59, 'ride'],
  [54, 'tambourine'], [56, 'cowbell'], [58, 'perc'],
]);

const awayFromZeroRound = (x) => Math.sign(x) * Math.floor(Math.abs(x) + 0.5);

/**
 * An SFZ file as the kit of a drums block (twin of SfzReader.Read with asDrumKit for the hits of SampledInstruments.KitHitsOf): every region named by the General MIDI
 * drum map of its key (key, else pitch_keycenter, else lokey; key60 for a key the map does not name), with its velocity range, round robin, tune, volume, ampeg
 * envelope, trigger, polyphony, group and off_by; and the off_time of the kit. o.files has the SFZ text, its includes and its samples as bytes (MissingFile asks
 * for one that is not there); o.sfzKeys: what the offsets of a <control> do with the keys (sfzKeyReading).
 * Returns { folder, regions, chokeFadeMs, stereoSamples }: a region of a stereo sample has its left side in samples and its right side
 * in right (the two passes of SampledInstruments.Stereo read channel 1, then 2); stereoSamples says a sample has two channels, which makes the block stereo from
 * ample 2 on (ample 1 played the left side only, unless another set made the block stereo).
 */
export function sfzDrumKit(o, sfzPath) {
  const dir = sfzPath.includes('/') ? sfzPath.slice(0, sfzPath.lastIndexOf('/')) : '', rate = o.rate, decoder = new TextDecoder();
  const regions = parseSfz(decoder.decode(fileOf(o.files, sfzPath)), (p) => decoder.decode(fileOf(o.files, under(dir, p))));
  const built = [];
  let offTimeMs = null, stereoSamples = false;
  const pathOf = samplePaths(regions, o.files, dir);
  for (const r of regions) {
    const samplePath = pathOf(r);
    if (samplePath === null) continue;
    const bytes = fileOf(o.files, under(dir, samplePath)), read = o.dry ? { samples: new Int16Array(0), stereo: false } : readWav(bytes, rate, 1), samples = read.samples;
    if (read.stereo) stereoSamples = true;
    const right = read.stereo ? readWav(bytes, rate, 2).samples : null;
    const written = int(r, 'key') ?? int(r, 'pitch_keycenter') ?? int(r, 'lokey'), offset = shiftIn(r, o.sfzKeys);
    if (written === null) continue;
    const midiKey = movedKey(written, offset);
    if (offset !== 0 && midiKey !== onKeyboard(midiKey)) continue;   // no key, or off the keyboard
    const velQ = (op, fallback) => Math.trunc(Math.max(0, Math.min(127, int(r, op) ?? fallback)) * 32768 / 127);
    const tune = Math.max(-2400, Math.min(2400, Math.trunc(hundredths(r.get('tune'), 0) / 100) + hundredths(r.get('transpose'), 0)));
    const trigger = r.get('trigger') ?? 'attack';
    // ampeg_*: seconds rounded to frames (away from zero), sustain in percent rounded half to even (IntegerEnvelope)
    const any = ['ampeg_attack', 'ampeg_decay', 'ampeg_sustain', 'ampeg_release', 'ampeg_hold'].some((op) => r.has(op));
    const ticks = (op) => { const s = real(r, op); return s === null ? 0 : Math.max(0, awayFromZeroRound(s * rate)); };
    const sustain = Math.max(0, Math.min(100, real(r, 'ampeg_sustain') ?? 100));
    const envelope = !any ? null : { attack: ticks('ampeg_attack'), decay: ticks('ampeg_decay'),
      sustain: roundHalfEven(sustain * 32768 / 100), release: ticks('ampeg_release'), hold: ticks('ampeg_hold') };
    const offBy = int(r, 'off_by') ?? 0;
    if (offBy !== 0 && real(r, 'off_time') !== null && real(r, 'off_time') > 0) offTimeMs = Math.max(offTimeMs ?? 0, awayFromZeroRound(real(r, 'off_time') * 1000));
    built.push({
      name: GM_DRUM_NAMES.get(midiKey) ?? `key${midiKey}`, root: -1, velLo: velQ('lovel', 0), velHi: velQ('hivel', 127), tune,
      gainQ15: gainOfCentiDb(hundredths(r.get('volume') ?? r.get('gain') ?? '0', 0)), sequence: Math.max(1, int(r, 'seq_position') ?? 1), samples, right, envelope,
      isRelease: trigger === 'release', trigger: trigger === 'first' || trigger === 'legato' ? trigger : 'attack',
      polyphony: Math.max(0, int(r, 'polyphony') ?? int(r, 'note_polyphony') ?? 0), group: int(r, 'group') ?? 0, offBy,
    });
  }
  if (!built.length) throw new AmpleError(`The SFZ file '${sfzPath}' defines no usable region (every region needs a key to map to a voice name).`);
  return { folder: sfzPath, regions: built, chokeFadeMs: offTimeMs, stereoSamples };
}
