// The twin of src/Ample.Tracker/Formats/ItWriter.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_it.cpp and ITTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { checkToken } from '../base.mjs';
import { ByteWriter } from './byte-writer.mjs';
import { cellBytesOf } from './cell-bytes.mjs';
import { containerWriterWrite } from './container-writer.mjs';
import { extensionWriterChunks, extensionWriterHasMacros, extensionWriterInstruments, extensionWriterMacros, extensionWriterSong, extensionWriterTail } from './extension-writer.mjs';
import { fitTextPageOf } from './fit-text.mjs';
import { itCompressionPack } from './it-compression.mjs';
import { itHistoryNumbers } from './it-history.mjs';
import { sampleCodingWrite } from './sample-coding.mjs';
import { textCodecEncodeMessage, textCodecUtf8Bytes } from './text-codec.mjs';
import { WriterMark, writerMarkDigit, writerMarkKept } from './writer-mark.mjs';
import { TrackerFormat, trackerPlace } from '../model/enums.mjs';
import { TrackerSequenceK } from '../model/pattern.mjs';
import { PitchLaw } from '../model/profile.mjs';
import { LoopKind, SampleEncoding, SampleStorage, VibratoWave } from '../model/sample.mjs';

// Writes an IT or MPTM file of a module that was made to fit one.
export const ItWriter = {
  // The most orders in the head of the file; an MPTM has the longer lists in its container.
  MostOrders: 256,
};

// The file, or nothing when it cannot be made: the reason is in the list then.
export function itWriterWrite(m, rules, losses, token) {
  let w = new ByteWriter();
  let mptm = rules.format === TrackerFormat.Mptm, macros = extensionWriterHasMacros(m), high = itWriterNeedsHigh(m);
  let orders = Math.min(m.sequences[0].orders.length, ItWriter.MostOrders - 1) + 1;
  let page = fitTextPageOf(rules, m.profile);
  let message = Uint8Array.from(m.message.length === 0 ? [] : textCodecEncodeMessage(m.message, page).data);
  itWriterHead(w, m, rules, orders, message.length, macros);
  itWriterStrips(w, m);
  for (let i = 0; i < orders - 1; i++) w.u8(itWriterOrderOf(m.sequences[0].orders[i]));
  w.u8(255);
  let instrumentsAt = w.length, samplesAt = instrumentsAt + m.instruments.length * 4, patternsAt = samplesAt + m.samples.length * 4;
  w.fill((m.instruments.length + m.samples.length + m.patterns.length) * 4, 0);
  if (m.editHistory.length > 0) itWriterHistory(w, m);
  if (macros) extensionWriterMacros(w, m.macros);
  if (rules.extended) extensionWriterChunks(w, m, page);
  for (let i = 0; i < m.instruments.length; i++) {
    w.u32At(instrumentsAt + i * 4, w.length);
    itWriterInstrument(w, m.instruments[i], page, high);
  }

  let heads = w.length;
  for (let i = 0; i < m.samples.length; i++) {
    w.u32At(samplesAt + i * 4, w.length);
    itWriterSample(w, m.samples[i], page);
  }

  if (message.length > 0) {
    w.u32At(0x38, w.length);
    w.put(message);
  }

  for (let p = 0; p < m.patterns.length; p++) {
    checkToken(token);
    if (!m.patterns[p].exists) continue;
    let start = w.length;
    w.u32At(patternsAt + p * 4, start);
    itWriterPattern(w, m.patterns[p], rules.format);
    if (w.length - start - 8 <= 65535) {
      w.u16At(start, w.length - start - 8);
      continue;
    }

    losses.refuse(`Pattern ${p} takes ${w.length - start - 8} bytes; this format has at most 65,535 for one.`, trackerPlace(undefined,
      undefined, undefined, undefined, undefined, undefined, undefined, p));
    return Uint8Array.of();
  }

  for (let i = 0; i < m.samples.length; i++) {
    checkToken(token);
    if (!itWriterHasData(m.samples[i])) continue;
    w.u32At(heads + i * 80 + 0x48, w.length);
    itWriterData(w, m.samples[i], token);
  }

  if (rules.extended) {
    extensionWriterInstruments(w, m);
    extensionWriterSong(w, m);
  }

  if (mptm) containerWriterWrite(w, m);
  else extensionWriterTail(w, m);
  return w.toArray();
}

export function itWriterOrderOf(order) { return order === TrackerSequenceK.Skip
  ? 254 : order === TrackerSequenceK.End ? 255 : Math.min(order, 253); }

// A map of keys to samples with a number over 255 has a second byte for each key.
export function itWriterNeedsHigh(m) {
  for (const i of m.instruments) {
    for (const e of i.map) {
      if (e.sample > 255) return true;
    }
  }

  return false;
}

export function itWriterHead(w, m, rules, orders, message, macros) {
  let p = m.profile;
  let song = m.sequences[0];
  let mptm = rules.format === TrackerFormat.Mptm;
  w.ascii(mptm ? 'tpm.' : 'IMPM');
  w.field(m.title, fitTextPageOf(rules, m.profile), 26);
  w.u8(Math.min(p.rowsPerBeat, 255));
  w.u8(Math.min(p.rowsPerMeasure, 255));
  w.u16(orders);
  w.u16(m.instruments.length);
  w.u16(m.samples.length);
  w.u16(m.patterns.length);
  w.u16(mptm ? 0x0891 : rules.flavour === 'it215' ? 0x0215 : 0x0214);
  w.u16(mptm ? 0x0888 : rules.flavour === 'it215' ? 0x0215 : 0x0214);
  let flags = (p.stereo ? 1 : 0) | (p.instrumentMode ? 4 : 0) | (p.pitch === PitchLaw.ItLinear
    ? 8 : 0) | (p.oldEffects ? 16 : 0) | (p.compatibleGxx ? 32 : 0);
  w.u16(flags | (macros ? 0x80 : 0) | (p.extendedFilterRange ? 0x1000 : 0));
  w.u16((message > 0 ? 1 : 0) | (m.editHistory.length > 0 ? 2 : 0) | 4 | (macros ? 8 : 0));
  w.u8(Math.trunc(p.globalVolume / 2));
  w.u8(Math.min(128, Math.max(0, p.samplePreAmp)));
  w.u8(song.speed);
  w.u8(Math.min(255, Math.max(31, Math.trunc(song.tempo / 10000))));
  w.u8(Math.min(128, Math.max(0, p.panSeparation)));
  w.u8(p.pitchWheelDepth & 255);
  w.u16(message);
  w.u32(0);
  let kept = writerMarkKept(m);
  if (kept === null) {
    w.ascii(WriterMark.It);
    w.u8(writerMarkDigit(p.name));
  } else {
    w.put(kept.data.slice());
  }
}

// The pan byte of a channel.
export function itWriterPanOf(c) { return (c.muted ? 128 : 0) | (c.surround ? 100 : Math.trunc(c.pan / 4)); }

// The channels that the song does not have are off, and unlike the last one that it has: that is how a reader counts them.
export function itWriterStrips(w, m) {
  let count = Math.min(m.channels.length, 64);
  let spare = itWriterPanOf(m.channels[count - 1]) === 0xA0 && m.channels[count - 1].volume === 64 ? 0 : 64;
  for (let c = 0; c < 64; c++) w.u8(c < count ? itWriterPanOf(m.channels[c]) : 0xA0);
  for (let c = 0; c < 64; c++) w.u8(c < count ? m.channels[c].volume : spare);
}

export function itWriterHistory(w, m) {
  w.u16(m.editHistory.length);
  for (const line of m.editHistory) {
    let n = itHistoryNumbers(line);
    w.u16(n[0]);
    w.u16(n[1]);
    w.u32(n[2]);
  }
}

export function itWriterInstrument(w, i, page, high) {
  w.ascii('IMPI');
  w.field(i.fileName, page, 12);
  w.u8(0);
  w.u8(i.nna);
  w.u8(i.dct);
  w.u8(i.dca);
  w.u16(Math.trunc(i.fadeout / 32));
  w.u8(i.pitchPanSeparation & 255);
  w.u8(i.pitchPanCenter - 1);
  w.u8(i.globalVolume);
  w.u8(i.pan === null ? 0xA0 : Math.trunc(i.pan / 4));
  w.u8(i.randomVolume);
  w.u8(i.randomPan);
  // not 0x0214: under that number a reader looks for the MIDI program and bank as ModPlug Tracker 1.09 wrote them
  w.u16(0x0215);
  w.u16(itWriterSamples(i));
  w.field(i.name, page, 26);
  w.u8(i.cutoff === null ? 0 : 128 | i.cutoff);
  w.u8(i.resonance === null ? 0 : 128 | i.resonance);
  w.u8(i.plugin > 0 && i.plugin < 128 ? 128 | i.plugin : i.midiChannel);
  // as OpenMPT writes them since 1.17: one less than the number, 7 bits a byte, 255 for none
  w.u8(i.midiProgram > 0 ? i.midiProgram - 1 : 255);
  w.u8(i.midiBank > 0 ? (i.midiBank - 1) & 127 : 255);
  w.u8(i.midiBank > 0 ? Math.min((i.midiBank - 1) >> 7, 255) : 255);
  for (const e of i.map) {
    w.u8(e.note - 1);
    w.u8(e.sample & 255);
  }

  itWriterEnvelope(w, i.volumeEnvelope);
  itWriterEnvelope(w, i.panEnvelope);
  itWriterEnvelope(w, i.pitchEnvelope);
  if (!high) {
    w.u32(0);
    return;
  }

  w.ascii('XTPM');
  for (const e of i.map) w.u8(e.sample >> 8);
}

// How many samples an instrument plays, which only other programs look at.
export function itWriterSamples(i) {
  let found = [];
  for (const e of i.map) {
    if (e.sample > 0 && found.indexOf(e.sample) < 0) found.push(e.sample);
  }

  return Math.min(found.length, 255);
}

export function itWriterEnvelope(w, e) {
  w.u8((e.on ? 1 : 0) | (e.loop === null ? 0 : 2) | (e.sustain === null ? 0 : 4) | (e.carry ? 8 : 0) | (e.isFilter ? 0x80 : 0));
  w.u8(Math.min(e.points.length, 25));
  w.u8(e.loop === null ? 0 : e.loop.start);
  w.u8(e.loop === null ? 0 : e.loop.end);
  w.u8(e.sustain === null ? 0 : e.sustain.start);
  w.u8(e.sustain === null ? 0 : e.sustain.end);
  for (let p = 0; p < 25; p++) {
    w.u8(p < e.points.length ? e.points[p].value & 255 : 0);
    w.u16(p < e.points.length ? e.points[p].tick : 0);
  }

  w.u8(0);
}

export function itWriterHasData(s) { return s.frames > 0 || s.opl !== null || s.externalPath !== null; }

export function itWriterSample(w, s, page) {
  let packed = s.source.storage === SampleStorage.It214 || s.source.storage === SampleStorage.It215,
    wide = s.encoding === SampleEncoding.Pcm16;
  let form = (itWriterHasData(s) ? 1 : 0) | (wide ? 2 : 0) | (s.channels === 2 ? 4 : 0) | (packed && s.frames > 0 ? 8 : 0);
  if (s.loop !== null) form |= s.loop.kind === LoopKind.PingPong ? 16 | 64 : 16;
  if (s.sustain !== null) form |= s.sustain.kind === LoopKind.PingPong ? 32 | 128 : 32;
  w.ascii('IMPS');
  w.field(s.fileName, page, 12);
  w.u8(0);
  w.u8(s.globalVolume);
  w.u8(form);
  w.u8(s.volume);
  w.field(s.name, page, 26);
  w.u8(itWriterConversion(s, packed));
  w.u8(s.pan === null ? 32 : 128 | Math.trunc(s.pan / 4));
  w.u32(s.opl !== null ? 12 : s.frames);
  w.u32(s.loop === null ? 0 : s.loop.start);
  w.u32(s.loop === null ? 0 : s.loop.end);
  w.u32(s.c5Rate);
  w.u32(s.sustain === null ? 0 : s.sustain.start);
  w.u32(s.sustain === null ? 0 : s.sustain.end);
  w.u32(0);
  w.u8(s.vibrato.speed);
  w.u8(s.vibrato.depth);
  w.u8(s.vibrato.sweep);
  w.u8(itWriterWaveOf(s.vibrato.wave));
}

// How the numbers of a sample are stored: 1 with a sign, 2 the high byte first, 4 as differences, or a kind of its own.
export function itWriterConversion(s, packed) {
  if (s.opl !== null) return 0x40;
  if (s.externalPath !== null) return 0x80;
  if (packed) return s.source.storage === SampleStorage.It215 ? 5 : 1;
  return (s.source.unsigned ? 0 : 1) | (s.source.bigEndian ? 2 : 0) | (s.source.storage === SampleStorage.Delta ? 4 : 0);
}

export function itWriterWaveOf(wave) { return (wave === VibratoWave.RampDown
  ? 1 : wave === VibratoWave.Square ? 2 : wave === VibratoWave.Random ? 3 : 0); }

export function itWriterData(w, s, token) {
  if (s.opl !== null) {
    for (const v of s.opl.bytes) w.u8(v);
    return;
  }

  if (s.externalPath !== null) {
    let path = textCodecUtf8Bytes(s.externalPath);
    for (let shift = 28; shift > 0; shift -= 7) {
      if (path.length >> shift !== 0) w.u8(((path.length >> shift) & 127) | 128);
    }

    w.u8(path.length & 127);
    w.put(path);
    return;
  }

  let wide = s.encoding === SampleEncoding.Pcm16;
  if (!(s.source.storage === SampleStorage.It214 || s.source.storage === SampleStorage.It215)) {
    w.put(sampleCodingWrite(s.data, s.frames, s.channels, wide, s.source));
    return;
  }

  for (let c = 0; c < s.channels; c++) {
    w.put(itCompressionPack(s.data, c, s.channels, s.frames, wide, s.source.storage === SampleStorage.It215, token));
  }
}

// A cell says which of its four parts are new and which are the ones of the last time in that channel.
export function itWriterPattern(w, p, format) {
  w.u16(0);
  w.u16(p.rows);
  w.u32(0);
  let masks = new Int32Array(128), notes = new Int32Array(128), instruments = new Int32Array(128), volumes = new Int32Array(128),
    commands = new Int32Array(128);
  notes.fill(-1);
  instruments.fill(-1);
  volumes.fill(-1);
  commands.fill(-1);
  for (let row = 0; row < p.rows; row++) {
    for (let c = 0; c < p.channels; c++) {
      let cell = cellBytesOf(format, p.cells[row * p.channels + c]);
      let mask = 0, command = cell.command * 256 + cell.param;
      if (cell.note >= 0) mask |= cell.note === notes[c] ? 0x10 : 1;
      if (cell.instrument !== 0) mask |= cell.instrument === instruments[c] ? 0x20 : 2;
      if (cell.volume !== 255) mask |= cell.volume === volumes[c] ? 0x40 : 4;
      if (command !== 0) mask |= command === commands[c] ? 0x80 : 8;
      if (mask === 0) continue;
      let fresh = mask !== masks[c] || c === 127;
      w.u8(fresh ? (c + 1) | 128 : c + 1);
      if (fresh) w.u8(mask);
      masks[c] = mask;
      if ((mask & 1) !== 0) w.u8(cell.note);
      if ((mask & 2) !== 0) w.u8(cell.instrument);
      if ((mask & 4) !== 0) w.u8(cell.volume);
      if ((mask & 8) !== 0) w.u16(Math.trunc(command / 256) + cell.param * 256);
      if (cell.note >= 0) notes[c] = cell.note;
      if (cell.instrument !== 0) instruments[c] = cell.instrument;
      if (cell.volume !== 255) volumes[c] = cell.volume;
      if (command !== 0) commands[c] = command;
    }

    w.u8(0);
  }
}
