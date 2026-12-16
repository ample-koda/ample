---
title: mda Piano
lead: A small sampled acoustic piano, built in, with no sample set to install.
---
## What mda-piano does

The `mda-piano` block is a port of the mda Piano by Paul Kellett (MIT), sample for sample. It plays fifteen looped piano waves at 22050 Hz that are built into AMPLE, with a decay envelope, a muffle filter and a stereo simulator. Notes go in, stereo audio comes out. The defaults are the original's preset "mda Piano".

{{amplet A soft piano phrase}}
composition "mda Piano" { ample 2  tempo 100  master-seed 1 }

midi-clip chords {
  notes "1:0:2:48:80 1:0:2:55:75 1:0:2:64:90 1:2:2:53:80 1:2:2:57:75 1:2:2:65:90"
  bars 2
}

mda-piano keys {
  from chords.notes -> notes
  muffle 60 %
  width 70 %
  gain -6 dB
}

master output {
  from keys.audio -> audio
}
{{/amplet}}

## The parameters

The knobs are the knobs of the original, in percent of their range.

| Parameter | Default | What it does |
|---|---|---|
| `decay` | 50 % | How fast a held note dies away. Higher is longer. |
| `release` | 50 % | How fast a note dies after it ends. |
| `hardness` | 50 % | Plays the wave of a lower (harder) or higher (softer) key group; 50 % is the note's own group. |
| `velocity-hardness` | 50 % | How much a harder touch moves to a harder wave. |
| `muffle` | 80.3 % | The cutoff of a low pass; higher is brighter. |
| `velocity-muffle` | 25.1 % | How much a harder touch opens the filter. |
| `sensitivity` | 37.6 % | How much louder a harder touch is. |
| `width` | 50 % | The pan spread by note and the stereo simulator. |
| `polyphony` | 33 % | 8 voices at 0 %, 32 at 100 %. |
| `tune` | 0 cents | Fine tuning. |
| `detune` | 24.6 % | A fixed detune per note, up to 50 cents. |
| `stretch` | 50 % | Stretch tuning above middle C; 50 % is none. |
| `rounding` | truncate | `nearest` rounds the whole numbers of the original to nearest instead of cutting them off. |
| `gain` | 0 dB | 0 dB is the level of the original. A full chord can clip, so use -6 to -9 dB for chords. |
| `enabled` | on | `off` makes silence. |

For an electric piano with the same kind of engine, see [mda ePiano](#/learn/ample/expert/mda-epiano). The port is checked against the original plugin source compiled as it is: the same float output, sample for sample.
