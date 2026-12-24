// The name of a pitch, in one place. There are two: the name that is SHOWN, which follows the behaviour `notes.names` (middle C is C4, or C5 as some other programs
// have it), and the name that is WRITTEN in a song, which is always C4 for 60. Nothing that goes into a song text may ask for the shown one.
// Native twin: src/Ample.Serendipity/PitchNames.cs; both read spec-tests/nectar/pitch-names.json. No DOM.

const NAMES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'];

/** The styles: which octave middle C (60) is shown in. */
export const C4 = 'c4', C5 = 'c5';

/** The octave number of a pitch as it is shown. */
export const shownOctave = (pitch, style = C4) => Math.floor(pitch / 12) - 1 + (style === C5 ? 1 : 0);

/** The name of a pitch in a song text: C4 is 60, whatever is shown. */
export const writtenPitch = (pitch) => `${NAMES[((pitch % 12) + 12) % 12]}${Math.floor(pitch / 12) - 1}`;

/** The name of a pitch on the screen. */
export const shownPitch = (pitch, style = C4) => `${NAMES[((pitch % 12) + 12) % 12]}${shownOctave(pitch, style)}`;

/** The name for a tip: with the other names on the screen it says the name in the song text as well. */
export const pitchTip = (pitch, style = C4) => (style === C5 ? `${shownPitch(pitch, C5)} · ${writtenPitch(pitch)} in the song text` : writtenPitch(pitch));
