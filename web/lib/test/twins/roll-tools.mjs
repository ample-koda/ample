import { CHORDS, chordPitches } from '../../chords.mjs';
import { arpeggiate } from '../../roll-tools.mjs';
import { generateRiff } from '../../riff.mjs';

export default {
  chords: () => CHORDS,
  chordPitches: ({ root, chord, ...voicing }) => chordPitches(root, chord, voicing),
  arpeggiate: ({ notes, octaves, ...options }) => arpeggiate(notes, { ...options, octaveRange: octaves }),
  riff: ({ at, root, ...options }) => generateRiff({ ...options, at0: at, rootPitch: root }),
};
