// The twin of src/Ample.Tracker/Foundations/Contract/TuningTable.cs,
// src/Ample.Tracker/Foundations/TuningTable.cs: the same names, the same order of work, the same bits.
import { exp2 } from '../../deterministic-math.mjs';
import { logsLog2 } from './logs.mjs';
import { numFixed, numInt, numParse } from './num.mjs';

// The pitches of a scale: one group of steps that repeats at a ratio (an octave, mostly). Immutable.
export class TuningTable {
  static most = 1024;
  ratios = null;
  // from the root, without the group's own ratio at the end
  group = 0;
  name = null;

  constructor(ratios, group, name) {
    this.ratios = ratios;
    this.group = group;
    this.name = name;
  }

  get steps() { return this.ratios.length; }

  get groupRatio() { return this.group; }

  static equal(steps, ratio) {
    if (steps < 1 || steps > TuningTable.most) throw new RangeError('A scale has 1 to 1024 steps.');
    if (!(ratio > 1) || !(ratio <= 1024)) throw new RangeError('The ratio of a group is above 1 and at most 1024.');
    let table = new Float64Array(steps);
    let octaves = logsLog2(ratio);
    for (let i = 0; i < steps; i++) table[i] = i === 0 ? 1.0 : exp2(octaves * i / steps);
    return new TuningTable(table, ratio, `${steps} equal steps`);
  }

  static fromRatios(ratios, name) {
    if (ratios.length < 1 || ratios.length > TuningTable.most) throw new RangeError('A scale has 1 to 1024 steps.');
    let table = new Float64Array(ratios.length);
    table[0] = 1.0;
    for (let i = 0; i < ratios.length; i++) {
      let r = ratios[i];
      if (!(r > 0) || !(r <= 1048576)) throw new RangeError(`Step ${i + 1} is not a ratio above 0.`);
      if (i + 1 < ratios.length) table[i + 1] = r;
    }

    let group = ratios[ratios.length - 1];
    if (!(group > 1)) throw new RangeError('The last step, the ratio of the group, must be above 1.');
    return new TuningTable(table, group, name);
  }

  // The scale of a Scala file, or what is wrong with it.
  static readScala(text) {
    let found = [];
    let said = ['', ''];
    let line = TuningTable.scalaSteps(text, found, said);
    return new ScalaScale(line === 0 ? TuningTable.fromRatios(found, said[0]) : null, said[1], line);
  }

  // Reads the text of a Scala file: { table, error, line }; table is null when the text is wrong.
  static parseScala(text) {
    const found = [], said = ['', ''], line = TuningTable.scalaSteps(text, found, said);
    return { table: line === 0 ? TuningTable.fromRatios(found, said[0]) : null, error: said[1], line };
  }

  // Reads the lines of a Scala file: 0, or the line that is wrong. said[0] is the description, said[1] the error.
  static scalaSteps(text, found, said) {
    let lines = text.split('\n');
    let count = -1;
    let described = false;
    for (let i = 0; i < lines.length; i++) {
      let l = lines[i].trim();
      if (l.startsWith('!')) continue;
      if (!described) {
        described = true;
        said[0] = l;
        continue;
      }
      if (count === found.length) break;
      if (l.length === 0) continue;
      let word = TuningTable.firstWord(l);
      if (count < 0) {
        count = numInt(word, -1);
        if (count >= 1 && count <= TuningTable.most) continue;
        said[1] = 'the number of steps must be 1 to 1024';
        return i + 1;
      }

      let ratio = TuningTable.scalaRatio(word);
      if (!(ratio > 0) || !(ratio <= 1048576)) {
        said[1] = `'${word}' is no pitch: write cents with a point (701.955) or a ratio (3/2)`;
        return i + 1;
      }

      found.push(ratio);
    }

    if (count > 0 && found.length === count && found[count - 1] > 1) return 0;
    said[1] = count < 0 ? 'the number of steps is missing' : found.length < count
      ? `${count - found.length} steps are missing` : 'the last step, where the scale repeats, must be above 1/1';
    return lines.length;
  }

  static firstWord(text) {
    let end = 0;
    while (end < text.length && text[end] !== ' ' && text[end] !== '\t') end++;
    return text.slice(0, end);
  }

  static scalaRatio(word) {
    if (word.includes('.')) {
      let cents = numParse(word);
      return Math.abs(cents) <= 24000 ? exp2(cents / 1200) : 0;
    }

    let slash = word.indexOf('/');
    if (slash < 0) return numInt(word, 0);
    let below = numInt(word.slice((slash + 1)), 0);
    return below < 1 ? 0 : numInt(word.slice(0, slash), 0) / below;
  }

  toScala() {
    let text = `! made by AMPLE\n!\n${this.name}\n ${this.ratios.length}\n!\n`;
    for (let i = 1; i < this.ratios.length; i++) text += ` ${numFixed(1200 * logsLog2(this.ratios[i]), 6)}\n`;
    return text + ` ${numFixed(1200 * logsLog2(this.group), 6)}\n`;
  }

  ratio(step) {
    let n = this.ratios.length, turn = (Math.floor(step / n) | 0), at = step - turn * n;
    let ratio = this.ratios[at];
    for (; turn > 0; turn--) ratio *= this.group;
    for (; turn < 0; turn++) ratio /= this.group;
    return ratio;
  }

  cents(step) { return 1200 * logsLog2(this.ratio(step)); }
}

// What a Scala file gave.
export class ScalaScale {
  // The scale; null when the text is wrong.
  table = null;
  // What is wrong.
  error = null;
  // The line that is wrong, from 1; 0 when none is.
  line = 0;

  // Makes it.
  constructor(table, error, line) {
    this.table = table;
    this.error = error;
    this.line = line;
  }
}
