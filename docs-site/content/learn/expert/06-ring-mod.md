---
title: Ring mod
lead: Multiply a sound by a tone: robots, bells and aliens.
---
## What ring mod does

The `ringmod` block multiplies a sound by a tone. Every frequency in the sound splits into two new ones, the sum and the difference with the tone, so the result sounds metallic and often out of tune on purpose. A low tone (10 to 50 Hz) makes the classic robot voice; a tone of a few hundred hertz makes bells and clangs.

{{amplet A robot voice}}
composition "robot voice" { ample 2  tempo 120  master-seed 7 }

speech voice at 1 for 2 {
  text "I am a robot. Take me to your leader."
}

ringmod robot {
  preset robot
  from voice.audio -> audio
}

master master {
  tail off
  from robot.audio -> audio
}
{{/amplet}}

## The parameters

- `frequency`: the tone, in Hz. It can also be a curve, such as `auto(1:30, 9:600)`, or a control.
- `shape`: `sine` (smooth) or `square` (harsher, buzzier).
- `mix`: how much of the effect is heard; `100 %` is only the effect.
- `wobble_rate` and `wobble_depth`: the tone moves up and down, for an unstable sound.
- `follow notes`: the tone follows the pitch of the notes on the `notes` input, times `ratio`, so the effect stays in tune with the music.

## Presets

A preset fills in every parameter the block does not write itself, so `preset robot` with `frequency 45 Hz` is a slightly higher robot.

| Preset | Sound |
|---|---|
| `robot` | 30 Hz, the classic robot voice |
| `bell` | 620 Hz at 80 % (with `follow notes`, 1.41 times the note): metallic and bell-like |
| `alien` | 180 Hz that wobbles 3 times a second |
| `radio` | a square tone at 1500 Hz mixed in lightly, like a broken radio |

## In tune with the music

With `follow notes` the tone is the pitch of the note that is held (the last one pressed wins), so a ring mod on a pad sounds like a bell choir in the key of the song.

{{amplet A bell that follows the chords}}
composition "ring bells" { ample 2  tempo 100  master-seed 7 }

midi-clip phrase {
  chords Am F C G
  bars 4
}

synth pad {
  wave saw
  gain -12 dB
  from phrase.notes -> notes
}

ringmod bells {
  preset bell
  follow notes
  from pad.audio -> audio
  from phrase.notes -> notes
}

master master {
  tail off
  from bells.audio -> audio
}
{{/amplet}}

The preview in the browser makes a steady or wobbling tone itself; a tone that follows notes, a curve or a control comes from the build. See the [`ringmod`](#/blocks/ringmod) block.
