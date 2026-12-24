// The twin of src/Ample.Tracker/Formats/OldSoundTracker.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_stk.cpp and MODTools.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { FlavourRules } from './flavour-rules.mjs';
import { modReaderCell, modReaderNoteOf, modReaderPeriodOf } from './mod-reader.mjs';
import { TrackerEffect } from '../model/cell.mjs';

// A file of the first SoundTrackers: 15 samples and no mark. Everything in it has to make sense, and what its effects mean depends on the
// program, which only the effects themselves show.
export class OldSoundTracker {
  // The programs, from the oldest one on.
  static programs = ['Ultimate SoundTracker 1.0 to 1.21', 'Ultimate SoundTracker 1.8 to 2.0',
    'SoundTracker 2.0 of The Exterminator or D.O.C. SoundTracker II', 'SoundTracker III, IV or VI', 'D.O.C. SoundTracker IX',
    'Master SoundTracker 1.0', 'SoundTracker 2.0 to 2.2'];
  static firstUltimate = 0;
  static ultimate = 1;
  static exterminator = 2;
  static third = 3;
  static ninth = 4;
  static master = 5;
  static second = 6;
  version = 0;
  slides = false;

  constructor() {
  }

  // The program, for people.
  get name() { return OldSoundTracker.programs[this.version]; }

  // Whether it is a program of the first author, in which the effects 1 and 2 mean something else.
  get isUltimate() { return this.version <= OldSoundTracker.ultimate; }

  // The letters that no name has: control characters, and everything above 127.
  static strange(b, at, length) {
    let count = 0;
    for (let i = 0; i < length; i++) {
      let c = b.u8(at + i);
      if (c !== 0 && (c < 32 || c > 127)) count++;
    }

    return count;
  }

  // 2 for a name with its end, 1 for none, 0 for what is no name.
  static nameKind(b, at, length) {
    let ended = false, letters = false;
    for (let i = 0; i < length; i++) {
      let c = b.u8(at + i);
      if (c !== 0 && (c < 32 || c > 127)) return 0;
      if (c === 0) ended = true;
      else if (ended) return 0;
      else letters = true;
    }

    return !ended ? 0 : letters ? 2 : 1;
  }

  // Whether the head of a file is one with 15 samples, and its first pattern a pattern.
  static is(b) {
    if (b.length < 600 + 1024) return false;
    let inTitle = OldSoundTracker.strange(b, 0, 20), strange = inTitle, names = 0, broken = 0, volumes = 0, highest = 0;
    let words = 0;
    for (let i = 0; i < 15; i++) {
      let at = 20 + i * 30;
      strange += OldSoundTracker.strange(b, at, 22) + (b.u8(at + 24) !== 0 ? 16 : 0);
      let kind = OldSoundTracker.nameKind(b, at, 22);
      if (kind === 2) names++;
      if (kind === 0) broken++;
      if (strange > 48 || b.u8(at + 25) > 64 || b.u16Be(at + 22) > 37000) return false;
      words += b.u16Be(at + 22);
      volumes |= b.u8(at + 25);
    }

    if ((inTitle > 5 && (names < 4 || broken > 1)) || words === 0 || volumes === 0) return false;
    for (let i = 0; i < 128; i++) highest = Math.max(highest, b.u8(472 + i));
    if (b.u8(470) > 128 || b.u8(471) > 220 || highest > 63 || (b.u8(471) === 0 && b.u8(470) === 0 && highest === 0)) return false;
    return OldSoundTracker.wrong(b, 600, false) <= 16;
  }

  // How many bytes of a pattern of four channels cannot be right.
  static wrong(b, at, wide) {
    let wrong = 0, mask = wide ? 0xE0 : 0xF0;
    for (let i = 0; i < 256; i++) {
      let first = b.u8(at + i * 4), period = ((first & 15) << 8) | b.u8(at + i * 4 + 1);
      if ((first & mask) !== 0) wrong++;
      if (wide || period === 0 || period === 0xFFF) continue;
      let note = modReaderNoteOf(period);
      if (note < FlavourRules.lowPaula || note > FlavourRules.highPaula || Math.abs(modReaderPeriodOf(note) - period) > 1) wrong += 2;
    }

    return wrong;
  }

  // Finds the program from the head and all patterns.
  static of(b, patterns) {
    let made = new OldSoundTracker();
    let disks = true;
    for (let i = 0; i < 15; i++) {
      let at = 20 + i * 30;
      if ((b.is(at, 'st-') || b.is(at, 'ST-')) && b.u8(at + 5) === ':'.charCodeAt(0)) disks = false;
      if (b.u16Be(at + 22) > 4999 || b.u16Be(at + 26) > 9999) made.version = OldSoundTracker.master;
    }

    if (OldSoundTracker.tempo(b) !== 120) {
      let late = made.version > OldSoundTracker.ultimate;
      made.version = Math.max(made.version, late ? (disks ? OldSoundTracker.ninth
        : OldSoundTracker.master) : disks ? OldSoundTracker.ultimate : OldSoundTracker.exterminator);
    }

    let breaks = 0;
    for (let p = 0; p < patterns; p++) breaks += made.look(b, 600 + p * 1024, disks);
    if (breaks > patterns + 32 && made.version === OldSoundTracker.second) made.version = OldSoundTracker.master;
    return made;
  }

  // The byte for the tempo; 120 when the file does not say one that counts.
  static tempo(b) { return b.u8(471) === 0 || b.is(0, 'jjk55\x00') ? 120 : b.u8(471); }

  // Gives the number of effects D in the pattern.
  look(b, from, disks) {
    let breaks = 0, single = 0, empty = 0;
    for (let i = 0; i < 256; i++) {
      let at = from + i * 4;
      let effect = b.u8(at + 2) & 15, param = b.u8(at + 3);
      if (empty !== 0 && b.all(at, 4, 0)) {
        // much room behind the last D: it was the end of the pattern
        empty++;
        if (empty > 32) this.version = OldSoundTracker.second;
      } else {
        empty = 0;
      }

      if (effect === 1 || effect === 2) {
        if (param > 0x1F && this.version === OldSoundTracker.ultimate) this.version = disks
          ? OldSoundTracker.ultimate : OldSoundTracker.firstUltimate;
        else if (effect === 1 && (param > 0 && param < 3)) this.version = Math.max(this.version, OldSoundTracker.exterminator);
        else if (effect === 1 && (param === 0x37 || param === 0x47)
          && this.version <= OldSoundTracker.exterminator) this.version = disks
          ? OldSoundTracker.ultimate : OldSoundTracker.firstUltimate;
      } else if (effect === 11) {
        this.version = OldSoundTracker.second;
      } else if (effect >= 12 && effect <= 14) {
        this.version = Math.max(this.version, OldSoundTracker.exterminator);
        if (effect === 13) {
          empty = 1;
          if (param !== 0 || i >= 4) breaks++;
        } else if (effect === 14 && (param > 1 || ++single > 1)) {
          this.slides = true;
        }
      } else if (effect === 15) {
        this.version = Math.max(this.version, OldSoundTracker.third);
      }
    }

    if (breaks > 0 && breaks < 3) this.version = OldSoundTracker.second;
    return breaks;
  }

  // A cell with the effect that these numbers meant in the program.
  cell(period, instrument, command, param) {
    let cell = modReaderCell(period, instrument, 0, 0);
    if (command === 0 && param === 0) return cell;
    if (command === 13 && this.version !== OldSoundTracker.second) command = 10;
    else if (command === 13) param = 0;
    else if (command === 12) param &= 127;
    else if (command === 15) param &= 15;
    else if (command === 14 && this.slides && (param > 1 || this.version < OldSoundTracker.ninth)) return ({ ...cell,
      effect: TrackerEffect.Raw, param: ((0xE00 | param) & 65535) });
    if (!this.isUltimate) return modReaderCell(period, instrument, command, param);
    if (command === 0) {
      return param < 3 ? cell : ({ ...cell, effect: TrackerEffect.Arpeggio, param: (param & 65535) });
    }
    if (command === 1) {
      return param === 0 ? cell : ({ ...cell, effect: TrackerEffect.Arpeggio, param: (param & 65535) });
    }
    if (command !== 2 || param === 0) return cell;
    return (param & 15) !== 0 ? ({ ...cell, effect: TrackerEffect.PortamentoUp, param: ((param & 15) & 65535) }) : ({ ...cell,
      effect: TrackerEffect.PortamentoDown, param: ((param >> 4) & 65535) });
  }
}
