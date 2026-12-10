---
title: mda Leslie
lead: A rotating speaker for organs and electric pianos.
---
## What mda-leslie does

The `mda-leslie` block is a port of the mda Leslie by Paul Kellett (MIT), sample for sample. It sums the sound to mono and splits it at a crossover: the bass goes to a turning drum, the treble to a turning horn. Each rotor moves its sound between left and right and up and down in level, and the horn also moves a short delay, which gives the pitch wobble of a real cabinet. Audio goes in, stereo audio comes out.

{{amplet An electric piano through a slow Leslie}}
composition "Leslie" { ample 2  tempo 92  master-seed 1 }

midi-clip chords {
  notes "1:0:2:57:90 1:0:2:60:80 1:0:2:64:85 1:2:2:55:70 1:2:2:59:75 1:2:2:62:80"
  bars 2
}

mda-epiano keys {
  from chords.notes -> notes
  gain -8 dB
}

mda-leslie cabinet {
  speed slow
  from keys.audio -> audio
}

master output {
  from cabinet.audio -> audio
}
{{/amplet}}

## Speed

`speed` is where the rotors go: `slow` (the chorale, about half a turn a second), `fast` (the tremolo, five to six turns a second) or `stop`. The rotors do not jump to the new speed: the horn gets there in about a second, the heavier drum takes longer, as in a real cabinet. `rotor-speed` scales both speeds (100 % is the original's).

## The other knobs

- `lo-width` and `hi-width`: how far the drum and the horn move between left and right.
- `lo-throb` and `hi-throb`: how much their level goes up and down as they turn.
- `hi-depth`: the pitch wobble of the horn.
- `crossover`: where drum and horn split, from about 150 Hz (0 %) to about 1500 Hz (100 %); 48 % is about 450 Hz.
- `output`: the level of the result, -20 to 20 dB. The block adds left and right before the cabinet, so a loud stereo source can clip: lower `output` or the source.

## Live and exact

The block is the original's arithmetic in float, checked against the compiled original. Pulse plays it with the build's own code, bit for bit, also from the middle of a song: the rotors run on to the place (they follow the time, not the sound). The browser plays it live in its chain and renders the build's samples in its preview.
