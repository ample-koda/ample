// The twin of src/Ample.Tracker/Editing/EditState.cs: the same names, the same order of work, the same bits.
import { addTo } from '../base.mjs';
import { numInt, numShortest, numText } from '../foundations/num.mjs';
import { TrackerPlaceK, TrackerSeverity, trackerIssue } from '../model/enums.mjs';
import { hashingOfSamples } from '../model/hashing.mjs';
import { trackerSample } from '../model/sample.mjs';
import { cellBlocksSorted } from '../text/cell-blocks.mjs';
import { TextFile } from '../text/importer.mjs';
import { Word, WordKind } from '../text/lexer.mjs';
import { trackerSampleBytes } from '../text/options.mjs';
import { sampleLoaderLoad } from '../text/sample-loader.mjs';
import { samplePathsWrong } from '../text/sample-paths.mjs';
import { SampleText } from '../text/section-result.mjs';
import { wavFileWrite } from '../text/wav-file.mjs';

// A module while a command changes it: what it was, what it is now, which numbers moved, and why the command is refused.
export class EditState {
  samples = null;
  moves = new Map();
  sounds = new Set();
  // The text.
  reading = null;
  // What the module was.
  before = null;
  // What it is.
  now = null;
  // What a person has to know.
  issues = [];
  // New sample files.
  files = [];
  // What is selected afterwards; null leaves it.
  selection = null;
  // Whether the command cannot be done.
  refused = false;

  // Makes it for a text that was read without its samples.
  constructor(reading, samples) {
    this.reading = reading;
    this.before = reading.module;
    this.now = reading.module;
    this.samples = samples;
  }

  // The format of the cells.
  get format() { return this.now.profile.format; }

  // Refuses the command; the first reason counts.
  refuse(code, message, place) {
    if (this.refused) return;
    this.refused = true;
    this.issues.length = 0;
    this.issues.push(trackerIssue(code, TrackerSeverity.Error, message, place));
  }

  // Refuses it because a place is not there.
  notThere(what) { this.refuse('AMP7090', `There is no ${what}.`, TrackerPlaceK.None); }

  // Refuses it because a value cannot be.
  bad(what) { this.refuse('AMP7093', what, TrackerPlaceK.None); }

  // Refuses it because it goes over a limit.
  over(what) { this.refuse('AMP7091', what, TrackerPlaceK.None); }

  // Says that something that went is still used.
  stillUsed(what) { this.issues.push(trackerIssue('AMP7094', TrackerSeverity.Warning, what, TrackerPlaceK.None)); }

  // Whether a number is in a range; the command is refused when it is not.
  within(what, value, low, high) {
    if (value >= low && value <= high) return true;
    this.bad(`${what} is ${numShortest(low)} to ${numShortest(high)}, not ${numShortest(value)}.`);
    return false;
  }

  // The number of one of some words, or -1 and the command is refused.
  choice(what, value, choices) {
    let at = choices.indexOf(value);
    if (at < 0) this.bad(`${what} is one of: ${choices.join(', ')}; not "${value}".`);
    return at;
  }

  // A pattern that is there, or null and the command is refused.
  pattern(number) {
    if (number >= 0 && number < this.now.patterns.length && this.now.patterns[number].exists) return this.now.patterns[number];
    this.notThere(`pattern ${number}`);
    return null;
  }

  // Whether a channel is there.
  hasChannel(number) {
    if (number >= 1 && number <= this.now.channels.length) return true;
    this.notThere(`channel ${number}`);
    return false;
  }

  // Whether a row of a pattern is there.
  hasRow(p, row) {
    if (row >= 0 && row < p.rows) return true;
    this.notThere(`row ${row}: this pattern has the rows 0 to ${p.rows - 1}`);
    return false;
  }

  // A sample, or null and the command is refused.
  sample(number) {
    if (number >= 1 && number <= this.now.samples.length) return this.now.samples[number - 1];
    this.notThere(`sample ${number}`);
    return null;
  }

  // An instrument, or null and the command is refused.
  instrument(number) {
    if (number >= 1 && number <= this.now.instruments.length) return this.now.instruments[number - 1];
    this.notThere(`instrument ${number}`);
    return null;
  }

  // A selection inside its pattern, or null and the command is refused.
  inside(s) {
    let p = this.pattern(s.pattern);
    if (p === null) return null;
    if (Math.max(s.row1, s.row2) >= 0 && Math.min(s.row1, s.row2) < p.rows && Math.max(s.channel1,
      s.channel2) >= 1 && Math.min(s.channel1, s.channel2) <= p.channels) {
      return cellBlocksSorted(s, p.rows, p.channels);
    }

    this.notThere(`cell of pattern ${s.pattern} in this selection`);
    return null;
  }

  // Puts a pattern in its place.
  setPattern(number, p) {
    let all = [...this.now.patterns];
    all[number] = p;
    this.now = ({ ...this.now, patterns: [...all] });
  }

  // Puts cells in a pattern.
  setCells(number, cells) { this.setPattern(number, ({ ...this.now.patterns[number], cells: [...cells] })); }

  // Puts a sample in its place.
  setSample(number, s) {
    let all = [...this.now.samples];
    all[number - 1] = s;
    this.now = ({ ...this.now, samples: [...all] });
  }

  // Puts an instrument in its place.
  setInstrument(number, i) {
    let all = [...this.now.instruments];
    all[number - 1] = i;
    this.now = ({ ...this.now, instruments: [...all] });
  }

  // Remembers where the numbers of a kind of statement went: by old number the new one, or -1.
  move(kind, to) { this.moves.set(kind, to); }

  // Where a number went; -1 when it is gone.
  moved(kind, number) {
    if (!this.moves.has(kind)) return number;
    let to = this.moves.get(kind);
    return number < to.length ? to[number] : number;
  }

  // Reads the sound of a sample; false and refused when its file cannot be used. replaced: the file gets another one in its place, so it need not be there.
  load(number, replaced = false) {
    let now = this.sample(number);
    if (now === null) return false;
    let s = this.reading.map.find('sample', number);
    if (this.sounds.has(number) || s === null || s.result === null
      || s.result.sample === null || s.result.sample.path.length === 0) return true;
    let t = s.result.sample;
    t.loaded = null;
    t.issues.length = 0;
    let loaded = sampleLoaderLoad(s.text, t, this.samples);
    for (const i of t.issues) {
      if (i.severity !== TrackerSeverity.Error) continue;
      if (replaced) {   // the loops of the text stay with the sample
        this.setSample(number, { ...now, loop: t.sample.loop, sustain: t.sample.sustain });
        return true;
      }

      this.refuse('AMP7092', `Sample ${number} has an error in the text; repair it first: ${i.message}`, ({ ...i.place,
        line: s.line + i.place.line }));
      return false;
    }

    addTo(this.sounds, number);
    let all = [...this.before.samples];
    all[number - 1] = loaded;
    this.before = ({ ...this.before, samples: [...all] });
    this.setSample(number, loaded);
    return true;
  }

  // The bytes of a file: a new one, or one beside the text; null when it is not there.
  file(path) {
    for (const f of this.files) {
      if (f.path === path) return trackerSampleBytes(f.bytes, '');
    }

    return this.samples(path);
  }

  // A sample of a WAV file, with a name; null and refused when the file cannot be used.
  take(path, name) {
    let wrong = samplePathsWrong(path);
    if (wrong.length > 0) {
      this.bad(wrong);
      return null;
    }

    let t = Object.assign(new SampleText(), { path, at: new Word(WordKind.Text, 0, 0, path, false), sample: trackerSample({ name }) });
    let s = sampleLoaderLoad('', t, this.samples);
    for (const i of t.issues) {
      if (i.severity !== TrackerSeverity.Error) continue;
      this.refuse(i.code === 'AMP7021' ? 'AMP7090' : 'AMP7093', i.message, TrackerPlaceK.None);
      return null;
    }

    return s;
  }

  // Puts a changed sound in a new file, and says so in the sample.
  write(s, beside) {
    let slash = beside.lastIndexOf('/'), dot = beside.lastIndexOf('.');
    let folder = slash < 0 ? '' : beside.slice(0, slash + 1), stem = beside.slice(slash + 1,
      slash + 1 + ((dot > slash ? dot : beside.length) - slash - 1));
    let dash = stem.lastIndexOf('-');
    if (dash > 0 && numInt(stem.slice(dash + 1, dash + 1 + (stem.length - dash - 1)), -1) >= 2) stem = stem.slice(0, dash);
    if (stem.length === 0) stem = 'sample';
    let n = 2;
    while (this.isTaken(`${folder}${stem}-${numText(n)}.wav`)) n++;
    let path = `${folder}${stem}-${numText(n)}.wav`;
    let made = ({ ...s, textPath: path, sha256: hashingOfSamples(s.data), missing: false, externalPath: null });
    this.files.push(new TextFile(path, wavFileWrite(made)));
    return made;
  }

  isTaken(path) {
    for (const s of this.now.samples) {
      if (s.textPath === path) return true;
    }

    return this.file(path) !== null;
  }
}
