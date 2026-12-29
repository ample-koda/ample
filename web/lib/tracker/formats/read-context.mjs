// The twin of src/Ample.Tracker/Formats/ReadContext.cs: the same names, the same order of work, the same bits.
import { sampleCodingFit } from './sample-coding.mjs';
import { VorbisSample } from './vorbis-sample.mjs';
import { oplPatch } from '../foundations/opl-patch.mjs';
import { TrackerPlaceK, trackerPlace } from '../model/enums.mjs';
import { IssueList } from '../model/issue-list.mjs';
import { ModelLimits, modelLimitsOver } from '../model/limits.mjs';
import { TrackerSequenceK } from '../model/pattern.mjs';
import { ExtraPlace, trackerExtra } from '../model/plugin.mjs';

// What every reader works with: the file, what it seems to be, the limits, the list of issues and the token.
export class ReadContext {
  // The file.
  file = null;
  // What it seems to be.
  sniff = null;
  // The limits.
  limits = null;
  // Stops the work.
  token = null;
  // A decoder for packed samples.
  codecs = null;
  // What was found.
  issues = null;
  // The dialect, that a reader can know better than Sniff.
  dialect = null;
  // The program, that a reader can know better than Sniff.
  madeWith = null;
  // Where the data that the reader knows ends; what comes after it is kept.
  end = 0;
  // The bytes of the samples that were read, as 16 bits.
  sampleBytes = 0;

  // The bytes of packed samples that were read, those that more than one sample reads counted each time.
  packedBytes = 0;

  // The most of them: samples may share data, but a file cannot ask for much more work than it has bytes.
  get packedLimit() { return this.file.length * 16 + 65536; }

  // Makes it.
  constructor(file, sniff, limits, token, codecs) {
    this.file = file;
    this.sniff = sniff;
    this.limits = limits;
    this.token = token;
    this.codecs = codecs;
    this.issues = new IssueList(limits.maxIssues);
    this.dialect = sniff.dialect;
    this.madeWith = sniff.madeWith;
  }

  // Notes that the data goes on to a place.
  reach(to) { this.end = Math.max(this.end, to); }

  // Reports an error and gives no module.
  refuse(code, message) {
    this.issues.error(code, message, TrackerPlaceK.None);
    return null;
  }

  // Reports the claims of a header that are over the limits; false when there are any.
  within(patterns, orders, channels, samples, instruments, cells, sampleBytes) {
    let over = modelLimitsOver(patterns, orders, channels, samples, instruments, cells, sampleBytes, this.limits);
    if (over !== null) this.issues.error('AMP7047', over, TrackerPlaceK.None);
    return over === null;
  }

    vorbis(ogg, frames) {
      const found = this.codecs ? this.codecs.decodeVorbis(ogg, frames) : null;
      return found ? new VorbisSample(found.data, found.channels) : null;
    }

  // Reports a sample that is cut off.
  cutSample(number, at) { this.issues.warn('AMP7044',
    `Sample ${number} is cut off: the file ends before it does, and the rest is silence.`, trackerPlace(undefined, undefined, undefined,
    at, undefined, undefined, undefined, undefined, undefined, undefined, `sample ${number}`)); }

  // The FM sound of a sample: always whole. The registers behind the end of the file are zero, and the sample is reported as one that is cut off.
  opl(number, at) {
    let bytes = this.file.take(at, 12);
    if (bytes.length < 12) this.cutSample(number, at);
    let whole = new Array(12).fill(0);
    for (let i = 0; i < bytes.length; i++) whole[i] = bytes[i];
    return oplPatch(whole);
  }

  // The loop of a sample, with a report when it had to be repaired.
  loop(number, start, end, frames, kind) {
    let loop = sampleCodingFit(start, end, frames, kind);
    if (loop === null || end > frames) {
      let fate = loop === null ? 'is left out' : 'ends at the end of the sample';
      this.issues.note('AMP7045', `The loop ${start} to ${end} of sample ${number} lies outside its ${frames} frames and ${fate}.`,
        trackerPlace(undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined, undefined,
        `sample ${number}`));
    }

    return loop;
  }

  // Takes off the orders that are more than a sequence can have. They stand after an end mark and are kept as bytes; without an end mark
  // before them the song would play other than it was made, so then the file is refused.
  fitOrders(orders, extras, at, width) {
    let count = orders.length, end = orders.indexOf(TrackerSequenceK.End);
    if (count <= ModelLimits.Orders) return true;
    if (end < 0 || end >= ModelLimits.Orders) {
      this.issues.error('AMP7047', `${count} orders are more than AMPLE reads: at most ${ModelLimits.Orders}.`, trackerPlace(undefined,
        undefined, undefined, at));
      return false;
    }

    this.issues.note('AMP7048',
      `The ${count - end} orders from the first end mark on are kept, not played: a sequence has at most ${ModelLimits.Orders}.`,
      trackerPlace(undefined, undefined, undefined, at, undefined, undefined, end));
    extras.push(trackerExtra('orders after the end', ExtraPlace.Orders, end, this.file.take(at + end * width, (count - end) * width)));
    while (orders.length > end) orders.splice(orders.length - 1, 1);
    return true;
  }

  // Reports the orders that point to a pattern that is not there.
  checkOrders(orders, patterns, fate) {
    for (let i = 0; i < orders.length; i++) {
      if (orders[i] < TrackerSequenceK.Skip && orders[i] >= patterns) {
        this.issues.warn('AMP7043', `Order ${i} asks for pattern ${orders[i]}, which is not there: ${fate}.`, trackerPlace(undefined,
          undefined, undefined, undefined, undefined, 0, i));
      }
    }
  }
}
