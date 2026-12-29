// The twin of src/Ample.Tracker/Playing/TuningRatios.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/tuning.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
import { logsPow } from '../foundations/logs.mjs';
import { TuningKind, trackerTuning } from '../model/instrument.mjs';

// What a tuning makes of a note.
export const TuningRatios = {
  // The lowest note that a tuning of OpenMPT has, seen from C-5, and how many it has.
  Lowest: -64,
  Notes: 128,
};

// The ratio of a note in a tuning (0 is C-5) with fine steps above it.
export function tuningRatiosOf(tuning, note, fine) {
  let whole = tuning.fineSteps + 1, steps = (Math.floor(fine / whole) | 0), rest = fine - steps * whole;
  let ratio = tuningRatiosPlain(tuning, note + steps);
  if (rest === 0) return ratio;
  let step = tuningRatiosPlain(tuning, note + steps + 1) / ratio;
  return step > 0 && Number.isFinite(step) ? ratio * logsPow(step, rest / whole) : ratio;
}

// The ratio of a note. A free tuning has 1 outside its list; the others go on for ever.
export function tuningRatiosPlain(tuning, note) {
  // equal steps have no list of ratios in a file
  if (tuning.kind === TuningKind.Geometric && tuning.groupSize > 0 && tuning.groupRatio > 0) {
    return logsPow(tuning.groupRatio, note / tuning.groupSize);
  }

  let at = note - tuning.firstNote, count = tuning.ratios.length;
  let ratio = 1;
  if (at < 0 || at >= count) {
    if (!tuningRatiosRepeats(tuning)) return 1;
    let groups = (Math.floor(at / tuning.groupSize) | 0);
    at -= groups * tuning.groupSize;
    for (let i = 0; i < groups; i++) ratio *= tuning.groupRatio;
    for (let i = 0; i < -groups; i++) ratio /= tuning.groupRatio;
  }

  let found = tuning.ratios[at] * ratio;
  return found > 0 ? found : 1;
}

export function tuningRatiosRepeats(tuning) { return tuning.kind === TuningKind.GroupGeometric
  && tuning.groupSize > 0 && tuning.groupSize <= tuning.ratios.length && tuning.groupRatio > 0; }

// The same tuning for a file. OpenMPT knows no note below the first one of a tuning, so one that starts higher is told from Lowest on.
export function tuningRatiosFromLowest(tuning) {
  if (tuning.firstNote <= -60) return tuning;
  if (tuning.kind === TuningKind.Geometric) return ({ ...tuning, firstNote: TuningRatios.Lowest });
  if (!tuningRatiosRepeats(tuning)) return tuning;
  let ratios = [];
  for (let i = 0; i < tuning.groupSize; i++) ratios.push(Math.fround(tuningRatiosPlain(tuning, TuningRatios.Lowest + i)));
  return ({ ...tuning, firstNote: TuningRatios.Lowest, ratios: [...ratios] });
}

// A tuning that a file ends somewhere: when notes of a pattern lie outside, it becomes a free one with the notes that it has.
export function tuningRatiosWithin(tuning, notes) {
  let last = tuning.firstNote + notes - 1;
  if (tuning.kind === TuningKind.General || notes < 1 || (tuning.firstNote <= -60 && last >= 59)) return tuning;
  let from = Math.max(tuning.firstNote, TuningRatios.Lowest * 2), until = Math.min(last, TuningRatios.Lowest + TuningRatios.Notes * 2);
  let ratios = [];
  let names = [];
  for (let note = from; note <= until; note++) {
    ratios.push(Math.fround(tuningRatiosPlain(tuning, note)));
    for (const name of tuning.noteNames) {
      if (tuning.groupSize > 0 && (note - name.index) % tuning.groupSize === 0) names.push(({ ...name, index: note }));
    }
  }

  return trackerTuning(tuning.name, TuningKind.General, from, [...ratios], 0, 0, tuning.fineSteps, [...names]);
}
