// The twin of src/Ample.Tracker/Formats/S3mReader.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_s3m.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { checkToken, same } from '../base.mjs';
import { effectLettersHas, effectLettersOfIt } from './effect-letters.mjs';
import { ModuleDraft } from './module-draft.mjs';
import { oldOpenMptOfS3m, oldOpenMptUpgrade } from './old-open-mpt.mjs';
import { sampleCodingRead, sampleCodingReadAdpcm } from './sample-coding.mjs';
import { SampleFit } from './sample-fit.mjs';
import { CodePage, textCodecStop } from './text-codec.mjs';
import { WriterMark } from './writer-mark.mjs';
import { oplPatch } from '../foundations/opl-patch.mjs';
import { TrackerEffect, TrackerNote, VolumeCommand, emptyCell, trackerCell } from '../model/cell.mjs';
import { TrackerFormat, TrackerPlaceK, trackerPlace } from '../model/enums.mjs';
import { hashingOfSamples } from '../model/hashing.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { ModuleFacts } from '../model/module.mjs';
import { TrackerSequenceK, trackerChannel, trackerPattern } from '../model/pattern.mjs';
import { ExtraPlace, trackerExtra } from '../model/plugin.mjs';
import { profilesOf, profilesWith } from '../model/profiles.mjs';
import { Quirk } from '../model/quirk.mjs';
import { LoopKind, SampleEncoding, SampleStorage, TrackerSampleK, sampleSource, trackerSample } from '../model/sample.mjs';

// Reads S3M files.
export const S3mReader = {
  ScreamOnly: Int32Array.of(Quirk.St3NoMutedChannels, Quirk.St3EffectMemory, Quirk.St3PortaSample, Quirk.St3VibratoMemory,
    Quirk.St3PortaAfterArpeggio, Quirk.St3OffsetNoInstr, Quirk.ApplyUpperPeriodLimit),
  ImpulseAlso: Int32Array.of(Quirk.PeriodsAreHertz, Quirk.ItRetrigger, Quirk.ItRetrigShort, Quirk.St3SampleSwap, Quirk.ItPortaNoNote,
    Quirk.ItPortamentoSwapResetsPos),
};

// The module, or null with the reason in the issues.
export function s3mReaderRead(r) {
  let b = r.file;
  let version = r.sniff.dialect === 'AMPLE' ? 0 : oldOpenMptOfS3m(b);
  let page = version !== 0 ? CodePage.Windows : CodePage.Dos;
  let orderCount = b.u16(0x20), instrumentCount = b.u16(0x22), patternCount = b.u16(0x24), flags = b.u16(0x26), made = b.u16(0x28);
  if (b.length < 0x60 + orderCount + (instrumentCount + patternCount) * 2) return r.refuse('AMP7041',
    'The head of this S3M file is cut off.');
  let instrumentsAt = 0x60 + orderCount, patternsAt = instrumentsAt + instrumentCount * 2, pansAt = patternsAt + patternCount * 2;
  let sampleBytes = 0;
  for (let i = 0; i < instrumentCount; i++) {
    let at = b.u16(instrumentsAt + i * 2) * 16;
    if (at > 0 && b.u8(at) === 1) {
      sampleBytes += b.left(0, b.u32(at + 0x10) * ((b.u8(at + 0x1F) & 2) !== 0 ? 2 : 1) * ((b.u8(at + 0x1F) & 4) !== 0 ? 2 : 1)) * 2;
    }
  }

  if (!r.within(patternCount, orderCount, 32, instrumentCount, 0, patternCount * 2048, sampleBytes)) return null;
  r.reach(pansAt);
  let grids = [];
  let channels = 1;
  let scream = r.sniff.dialect.startsWith('ScreamTracker'), gus = r.sniff.profile === 'scream-tracker-3-gus',
    own = r.sniff.dialect === 'AMPLE';
  for (let p = 0; p < patternCount; p++) {
    checkToken(r.token);
    let cells = new Array(2048).fill(emptyCell);
    channels = Math.max(channels, s3mReaderGrid(r, p, b.u16(patternsAt + p * 2) * 16, cells));
    grids.push(cells);
  }

  for (let c = 0; c < 32; c++) {
    if (b.u8(0x40 + c) !== 255) channels = Math.max(channels, c + 1);
  }

  if (made < 0x1320 && !own) s3mReaderOldCells(r, grids, made, scream, gus);
  let patterns = [];
  for (const grid of grids) {
    let cells = new Array(64 * channels).fill(emptyCell);
    for (let row = 0; row < 64; row++) {
      for (let c = 0; c < channels; c++) cells[row * channels + c] = grid[row * 32 + c];
    }

    patterns.push(trackerPattern(64, channels, [...cells]));
  }

  let samples = [];
  for (let i = 0; i < instrumentCount; i++) {
    checkToken(r.token);
    samples.push(s3mReaderSample(r, i + 1, b.u16(instrumentsAt + i * 2) * 16, page));
  }

  let orders = [];
  for (let i = 0; i < orderCount; i++) {
    let order = b.u8(0x60 + i);
    orders.push(order === 254 ? TrackerSequenceK.Skip : order === 255 ? TrackerSequenceK.End : (order & 65535));
  }

  while (orders.length > 0 && orders[orders.length - 1] === TrackerSequenceK.End) orders.splice(orders.length - 1, 1);
  let extras = [];
  if (!r.fitOrders(orders, extras, 0x60, 1)) return null;
  r.checkOrders(orders, patternCount, 'it is skipped');
  let master = b.u8(0x33), gain = master & 127, speed = b.u8(0x31), tempo = b.u8(0x32), volume = b.u8(0x30);
  let stereo = (master & 128) !== 0;
  let strips = [];
  for (let c = 0; c < channels; c++) strips.push(s3mReaderChannel(b, c, stereo || version !== 0, scream, pansAt));
  if (b.u8(0x35) === 0xFC) r.reach(pansAt + 32);
  if (speed === 0 || (speed === 255 && (scream || own))) speed = 6;
  if (tempo < 33) tempo = scream || own ? 125 : 32;
  let loud = master === 2 || master === 18 ? 32 : gain === 0 ? 48 : Math.max(gain, 16);
  if (b.u16(0x2A) === 1 && master < 8) loud = Math.min((master + 1) * 16, 127);
  // the Gravis driver does not look at this volume
  if (gus && !own) loud = 48;
  let rules = s3mReaderBehaviours(r, made);
  let profile = ({ ...((flags & 1) !== 0 ? profilesWith(rules, Quirk.St2Vibrato, true) : rules),
    globalVolume: volume === 0 && made < 0x1320 ? 256 : Math.min(volume, 64) * 4, samplePreAmp: loud, stereo: stereo || version !== 0,
    amigaLimits: (flags & 0x10) !== 0, fastVolumeSlides: (flags & 0x40) !== 0 || made === 0x1300 });

  // Scream Tracker has no filters: only later programs mean one with Zxx
  let filters = own || s3mReaderIsModPlug(r, made) || (made >= 0x2000 && (made >> 12 !== 3 || made >= 0x3214));
  if (!r.sniff.certain) {
    r.issues.note('AMP7049', `It is not certain which program wrote this file; it is played as ${r.dialect}.`, TrackerPlaceK.None);
  }
  // the version of OpenMPT and the day of Schism Tracker stand there, which is no data of the song
  let number = version !== 0 || made === 0x4FFF;
  if (!b.all(0x36, 8, 0) && !number && !b.is(0x36, WriterMark.S3m)) extras.push(trackerExtra('S3M reserved', ExtraPlace.Reserved, 0,
    b.take(0x36, 8)));
  let d = Object.assign(new ModuleDraft(profile), { title: r.sniff.title, madeWith: r.madeWith,
    macros: filters ? ModuleFacts.Macros : ModuleDraft.quiet(ModuleFacts.Macros, patterns), tempo: tempo * 10000, speed, version });
  d.channels.push(...strips);
  d.samples.push(...samples);
  d.patterns.push(...patterns);
  d.orders.push(...orders);
  d.extras.push(...extras);
  oldOpenMptUpgrade(r, d);
  return d.build();
}

// The profile with the behaviours of the program that wrote the file: others than Scream Tracker do not have all its faults.
export function s3mReaderBehaviours(r, made) {
  let p = profilesOf(r.sniff.profile);
  let kind = made >> 12;
  if (r.sniff.dialect === 'AMPLE') return p;
  let schism = kind === 4 && made !== 0x4100;
  let like = s3mReaderIsModPlug(r, made);
  if (kind === 2 || kind === 3 || kind === 4 || like) {
    for (const quirk of S3mReader.ScreamOnly) p = profilesWith(p, quirk, false);
  }

  // Schism Tracker writes the day; 0x4FFF says that the days stand elsewhere
  let day = made === 0x4FFF ? r.file.u16(0x36) : made - 0x4050;
  if (kind === 3) {
    for (const quirk of S3mReader.ImpulseAlso) p = profilesWith(p, quirk, true);
  }

  if (schism || kind === 3) p = profilesWith(p, Quirk.S3mLowPeriods, true);
  if (schism && day >= 4201) p = profilesWith(p, Quirk.PeriodsAreHertz, true);
  if (schism && day >= 2386) p = profilesWith(p, Quirk.ItRetrigShort, true);
  if (schism || made <= 0x1301) p = profilesWith(p, Quirk.St3TonePortaWithAdlibNote, false);
  if (kind === 6 || made === 0x4100 || like) p = profilesWith(p, Quirk.St3LimitPeriod, true);
  return schism && day < 3299 ? ({ ...p, synthPreAmp: 64 }) : p;
}

// ModPlug and early Schism Trackers call themselves ScreamTracker 3.20.
export function s3mReaderIsModPlug(r, made) { return made >> 12 === 1
  && (r.sniff.dialect === 'ModPlug Tracker' || r.sniff.dialect === 'Schism Tracker'); }

// Three commands had another meaning before ScreamTracker 3.20: SAx put a channel left or right on a SoundBlaster, O00 had no memory up to
// 3.01, and PixPlay took Z00 to Z0F for a place between left and right.
export function s3mReaderOldCells(r, grids, made, scream, gus) {
  let channels = 4, left = 0, right = 0;
  for (let c = 4; c < 32; c++) {
    if (r.file.u8(0x40 + c) !== 255) channels = c + 1;
  }

  let pans = true, changed = false;
  for (const grid of grids) {
    for (let i = 0; i < grid.length; i++) {
      let cell = grid[i];
      if (cell.effect === TrackerEffect.S3mExtended && (cell.param & 0xF0) === 0xA0) grid[i] = s3mReaderSide(cell,
        r.file.u8(0x40 + i % 32) & 127, gus);
      else if (cell.effect === TrackerEffect.Offset && cell.param === 0 && scream && made <= 0x1301) grid[i] = ({ ...cell,
        effect: TrackerEffect.None });
      else if (cell.effect === TrackerEffect.Macro) {
        if (cell.param > 15) pans = false;
        else if (cell.param < 8) left++;
        else if (cell.param > 8) right++;
      }

      changed |= !same(grid[i], cell);
    }
  }

  if (pans && left + right >= channels && right - left < channels) {
    changed = true;
    for (const grid of grids) {
      for (let i = 0; i < grid.length; i++) {
        if (grid[i].effect === TrackerEffect.Macro) {
          grid[i] = ({ ...grid[i], effect: TrackerEffect.S3mExtended, param: ((grid[i].param | 0x80) & 65535) });
        }
      }
    }
  }

  if (changed) {
    r.issues.note('AMP7049', 'Commands that meant something else in this old version (SAx, O00 or Zxx) stand as what they did then.',
      TrackerPlaceK.None);
  }
}

export function s3mReaderSide(cell, type, gus) {
  let how = cell.param & 15;
  if (gus || type >= 16 || how > 7) return ({ ...cell, effect: TrackerEffect.None, param: 0 });
  let right = (type & 8) !== 0, swapped = how === 1 || how === 3;
  return ({ ...cell, param: ((how > 3 ? 0x88 : right !== swapped ? 0x8C : 0x83) & 65535) });
}

export function s3mReaderChannel(b, index, stereo, scream, pansAt) {
  let type = b.u8(0x40 + index), kind = type & 127;
  let pan = !stereo || kind >= 16 ? 128 : kind >= 8 ? 204 : 51;
  if (b.u8(0x35) === 0xFC) {
    let given = b.u8(pansAt + index);
    if ((given & 32) !== 0 && (!scream || (kind < 16 || kind > 29))) pan = Math.trunc(((given & 15) * 256 + 8) / 15);
  }

  return trackerChannel('', pan, 64, false, type >= 128, 0, null, (type & 255));
}

// Fills 64 rows of 32 channels; gives the number of channels that hold something.
export function s3mReaderGrid(r, number, at, cells) {
  let b = r.file;
  if (at === 0) return 1;
  let p = at + 2, end = b.length;
  let row = 0, channels = 1;
  let strange = false;
  while (row < 64 && p < end) {
    let what = b.u8(p++);
    if (what === 0) {
      row++;
      continue;
    }

    let note = 255, instrument = 0, volume = 255, command = 0, param = 0;
    if ((what & 32) !== 0) {
      note = b.u8(p++);
      instrument = b.u8(p++);
    }

    if ((what & 64) !== 0) volume = b.u8(p++);
    if ((what & 128) !== 0) {
      command = b.u8(p++);
      param = b.u8(p++);
    }

    let cell = s3mReaderCell(note, instrument, volume, command, param);
    strange |= cell.effect === TrackerEffect.Raw || cell.volumeCommand === VolumeCommand.Raw;
    channels = Math.max(channels, (what & 31) + 1);
    cells[row * 32 + (what & 31)] = cell;
  }

  r.reach(p);
  if (row < 64) {
    r.issues.warn('AMP7042', `Pattern ${number} is cut off in row ${row}: the rest of it is empty.`, trackerPlace(undefined, undefined,
      undefined, at, undefined, undefined, undefined, number, row));
  }
  if (strange) {
    r.issues.note('AMP7054', `Pattern ${number} has commands that S3M does not define: they are kept and do nothing.`,
      trackerPlace(undefined, undefined, undefined, at, undefined, undefined, undefined, number));
  }
  return channels;
}

// A cell from its bytes in the file.
export function s3mReaderCell(note, instrument, volume, command, param) {
  let key = note === 254 ? TrackerNote.Cut : note < 0xF0 ? Math.min((note >> 4) * 12 + (note & 15) + 13, 120) : 0;
  let kind = volume >= 128 && volume <= 192 ? VolumeCommand.Panning : volume === 255 ? VolumeCommand.None : VolumeCommand.Volume;
  let amount = kind === VolumeCommand.Panning ? volume - 128 : kind === VolumeCommand.None ? 0 : Math.min(volume, 64);
  let effect = effectLettersOfIt(command === 255 ? 0 : command === 28 ? 26 : command);
  if (!effectLettersHas(TrackerFormat.S3m, effect)) effect = TrackerEffect.Raw;
  if (effect === TrackerEffect.Raw) param |= command << 8;
  return trackerCell((key & 255), (instrument & 255), kind, (amount & 65535), effect, (param & 65535));
}

export function s3mReaderSample(r, number, at, page) {
  let b = r.file;
  if (at === 0) return TrackerSampleK.Empty;
  r.reach(at + 80);
  let type = b.u8(at);
  let rate = b.u32(at + 0x20);
  // Scream Tracker takes the low half of the rate of an FM sound, and no more than 65535 for a sample; a file of AMPLE names it as its maker
  if (r.sniff.dialect === 'AMPLE' || r.sniff.dialect.startsWith('ScreamTracker')) rate = type === 2 ? rate % 65536 : Math.min(rate, 65535);
  let named = trackerSample({ name: textCodecStop(b, at + 0x30, 28, page), fileName: textCodecStop(b, at + 1, 12, page),
    volume: Math.min(64, b.u8(at + 0x1C)), c5Rate: rate === 0 ? 8363 : Math.min(ModelLimits.Rate,
    Math.max(SampleFit.lowestRate(TrackerFormat.S3m), rate)) });
  if (type >= 3 && type <= 7) {
    r.issues.warn('AMP7052', `Sample ${number} is a drum of the FM chip, which no program plays: it is silent.`, trackerPlace(undefined,
      undefined, undefined, at, undefined, undefined, undefined, undefined, undefined, undefined, `sample ${number}`));
    return ({ ...named, missing: true });
  }

  if (type === 2) {
    return ({ ...named, encoding: SampleEncoding.Opl, opl: oplPatch([...b.take(at + 0x10, 12)]) });
  }
  if (type !== 1) return named;
  let flags = b.u8(at + 0x1F), channels = (flags & 2) !== 0 ? 2 : 1;
  let wide = (flags & 4) !== 0;
  let frames = b.u32(at + 0x10), start = b.u32(at + 0x14), end = b.u32(at + 0x18);
  let from = (b.u8(at + 0x0D) * 65536 + b.u16(at + 0x0E)) * 16;
  if (frames === 0 || from === 0) return ({ ...named, encoding: wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8 });
  let packed = b.u8(at + 0x1E) === 4 && !wide && channels === 1;
  let source = packed ? sampleSource(SampleStorage.Adpcm4) : sampleSource(SampleStorage.Raw, b.u16(0x2A) !== 1);
  let data = packed ? sampleCodingReadAdpcm(b, from, frames, channels) : sampleCodingRead(b, from, frames, channels, wide, source);
  r.reach(from + data.used);
  if (data.cut) r.cutSample(number, from);
  return ({ ...named, encoding: wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8, channels, frames: data.frames, data: data.data,
    loop: (flags & 1) !== 0 && end > 1 ? r.loop(number, start, end, data.frames, LoopKind.Forward) : null, source,
    sha256: hashingOfSamples(data.data) });
}
