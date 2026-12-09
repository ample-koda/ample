// The pitch rules of the chord steps inversion, drop and voicing (plan/note-tools/NT19-chords.md), twin of src/Ample.Language/ChordVoicings.cs.
// Used by the note pipeline (voiceChords in note-pipeline.mjs) and by the chord actions of the piano roll (voicedPitches in notes-model.mjs).

/** inversion(n): the lowest tone goes up an octave, n times; a negative n takes the highest tone down (twin of ChordVoicings.Inversion). */
export const chordInversion = (pitches, n) => {
  const p = [...pitches];
  for (let step = 0; step < Math.abs(n); step++) {
    let at = 0;
    for (let k = 1; k < p.length; k++) if (n > 0 ? p[k] < p[at] : p[k] >= p[at]) at = k;
    p[at] += n > 0 ? 12 : -12;
  }
  return p;
};
/** drop(k, ...): the k-th tone from the top goes down an octave; a chord with fewer tones than a k is left (twin of ChordVoicings.Drop). */
export const chordDrop = (pitches, from) => {
  if (from.some((k) => k > pitches.length)) return null;
  const p = [...pitches];
  for (const k of new Set(from)) p[pitches.length - k] -= 12;
  return p;
};
/** voicing(close|open) (twin of ChordVoicings.Voicing). */
export const chordVoicing = (pitches, mode) => pitches.map((x, k) => (k === 0 ? x : mode === 'close' ? pitches[0] + ((x - pitches[0]) % 12) : k % 2 === 1 ? x + 12 : x));
