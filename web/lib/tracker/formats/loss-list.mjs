// The twin of src/Ample.Tracker/Formats/LossList.cs: the same names, the same order of work, the same bits.
import { TrackerPlaceK, TrackerSeverity, trackerIssue, trackerLoss } from '../model/enums.mjs';

// One kind of thing that is lost, while it is being counted.
export class LossEntry {
  // What it is, for a person.
  what = null;
  // Where it is first.
  first = null;
  // Whether it can be heard.
  sound = false;
  // How often.
  count = 0;

  // Makes it.
  constructor(what, first, sound) {
    this.what = what;
    this.first = first;
    this.sound = sound;
  }
}

// What another format does not keep, one entry for each kind of thing, in the order in which it was found.
export class LossList {
  entries = [];
  refusals = [];

  // Counts something that is lost.
  add(what, place, sound) {
    for (const e of this.entries) {
      if (e.what !== what) continue;
      e.count++;
      return;
    }

    this.entries.push(Object.assign(new LossEntry(what, place, sound), { count: 1 }));
  }

  // Counts something of the whole song.
  song(what, sound) { this.add(what, TrackerPlaceK.None, sound); }

  // Something that a file of the format cannot have, so that there is no file.
  refuse(what, place) {
    if (this.refusals.length < 100) this.refusals.push(trackerIssue('AMP7071', TrackerSeverity.Error, what, place));
  }

  // The losses.
  losses() {
    let all = [];
    for (const e of this.entries) all.push(trackerLoss('AMP7070', e.what, e.count, e.first, e.sound));
    return all;
  }

  // The losses as issues, for the edit that changes the format.
  issues() {
    let all = [];
    for (const e of this.entries) {
      let times = e.count === 1 ? '' : ` (${e.count} times)`;
      all.push(trackerIssue('AMP7070', e.sound ? TrackerSeverity.Warning : TrackerSeverity.Info, `${e.what}${times}`, e.first));
    }

    return all;
  }
}
