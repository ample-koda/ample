---
title: Tape
lead: Warmth, wobble and grit of an analog tape machine.
---
## What tape does

The `tape` block puts a sound on tape and plays it back, after the Airwindows plugins ToTape9 and TapeDust. In order: an input gain, a Dolby-like
tilt that pushes the highs onto the tape and takes them back, flutter (the speed of the tape wobbles a little), bias, a soft saturating head, the low
bump the playback head adds, the tilt back, an output gain and a gentle clipper. TapeDust in front adds random small changes of level and a little
noise. A mono sound comes out in stereo, because the two sides of the tape wobble on their own.

{{amplet Keys on warm tape}}
composition "tape keys" { ample 2  tempo 84  master-seed 5 }

midi-clip chords {
  chords Fmaj7 Em7 Dm7 G7
  bars 4
}

piano keys {
  from chords.notes -> notes
}

tape deck {
  input 70 %
  flutter 40 %
  head-bump 60 %
  from keys.audio -> audio
}

master master {
  tail off
  from deck.audio -> audio
}
{{/amplet}}

## The parameters

| Parameter | Default | What it does |
|---|---|---|
| `input` | 50 % | How hard the sound hits the tape. 50 % leaves the level as it is; 100 % is four times louder and saturates. |
| `tilt` | 50 % | The emphasis around the tape. Above 50 % the highs go on louder and come back down. |
| `shape` | 50 % | Where that emphasis turns, from the low end to the top. |
| `flutter` | 50 % | How far the tape speed wobbles. 0 % holds it still. |
| `flutter-speed` | 50 % | How fast the flutter moves. |
| `bias` | 50 % | 50 % is neutral. Above it the highs are smoothed (over-bias), below it they stick and grit (under-bias). |
| `head-bump` | 50 % | The level of the low bump of the playback head. |
| `head-frequency` | 50 % | Where the bump sits, from 25 Hz to 200 Hz. |
| `output` | 50 % | The level after the tape. 50 % is as it is. |
| `dust` | 0 % | TapeDust in front: random small level changes and a little noise. 0 % is off. |
| `enabled` | on | `off` passes the sound through. |

The tape plays live in Pulse and in the browser, sample for sample as the build, and every knob turns without a break: the flutter and the
grain go on where they are.

See the [`tape`](#/blocks/tape) block. The tape is a port of Airwindows ToTape9 and TapeDust by Chris Johnson (MIT).
