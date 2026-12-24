// The twin of src/Ample.Tracker/Playing/Macro.cs: the same names, the same order of work, the same bits.
// After OpenMPT soundlib/MIDIMacros.cpp and MIDIMacroParser.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).

// A MIDI macro as numbers: 0 to 15 is a hex digit, anything above is the code of a letter that stands for a value. Made once, so that
// nothing reads text while the song plays.
export const Macro = {
  // The most bytes that a macro can give.
  MostBytes: 32,
  Letters: 'cnvuxyabophmzs',
};

// Reads the text of a macro; letters without a meaning are left out, as OpenMPT does.
export function macroCompile(text) {
  let found = [];
  for (const letter of text) {
    if (letter >= '0' && letter <= '9') found.push(letter.charCodeAt(0) - '0'.charCodeAt(0));
    else if (letter >= 'A' && letter <= 'F') found.push(letter.charCodeAt(0) - 'A'.charCodeAt(0) + 10);
    else if (Macro.Letters.includes(letter)) found.push(letter.charCodeAt(0));
  }

  return Int32Array.from([...found]);
}

// The bytes of a MIDI message by its first byte.
export function macroLengthOf(status) {
  let kind = status & 0xF0;
  if (kind === 0xC0 || kind === 0xD0 || status === 0xF1 || status === 0xF3) return 2;
  return kind === 0xF0 && status !== 0xF2 ? 1 : 3;
}
