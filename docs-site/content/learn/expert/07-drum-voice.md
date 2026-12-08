---
title: Drum voice
lead: Drums made from oscillators and noise, with no samples.
---
## Drums without samples

The `drum-voice` block makes drums from oscillators and noise: 808 and 909 style kicks, snares, claps, hats, toms and cowbells, chiptune drums and odd ones. The classic drum machines were synthesized too. For other instruments AMPLE prefers samples.

The block is experimental: it needs the instrument-depth switch, `AMPLE_EXPERIMENTAL=sections` (or `sections` under `experimental` in the project settings). Without it a song with this block gets the error AMP6020.

{{amplet A small 808 kit}}
composition "my first drum machine" { ample 1  tempo 112  master-seed 7 }

drum-voice kit808 {
  voice kick  { preset 808-kick }
  voice snare { preset 909-snare }
  voice hat   { preset 808-hat }
  pattern kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x.
}

master master {
  from kit808.audio -> audio
}
{{/amplet}}

Each `voice <name> { ... }` is one drum. It starts from a `preset` and changes only what differs, so a short song stays short. The pattern is written exactly as for `drums`: a lane per voice, with its name and its steps. Every lane must be one of the block's voices (AMP2109 otherwise).

## What a voice is made of

A sound is built from layers that are added up:

- **tone**: an oscillator whose pitch falls from a start to an end pitch (the boom of a kick, the body of a snare or a tom);
- **noise**: white or pink noise through a filter, with its own decay (the rattle of a snare, a hat, a clap);
- **click**: a very short transient for the attack;
- **amp**: attack and decay of the whole sound, then drive and level.

The noise is seeded by the block, so the same text gives the same sound on every machine.

## Presets

`808-kick`, `808-snare`, `808-clap`, `808-hat`, `808-open-hat`, `808-tom`, `808-cowbell`, `808-rim`, `909-kick`, `909-snare`, `909-clap`, `909-hat`, `909-open-hat`, `chip-kick`, `chip-snare`, `chip-hat`, `long-kick` (falls for two seconds), `noise-snare` (pure noise), `pedal-hat` (a hat closed by the foot),
`china`, `rimshot`, `cross-stick`, `ride-bow`, `ride-bell` and `crash` (its metal blooms after a short splash).

## Changing a voice

| Option | What it does |
|---|---|
| `wave` | the wave of the tone: `sine`, `triangle` or `square` |
| `tone`, `noise`, `click` | the level of each layer, 0 to 100 % (0 switches it off) |
| `pitch` | a start and an end (`110Hz..45Hz`) or one pitch (`560Hz`) |
| `pitch-decay`, `tone-decay` | how fast the pitch falls, how long the tone lasts (ms) |
| `noise-color`, `noise-filter` | `white` or `pink`; `lowpass`, `highpass` or `bandpass` |
| `cutoff`, `resonance`, `noise-decay` | the noise filter (Hz or kHz, %) and how long the noise lasts |
| `click-length`, `attack`, `decay` | the click and the whole sound (ms) |
| `drive`, `level` | saturation in %, level in dB |
| `bursts`, `spread` | how often the noise starts again (a clap: 3 or 4, from 1 to 8) and the time between (ms) |

An option a voice does not have, or a word a choice does not take (`preset 808-kik`), is the error AMP1125.

{{amplet Kick, snare and clap with changes}}
composition "tweaked drums" { ample 1  tempo 100  master-seed 7 }

drum-voice kit {
  voice kick  { preset 808-kick  pitch 110Hz..45Hz  decay 700ms }
  voice snare { preset 909-snare  noise-decay 160ms  drive 20 % }
  voice clap  { preset 808-clap  bursts 4 }
  pattern kick:x..x..x...x..... snare:....x.......x... clap:............x...
}

master master {
  from kit.audio -> audio
}
{{/amplet}}

## Chance in the pattern

Steps work as in the `drums` block: strength, flams, rolls and chance. `x?` plays 50 % of the time, `x?30%` 30 %. The chance is drawn from the block's `seed`, so the same number gives the same hits.

{{amplet Chiptune drums with chance hats}}
composition "chance hats" { ample 1  tempo 120  master-seed 7 }

drum-voice chip {
  voice kick  { preset chip-kick }
  voice snare { preset chip-snare }
  voice hat   { preset chip-hat }
  pattern kick:x...x...x...x... snare:....x.......x... hat:x?x?x?80%x?x?x?x?30%x?x?x?x?
  seed 5
}

master master {
  from chip.audio -> audio
}
{{/amplet}}

`patterns`, `song`, `swing`, `humanize`, `nudge` and `choke` work as in `drums` too. The lesson "Drum steps as full notes" explains every step.

## A kit in a file

The voices can live in a `.ampledrum` file so several songs share one kit: `file drums/808.ampledrum`. A voice written in the song wins over one of the same name in the file.

- `ample drum-voice extract song.amplet kit808` writes the voices of the block to a new file under `drums/` and lets the block read it.
- `ample drum-voice embed song.amplet kit808` copies the voices back into the block in place of its `file` line.

Extract followed by embed gives the same song text. See the [`drum-voice`](#/blocks/drum-voice) block.
