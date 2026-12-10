---
title: Saturation and lo-fi models
lead: The distortion and the bitcrusher can run Airwindows plugins, sample for sample.
---
## A model in a section

A `distortion` or a `bitcrusher` normally uses AMPLE's own curve. A section picks another model: `saturation { model density3 }` in a distortion, `crusher { model bitglitter }` in a bitcrusher. The knobs of that model go in a section of the same name, with the plugin's own 0 to 1 values. With a model set, the flat options of the block (and the sections of other models) are an error, so the song always says which knobs are heard.

Every model is a port of an Airwindows plugin by Chris Johnson (MIT), in the plugin's own order of operations, and is checked against the plugin compiled from its source.

{{amplet Desk4 on a saw line}}
composition "Desk4 console" { ample 2  tempo 100  master-seed 23 }

midi-clip line {
  melody "a3:0.5 c4:0.5 e4:1 a4:1 g4:1 e4:1 d4:1 c4:2"
  bars 2
}

synth saw {
  wave saw
  cutoff 5000 Hz
  gain -6 dB
  from line.notes -> notes
}

distortion desk {
  saturation { model desk4 }
  desk4 { overdrive 0.35  hi-choke 0.3  power-sag 0.3  frequency 0.54  output-trim 0.84  dry-wet 1 }
  from saw.audio -> audio
}

master output {
  from desk.audio -> audio
}
{{/amplet}}

## Distortion models

| Model | What it is | Its section |
|---|---|---|
| `density3` | A smooth saturation that thickens the sound; above 1 it folds. | `density3 { density highpass output dry-wet }` |
| `purestdrive` | A gentle drive that only acts where the sound is loud. | `purestdrive { drive }` |
| `mackity` | The sound of a small mixing desk pushed hard. | `mackity { in-trim out-pad }` |
| `tube2` | A tube stage, asymmetric and warm. | `tube2 { input tube }` |
| `desk4` | A console channel: overdrive, a choke of the highs and a sagging power supply. | `desk4 { overdrive hi-choke power-sag frequency output-trim dry-wet }` |
| `peaksonly` | Keeps only the peaks of the wave, a hollow and thin sound. It has no knobs and no section. | none |

## Bitcrusher models

{{amplet BitGlitter on a saw line}}
composition "Lofi models" { ample 2  tempo 100  master-seed 22 }

midi-clip line {
  melody "a3:0.5 c4:0.5 e4:1 a4:1 g4:1 e4:1 d4:1 c4:2"
  bars 2
}

synth saw {
  wave saw
  cutoff 5000 Hz
  gain -6 dB
  from line.notes -> notes
}

bitcrusher crush {
  crusher { model bitglitter }
  bitglitter { input 0.6  glitter 0.5  output 0.5  dry-wet 1 }
  from saw.audio -> audio
}

master output {
  from crush.audio -> audio
}
{{/amplet}}

| Model | What it is | Its section |
|---|---|---|
| `bitglitter` | A sample-rate and bit crusher that glitches between the steps. | `bitglitter { input glitter output dry-wet }` |
| `derez5` | A smooth sample-rate and bit reduction, with a square and a bass control. | `derez5 { derez trim square bright bassis output }` |
| `pockey2` | The crunch of an old 12-bit sampler. | `pockey2 { defreq derez dry-wet }` |

All these models play live in Pulse and in the browser preview, with the same samples as the build. The Remix demos `saturation-models`, `desk4-console` and `lofi-models` play each model in turn.
