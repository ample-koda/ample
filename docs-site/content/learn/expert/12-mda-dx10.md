---
title: mda DX10
lead: A two-operator FM synthesizer with 32 programs, from electric pianos to basses and drums.
---
## What mda-dx10 does

The `mda-dx10` block is a port of the mda DX10 by Paul Kellett (MIT), sample for sample. Each of its eight voices has two sine operators: a modulator with its own envelope bends the phase of a carrier, as in the classic FM synths. A slow sine LFO adds vibrato. Notes go in, mono audio comes out (the same on both channels).

{{amplet An FM electric piano}}
composition "DX10" { ample 2  tempo 100  master-seed 1 }

midi-clip chords {
  notes "1:0:2:57:90 1:0:2:60:80 1:0:2:64:85 1:2:2:55:70 1:2:2:59:75 1:2:2:62:80"
  bars 2
}

mda-dx10 keys {
  from chords.notes -> notes
  preset jazz-e-piano
  gain -6 dB
}

master output {
  from keys.audio -> audio
}
{{/amplet}}

## Presets

`preset` picks one of the 32 programs of the original, by its own name in lower case with the words joined by `-`. A knob the block writes itself always wins over the preset.

| Kind | Presets |
|---|---|
| Electric pianos | `bright-e-piano` (the default), `jazz-e-piano`, `e-piano-pad`, `fuzzy-e-piano` |
| Keys and plucks | `soft-chimes`, `harpsichord`, `funk-clav`, `sitar`, `tinkle`, `koto`, `harp`, `jazz-guitar` |
| Organ and pads | `chiff-organ`, `space-pad`, `harmonics` |
| Brass, reeds and strings | `trumpet`, `horn`, `reed-1`, `reed-2`, `violin` |
| Basses | `chunky-bass`, `e-bass`, `clunk-bass`, `thick-bass`, `sine-bass`, `square-bass`, `upright-bass-1`, `upright-bass-2` |
| Drums and noises | `steel-drum`, `log-drum`, `scratch`, `syn-tom` |

## The parameters

The knobs are the sixteen knobs of the original, in percent of their range (the defaults are those of `bright-e-piano`).

| Parameter | Default | What it does |
|---|---|---|
| `attack` | 0 % | Attack of the carrier, the sound you hear. |
| `decay` | 65 % | How long a held note lasts; above 98 % it does not die away. |
| `release` | 44.1 % | How long a note rings after it ends. |
| `coarse` | 84.2 % | The whole part of the ratio of modulator to carrier, 0 to 40. |
| `fine` | 32.9 % | Below 50 % a small detune of the ratio; from 50 % the steps 1/4, 1/3, 1/2, 2/3 and 3/4. |
| `mod-init` | 23 % | Modulator level at the start of a note (how bright the attack is). |
| `mod-decay` | 80 % | How fast the modulator moves from its start to its sustain level. |
| `mod-sustain` | 5 % | Modulator level while the note is held. |
| `mod-release` | 80 % | How fast the modulator falls after the note ends. |
| `mod-velocity` | 90 % | How much velocity changes the brightness. |
| `vibrato` | 0 % | Depth of the vibrato. |
| `octave` | 0 | -3 to 3 octaves. |
| `tune` | 0 cents | Fine tuning, -100 to 100 cents. |
| `waveform` | 44.7 % | Shape of the carrier: 0 % is close to a sine, higher is richer. |
| `mod-thru` | 0 % | How much of the modulator itself is heard. |
| `lfo-rate` | 41.4 % | Vibrato rate: 25 x value squared Hz. |
| `gain` | 0 dB | -36 to 24 dB. 0 dB is the level of the original. |
| `enabled` | on | `off` makes silence. |

The pitch bend, the mod wheel, the volume controller and the sustain pedal of the original are not ported. A ninth note takes the quietest of the eight voices, as in the original.

The block plays live everywhere with the engine of the build: in Pulse (the same samples as the build, also from the middle of a song, and notes from a keyboard while it plays), in the browser (live notes from the keyboard dock, a MIDI keyboard and the piano roll; the browser preview gives the samples of the build) and in Remix. The port is checked against the original plugin source compiled as it is: the same float output, sample for sample.
