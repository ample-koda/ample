---
title: Reverb rooms and the stereo ensemble
lead: Freeverb, two Airwindows rooms and a chorus without wobble, as models of the reverb and the chorus.
---
## Reverb rooms

The reverb 2.0 picks its room with `room { model ... }`. Next to AMPLE's own room and `nectar`, three ports of well-known reverbs are rooms, each with the knobs of the original in a section of the same name:

| Model | What it is | Its section |
|---|---|---|
| `freeverb` | Freeverb of Jezar at Dreampoint (public domain), the same floats as the original sources. `flavour stk` gives the FreeVerb of the Synthesis ToolKit. | `freeverb { room-size damping width wet dry freeze flavour mix }` |
| `kcybercity` | Airwindows kCyberCity (MIT), a large arena. | `kcybercity { regen position dry-wet }` |
| `alien-spaceship` | Airwindows kAlienSpaceship (MIT), a strange, dark hall. | `alien-spaceship { regen derez filter early position wet }` |

{{amplet Freeverb on a piano phrase}}
composition "Freeverb" { ample 2  tempo 90  master-seed 2000 }

midi-clip phrase {
  melody "d5:0.5 r:0.5 f5:0.5 r:0.5 a5:1 r:1 g5:0.5 r:0.5 e5:0.5 r:0.5 c5:2 r:6"
  bars 4
}

piano keys {
  gain 4
  from phrase.notes -> notes
}

reverb hall {
  room { model freeverb }
  freeverb { room-size 0.8  damping 0.4  wet 0.3  dry 0.5 }
  from keys.audio -> audio
}

master output {
  from hall.audio -> audio
}
{{/amplet}}

{{amplet kAlienSpaceship on chords}}
composition "Alien spaceship" { ample 2  tempo 84  master-seed 2604 }

midi-clip chords {
  chords Dm7 Bbmaj7 Gm7 A7
  bars 4
}

piano keys {
  gain 2
  from chords.notes -> notes
}

reverb hall {
  room { model alien-spaceship }
  alien-spaceship { regen 0.6  derez 0.8  filter 0.6  early 0.5  position 0.4  wet 0.35 }
  from keys.audio -> audio
}

master output {
  from hall.audio -> audio
}
{{/amplet}}

## The stereo ensemble

The chorus 2.0 has a second model, `voices { model stereo-ensemble }`: a port of the Airwindows StereoEnsemble (MIT). Twelve fixed delays, panned across the stereo field, make a sound wide without the wobble of a chorus. `stereo-ensemble { depth level }` sets how far it spreads and how loud the ensemble is.

{{amplet A wide piano}}
composition "Stereo ensemble" { ample 2  tempo 76  master-seed 5303 }

midi-clip chords {
  chords Am7 Fmaj7 Cmaj7 G
  bars 4
}

piano keys {
  gain -2.5
  from chords.notes -> notes
}

chorus band {
  voices { model stereo-ensemble }
  stereo-ensemble { depth 40 %  level 80 % }
  from keys.audio -> audio
}

master output {
  from band.audio -> audio
}
{{/amplet}}

These models play live in Pulse and in the browser preview, with the same samples as the build. The Remix demos `freeverb-ab`, `kcybercity-arena`, `alien-spaceship` and `stereo-ensemble` play them.
