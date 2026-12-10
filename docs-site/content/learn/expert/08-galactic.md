---
title: Galactic reverb
lead: A huge, dark space reverb with a slow drift.
---
## What galactic does

The `galactic` block is a reverb after the Airwindows plugin Galactic. Twelve delay lines in three blocks feed each other, left into right and back, so the tail grows and smears into a wide, dark cloud. A mono sound comes out in stereo.

{{amplet A pad in a huge space}}
composition "galactic pad" { ample 2  tempo 80  master-seed 5 }

midi-clip phrase {
  chords Am F C G
  bars 4
}

synth pad {
  wave saw
  gain -12 dB
  from phrase.notes -> notes
}

galactic space {
  bigness 100 %
  mix 60 %
  from pad.audio -> audio
}

master master {
  tail off
  from space.audio -> audio
}
{{/amplet}}

## The parameters

| Parameter | Default | What it does |
|---|---|---|
| `replace` | 50 % | How much of the tail is replaced on every round. 0 % rings longest and sends no sound into the room; 100 % dies away fastest. |
| `brightness` | 50 % | The low-pass in front of and behind the room. 0 % is dark. |
| `detune` | 50 % | The speed of the vibrato on the pre-delay, which smears the pitch of the tail. 0 % holds it still. |
| `bigness` | 100 % | The length of the delay lines, from a small room to a huge space. |
| `mix` | 100 % | Dry and wet. The curve is steep: 50 % already gives 87.5 % wet. |
| `enabled` | on | `off` passes the sound through. |

Below 44.1 kHz the delay lines shrink with the rate, so the room keeps its time. The reverb ends with the block: the tail does not ring on after the last bar.

See the [`galactic`](#/blocks/galactic) block. The reverb is a port of Airwindows Galactic by Chris Johnson (MIT).
