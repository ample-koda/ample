// The twin of src/Ample.Tracker/Formats/ModReader.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_mod.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { checkToken } from '../base.mjs';
import { effectLettersOfXm } from './effect-letters.mjs';
import { FormatConversion } from './format-conversion.mjs';
import { ModHeader } from './mod-header.mjs';
import { ModFacts, modRulesIsByScreen, modRulesMean, modRulesOf } from './mod-rules.mjs';
import { OldSoundTracker } from './old-sound-tracker.mjs';
import { sampleCodingRead, sampleCodingReadAdpcm } from './sample-coding.mjs';
import { CodePage, textCodecField } from './text-codec.mjs';
import { TrackerEffect, VolumeCommand, emptyCell, trackerCell } from '../model/cell.mjs';
import { TrackerPlaceK, trackerPlace } from '../model/enums.mjs';
import { hashingOfSamples } from '../model/hashing.mjs';
import { trackerModule } from '../model/module.mjs';
import { TrackerSequenceK, trackerChannel, trackerPattern, trackerSequence } from '../model/pattern.mjs';
import { rawPeriod } from '../model/plugin.mjs';
import { profilesOf } from '../model/profiles.mjs';
import { Quirk } from '../model/quirk.mjs';
import { LoopKind, SampleStorage, sampleSource, trackerSample } from '../model/sample.mjs';
import { Tables } from '../playing/tables.mjs';

// Reads MOD files, with 31 or 15 samples.
export const ModReader = {
  // The notes that a MOD can hold start here: the first entry of Tables.ModPeriods.
  FirstNote: 25,
};

// The module, or null with the reason in the issues.
export function modReaderRead(r) {
  let header = ModHeader.of(r.file);
  if (header === null) return r.refuse('AMP7041', 'The head of this MOD file is damaged.');
  let b = header.file;
  let channels = header.channels, stored = header.halves ? Math.trunc(channels / 2) : channels;
  let length = modReaderOrders(b, header.songAt), restart = b.u8(header.songAt + 1), parts = header.patterns(stored);
  let patternBytes = 256 * stored, sampleBytes = 0;
  let facts = new ModFacts();
  for (let i = 0; i < header.samples; i++) {
    let words = b.u16Be(20 + i * 30 + 22);
    facts.sample(words, b.u16Be(20 + i * 30 + 28), b.u8(20 + i * 30 + 25));
    sampleBytes += words * 2;
  }

  if (header.halves) parts += parts % 2;
  let patterns = header.halves ? Math.trunc(parts / 2) : parts;
  if (!r.within(patterns, 256, channels, header.samples, 0, patterns * 64 * channels, Math.min(sampleBytes, b.length) * 2)) return null;

  let periods = [];
  let made = [];
  for (let p = 0; p < patterns; p++) {
    checkToken(r.token);
    made.push(modReaderPattern(r, header, p, periods));
  }

  let at = header.patternsAt + parts * patternBytes;
  r.reach(at);
  let orders = [];
  for (let i = 0; i < length; i++) {
    let order = b.u8(header.songAt + 2 + i);
    let mark = order >= Math.max(parts, 254);
    orders.push(mark ? order === 255 ? TrackerSequenceK.End : TrackerSequenceK.Skip
      : ((header.halves ? Math.trunc(order / 2) : order) & 65535));
  }

  r.checkOrders(orders, patterns, 'it is skipped');
  facts.cells(made, header.halves);
  let profile = modReaderProfile(r, header, facts, made, orders, restart);
  let whole = header.mark === 'M.K.' && facts.amigaNotes && !facts.emptyLoud;
  let samples = [];
  for (let i = 0; i < header.samples; i++) {
    checkToken(r.token);
    samples.push(header.samples === 15 ? modReaderOldSample(r, i, at) : modReaderSample(r, header, profile, i, at, whole));
    at += modReaderSize(b, i);
    if (samples[i].source.storage === SampleStorage.Adpcm4) at = r.end;
  }

  let strips = [];
  for (let c = 0; c < channels; c++) strips.push(trackerChannel('', c % 4 === 0 || c % 4 === 3 ? 0 : 256));
  let tempo = 1250000, back = 0;
  if (header.samples === 15) {
    let slow = OldSoundTracker.tempo(b);
    if (slow !== 120) {
      tempo = (Math.min(5000000, Math.max(320000, Math.floor(709379.0 * 2.5 / ((240 - slow) * 122.0) * 10000 + 0.5))) | 0);
    }
  } else if (restart < length && (restart !== 120 || channels !== 4)) {
    back = restart;
  }

  return trackerModule({ title: textCodecField(b, 0, 20, CodePage.Latin1), madeWith: r.madeWith, profile, channels: [...strips],
    samples: [...samples], patterns: [...made], sequences: [trackerSequence('', [...orders], back, tempo, 6)],
    rawPeriods: [...periods] });
}

// The bytes of a sample; a length of one word says that there is none.
export function modReaderSize(b, index) {
  let words = b.u16Be(20 + index * 30 + 22);
  return words === 1 ? 0 : words * 2;
}

// The gain of the samples: a file does not say it, and more channels are together louder.
export function modReaderGain(channels) { return Math.min(128, Math.max(32, Math.trunc(256 / Math.max(1, channels)))); }

// The orders that play. A file that says none has them up to the last one that is not 0.
export function modReaderOrders(b, at) {
  let count = b.u8(at);
  if (count > 0) return Math.min(count, 128);
  count = 128;
  while (count > 1 && b.u8(at + 1 + count) === 0) count--;
  return count;
}

// The note whose period is the nearest to one of a MOD file.
export function modReaderNoteOf(period) {
  let best = 0;
  for (let i = 1; i < Tables.ModPeriods.length; i++) {
    if (Math.abs(Tables.ModPeriods[i] - period) < Math.abs(Tables.ModPeriods[best] - period)) best = i;
  }

  return best + ModReader.FirstNote;
}

// The period of a note in a MOD file; 0 when the table does not hold it.
export function modReaderPeriodOf(note) { return note >= ModReader.FirstNote
  && note < ModReader.FirstNote + Tables.ModPeriods.length ? Tables.ModPeriods[note - ModReader.FirstNote] : 0; }

// A cell from its bytes in the file.
export function modReaderCell(period, instrument, command, param) { return trackerCell(((period === 0
  ? 0 : modReaderNoteOf(period)) & 255), (instrument & 255), VolumeCommand.None, 0, effectLettersOfXm(command, param), (param & 65535)); }

export function modReaderPattern(r, header, number, periods) {
  let b = header.file;
  let channels = header.channels, stored = header.halves ? Math.trunc(channels / 2) : channels;
  let cells = new Array(64 * channels).fill(emptyCell);
  let size = 256 * stored, from = header.patternsAt + number * size * (header.halves ? 2 : 1);
  for (let row = 0; row < 64; row++) {
    for (let c = 0; c < channels; c++) {
      let at = from + Math.trunc(c / stored) * size + (row * stored + c % stored) * 4;
      let b0 = b.u8(at), period = ((b0 & 15) << 8) | b.u8(at + 1), b2 = b.u8(at + 2), param = b.u8(at + 3);
      let note = period === 0 ? 0 : modReaderNoteOf(period), instrument = (b0 & 16) | (b2 >> 4), command = b2 & 15;
      if ((period !== 0 && modReaderPeriodOf(note) !== period) || (b0 & 0xE0) !== 0) periods.push(rawPeriod(number, row, c + 1,
        period | ((b0 & 0xE0) << 8)));
      cells[row * channels + c] = header.program === null ? modReaderCell(period, instrument, command,
        param) : header.program.cell(period, instrument, command, param);
    }
  }

  if (from + size > b.length) {
    r.issues.warn('AMP7042', `Pattern ${number} is cut off: the file ends in it, and the rest of it is empty.`, trackerPlace(undefined,
      undefined, undefined, from, undefined, undefined, undefined, number));
  }

  return trackerPattern(64, channels, [...cells]);
}

export function modReaderSample(r, header, profile, index, at, whole) {
  let b = header.file;
  let head = 20 + index * 30;
  let size = b.u16Be(head + 22) * 2, start = b.u16Be(head + 26) * 2, length = b.u16Be(head + 28) * 2, finetune = b.u8(head + 24) & 15;
  if (length > 2 && start + length > size && Math.trunc(start / 2) + length <= size) start = Math.trunc(start / 2);
  if (size === 2) size = 0;
  let noise = header.mark === 'M&K!' || header.mark === 'FEST';
  let source = sampleSource(header.steps ? SampleStorage.Delta : SampleStorage.Raw);
  let data = null;
  let frames = size;
  if (size > 0 && !header.steps && b.is(at, 'ADPCM')) {
    source = sampleSource(SampleStorage.Adpcm4);
    data = sampleCodingReadAdpcm(b, at + 5, size, 1);
    r.reach(at + 5 + data.used);
  } else {
    // a loop that ends behind its sample plays on into the next one, which stood right behind it in the memory of the Amiga
    if (whole && size > 4 && length >= 4) frames = Math.max(size, start + length);
    if (frames > size) frames = Math.max(size, b.left(at, frames));
    data = sampleCodingRead(b, at, frames, 1, false, source);
    r.reach(at + Math.min(data.used, size));
  }

  if (data.cut) r.cutSample(index + 1, at);
  let loop = null;

  // two or four words at the start of four channels are the mark for "no loop" of some programs
  let tiny = header.channels === 4 && start === 0 && length <= 8 && frames > length;
  if (length > 2 && frames > 0 && !tiny) {
    loop = r.loop(index + 1, start, start + length, data.frames, LoopKind.Forward);
    if (loop !== null) {
      let found = loop;
      let first = found.start === 0 && found.end < data.frames && profile.quirks.bits[Quirk.ModOneShotLoops] !== 0;
      loop = found.end - found.start < 4 ? null : ({ ...found, oneShotFirst: first });
    }
  }

  return trackerSample({ name: textCodecField(b, head, 22, CodePage.Latin1), frames: data.frames, data: data.data,
    c5Rate: FormatConversion.modRate(profile.name), finetune: ((noise
    ? Math.trunc(-(finetune + 1) / 2) : finetune > 7 ? finetune - 16 : finetune) << 24 >> 24), volume: Math.min(64, b.u8(head + 25)),
    loop, source, sha256: hashingOfSamples(data.data) });
}

// The oldest programs count the start of a loop in bytes, and never play what stands before it.
export function modReaderOldSample(r, index, at) {
  let b = r.file;
  let head = 20 + index * 30;
  let size = modReaderSize(b, index), start = b.u16Be(head + 26), length = b.u16Be(head + 28) * 2;
  let loops = size > 0 && length >= 4 && (start > 0 || length > 8 || size <= length);
  let end = Math.min(start + length, size);
  if (start >= end || end - start < 4) loops = false;
  if (!loops) start = 0;
  let source = sampleSource(SampleStorage.Raw);
  let data = sampleCodingRead(b, at + start, size - start, 1, false, source);
  r.reach(at + start + data.used);
  if (data.cut) r.cutSample(index + 1, at);
  let loop = null;
  if (loops) loop = r.loop(index + 1, 0, end - start, data.frames, LoopKind.Forward);
  return trackerSample({ name: textCodecField(b, head, 22, CodePage.Latin1), frames: data.frames, data: data.data,
    c5Rate: FormatConversion.modRate('soundtracker-15'), volume: Math.min(64, b.u8(head + 25)), loop, source,
    sha256: hashingOfSamples(data.data) });
}

// Which program's rules hold: the mark says a little, the cells and the samples say the rest. The cells get the effects that they
// had there.
export function modReaderProfile(r, header, facts, patterns, orders, restart) {
  if (header.samples === 15) {
    r.issues.note('AMP7049', `This file has no mark; its data looks like ${header.madeWith}.`, TrackerPlaceK.None);
    modReaderSilent(r, patterns, 'The volume slides that go on by themselves');
    return ({ ...profilesOf(header.profile), samplePreAmp: 64 });
  }

  let name = header.channels === 8 && header.mark === 'M.K.' ? 'mod-pc' : header.profile;
  let changed = modRulesMean(patterns, name, header.mark, facts);
  if (changed !== null) {
    r.issues.note('AMP7049',
      'The effects of this module are those of an older program than its mark says: some mean something else, or nothing.', changed);
  }

  modReaderSilent(r, patterns, 'The long arpeggios of His Master\'s Noise');
  if (modRulesIsByScreen(header.mark, facts, patterns, orders)) {
    name = 'protracker-vblank';
    let why = 'The tempo commands of this module would make it last over 8 minutes, so they are read as speeds (VBlank timing).'
      + ' The profile protracker-2.3 reads them as tempos.';
    r.issues.note('AMP7049', why, TrackerPlaceK.None);
  }

  return modRulesOf(name, header.mark, header.channels, restart, facts);
}

// An effect that no other program has is kept in the cell, and does nothing.
export function modReaderSilent(r, patterns, what) {
  for (let n = 0; n < patterns.length; n++) {
    let p = patterns[n];
    for (let i = 0; i < p.cells.length; i++) {
      if (p.cells[i].effect !== TrackerEffect.Raw) continue;
      r.issues.warn('AMP7049', `${what} are not played by AMPLE; the cells keep them.`, trackerPlace(undefined, undefined, undefined,
        undefined, undefined, undefined, undefined, n, Math.trunc(i / p.channels), i % p.channels + 1));
      return;
    }
  }
}
