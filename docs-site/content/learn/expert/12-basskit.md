---
title: BassKit bass enhancer
lead: Adds weight to a thin bass with a driven head bump and a sub-octave.
---
## What basskit does

The `basskit` block is a bass enhancer after the Airwindows plugin BassKit. The two channels are summed and the low end is cut out with a steep low-pass. That low end is driven into a soft-saturating "head bump", and from the head bump a sub-octave is made, one octave below it. Both are added back to the sound on both channels, so a thin bass line gets weight without a change of its pitch. A mono sound stays mono.

{{amplet A bass line with some weight added}}
composition "BassKit" { ample 2  tempo 90  master-seed 5 }

midi-clip line {
  melody "a2:1:100 a2:1:90 c3:1:100 e2:1:100"
  bars 2
}

synth bass {
  wave saw
  gain -12 dB
  from line.notes -> notes
}

basskit weight {
  drive 60 %
  bass 60 %
  sub 40 %
  from bass.audio -> audio
}

master master {
  tail off
  from weight.audio -> audio
}
{{/amplet}}

## The parameters

| Parameter | Default | What it does |
|---|---|---|
| `drive` | 50 % | How hard the bass is driven into the head bump. 0 % adds almost nothing. |
| `voicing` | 50 % | The frequency the bass is taken from, from a low rumble (0 %) up towards the low mids (100 %). |
| `bass` | 50 % | The level of the head bump that is added back, from -100 % to 100 %. 0 % adds none; a negative value adds it with the sign turned. |
| `sub` | 25 % | The level of the sub-octave that is added back, from -100 % to 100 %. 0 % adds none. |
| `enabled` | on | `off` passes the sound through. |

The plugin's own default adds nothing (bass and sub in the middle); the block starts with some bass and a little sub instead. The sub-octave is found from the zero crossings of the bass, so it follows single notes best; a chord gives a rough sub.

See the [`basskit`](#/blocks/basskit) block. The enhancer is a port of Airwindows BassKit by Chris Johnson (MIT).
