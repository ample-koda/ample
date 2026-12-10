---
title: Macro oscillator
lead: Twenty-four synthesis engines in one block, three knobs each.
---
## What macro does

The `macro` block is a port of Plaits by Mutable Instruments (Emilie Gillet, MIT). `engine` picks one of 24 engines: classic waveforms, FM, six-operator FM with DX7 patches, wavetables, chords, speech, noise, strings, modal resonators and drums. Every engine takes the same three controls: `harmonics`, `timbre` and `morph`. A note sets the pitch, its length the trigger and its velocity the loudness.

{{amplet Chords that change under one held note}}
composition "macro chords" { ample 2  tempo 90  master-seed 3 }

midi-clip phrase {
  melody C3:4 A2:4 F2:4 G2:4
  bars 4
}

macro keys {
  engine chords
  harmonics auto(1:20, 5:80)
  timbre 40 %
  morph 60 %
  voices 2
  output stereo
  gain -6 dB
  from phrase.notes -> notes
}

master master {
  tail off
  from keys.audio -> audio
}
{{/amplet}}

## The parameters

| Parameter | Default | What it does |
|---|---|---|
| `engine` | analog | The engine. The order is that of the module: the green bank, then the red and the orange. |
| `harmonics` | 50 % | The first control of the engine (a chord, a patch, a ratio, a detune). Can be a curve. |
| `timbre` | 50 % | The second control (brightness, modulation index, inversion). Can be a curve. |
| `morph` | 50 % | The third control (waveform, feedback, decay). Can be a curve. |
| `decay` | 50 % | The length of the internal envelope and of the low pass gate ping. |
| `colour` | 50 % | The low pass gate: 0 % is a VCA, 100 % a low pass filter. |
| `pitch-env`, `timbre-env`, `morph-env` | 0 % | How much the internal envelope (or the matching CV input) moves the pitch, timbre and morph; -100 % to 100 %. |
| `mode` | ping | `ping`: a note pings the gate. `gate`: the gate follows the held note. `drone`: no trigger, the gate follows the note. `free`: never closes. |
| `output` | main | `main`, `aux` (the second output of the engine), `mix`, or `stereo` (main left, aux right). |
| `voices` | 1 | 1 is the module. Up to 8 voices, each note on the next voice. |
| `velocity` | 100 % | How much the velocity sets the loudness. |
| `tune`, `octave` | 0 | Cents (-100 to 100) and octaves (-9 to 4). |
| `chord-set` | module | `extended` gives the larger chord table of the module's option. |
| `wavetable-bank`, `terrain`, `six-op-bank` | | A file of the project that replaces the user data: 64 wave numbers and 15 waves, a 64 x 64 terrain, or 32 DX7 patches (a 4104-byte 32-voice .syx works). |
| `gain` | 0 dB | -36 to 24 dB. |
| `enabled` | on | `off` makes silence. |

The CV inputs `engine-in`, `fm-in`, `harmonics-in`, `timbre-in`, `morph-in`, `trigger-in` and `level-in` take audio from another block, read as the module reads its jacks.

The module runs at 48 kHz in blocks of 12 samples and is resampled to the song rate. The patch and ratio tables are in [docs/macro.md](https://github.com/ample-koda/ample/blob/main/docs/macro.md).

See the [`macro`](#/blocks/macro) block.
