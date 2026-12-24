// The twin of src/Ample.Tracker/Formats/XmWriter.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_xm.cpp and XMTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { checkToken } from '../base.mjs';
import { ByteWriter } from './byte-writer.mjs';
import { cellBytesOf } from './cell-bytes.mjs';
import { extensionWriterChunks, extensionWriterHasMacros, extensionWriterInstruments, extensionWriterMacros, extensionWriterSong, extensionWriterTail } from './extension-writer.mjs';
import { OpenMptChunks } from './open-mpt-chunks.mjs';
import { profileFitHasMacroEffects } from './profile-fit.mjs';
import { sampleCodingWrite } from './sample-coding.mjs';
import { CodePage, textCodecEncodeMessage } from './text-codec.mjs';
import { writerMarkXmMaker } from './writer-mark.mjs';
import { TrackerEffect, VolumeCommand } from '../model/cell.mjs';
import { TrackerFormat, trackerPlace } from '../model/enums.mjs';
import { PitchLaw } from '../model/profile.mjs';
import { LoopKind, SampleEncoding, SampleStorage, VibratoWave, sampleSource } from '../model/sample.mjs';

// Writes an XM file, version 1.04, of a module that was made to fit one.

// The file, or nothing when it cannot be made: the reason is in the list then.
export function xmWriterWrite(m, owned, rules, losses, token) {
  let w = new ByteWriter();
  let song = m.sequences[0];
  w.ascii('Extended Module: ');
  w.spaced(m.title, CodePage.Windows, 20);
  w.u8(0x1A);
  w.ascii(writerMarkXmMaker(m.profile, rules.extended).padEnd(20));
  w.u16(0x0104);
  w.u32(276);
  w.u16(song.orders.length);
  w.u16(song.restart);
  w.u16(m.channels.length);
  w.u16(m.patterns.length);
  w.u16(m.instruments.length);
  w.u16((m.profile.pitch === PitchLaw.Ft2Linear ? 1 : 0) | (m.profile.extendedFilterRange ? 0x1000 : 0));
  w.u16(song.speed);
  w.u16(Math.trunc(song.tempo / 10000));
  for (const o of song.orders) w.u8(o);
  w.fill(256 - song.orders.length, 0);
  for (let p = 0; p < m.patterns.length; p++) {
    checkToken(token);
    let start = w.length;
    xmWriterPattern(w, m.patterns[p]);
    if (w.length - start - 9 <= 65535) continue;
    losses.refuse(`Pattern ${p} takes ${w.length - start - 9} bytes; an XM has at most 65,535 for one.`, trackerPlace(undefined,
      undefined, undefined, undefined, undefined, undefined, undefined, p));
    return Uint8Array.of();
  }

  let first = 0;
  for (let i = 0; i < m.instruments.length; i++) {
    checkToken(token);
    xmWriterInstrument(w, m, m.instruments[i], first, owned[i]);
    first += owned[i];
  }

  if (rules.extended) {
    if (m.message.length > 0) {
      let message = textCodecEncodeMessage(m.message, CodePage.Windows).data;
      w.ascii('text');
      w.u32(message.length);
      w.put(message);
    }

    // a file that says FastTracker 2 and has no macros gets silent ones when it is read (Load_xm.cpp 1058-1063 of OpenMPT), so they are written when they
    // are used
    if (extensionWriterHasMacros(m) || profileFitHasMacroEffects(m)) {
      w.ascii('MIDI');
      w.u32(OpenMptChunks.MacroBytes);
      extensionWriterMacros(w, m.macros);
    }

    extensionWriterChunks(w, m, CodePage.Windows);
    extensionWriterInstruments(w, m);
    extensionWriterSong(w, m);
  }

  extensionWriterTail(w, m);
  return w.toArray();
}

export function xmWriterPattern(w, p) {
  w.u32(9);
  w.u8(0);
  w.u16(p.rows);
  let sizeAt = w.length;
  w.u16(0);
  let any = false;
  for (const c of p.cells) {
    any |= c.note !== 0 || c.instrument !== 0 || c.volumeCommand !== VolumeCommand.None
      || c.effect !== TrackerEffect.None || c.param !== 0;
  }
  if (!any) return;
  let start = w.length;
  for (const c of p.cells) xmWriterCell(w, cellBytesOf(TrackerFormat.Xm, c));
  w.u16At(sizeAt, (w.length - start) & 0xFFFF);
}

export function xmWriterCell(w, c) {
  let mask = (c.note !== 0 ? 1 : 0) | (c.instrument !== 0 ? 2
    : 0) | (c.volume !== 0 ? 4 : 0) | (c.command !== 0 ? 8 : 0) | (c.param !== 0 ? 16 : 0);
  if (mask !== 31) w.u8(mask | 128);
  if ((mask & 1) !== 0) w.u8(c.note);
  if ((mask & 2) !== 0) w.u8(c.instrument);
  if ((mask & 4) !== 0) w.u8(c.volume);
  if ((mask & 8) !== 0) w.u8(c.command);
  if ((mask & 16) !== 0) w.u8(c.param);
}

export function xmWriterInstrument(w, m, i, first, count) {
  w.u32(count === 0 ? 33 : 263);
  w.field(i.name, CodePage.Windows, 22);
  w.u8(i.xmTypeByte);
  w.u16(count);
  w.u32(40);
  if (count === 0) return;
  for (let k = 12; k < 108; k++) {
    let sample = i.map[k].sample - first - 1;
    w.u8(sample >= 0 && sample < count ? sample : count);
  }

  xmWriterPoints(w, i.volumeEnvelope, 0);
  xmWriterPoints(w, i.panEnvelope, 32);
  w.u8(i.volumeEnvelope.points.length);
  w.u8(i.panEnvelope.points.length);
  xmWriterMarks(w, i.volumeEnvelope);
  xmWriterMarks(w, i.panEnvelope);
  w.u8(xmWriterType(i.volumeEnvelope));
  w.u8(xmWriterType(i.panEnvelope));
  let v = m.samples[first].vibrato;
  w.u8(xmWriterWaveOf(v.wave));
  w.u8(v.sweep);
  w.u8(v.depth);
  w.u8(v.speed);
  w.u16(i.fadeout);
  w.u8(i.midiChannel !== 0 ? 1 : 0);
  w.u8(i.midiChannel !== 0 ? Math.min(i.midiChannel, 16) - 1 : 0);
  w.u16(Math.max(i.midiProgram - 1, 0));
  w.u16(i.pitchWheelDepth & 0xFFFF);
  w.fill(16, 0);
  for (let s = first; s < first + count; s++) xmWriterHead(w, m.samples[s]);
  for (let s = first; s < first + count; s++) {
    let one = m.samples[s];
    if (one.frames > 0) {
      w.put(sampleCodingWrite(one.data, one.frames, one.channels, one.encoding === SampleEncoding.Pcm16,
        sampleSource(SampleStorage.Delta)));
    }
  }
}

export function xmWriterPoints(w, e, middle) {
  for (let i = 0; i < 12; i++) {
    w.u16(i < e.points.length ? e.points[i].tick : 0);
    w.u16(i < e.points.length ? e.points[i].value + middle : 0);
  }
}

export function xmWriterMarks(w, e) {
  w.u8(e.sustain === null ? 0 : e.sustain.start);
  w.u8(e.loop === null ? 0 : e.loop.start);
  w.u8(e.loop === null ? 0 : e.loop.end);
}

export function xmWriterType(e) { return (e.on ? 1 : 0) | (e.sustain === null ? 0 : 2) | (e.loop === null ? 0 : 4); }

export function xmWriterWaveOf(wave) { return (wave === VibratoWave.Square
  ? 1 : wave === VibratoWave.RampUp ? 2 : wave === VibratoWave.RampDown ? 3 : wave === VibratoWave.Random ? 4 : 0); }

export function xmWriterHead(w, s) {
  let unit = s.channels * (s.encoding === SampleEncoding.Pcm16 ? 2 : 1),
    loop = s.loop === null ? 0 : s.loop.kind === LoopKind.PingPong ? 2 : 1;
  w.u32(s.frames * unit);
  w.u32(s.loop === null ? 0 : s.loop.start * unit);
  w.u32(s.loop === null ? 0 : (s.loop.end - s.loop.start) * unit);
  w.u8(s.volume);
  w.u8(s.finetune & 255);
  w.u8(loop | (s.encoding === SampleEncoding.Pcm16 ? 16 : 0) | (s.channels === 2 ? 32 : 0));
  w.u8(s.pan ?? 128);
  w.u8(s.relativeNote & 255);
  // Spaces and the length of the name, as FastTracker 2 has them: with other bytes a reader takes the file for one of another program.
  let length = w.length;
  w.u8(0);
  w.u8At(length, w.spaced(s.name, CodePage.Windows, 22));
}
