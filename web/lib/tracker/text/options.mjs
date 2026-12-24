// The twin of src/Ample.Tracker/Contract/TrackerText.cs: the same names, the same order of work, the same bits.

// A piece of a text.
export function textSpan(start, length) {
  return { start, length };
}

// The columns of a pattern cell.
export const TrackerColumn = Object.freeze({
  // The note.
  Note: 0,
  // The instrument or sample number.
  Instrument: 1,
  // The volume column.
  Volume: 2,
  // The effect letter.
  Effect: 3,
  // The parameter of the effect.
  Param: 4,
});

// What was read from a tracker text. Module is null only when an issue is an Error; Map is always there, for the editor.
export function trackerParse(module, map, issues) {
  return { module, map, issues };
}

// A WAV file and the lower-case hex sha-256 of its bytes.
export function trackerSampleBytes(wav, sha256) {
  return { wav, sha256 };
}

// Only here, C# has one type for it: what a caller gives for a file, as the core reads it. A Uint8Array is the WAV file itself; nothing at all is no file.
export function trackerSampleBytesOf(given) {
  if (given === null || given === undefined) return null;
  return given instanceof Uint8Array ? trackerSampleBytes(given, '') : given;
}

// The same for a function that gives the file of a path.
export function trackerSampleSourceOf(samples) {
  return (path) => trackerSampleBytesOf(samples(path));
}

// How a module is written as text.
export function trackerTextOptions(init = {}) {
  return {
    // The path that a sample gets (its number from 1); null uses the path it was read from, else `samples/NN-name.wav`.
    samplePath: null,
    // Writes `sha256=` behind every sample path.
    withHashes: false,
    // Puts a chunk of more than 4 KiB in a file with this call (name, bytes, back comes the path); null keeps it in the text.
    fileForChunks: null,
    ...init,
  };
}

export const TrackerTextOptionsK = {
  Default: trackerTextOptions(),
};

// The kinds of words in a tracker text, for colours.
export const TrackerTokenKind = Object.freeze({
  // A word that starts a statement.
  Keyword: 0,
  // A word inside a statement.
  Option: 1,
  // A number.
  Number: 2,
  // A quoted text.
  Text: 3,
  // A comment.
  Comment: 4,
  // A note, key off, cut or fade.
  Note: 5,
  // An instrument number in a cell.
  Instrument: 6,
  // A volume column.
  Volume: 7,
  // An effect with its parameter.
  Effect: 8,
  // A brace, bar or equals sign.
  Punctuation: 9,
  // Something the tracker does not know.
  Unknown: 10,
});

// One word of a tracker text.
export function trackerToken(kind, start, length) {
  return { kind, start, length };
}

// One proposal at a place in the text: what to show, what to write, over which characters, and a sentence.
export function trackerCompletion(label, insert, replace, detail) {
  return { label, insert, replace, detail };
}

// The help for a place in the text.
export function trackerHover(span, title, body) {
  return { span, title, body };
}

// The text form of a module (`.ampletracker`).
export const TrackerText = {
  // The version that `tracker 1` names.
  Version: 1,
};

// The files an import writes: the text and one WAV per sample. Write them all or none.
export function trackerExtract(text, files) {
  return { text, files };
}
