---
title: OrbitKick
lead: Makes a synthesised kick from the peaks of any sound.
---
## What orbitkick does

The `orbitkick` block is a kick synthesiser after the Airwindows plugin OrbitKick. It listens to the sound that goes in. Every loud positive peak starts a thump: a sine-like wave that sweeps down from a pitch set by the peak and fades away. The thump is mixed with the sound. Put it after a click, a snare or a clap and the hit gets a kick under it. A mono sound stays mono.

{{amplet A click that gets a kick}}
composition "OrbitKick" { ample 2  tempo 100  master-seed 5 }

midi-clip beat {
  notes 1:0:0.25:60:127 1:2:0.25:60:127 2:0:0.25:60:127 2:2:0.25:60:127
  bars 2
}

synth click {
  wave square
  gain -6 dB
  from beat.notes -> notes
}

orbitkick thump {
  drop 40 %
  mix 70 %
  from click.audio -> audio
}

master master {
  tail off
  from thump.audio -> audio
}
{{/amplet}}

## The parameters

| Parameter | Default | What it does |
|---|---|---|
| `drop` | 50 % | How fast the kick falls. 0 % holds the pitch and rings long; 100 % drops quickly and is brief. |
| `shape` | 50 % | How exponential the fall is. 0 % falls evenly; 100 % starts fast and settles. |
| `start` | 50 % | How high the kick starts. A higher start is a higher and more attacking thump, and louder. |
| `finish` | 50 % | How much of the tail is let through before the kick is cut off. |
| `threshold` | 50 % | How loud a positive peak must be to start a kick. The curve is a cube: 50 % is about -18 dBFS. |
| `mix` | 100 % | Dry and wet. 100 % is only the kick; 50 % is the sound and the kick both at full level; 0 % is only the sound. |
| `enabled` | on | `off` passes the sound through. |

Only peaks above the threshold start a kick, so a quiet sound makes none: lower `threshold` for that. A new peak that is louder than what is left of the kick restarts it.

See the [`orbitkick`](#/blocks/orbitkick) block. The kick is a port of Airwindows OrbitKick by Chris Johnson (MIT).
