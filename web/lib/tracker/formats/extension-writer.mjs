// The twin of src/Ample.Tracker/Formats/ExtensionWriter.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/InstrumentExtensions.cpp and Sndfile save code (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { ByteWriter } from './byte-writer.mjs';
import { itWriterPanOf } from './it-writer.mjs';
import { openMptChunksNameOf } from './open-mpt-chunks.mjs';
import { openMptExtensionsNumberOf } from './open-mpt-extensions.mjs';
import { TargetFit } from './target-fit.mjs';
import { CodePage, textCodecUtf8Bytes } from './text-codec.mjs';
import { WriterMark } from './writer-mark.mjs';
import { TrackerFormat } from '../model/enums.mjs';
import { FilterMode, PluginVelocity, PluginVolume } from '../model/instrument.mjs';
import { ModuleFacts } from '../model/module.mjs';
import { ExtraPlace } from '../model/plugin.mjs';
import { TempoMode } from '../model/profile.mjs';
import { profilesStoredBits } from '../model/profiles.mjs';

// Writes what OpenMPT adds to an XM, IT or MPTM file: the counterpart of OpenMptChunks and OpenMptExtensions.

  // ---- The parts with a name of four letters and a length ----

// The names of the patterns, the names and plugins of the channels, and the plugins.
export function extensionWriterChunks(w, m, page) {
  let patterns = 0, names = 0, plugins = 0;
  for (let i = 0; i < m.patterns.length; i++) {
    if (m.patterns[i].name.length > 0) patterns = i + 1;
  }

  for (let i = 0; i < m.channels.length; i++) {
    if (m.channels[i].name.length > 0) names = i + 1;
    if (m.channels[i].plugin !== 0) plugins = i + 1;
  }

  if (patterns > 0) extensionWriterOpen(w, 'PNAM', patterns * 32);
  for (let i = 0; i < patterns; i++) w.field(m.patterns[i].name, page, 32);
  if (names > 0) extensionWriterOpen(w, 'CNAM', names * 20);
  for (let i = 0; i < names; i++) w.field(m.channels[i].name, page, 20);
  if (plugins > 0) extensionWriterOpen(w, 'CHFX', plugins * 4);
  for (let i = 0; i < plugins; i++) w.u32(m.channels[i].plugin);
  for (const p of m.plugins) extensionWriterPlugin(w, p);
}

export function extensionWriterOpen(w, id, size) {
  w.ascii(id);
  w.u32(size);
}

export function extensionWriterPlugin(w, p) {
  let dry = p.dryWet !== 0, program = p.program !== 0;
  let more = (dry ? 8 : 0) + (program ? 8 : 0);
  let data = p.data.slice(), reserved = p.reserved.length === 17 ? p.reserved.slice() : new Uint8Array(17);
  extensionWriterOpen(w, openMptChunksNameOf(p.slot), 136 + data.length + more);
  w.u32(p.magic);
  w.u32(p.id);
  w.u8(p.routing);
  w.u8(p.mixMode);
  w.u8(p.gain);
  w.u8(reserved[0]);
  w.u32(p.output === 0 ? 0 : 127 + p.output);
  for (let i = 1; i < 17; i++) w.u8(reserved[i]);
  w.field(p.name, CodePage.Windows, 32);
  w.field(p.library, CodePage.Windows, 64);
  w.u32(data.length);
  w.put(data);
  // the parts after the data have a length together (SaveMixPlugins, Load_it.cpp 2126-2168 of OpenMPT)
  w.u32(more);
  if (dry) {
    w.ascii('DWRT');
    w.f32(p.dryWet);
  }

  if (!program) return;
  w.ascii('PROG');
  w.s32(p.program);
}

// Whether the macros are other ones than every module has.
export function extensionWriterHasMacros(m) { return !TargetFit.sameMacros(m.macros, ModuleFacts.Macros); }

// The block of 153 macros.
export function extensionWriterMacros(w, macros) {
  for (const text of macros.global) w.field(text, CodePage.Latin1, 32);
  for (const text of macros.parametered) w.field(text, CodePage.Latin1, 32);
  for (const text of macros.fixed) w.field(text, CodePage.Latin1, 32);
}

  // ---- The properties of the instruments ----

// The list of the instruments. A property stands there for all of them, or not at all.
export function extensionWriterInstruments(w, m) {
  let all = new ByteWriter();
  let xm = m.profile.format === TrackerFormat.Xm;
  if (!xm) {
    extensionWriterFields(all, m, '..OF', 4);
    extensionWriterFields(all, m, '...P', 4);
  }

  extensionWriterFields(all, m, '..VR', 2);
  extensionWriterFields(all, m, '.PiM', 1);
  extensionWriterFields(all, m, '..CM', 1);
  extensionWriterFields(all, m, '..PM', 1);
  extensionWriterFields(all, m, '..BM', 2);
  extensionWriterFields(all, m, 'HEVP', 1);
  extensionWriterFields(all, m, 'HOVP', 1);
  extensionWriterFields(all, m, '...R', 1);
  if (!xm) {
    extensionWriterFields(all, m, '..SC', 1);
    extensionWriterFields(all, m, '..SR', 1);
    extensionWriterFields(all, m, '..MF', 1);
    extensionWriterFields(all, m, 'DWPM', 1);
    extensionWriterFields(all, m, 'LTTP', 2);
    extensionWriterFields(all, m, 'PTTF', 2);
    extensionWriterEnvelopes(all, m, 0, '..EV', '.[PV', '.[EV', 'NREV');
    extensionWriterEnvelopes(all, m, 1, '..EP', '.[PP', '.[EP', 'NREA');
    extensionWriterEnvelopes(all, m, 2, '.EiP', '[PiP', '[EiP', 'NREP');
  }

  for (const e of m.extras) {
    if (e.place !== ExtraPlace.Instruments) continue;
    all.ascii(e.id);
    all.u16(m.instruments.length === 0 ? 0 : Math.trunc(e.data.length / m.instruments.length));
    all.put(e.data.slice());
  }

  if (all.length === 0) return;
  w.ascii('XTPM');
  w.put(all.toArray());
}

// The number that a property has in the file.
export function extensionWriterValue(i, id) {
  if (id === '..OF') return i.fadeout;
  if (id === '...P') return i.pan ?? 128;
  if (id === '..VR') return i.volumeRamp;
  if (id === '.PiM') return i.plugin;
  if (id === '..CM') return i.midiChannel;
  if (id === '..PM') return i.midiProgram;
  if (id === '..BM') return i.midiBank;
  if (id === 'HEVP') return i.velocityStyle === PluginVelocity.NoteVolume ? 1 : 0;
  if (id === 'HOVP') return extensionWriterNumberOf(i.volumeStyle);
  if (id === '...R') return openMptExtensionsNumberOf(i.resampling);
  if (id === '..SC') return i.randomCutoff;
  if (id === '..SR') return i.randomResonance;
  if (id === '..MF') return i.filter === FilterMode.LowPass ? 0 : i.filter === FilterMode.HighPass ? 1 : 255;
  if (id === 'DWPM') return i.pitchWheelDepth & 255;
  if (id === 'LTTP') return Math.trunc(i.lockTempo / 10000);
  return i.lockTempo % 10000;
}

export function extensionWriterNumberOf(style) { return (style === PluginVolume.DryWet
  ? 1 : style === PluginVolume.Ignore ? 2 : style === PluginVolume.Custom ? 3 : 0); }

// Whether the instrument itself, as the file has it, does not say this value.
export function extensionWriterNeeds(i, id, value, m) {
  if (id === '..OF') return value % 32 !== 0;
  if (id === '...P') return value % 4 !== 0;
  if (id === '...R') return value !== 5;
  if (id === '..MF') return value !== 255;
  if (id === 'DWPM') return i.pitchWheelDepth !== m.profile.pitchWheelDepth;
  return value !== 0;
}

export function extensionWriterFields(w, m, id, size) {
  let needed = false;
  for (const i of m.instruments) needed |= extensionWriterNeeds(i, id, extensionWriterValue(i, id), m);
  if (!needed) return;
  w.ascii(id);
  w.u16(size);
  for (const i of m.instruments) {
    let value = extensionWriterValue(i, id);
    if (size === 1) w.u8(value);
    else if (size === 2) w.u16(value);
    else w.u32(value);
  }
}

export function extensionWriterEnvelopeOf(i, which) { return which === 0
  ? i.volumeEnvelope : which === 1 ? i.panEnvelope : i.pitchEnvelope; }

// The instrument itself holds 25 points. With more, the number comes first, then the ticks, then the values.
export function extensionWriterEnvelopes(w, m, which, counts, ticks, values, nodes) {
  let most = 0, middle = which === 0 ? 0 : 32;
  let released = false;
  for (const i of m.instruments) {
    let e = extensionWriterEnvelopeOf(i, which);
    most = Math.max(most, e.points.length);
    released |= e.releaseNode !== null;
  }

  if (most > 25) {
    w.ascii(counts);
    w.u16(4);
    for (const i of m.instruments) w.u32(extensionWriterEnvelopeOf(i, which).points.length);
    w.ascii(ticks);
    w.u16(most * 2);
    for (const i of m.instruments) {
      let e = extensionWriterEnvelopeOf(i, which);
      for (let p = 0; p < most; p++) w.u16(p < e.points.length ? e.points[p].tick : 0);
    }

    w.ascii(values);
    w.u16(most);
    for (const i of m.instruments) {
      let e = extensionWriterEnvelopeOf(i, which);
      for (let p = 0; p < most; p++) w.u8(p < e.points.length ? e.points[p].value + middle : 0);
    }
  }

  if (!released) return;
  w.ascii(nodes);
  w.u16(1);
  for (const i of m.instruments) w.u8(extensionWriterEnvelopeOf(i, which).releaseNode ?? 255);
}

  // ---- The properties of the song ----

// The list of the song.
export function extensionWriterSong(w, m) {
  let p = m.profile;
  let song = m.sequences[0];
  let xm = p.format === TrackerFormat.Xm;
  w.ascii('STPM');
  extensionWriterNumber(w, 'VWSL', WriterMark.Version);
  extensionWriterNumber(w, '..TD', Math.trunc(song.tempo / 10000));
  if (song.tempo % 10000 !== 0) extensionWriterNumber(w, 'DTFR', song.tempo % 10000);
  extensionWriterNumber(w, '.BPR', p.rowsPerBeat);
  extensionWriterNumber(w, '.MPR', p.rowsPerMeasure);
  extensionWriterNumber(w, '...C', m.channels.length);
  extensionWriterNumber(w, '..MT', p.tempo === TempoMode.Alternative ? 1 : p.tempo === TempoMode.Modern ? 2 : 0);
  extensionWriterNumber(w, '.MMP', p.mix);
  extensionWriterNumber(w, '.APS', p.samplePreAmp);
  extensionWriterNumber(w, 'VTSV', p.synthPreAmp);
  extensionWriterNumber(w, '.VGD', p.globalVolume);
  if (!xm && song.restart !== 0) extensionWriterNumber(w, '..PR', song.restart);
  extensionWriterNumber(w, 'RSMP', openMptExtensionsNumberOf(p.resampling));
  for (let i = 0; i < m.samples.length; i++) {
    if (m.samples[i].cues.length > 0) extensionWriterCues(w, i + 1, m.samples[i]);
  }

  if (p.swing.length > 0) {
    w.ascii('SWNG');
    w.u16(2 + p.swing.length * 4);
    extensionWriterSwing(w, [...p.swing]);
  }

  let rules = false;
  for (const e of m.extras) rules |= e.place === ExtraPlace.Song && e.id === '.FSM';
  if (!rules) extensionWriterPart(w, '.FSM', profilesStoredBits(p.quirks));
  if (m.artist.length > 0) extensionWriterPart(w, 'AUTH', textCodecUtf8Bytes(m.artist));
  if (m.midiMappings.length > 0) extensionWriterPart(w, 'AMIM', m.midiMappings.slice());
  extensionWriterColors(w, m);
  if (!xm && m.channels.length > 64) {
    w.ascii('SnhC');
    w.u16((m.channels.length - 64) * 2);
    for (let c = 64; c < m.channels.length; c++) {
      w.u8(itWriterPanOf(m.channels[c]));
      w.u8(m.channels[c].volume);
    }
  }

  for (const e of m.extras) {
    if (e.place === ExtraPlace.Song) extensionWriterPart(w, e.id, e.data.slice());
  }
}

export function extensionWriterNumber(w, id, value) {
  w.ascii(id);
  w.u16(4);
  w.u32(value);
}

export function extensionWriterPart(w, id, data) {
  w.ascii(id);
  w.u16(data.length);
  w.put(data);
}

export function extensionWriterCues(w, number, s) {
  w.ascii('CUES');
  w.u16(2 + s.cues.length * 4);
  w.u16(number);
  for (const cue of s.cues) w.u32(cue);
}

// The weights of the rows of a beat.
export function extensionWriterSwing(w, swing) {
  w.u16(swing.length);
  for (const row of swing) w.u32(row);
}

export function extensionWriterColors(w, m) {
  let any = false;
  for (const c of m.channels) any |= c.color !== null;
  if (!any) return;
  w.ascii('CCOL');
  w.u16(m.channels.length * 4);
  for (const c of m.channels) {
    let color = c.color ?? 0;
    w.u8((color >> 16) & 255);
    w.u8((color >> 8) & 255);
    w.u8(color & 255);
    w.u8(c.color === null ? 1 : 0);
  }
}

// What stood behind the last part of a file that is known.
export function extensionWriterTail(w, m) {
  for (const e of m.extras) {
    if (e.place === ExtraPlace.End) w.put(e.data.slice());
  }
}
