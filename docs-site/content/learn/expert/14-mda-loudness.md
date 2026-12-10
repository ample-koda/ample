---
title: mda Loudness
lead: An equal-loudness contour for music heard quieter than it was mixed.
---
## What mda-loudness does

The `mda-loudness` block is a port of the mda Loudness by Paul Kellett (MIT), sample for sample. The ear hears less bass (and a little less treble) when music plays quietly. A mix made loud sounds thin when it is played softly; this block puts back what the ear loses, or takes it out to hear a loud mix as it would sound quietly. Audio goes in, stereo audio comes out.

{{amplet An electric piano heard 20 dB quieter, with the lows put back}}
composition "Loudness" { ample 2  tempo 92  master-seed 1 }

midi-clip chords {
  notes "1:0:2:57:90 1:0:2:60:80 1:0:2:64:85 1:2:2:55:70 1:2:2:59:75 1:2:2:62:80"
  bars 2
}

mda-epiano keys {
  from chords.notes -> notes
  gain -8 dB
}

mda-loudness contour {
  loudness 20 dB
  link on
  from keys.audio -> audio
}

master output {
  from contour.audio -> audio
}
{{/amplet}}

## The knobs

- `loudness`: how many dB quieter the music is heard than it was mixed, -60 to 60 dB. Positive puts back the lows (and some highs) as two gentle shelves; negative takes them out. The original reads a table of 13 rows from -60 to +60 dB and goes between them.
- `output`: the level of the result, -60 to 60 dB.
- `link on`: turns the level down by the loudness, so a boost of the lows does not make the whole louder (the gain stays at 0 dB or less).

The original's knobs run from 0 to 1 and show dB as 60 × (2v − 1)², with its sign. The block takes the dB you write and gives the original the knob that shows it, so `loudness 9.6 dB` is the original's default.

## Not a loudness meter

This block shapes the sound; it does not measure or set a level in LUFS. For a target level use `normalize`.

## Live and exact

The block is the original's arithmetic in float, checked against the compiled original. Pulse plays it with the build's own code, bit for bit, also from the middle of a song after a short warm-up of its filters. The browser plays it live in its chain and renders the build's samples in its preview.
