// The twin of src/Ample.Tracker/Contract/TrackerEdit.cs: the same names, the same order of work, the same bits.

// A change of a text: Length characters from Start on become Replacement.
export function textPatch(start, length, replacement) {
  return { start, length, replacement };
}

// A block of a pattern, both corners in it. Channels count from 1.
export function trackerSelection(pattern, row1, channel1, column1, row2, channel2, column2) {
  return { pattern, row1, channel1, column1, row2, channel2, column2 };
}

// A cell and its new text (the four columns, without the channel number).
export function trackerCellText(pattern, row, channel, text) {
  return { pattern, row, channel, text };
}

// What a cell must have. Null does not matter; notes and instruments are ranges, both ends in them; letters are those of the format (`v`,
// `G`, `S8`).
export function trackerFind(noteFrom = null, noteTo = null, instrumentFrom = null, instrumentTo = null, volumeLetter = null,
  volumeFrom = null, volumeTo = null, effectLetter = null, paramFrom = null, paramTo = null) {
  return { noteFrom, noteTo, instrumentFrom, instrumentTo, volumeLetter, volumeFrom, volumeTo, effectLetter, paramFrom, paramTo };
}

// What a found cell gets. Null leaves a column. A text sets it (empty clears it); a Delta adds to it.
export function trackerReplace(note = null, noteDelta = 0, instrument = null, instrumentDelta = 0, volume = null, volumeDelta = 0,
  effect = null, paramDelta = 0) {
  return { note, noteDelta, instrument, instrumentDelta, volume, volumeDelta, effect, paramDelta };
}

// What an edit did. No patches and an Error: it was refused and nothing changed. Files are new sample files; none replaces an old one.
export function trackerEditResult(patches, files, issues, selection) {
  return { patches, files, issues, selection };
}
