// The twin of src/Ample.Tracker/Contract/TrackerIssue.cs,
// src/Ample.Tracker/Contract/TrackerFormats.cs: the same names, the same order of work, the same bits.

// How bad an issue is.
export const TrackerSeverity = Object.freeze({
  // Worth knowing; nothing is wrong.
  Info: 0,
  // It plays, but not everything is as the file or the text says.
  Warning: 1,
  // Something could not be done.
  Error: 2,
});

// Where an issue is. All numbers are as a person sees them in the text form: channels, instruments and samples count from 1, patterns,
// rows, orders and sequences from 0; -1 is not given.
export function trackerPlace(line = -1, column = -1, endColumn = -1, byteOffset = -1, chunk = null, sequence = -1, order = -1,
  pattern = -1, row = -1, channel = -1, field = null) {
  return { line, column, endColumn, byteOffset, chunk, sequence, order, pattern, row, channel, field };
}

export const TrackerPlaceK = {
  None: trackerPlace(-1),
};

// One thing to tell a person: a stable code, a sentence, a place and, when there is one, the repair in words.
export function trackerIssue(code, severity, message, place, fix = null) {
  return { code, severity, message, place, fix };
}

// The five module formats.
export const TrackerFormat = Object.freeze({
  // Amiga modules and their relatives.
  Mod: 0,
  // ScreamTracker 3.
  S3m: 1,
  // FastTracker 2.
  Xm: 2,
  // Impulse Tracker.
  It: 3,
  // OpenMPT's own format.
  Mptm: 4,
});

// What a file is, from a look at its first bytes: the format, the program that made it and the profile that plays it.
export function trackerSniff(format, dialect, profile, madeWith, certain, title) {
  return { format, dialect, profile, madeWith, certain, title };
}

// The result of reading a file. Module is null when the file was refused; then an Error says why.
export function trackerReadResult(module, issues) {
  return { module, issues };
}

// One kind of thing an export loses: what, how often, where first, and whether it can be heard.
export function trackerLoss(code, what, count, first, changesSound) {
  return { code, what, count, first, changesSound };
}

// What an export would do. PlanId names the losses a person has seen; Write asks for it.
export function trackerWritePlan(target, flavour, losses, refusals, bytes, planId) {
  return { target, flavour, losses, refusals, bytes, planId };
}

// The wanted format and its flavour: auto, or one of pt, multi (mod), st3, modern (s3m), ft2, mpt (xm), it214, it215, mpt (it), mpt
// (mptm).
export function trackerWriteOptions(target, flavour = 'auto', sequence = 0) {
  return { target, flavour, sequence };
}

// Reads and writes module files. The content decides what a file is, never its name.
export const TrackerFormats = {
  // The file name extensions of modules, with the dot.
  Extensions: ['.mod', '.nst', '.m15', '.stk', '.wow', '.s3m', '.xm', '.it', '.mptm'],
};
