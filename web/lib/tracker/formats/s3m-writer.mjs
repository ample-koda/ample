// The twin of src/Ample.Tracker/Formats/S3mWriter.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_s3m.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { checkToken } from '../base.mjs';
import { ByteWriter } from './byte-writer.mjs';
import { cellBytesOf } from './cell-bytes.mjs';
import { extensionWriterTail } from './extension-writer.mjs';
import { s3mPanDefault, s3mPanNumber } from './s3m-pan.mjs';
import { sampleCodingWrite } from './sample-coding.mjs';
import { CodePage } from './text-codec.mjs';
import { WriterMark, writerMarkDigit, writerMarkKept } from './writer-mark.mjs';
import { TrackerFormat, trackerPlace } from '../model/enums.mjs';
import { TrackerSequenceK } from '../model/pattern.mjs';
import { Quirk } from '../model/quirk.mjs';
import { SampleEncoding, SampleStorage, sampleSource } from '../model/sample.mjs';

// Writes an S3M file of a module that was made to fit one.

// The file, or nothing when it cannot be made: the reason is in the list then.
export function s3mWriterWrite(m, losses, token) {
  let w = new ByteWriter();
  let song = m.sequences[0];
  let orders = Math.max(2, song.orders.length + song.orders.length % 2);
  s3mWriterHead(w, m, song, orders);
  for (const o of song.orders) w.u8(o === TrackerSequenceK.Skip ? 254 : o === TrackerSequenceK.End ? 255 : o);
  w.fill(orders - song.orders.length, 255);
  let samplesAt = w.length, patternsAt = samplesAt + m.samples.length * 2;
  w.fill((m.samples.length + m.patterns.length) * 2, 0);
  for (let c = 0; c < 32; c++) w.u8(c < m.channels.length ? s3mWriterPan(m.channels[c], m.profile.stereo) : 0);
  w.align(16);
  let heads = new Int32Array(m.samples.length);
  for (let i = 0; i < heads.length; i++) {
    heads[i] = w.length;
    w.u16At(samplesAt + i * 2, Math.trunc(w.length / 16));
    s3mWriterSample(w, m.samples[i], m.samples[i].frames > 0 ? s3mWriterCardAddress(m.profile.name, i) : 0);
  }

  for (let p = 0; p < m.patterns.length; p++) {
    checkToken(token);
    w.align(16);
    if (w.length >= 1 << 20) {
      losses.refuse('The heads and the patterns take more than the 1,048,576 bytes that an S3M can point at.', trackerPlace(undefined,
        undefined, undefined, undefined, undefined, undefined, undefined, p));
      return Uint8Array.of();
    }

    w.u16At(patternsAt + p * 2, Math.trunc(w.length / 16));
    s3mWriterPattern(w, m.patterns[p]);
  }

  for (let i = 0; i < heads.length; i++) {
    checkToken(token);
    let s = m.samples[i];
    if (s.frames === 0) continue;
    w.align(16);
    let place = Math.trunc(w.length / 16);
    if (place >= 1 << 24) {
      losses.refuse('The samples take more than the 268,435,456 bytes that an S3M can point at.', trackerPlace(undefined, undefined,
        undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, `sample ${i + 1}`));
      return Uint8Array.of();
    }

    w.u8At(heads[i] + 0x0D, place >> 16);
    w.u16At(heads[i] + 0x0E, place & 0xFFFF);
    w.put(sampleCodingWrite(s.data, s.frames, s.channels, s.encoding === SampleEncoding.Pcm16, sampleSource(SampleStorage.Raw, true)));
  }

  extensionWriterTail(w, m);
  return w.toArray();
}

export function s3mWriterHead(w, m, song, orders) {
  let p = m.profile;
  w.field(m.title, CodePage.Dos, 28);
  w.u8(0x1A);
  w.u8(16);
  w.u16(0);
  w.u16(orders);
  w.u16(m.samples.length);
  w.u16(m.patterns.length);
  w.u16((p.quirks.bits[Quirk.St2Vibrato] !== 0 ? 1 : 0) | (p.amigaLimits ? 0x10 : 0) | (p.fastVolumeSlides ? 0x40 : 0));
  w.u16(0x1320);
  w.u16(2);
  w.ascii('SCRM');
  w.u8(Math.trunc(p.globalVolume / 4));
  w.u8(song.speed);
  w.u8(Math.trunc(song.tempo / 10000));
  w.u8(Math.min(127, Math.max(16, p.samplePreAmp)) | (p.stereo ? 128 : 0));
  w.u8(16);
  w.u8(0xFC);
  let kept = writerMarkKept(m);
  if (kept === null) {
    w.ascii(WriterMark.S3m);
    w.u8(writerMarkDigit(p.name));
    w.u16(0);
  } else {
    w.put(kept.data.slice());
  }

  w.u16(0);
  for (let c = 0; c < 32; c++) w.u8(c < m.channels.length ? m.channels[c].s3mType : 255);
}

// A channel that is where its type puts it needs no place of its own.
export function s3mWriterPan(c, stereo) { return c.pan === s3mPanDefault(c.s3mType, stereo) ? 0 : 32 | s3mPanNumber(c.pan); }

// Scream Tracker leaves the place of a sample in the memory of a Gravis card, and 1 with a Sound Blaster. Other players look at it to
// know which of the two they must sound like (Load_s3m.cpp, gusAddresses); 0 says that another program wrote the file.
export function s3mWriterCardAddress(profile, sample) { return profile === 'scream-tracker-3-gus' ? sample + 2
  : profile === 'scream-tracker-3-sb' ? 1 : 0; }

export function s3mWriterSample(w, s, address) {
  let fm = s.opl !== null, sound = s.frames > 0;
  w.u8(fm ? 2 : sound ? 1 : 0);
  w.field(s.fileName, CodePage.Dos, 12);
  w.fill(3, 0);
  if (s.opl !== null) {
    for (const v of s.opl.bytes) w.u8(v);
  } else {
    w.u32(s.frames);
    w.u32(s.loop === null ? 0 : s.loop.start);
    w.u32(s.loop === null ? 0 : s.loop.end);
  }

  w.u8(s.volume);
  w.u16(0);
  w.u8(fm ? 0 : (s.loop === null ? 0 : 1) | (s.channels === 2 ? 2 : 0) | (s.encoding === SampleEncoding.Pcm16 ? 4 : 0));
  w.u32(s.c5Rate);
  w.fill(4, 0);
  w.u16(address);
  w.fill(6, 0);
  w.field(s.name, CodePage.Dos, 28);
  w.ascii(fm ? 'SCRI' : 'SCRS');
}

export function s3mWriterPattern(w, p) {
  let start = w.length;
  w.u16(0);
  for (let row = 0; row < p.rows; row++) {
    for (let c = 0; c < p.channels; c++) {
      let cell = cellBytesOf(TrackerFormat.S3m, p.cells[row * p.channels + c]);
      let note = cell.note !== 255 || cell.instrument !== 0, volume = cell.volume !== 255,
        command = cell.command !== 0 || cell.param !== 0;
      if (!note && !volume && !command) continue;
      w.u8(c | (note ? 32 : 0) | (volume ? 64 : 0) | (command ? 128 : 0));
      if (note) {
        w.u8(cell.note);
        w.u8(cell.instrument);
      }

      if (volume) w.u8(cell.volume);
      if (!command) continue;
      w.u8(cell.command);
      w.u8(cell.param);
    }

    w.u8(0);
  }

  w.u16At(start, w.length - start);
}
