---
title: mda ePiano
lead: A Rhodes-style electric piano, with tremolo and autopan.
---
## What mda-epiano does

The `mda-epiano` block is a port of the mda ePiano by Paul Kellett (MIT), sample for sample. It plays the recorded electric piano waves of the original (built into AMPLE, so no sample set is needed): eleven key groups, each with three velocity layers. A soft overdrive, a treble shelf and an LFO for tremolo or autopan follow. Notes go in, stereo audio comes out.

{{amplet A tremolo electric piano}}
composition "ePiano" { ample 2  tempo 92  master-seed 1 }

midi-clip chords {
  notes "1:0:2:57:90 1:0:2:60:80 1:0:2:64:85 1:2:2:55:70 1:2:2:59:75 1:2:2:62:80"
  bars 2
}

mda-epiano keys {
  from chords.notes -> notes
  preset tremolo
  gain -6 dB
}

master output {
  from keys.audio -> audio
}
{{/amplet}}

## Presets

`preset` picks one of the programs of the original as the starting point. A knob the block writes itself always wins over the preset.

| Preset | What it changes |
|---|---|
| `classic` | The original's "Default". |
| `bright` | Hardness 100 %, treble 80 %, overdrive 50 %. |
| `mellow` | Hardness 0 %, treble 0 %, detune 24.6 %. |
| `autopan` | The LFO moves the sound from left to right (modulation 25 %), detune 24.6 %. |
| `tremolo` | The LFO moves the level (modulation 75 %), detune 24.6 %. |

## The parameters

The knobs are the twelve knobs of the original, in percent of their range (the defaults are the program "Default").

| Parameter | Default | What it does |
|---|---|---|
| `decay` | 50 % | How fast a held note dies away. |
| `release` | 50 % | How fast a note dies after it ends. |
| `hardness` | 50 % | Plays the wave of a lower (harder) or higher (softer) key group, up to 6 keys either way. |
| `treble` | 50 % | A treble shelf: 50 % is flat, 0 % cuts, 100 % boosts. |
| `modulation` | 50 % | The LFO depth: 50 % is none, below it autopan, above it tremolo. |
| `lfo-rate` | 65 % | 0.07 Hz at 0 %, 4.2 Hz at 65 %, 36.6 Hz at 100 %. |
| `sensitivity` | 25 % | How much louder a harder touch is. Velocities above 48 and above 80 also play a harder recorded layer. |
| `width` | 50 % | The pan spread by note. |
| `polyphony` | 50 % | 1 voice at 0 %, 16 at 50 %, 32 at 100 %. |
| `tune` | 0 cents | Fine tuning, -50 to 50 cents. |
| `detune` | 14.6 % | A fixed detune per note, up to 50 cents. |
| `overdrive` | 0 % | A soft clip of each voice. |
| `rounding` | truncate | `nearest` rounds the whole numbers of the original to nearest instead of cutting them off. |
| `gain` | 0 dB | -36 to 24 dB. 0 dB is the level of the original; a full chord can clip, so use -6 to -9 dB for chords. |
| `enabled` | on | `off` makes silence. |

The sustain pedal, the mod wheel and the volume controller of the original are not ported.

The block plays live everywhere with the engine of the build: in Pulse (the same samples as the build, also from the middle of a song, and notes from a keyboard while it plays), in the browser (live notes from the keyboard dock, a MIDI keyboard and the piano roll; the browser preview gives the samples of the build) and in Remix. The port is checked against the original plugin source compiled as it is: the same float output, sample for sample.
