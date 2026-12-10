---
title: Modal physical model
lead: A bow, a breath and a mallet on a resonating body.
---
## What modal does

The `modal` block is a port of Elements by Mutable Instruments (Emilie Gillet, MIT). Three exciters set a body in motion: a bow, a blow (breath noise through a reed and a tube) and a strike (a mallet, a plectrum, samples or particles). The body is a modal resonator of 64 modes, one string or five strings tuned to a chord. A reverb sits at the end. A note sets the pitch, its length how long the exciters play, its velocity the strength.

{{amplet A bowed string that speaks at once}}
composition "modal cello" { ample 2  tempo 80  master-seed 5 }

midi-clip phrase {
  melody D3:2 F3:2 A3:4
  bars 2
}

modal cello {
  model string
  bow 80 %
  bow-speak 40 %
  strike 0 %
  damping 60 %
  space 70 %
  gain -6 dB
  from phrase.notes -> notes
}

master master {
  tail off
  from cello.audio -> audio
}
{{/amplet}}

## The parameters

| Parameter | Default | What it does |
|---|---|---|
| `model` | modal | `modal` (64 modes), `string`, `strings` (five strings tuned to a chord) or `ominous` (two FM oscillators instead of exciters and a body). |
| `voices` | 1 | 1 is the module. Up to 8 voices, each note on the next voice. |
| `legato` | off | `on`: with one voice, a note that starts before the last one ends changes the pitch without a new strike. |
| `velocity` | 100 % | How much the velocity sets the strength. 0 % plays every note at the same strength. |
| `contour` | 100 % | The envelope of the bow and the blow: 0 % a short attack and decay, 50 % a decay to a sustain level, 100 % full level while the note lasts. |
| `bow`, `bow-timbre` | 0 %, 50 % | The level of the bow and its brightness. |
| `bow-speak` | 0 % | A burst of bow noise at the start of a note, so a bowed note speaks sooner. Not in the module; 0 % is the module. |
| `blow`, `flow`, `blow-timbre` | 0 %, 50 %, 50 % | The level of the breath (above 67 % the tube comes in), the air flow and the brightness. |
| `strike`, `mallet`, `strike-timbre` | 80 %, 50 %, 50 % | The level of the strike (above 80 % the raw strike is mixed in), its kind (samples, mallet, plectrum, particles) and its brightness. |
| `geometry` | 20 % | The shape of the body: the spacing of the modes, or the chord of `strings`. |
| `brightness` | 50 % | How much the high modes ring. |
| `damping` | 25 % | How fast the body stops ringing. A string at 100 % rings forever. |
| `position` | 30 % | Where the body is picked up; it changes the tone. |
| `space` | 50 % | From dry (0 %, the raw exciter on the left) through a wider image to the reverb; 175 % and above freezes the reverb. |
| `fm` | 0 % | How far the `fm-in` input moves the pitch, -100 % to 100 %. |
| `serial` | 0 | A serial number that sets the values the knobs do not reach (reverb, side movement, exciter). 0 is the module. |
| `low-cut` | 0 Hz | A 24 dB per octave high-pass on the output, 0 to 200 Hz. Not in the module. |
| `gain` | 0 dB | -36 to 24 dB. |
| `enabled` | on | `off` makes silence. |

The inputs `blow-in` and `strike-in` add audio from another block to the blow and the strike (a noise gate mutes them below -80 dB); `fm-in` moves the pitch. With `ominous` the two audio inputs modulate the phase of the two oscillators.

The module runs at 32 kHz in blocks of 16 samples and is resampled to the song rate.

See the [`modal`](#/blocks/modal) block.
