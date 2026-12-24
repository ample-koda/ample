// The twin of src/Ample.Tracker/Formats/ModHeader.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/Load_mod.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { Bytes } from './bytes.mjs';
import { OldSoundTracker } from './old-sound-tracker.mjs';
import { Sniffer } from './sniffer.mjs';

// What the head of a MOD file says: its channels, its samples and the program that made it.
export class ModHeader {
  // 31, or 15 for the oldest files.
  samples = 0;
  // The channels of the song.
  channels = 0;
  // The program or family.
  dialect = null;
  // The profile that plays it.
  profile = null;
  // The program, for people.
  madeWith = null;
  // Whether the mark leaves no doubt.
  certain = true;
  // Whether a pattern of 8 channels is stored as two patterns of 4.
  halves = false;
  // Where the patterns start.
  patternsAt = 1084;
  // The mark in the file, or nothing for the oldest files.
  mark = '';
  // The bytes of the file, in the order that they should have.
  file = new Bytes([], 0);
  // The program of a file with 15 samples.
  program = null;

  constructor(samples, channels, dialect, profile, madeWith) {
    this.samples = samples;
    this.channels = channels;
    this.dialect = dialect;
    this.profile = profile;
    this.madeWith = madeWith;
  }

  // Whether the samples are stored as steps.
  get steps() { return this.mark.length > 0 && this.mark[1] === '\x00'; }

  // Where the song length stands; the restart byte and the 128 orders follow.
  get songAt() { return this.samples === 31 ? 950 : 470; }

  // Reads the head; null when this is no MOD.
  static of(b) {
    if (b.length >= 1084) {
      let mark = b.ascii(1080, 4);
      let file = mark === '.M.K' ? ModHeader.straight(b) : b;
      let marked = ModHeader.marked(file, mark);
      if (marked !== null && ModHeader.wrong(file) <= (mark[1] === '\x00' ? 1 : 40)) {
        marked.mark = mark;
        marked.file = file;
        return marked;
      }
    }

    return ModHeader.old(b);
  }

  static digit(c) { return c >= '0' && c <= '9' ? c.charCodeAt(0) - '0'.charCodeAt(0) : -1; }

  static marked(b, mark) {
    if (mark === 'M.K.' || mark === 'M!K!' || mark === 'PATT' || mark === 'NSMS' || mark === 'LARD' || mark === '.M.K') {
      let header = new ModHeader(31, 4, 'ProTracker', 'protracker-2.3', mark === 'M!K!' ? 'ProTracker 2.3 or later' : 'ProTracker');
      if (mark === 'M.K.' && ModHeader.isGrave(b)) {
        header.channels = 8;
        header.dialect = 'Mod\'s Grave';
        header.madeWith = 'Mod\'s Grave';
      } else if (mark !== 'M.K.' && mark !== 'M!K!') {
        header.madeWith = 'a ProTracker relative';
      }

      return header;
    }

    if (mark === 'M\x00\x00\x00' || mark === '8\x00\x00\x00') {
      return Object.assign(new ModHeader(31, mark[0] === '8' ? 8 : 4, 'Inconexia', 'mod-pc', 'the demo Inconexia'), { certain: false });
    }

    if (mark === 'N.T.') return new ModHeader(31, 4, 'NoiseTracker', 'protracker-vblank', 'NoiseTracker');
    if (mark === 'M&K!' || mark === 'FEST') {
      return new ModHeader(31, 4, 'His Master\'s Noise', 'protracker-vblank', 'His Master\'s NoiseTracker');
    }
    if (mark === 'FLT4' || mark === 'EXO4') return new ModHeader(31, 4, 'StarTrekker', 'startrekker', 'StarTrekker');
    if (mark === 'FLT8' || mark === 'EXO8') {
      return Object.assign(new ModHeader(31, 8, 'StarTrekker', 'startrekker', 'StarTrekker'), { halves: true });
    }
    if (mark === 'OKTA' || mark === 'OCTA' || mark === 'CD81') return new ModHeader(31, 8, 'Octalyser', 'mod-pc', 'Octalyser');
    if (mark === 'WARD') {
      return Object.assign(new ModHeader(31, 8, 'FastTracker 2', 'mod-pc', 'a program for the PC'), { certain: false });
    }
    if (mark === 'CD61') return new ModHeader(31, 6, 'Octalyser', 'mod-pc', 'Octalyser');
    let one = ModHeader.digit(mark[0]), two = ModHeader.digit(mark[1]), last = ModHeader.digit(mark[3]);
    if (one > 0 && mark.endsWith('CHN')) {
      return Object.assign(new ModHeader(31, one, one % 2 === 1 ? 'TakeTracker' : 'FastTracker 2', 'mod-pc',
        one % 2 === 1 ? 'TakeTracker' : 'FastTracker'), { certain: false });
    }

    if (one > 0 && two >= 0 && (mark.endsWith('CH') || mark.endsWith('CN'))) {
      let name = mark[3] === 'N' ? 'TakeTracker' : 'FastTracker 2';
      return Object.assign(new ModHeader(31, one * 10 + two, name, 'mod-pc', name), { certain: false });
    }

    if (last > 0 && mark.startsWith('TDZ')) return new ModHeader(31, last, 'TakeTracker', 'mod-pc', 'TakeTracker');
    if (last >= 4 && last <= 8 && mark.startsWith('FA0')) {
      return Object.assign(new ModHeader(31, last, 'Digital Tracker', 'mod-pc', 'Digital Tracker'), { patternsAt: 1088 });
    }

    return null;
  }

  // An M.K. file with 8 channels: made from a 669, which has no finetune and no volumes, and as long as eight channels need.
  static isGrave(b) {
    let samples = 0;
    for (let i = 0; i < 31; i++) {
      let at = 20 + i * 30;
      let words = b.u16Be(at + 22);
      if (b.u8(at + 24) !== 0 || (words > 0 && b.u8(at + 25) !== 64)) return false;
      samples += words * 2;
    }

    let patterns = 0;
    for (let i = 0; i < 128; i++) {
      let order = b.u8(952 + i);
      if (order < 128) patterns = Math.max(patterns, order + 1);
    }

    if (b.u8(951) !== 0 || samples === 0 || 1084 + patterns * 2048 + samples !== Math.trunc(b.length / 2) * 2) return false;
    return b.length > Sniffer.Head || OldSoundTracker.wrong(b, 1084 + patterns * 1024, true) <= 16;
  }

  // What cannot be right in the heads of the samples.
  static wrong(b) {
    let count = 0;
    for (let i = 0; i < 31; i++) {
      let at = 20 + i * 30;
      if (b.u8(at + 25) > 64) count++;
      if (b.u8(at + 24) > 15) count++;
      if (b.u16Be(at + 26) > b.u16Be(at + 22) * 2) count++;
    }

    return count;
  }

  // In one game the bytes of the head and of the first pattern stand the wrong way round, two by two.
  static straight(b) {
    let data = b.take(0, b.length);
    for (let i = 0; i + 1 < Math.min(data.length, 1084 + 1024); i += 2) {
      if (i === 1080 || i === 1082) continue;
      [data[i], data[i + 1]] = [data[i + 1], data[i]];
    }

    return new Bytes(data, b.length);
  }

  // How many patterns of a file are read. An order behind the end of the song counts too, unless the file is too short for that and what
  // stands there is no pattern.
  patterns(stored) {
    let length = this.file.u8(this.songAt), all = 0, used = 0, most = 0;
    if (length === 0 || length > 128) length = 128;
    let samples = 0;
    for (let i = 0; i < 128; i++) {
      let order = this.file.u8(this.songAt + 2 + i);
      most = Math.max(most, order + 1);
      if (order >= 128 || order < all) continue;
      all = order + 1;
      if (i < length) used = all;
    }

    for (let i = 0; i < this.samples; i++) {
      let words = this.file.u16Be(20 + i * 30 + 22);
      if (words > 1) samples += words * 2;
    }

    let size = 256 * stored, rest = Math.trunc(this.file.length / 2) * 2 - this.patternsAt - samples,
      hidden = this.patternsAt + used * size;
    if (all !== used && (this.samples === 15 || rest === used * size)
      && (hidden + 1024 > this.file.length || OldSoundTracker.wrong(this.file, hidden, true) > 64)) all = used;
    return most > all && rest === most * size ? most : all;
  }

  static old(b) {
    if (!OldSoundTracker.is(b)) return null;
    let header = Object.assign(new ModHeader(15, 4, 'SoundTracker', 'soundtracker-15', ''), { certain: false, patternsAt: 600, file: b });
    let patterns = header.patterns(4), wrong = 0;
    let samples = 0;
    for (let i = 0; i < 15; i++) samples += b.u16Be(20 + i * 30 + 22) * 2;
    let needed = patterns * 1024 + samples;
    if (600 + needed - Math.min(needed, 65536) > b.length) return null;
    for (let p = 0; p < patterns && 600 + p * 1024 + 1024 <= Math.min(b.length, Sniffer.Head); p++) {
      let plays = false;
      for (let i = 0; i < Math.min(b.u8(470), 128); i++) plays |= b.u8(472 + i) === p;
      if (plays) wrong += OldSoundTracker.wrong(b, 600 + p * 1024, false);
    }

    if (wrong > Math.max(512, patterns * 128)) return null;
    header.program = OldSoundTracker.of(b, patterns);
    header.madeWith = header.program.name;
    if (header.program.isUltimate) header.dialect = 'Ultimate SoundTracker';
    return header;
  }
}
