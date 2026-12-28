// The twin of src/Ample.Tracker/Formats/OpenMptChunks.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_it.cpp and plugins/PlugInterface.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { CodePage, textCodecDecode, textCodecField, textCodecMessage, textCodecStop } from './text-codec.mjs';
import { numText } from '../foundations/num.mjs';
import { trackerPlace } from '../model/enums.mjs';
import { ModelLimits } from '../model/limits.mjs';
import { ExtraPlace, TrackerPluginK, trackerExtra, trackerMidiMacros, trackerPlugin } from '../model/plugin.mjs';

// The parts that ModPlug and OpenMPT put in XM and IT files: a message, macros, names, plugins.
export const OpenMptChunks = {
  // The bytes of the block of macros: 153 texts of 32.
  MacroBytes: 4896,
};

// Reads the parts from where the reader is, until something else comes.
export function openMptChunksRead(r, d, page) {
  let b = r.file;
  while (true) {
    let at = r.end, size = b.u32(at + 4);
    if (b.left(at, 8) < 8 || size > b.length - at - 8) return;
    let from = at + 8;
    if (b.is(at, 'text')) {
      d.message = textCodecMessage(b.take(from, size), page);
    } else if (b.is(at, 'MIDI')) {
      d.macros = openMptChunksMacros(b, from, size);
    } else if (b.is(at, 'PNAM')) {
      for (let i = 0; i < d.patterns.length && (i + 1) * 32 <= size; i++) d.patterns[i] = ({ ...d.patterns[i], name: textCodecField(b,
        from + i * 32, 32, page) });
      openMptChunksLater(d, 'PNAM', from, size, b, d.patterns.length === 0);
    } else if (b.is(at, 'CNAM')) {
      d.needChannels(Math.min(Math.trunc(size / 20), ModelLimits.Channels));
      for (let i = 0; i < d.channels.length && (i + 1) * 20 <= size; i++) d.channels[i] = ({ ...d.channels[i], name: textCodecField(b,
        from + i * 20, 20, page) });
    } else if (b.is(at, 'CHFX')) {
      d.needChannels(Math.min(Math.trunc(size / 4), ModelLimits.Channels));
      for (let i = 0; i < d.channels.length && (i + 1) * 4 <= size; i++) {
        d.channels[i] = ({ ...d.channels[i], plugin: Math.min(b.u32(from + i * 4), ModelLimits.Plugins) });
      }
    } else if (openMptChunksSlotOf(b, at) > 0 && size >= 132) {
      openMptChunksPlugin(r, d, openMptChunksSlotOf(b, at), from, size);
    } else {
      return;
    }

    r.reach(from + size);
  }
}

// In an IT file the names of the patterns stand before the patterns: they wait among the extras until there are any.
export function openMptChunksLater(d, id, from, size, b, wait) {
  if (wait) d.extras.push(trackerExtra(id, ExtraPlace.Header, -1, b.take(from, size)));
}

// Gives the patterns the names that waited for them.
export function openMptChunksNamePatterns(d, page) {
  for (let i = d.extras.length - 1; i >= 0; i--) {
    let waiting = d.extras[i];
    if (waiting.order !== -1 || waiting.id !== 'PNAM') continue;
    d.extras.splice(i, 1);
    let names = waiting.data.slice();
    for (let p = 0; p < d.patterns.length && (p + 1) * 32 <= names.length; p++) {
      d.patterns[p] = ({ ...d.patterns[p], name: textCodecDecode(names.subarray(p * 32, p * 32 + 32).slice(), page) });
    }
  }
}

// The number of a plugin slot from the name of its part (FX00 is 1, F100 is 101); 0 when it is no such name.
export function openMptChunksSlotOf(b, at) {
  if (b.u8(at) !== 'F'.charCodeAt(0)) return 0;
  let high = b.u8(at + 1), ten = b.u8(at + 2) - '0'.charCodeAt(0), one = b.u8(at + 3) - '0'.charCodeAt(0);
  if (ten < 0 || ten > 9 || one < 0 || one > 9) return 0;
  let slot = high === 'X'.charCodeAt(0) ? ten * 10 + one + 1
    : high >= '1'.charCodeAt(0) && high <= '9'.charCodeAt(0) ? (high - '0'.charCodeAt(0)) * 100 + ten * 10 + one + 1 : 0;
  return slot > ModelLimits.Plugins ? 0 : slot;
}

// The name of the part of a plugin slot.
export function openMptChunksNameOf(slot) {
  let n = slot - 1;
  let low = numText(n % 100).padStart(2, '0');
  return n < 100 ? 'FX' + low : 'F' + numText(Math.trunc(n / 100)) + low;
}

export function openMptChunksPlugin(r, d, slot, at, size) {
  let b = r.file;
  let output = (b.u32(at + 12) & 0xFF), program = 0;
  let dry = 0;
  let data = Math.min(b.u32(at + 128), size - 132), p = at + 136 + data;
  // the length of what follows the data; a slot may end right after it (ReadMixPluginChunk, Load_it.cpp 2268-2310 of OpenMPT)
  let end = p > at + size ? p : Math.min(at + size, p + b.u32(p - 4));
  while (p + 8 <= end) {
    if (b.is(p, 'DWRT')) {
      dry = b.f32(p + 4);
      if (!Number.isFinite(dry)) {
        dry = 0;
        r.issues.warn('AMP7044', `The dry part of plugin ${slot} is no number: 0 is taken.`, trackerPlace(undefined, undefined,
          undefined, p, openMptChunksNameOf(slot)));
      }

      p += 8;
    } else if (b.is(p, 'PROG')) {
      program = Math.max(0, b.s32(p + 4));
      p += 8;
    } else {
      p += 8 + b.u32(p + 4);
    }
  }

  let reserved = new Uint8Array(17);
  reserved[0] = (b.u8(at + 11) & 255);
  for (let i = 0; i < 16; i++) reserved[i + 1] = (b.u8(at + 16 + i) & 255);
  let any = false;
  for (const v of reserved) any |= v !== 0;
  let magic = b.u32(at), id = b.u32(at + 4);
  let name = textCodecStop(b, at + 32, 32, CodePage.Windows), library = textCodecStop(b, at + 64, 64, CodePage.Windows);
  if (magic === 0 && id === 0) return;
  for (const have of d.plugins) {
    if (have.slot !== slot) continue;
    r.issues.warn('AMP7046', `Plugin ${slot} is there twice; the first one counts.`, trackerPlace(undefined, undefined, undefined, at,
      openMptChunksNameOf(slot)));
    return;
  }

  d.plugins.push(trackerPlugin(slot, (magic >>> 0), (id >>> 0), { routing: (b.u8(at + 8) & 255), mixMode: (b.u8(at + 9) & 255),
    gain: (b.u8(at + 10) & 255), output: output >= 128 ? output - 127 : 0, name, library, dryWet: Math.fround(dry), program,
    data: b.take(at + 132, data), reserved: any ? reserved : new Uint8Array(0) }));
  let what = magic === TrackerPluginK.Vst2 ? `Plugin ${slot} is the VST plugin ${library}: it is named, not loaded.`
    : `Plugin ${slot} is ${library} (${name}).`;
  r.issues.note('AMP7051', what, trackerPlace(undefined, undefined, undefined, at, openMptChunksNameOf(slot)));
}

// The macros of a block of 153 texts; the ones that are cut off are empty.
export function openMptChunksMacros(b, at, size) {
  let all = new Array(153).fill(null);
  for (let i = 0; i < 153; i++) all[i] = (i + 1) * 32 <= size ? textCodecStop(b, at + i * 32, 32, CodePage.Latin1) : '';
  return trackerMidiMacros([...all.slice(0, 9)], [...all.slice(9, 25)], [...all.slice(25, 153)]);
}
