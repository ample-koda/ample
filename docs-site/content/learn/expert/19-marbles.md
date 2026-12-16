---
title: Marbles
lead: Random notes and rhythms that stay musical, for generative and ambient parts.
---
## What marbles does

The `marbles` block is a MIDI effect after Marbles by Mutable Instruments (Emilie Gillet, MIT). A t section makes the rhythm: its model decides when the
three voices t1, t2 and t3 play. Three x channels pick a pitch for each pulse, from a random value that is shaped by `spread` and `x-bias` and pulled
onto a scale by `steps`. `deja-vu` makes the module repeat itself: at 0 % every value is new, at 50 % it loops the last `length` values, near 100 % it
plays them in a random order.

Without notes coming in it plays all through its part, from `root`. With notes coming in (a clip of chords), it plays only while a chord sounds, and
the lowest note of the chord is the root there. A seed (the block's seed, or `seed`) fixes everything, so a song sounds the same on every build, and a
range build gives the same notes as the bars of the whole song.

{{amplet A drifting line over two chords}}
composition "Marbles preview" { ample 2  tempo 84  master-seed 23 }

midi-clip roots {
  bars 4
  chords Dm Dm Am Am
}

marbles drift {
  model coin
  rate 1/8
  t-bias 40
  spread 35
  steps 80
  scale pentatonic
  deja-vu 50
  length 8
  from roots.notes -> notes
}

synth glass {
  wave triangle
  gain -10 dB
  from drift.notes -> notes
}

master master {
  from glass.audio -> audio
}
{{/amplet}}

## The parameters

| Parameter | Default | What it does |
|---|---|---|
| `model` | coin | The t model: `coin` (t1 and t3 take turns, `t-bias` leans), `independent`, `three-states`, `drums`, `markov`, `clusters`, `divider`. |
| `rate` | 1/8 | The step of the clock: 1/4, 1/8, 1/16 or 1/32 of a whole note. |
| `t-bias` | 50 | The lean of the model (which voice wins, how dense, the ratio of the divider). |
| `jitter` | 0 | How much each step is early or late. |
| `deja-vu`, `deja-vu-on` | 0, both | The loop of random values, for the rhythm (`t`), the pitches (`x`) or both. |
| `length` | 8 | The length of the loop, 1 to 16. |
| `spread` | 50 | How far the pitches go from the middle: low is narrow, high is wide and then only the edges. |
| `x-bias` | 50 | Lower or higher pitches. |
| `steps` | 75 | Below 50 the pitch is free (rounded to a semitone); above 50 more and more only the strong degrees of the scale. |
| `scale` | major | `major`, `minor`, `pentatonic`, `pelog`, `bhairav`, `shri` (the presets of the module). |
| `range` | narrow | Two octaves up (`narrow`), five up (`positive`), or five down and five up (`full`) from the root. |
| `root` | 48 | The root when no notes come in (MIDI note). |
| `voices` | t1+t3 | Which pulses play: `t1`, `t2` (every step), `t3`, `t1+t3` or `all`. |
| `gate`, `velocity` | 50, 90 | The length of a note as a part of the time to the next pulse of its voice, and its velocity. |
| `seed` | | A number that replaces the block's seed. |

## How it differs from the module

The random generators, the beta distributions, the deja-vu loop, the quantizer and every t model are the code of the module, and a test compares them
with the original C++ value for value. Some things cannot be the same in a song:

- **A step clock instead of ramps.** The module runs on sample ramps; here a step is a grid step of the song, so pulses land on the song's grid.
- **The jitter is close, not exact.** Each step gets its length from the jitter of the module, but the ramps of the module are not followed sample by sample.
- **One random generator per channel.** The t section and each x channel have their own generator, seeded from the block's seed, so a voice
  you switch off does not change the others.
- **Microtonal scales are rounded.** `pelog`, `bhairav` and `shri` have degrees between semitones; a MIDI note takes the nearest semitone.

See the [`marbles`](#/blocks/marbles) block.
