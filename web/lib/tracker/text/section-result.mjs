// The twin of src/Ample.Tracker/Text/SectionResult.cs: the same names, the same order of work, the same bits.
import { TrackerSampleK } from '../model/sample.mjs';

// A value of the whole song as it is written.
export class SongValue {
  // The word in front of it.
  key = null;
  // The number, or the number of the choice.
  number = 0;
  // What is written.
  word = null;
  // Where.
  at = null;

  // Makes it.
  constructor(key, number, word, at) {
    this.key = key;
    this.number = number;
    this.word = word;
    this.at = at;
  }
}

// A sample as the text says it: its sound is in a file.
export class SampleText {
  // Everything but the sound.
  sample = TrackerSampleK.Empty;
  // The path of the WAV; empty without one.
  path = '';
  // The fingerprint that the sound must have; empty is any.
  hash = '';
  // The bits that the text asks for; 0 is those of the file.
  bits = 0;
  // Whether the text gives a rate.
  hasRate = false;
  // Whether the text gives a loop.
  hasLoop = false;
  // Where the path stands.
  at = null;
  // The sample with its sound; null until the file was asked for.
  loaded = null;
  // What loading it said.
  issues = [];

}

// What a statement of the text says. Places in its issues count from the first line of the statement.
export class SectionResult {
  // Its first word; `song` for a line with values of the song.
  kind = null;
  // The number behind the first word, or -1.
  number = -1;
  // Where that number stands.
  at = null;
  // What is wrong with it.
  issues = [];
  // The title, the name of the format, and other texts.
  text = '';
  // The second text, such as the program that saved the module.
  second = '';
  // The values of the song, quirks and flags.
  values = [];
  // The channel.
  channel = null;
  // The sample.
  sample = null;
  // The instrument.
  instrument = null;
  // The pattern.
  pattern = null;
  // The pattern with the channels of the whole module; made when it is needed.
  wide = null;
  // The place of the first character of each row that is written, or -1.
  rowStarts = Int32Array.of();
  // The line of each row that is written, from 0, or -1.
  rowLines = Int32Array.of();
  // Every instrument number that the pattern or the map uses, and where it was first seen.
  uses = [];
  // The sequence; a speed or tempo of 0 is that of the song.
  sequence = null;
  // The words of the orders, by order.
  orders = [];
  // The tuning.
  tuning = null;
  // The plugin.
  plugin = null;
  // The macros that differ.
  macros = null;
  // Raw bytes.
  data = Uint8Array.of();
  // The file that the bytes stand in; empty when they are in the text.
  dataPath = '';
  // Lines of text.
  lines = [];
  // The kept part, without its data.
  extra = null;
  // Where the file came from.
  origin = null;
  // Raw periods.
  periods = [];

  // Makes it.
  constructor(kind) {
    this.kind = kind;
  }
}
