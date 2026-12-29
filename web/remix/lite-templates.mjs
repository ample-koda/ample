// The text of a new song in Remix and in Studio. The same body is StarterSong.Body in src/Ample.Storage/Projects/StarterSong.cs (a test keeps the two equal).
// It uses only sounds that are built in (synths), so it plays in an empty project; it has a mixer and a master.

/** What follows the composition line of a new song. */
export const STARTER_BODY = `
# A starter song: chords, a bass and a beat, through a mixer to the master.
# Build it to hear it (Ctrl+Enter), or press Listen to hear it while you edit.

# The chords, one a bar. Try Dm G Em Am, or write more bars.
midi-clip chordsClip at 1 for 4 {
  chords Am F C G
}

# The bass: the root of each chord, one note a beat (a2 is the A in the second octave).
midi-clip bassClip at 1 for 4 {
  melody "a2:1 a2:1 a2:1 a2:1 f2:1 f2:1 f2:1 f2:1 c3:1 c3:1 c3:1 c3:1 g2:1 g2:1 g2:1 g2:1"
}

# One bar of beat, as notes (bar:beat:length:pitch:velocity): a kick on every beat and a hat between them. It is repeated for four bars.
midi-clip kickBar at 1 for 1 {
  notes 1:0:0.3:36:120 1:1:0.3:36:100 1:2:0.3:36:110 1:3:0.3:36:100
}
midi-clip hatBar at 1 for 1 {
  notes 1:0.5:0.05:90:70 1:1.5:0.05:90:60 1:2.5:0.05:90:70 1:3.5:0.05:90:60
}
midi-clip kickPart at 1 for 4 {
  notes kickBar.notes |> repeat(4)
}
midi-clip hatPart at 1 for 4 {
  notes hatBar.notes |> repeat(4)
}

# The sounds: a pad, a bass, a kick and a hat. Change a wave or a gain and listen.
synth pad at 1 for 4 {
  wave saw
  attack 300 ms
  release 600 ms
  detune 10
  cutoff 2400 Hz
  gain -16 dB
  from chordsClip.notes -> notes
}
synth bass at 1 for 4 {
  wave triangle
  attack 5 ms
  decay 150 ms
  sustain 70
  release 80 ms
  gain -8 dB
  from bassClip.notes -> notes
}
synth kick at 1 for 4 {
  wave sine
  attack 1 ms
  decay 160 ms
  sustain 0
  release 40 ms
  gain -6 dB
  from kickPart.notes -> notes
}
synth hat at 1 for 4 {
  wave noise
  attack 1 ms
  decay 40 ms
  sustain 0
  release 20 ms
  cutoff 9000 Hz
  gain -22 dB
  from hatPart.notes -> notes
}

# The mixer sets how loud each one is (a gain in dB for every input), and the master is what you hear.
mixer console {
  inputs 4
  gains "0 0 0 0"
  from pad.audio -> audio1
  from bass.audio -> audio2
  from kick.audio -> audio3
  from hat.audio -> audio4
}

master out {
  from console.audio -> audio
}
`;

/** What follows the composition line of the Beat: the same text as src/Ample.Storage/Projects/Templates/beat.body.txt (StarterSongTests keeps the two equal). */
export const BEAT_BODY = `
# Beat: four drum channels without steps, with a bass and a synth. They play into the mixer.
# Click a step in the channel rack, or write it here: x is a hit, X an accent, o a soft one and . a rest. Sixteen steps are one bar.
drums beat at 1 for 4 {
  tint red
  kit ample-circuit
  pattern kick:................ clap:................ hat:................ snare:................
}

# The bass, as notes (bar:beat:length:pitch:velocity). Open it in the piano roll to change it.
midi-clip bassNotes at 1 for 4 {
  notes 1:0:0.5:33:110 1:1.5:0.5:33:95 1:2.5:0.5:36:100 2:0:0.5:29:110 2:1.5:0.5:29:95 2:2.5:0.5:33:100 3:0:0.5:36:110 3:1.5:0.5:36:95 3:2.5:0.5:40:100 4:0:0.5:31:110 4:1.5:0.5:31:95 4:2.5:0.5:35:100
}
synth bass at 1 for 4 {
  tint orange
  wave saw
  attack 3 ms
  decay 180 ms
  sustain 55
  release 90 ms
  cutoff 900 Hz
  gain -10 dB
  from bassNotes.notes -> notes
}

# The synth: one long chord a bar.
midi-clip chordNotes at 1 for 4 {
  notes 1:0:4:57:80 1:0:4:60:80 1:0:4:64:80 2:0:4:53:80 2:0:4:57:80 2:0:4:60:80 3:0:4:55:80 3:0:4:60:80 3:0:4:64:80 4:0:4:55:80 4:0:4:59:80 4:0:4:62:80
}
synth keys at 1 for 4 {
  tint blue
  wave triangle
  attack 20 ms
  decay 300 ms
  sustain 60
  release 400 ms
  detune 8
  cutoff 2600 Hz
  gain -16 dB
  from chordNotes.notes -> notes
}

# The mixer sets how loud each one is (a gain in dB for every input), and the master is what you hear. Five inputs are free for what you add.
mixer console {
  inputs 8
  gains "0 0 0 0 0 0 0 0"
  from beat.audio -> audio1
  from bass.audio -> audio2
  from keys.audio -> audio3
}

master out {
  from console.audio -> audio
}
`;

/** The text of a new song: the composition line and the starter body. */
// the current ample N (AmpleVersions.Current, CURRENT_AMPLE of web/lib/drum-kit-names.mjs; a node test keeps them equal)
export const LITE_AMPLE = 4;
export const songTemplate = (name, { tempo = 100, seed = 1 } = {}) => `composition "${name}" { ample ${LITE_AMPLE}  tempo ${tempo}  master-seed ${seed} }\n${STARTER_BODY}`;
/** The text of a new song with a beat: empty steps to click, a bass and a synth (the start of the Nectar workflow, tempo 130 like SongTemplates). */
export const beatTemplate = (name, { tempo = 130, seed = 1 } = {}) => `composition "${name}" { ample ${LITE_AMPLE}  tempo ${tempo}  master-seed ${seed} }\n${BEAT_BODY}`;
