// The twin of src/Ample.Tracker/Playing/TurnedLoops.cs: the same names, the same order of work, the same bits.
import { TrackerEffect } from '../model/cell.mjs';
import { SampleEncoding } from '../model/sample.mjs';

// Copies of the samples that the invert loop effect (EFx) of ProTracker changes, and which frames are turned round. A frame that is turned
// twice is as before, so one bit per frame is the whole state.
export class TurnedLoops {
  // The copy of a sample by number; an empty list when it has none.
  copies = null;
  // One bit per frame of each copy, 32 in a number.
  marks = null;
  // How many numbers all marks have.
  words = 0;
  // True when a sample was too long for the limits: the effect does nothing to it.
  limited = false;

  constructor(score) {
    let count = score.samples.length, words = 0;
    let bytes = 0;
    let used = score.isMod && TurnedLoops.uses(score.module), limited = false;
    this.copies = new Array(count).fill(null);
    this.marks = new Array(count).fill(null);
    for (let i = 0; i < count; i++) {
      this.copies[i] = [];
      this.marks[i] = [];
      let sample = score.samples[i];
      if (!used || sample.loopEnd === 0 || sample.stereo || sample.source.encoding !== SampleEncoding.Pcm8) continue;
      if (bytes + sample.length > score.limits.maxMutatedBytes) {
        limited = true;
        continue;
      }

      bytes += sample.length;
      this.copies[i] = sample.data.slice();
      this.marks[i] = new Int32Array(Math.trunc((sample.length + 31) / 32));
      words += this.marks[i].length;
    }

    this.words = words;
    this.limited = limited;
  }

  static uses(module) {
    for (const pattern of module.patterns) {
      for (const cell of pattern.cells) {
        if (cell.effect === TrackerEffect.ModExtended && (cell.param & 0xF0) === 0xF0 && (cell.param & 15) !== 0) return true;
      }
    }

    return false;
  }

  // Turns one frame round.
  turn(sample, frame) {
    let copy = this.copies[sample];
    if (frame < 0 || frame >= copy.length) return;
    copy[frame] = ((-1 - copy[frame]) << 16 >> 16);
    this.marks[sample][frame >> 5] ^= 1 << (frame & 31);
  }

  // Everything as in the module.
  reset() {
    for (let i = 0; i < this.marks.length; i++) {
      for (let word = 0; word < this.marks[i].length; word++) {
        if (this.marks[i][word] !== 0) this.set(i, word, 0);
      }
    }
  }

  // Gives 32 frames the marks of a saved state.
  set(sample, word, marks) {
    let changed = this.marks[sample][word] ^ marks;
    for (let bit = 0; bit < 32; bit++) {
      if (((changed >> bit) & 1) !== 0) this.turn(sample, word * 32 + bit);
    }
  }
}
