// The twin of src/Ample.Tracker/Formats/FormatRules.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/mod_specifications.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { TrackerFormat } from '../model/enums.mjs';

// What a format can hold. A module over these limits plays in AMPLE; a file of the format cannot have it.
export class FormatRules {
  static all = [new FormatRules(TrackerFormat.Mod, 'MOD', 25, 108, 128, 128, 99, 32, 255, 31, 64, 64, 31, 0),
    new FormatRules(TrackerFormat.S3m, 'S3M', 13, 108, 100, 255, 32, 33, 255, 255, 64, 64, 99, 0), new FormatRules(TrackerFormat.Xm,
    'XM', 13, 108, 256, 255, 127, 32, 1000, 31, 1, 1024, 3999, 255), new FormatRules(TrackerFormat.It, 'IT', 1, 120, 240, 256, 127, 32,
    512, 255, 1, 1024, 3999, 255), new FormatRules(TrackerFormat.Mptm, 'MPTM', 1, 120, 4000, 4000, 128, 1, 1000, 255, 1, 1024, 3999,
    255)];
  // The format.
  format = 0;
  // Its name for a person.
  name = null;
  // The lowest note.
  lowNote = 0;
  // The highest note.
  highNote = 0;
  // The most patterns.
  patterns = 0;
  // The most orders.
  orders = 0;
  // The most channels.
  channels = 0;
  // The lowest tempo in beats per minute.
  lowTempo = 0;
  // The highest tempo in beats per minute.
  highTempo = 0;
  // The highest speed.
  speed = 0;
  // The fewest rows of a pattern.
  lowRows = 0;
  // The most rows of a pattern.
  highRows = 0;
  // The most samples.
  samples = 0;
  // The most instruments; 0 has none.
  instruments = 0;

  constructor(format, name, lowNote, highNote, patterns, orders, channels, lowTempo, highTempo, speed, lowRows, highRows, samples,
    instruments) {
    this.format = format;
    this.name = name;
    this.lowNote = lowNote;
    this.highNote = highNote;
    this.patterns = patterns;
    this.orders = orders;
    this.channels = channels;
    this.lowTempo = lowTempo;
    this.highTempo = highTempo;
    this.speed = speed;
    this.lowRows = lowRows;
    this.highRows = highRows;
    this.samples = samples;
    this.instruments = instruments;
  }

  // The rules of a format.
  static of(format) { return FormatRules.all[format]; }
}
