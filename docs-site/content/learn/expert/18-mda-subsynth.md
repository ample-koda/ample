---
title: mda SubSynth
lead: A sub-octave under kick and bass, for the low end of EDM and trap.
---
## What mda-subsynth does

The `mda-subsynth` block is a port of the mda SubSynth by Paul Kellett (MIT), sample for sample. It listens to the low part of the sound (the two sides summed and low-passed), makes a note one octave below it and mixes that in under the dry sound. Put it after a kick or a bass; audio goes in, stereo audio comes out.

{{amplet A bass with a sine sub that follows it}}
composition "SubSynth" { ample 2  tempo 100  master-seed 1 }

midi-clip roots {
  melody "a1:2 e2:2 d2:2 e2:2"
  bars 2
}

bass low {
  gain -6 dB
  from roots.notes -> notes
}

mda-subsynth sub {
  type oscillator
  level 60 %
  tune 50 Hz
  from low.audio -> audio
}

master output {
  from sub.audio -> audio
}
{{/amplet}}

## The types

- `distort`: the low part is turned into a square wave and filtered again: a hard, harmonic sub that follows the sound.
- `divide`: an octave divider flips a square wave at half the frequency of the low part: a clean octave down.
- `invert`: the same divider, but the waveform of the low part is kept: a softer octave down.
- `oscillator`: a sine at the `tune` pitch, switched on when the low part passes the threshold and left to ring for `release`. It is the cleanest sub for a kick, and the only type where `tune` is a pitch.

## The knobs

- `level`: how much of the sub is mixed in, 0 to 100 %.
- `dry`: how much of the original stays in the mix, 0 to 100 %.
- `threshold`: the level of the low part (-60 to 0 dB) above which the sub is made. Raise it so quiet parts make no sub.
- `tune`: in Hz. For `oscillator` it is the pitch of the sine; for the other types it sets the cut-off of the filters. The original runs it from about 10 to 320 Hz at 44.1 kHz; the numbers the block takes are for the rate of the take, as the original shows them.
- `release`: in ms, how long the `oscillator` rings after the low part falls below the threshold (the original shows it for the rate of the take). The other types ignore it.

The original's knobs run from 0 to 1. The block takes the percentages, Hz, dB and ms you write and gives the original the knob that shows them, so the defaults (`level 30 %`, `tune 80 Hz`, `dry 100 %`, `threshold -24 dB`, `release 140 ms`) are the original's program within a part in a thousand.

## Live and exact

The block is the original's arithmetic in float, checked against the compiled original. Pulse plays it with the build's own code, bit for bit; the divider and the oscillator carry state from the whole song, so a seek into the middle of a song is exact for `distort` and needs a saved state for the other types (a short warm-up is near). The browser plays it live in its chain and renders the build's samples in its preview. A knob turned while it plays keeps the filters and restarts the octave divider, as in the original.
