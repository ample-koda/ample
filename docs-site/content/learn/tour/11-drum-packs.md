---
title: The tr-808 pack
order: 110
lead: A free pack with a drum kit and a tuned bass, made from recordings of a Roland TR-808.
---
## Install

```
ample packs install tr-808
```

The pack has two sets: `pack:free/tr-808/kit` and `pack:free/tr-808/bass`. The samples are by Michael Fischer (1994). The author says they are free; there is no licence text. Check the terms yourself before you release music with them.

## The kit

Voices: `kick` (also `kickshort`, `kicklong`), `snare`, `hat`, `open`, `clap`, `rim`, `cowbell`, `clave`, `maracas`, `cymbal`, toms `lowtom`, `tom`, `hightom` and congas `lowconga`, `conga`, `highconga`. One sample per voice, at mid knob positions.

{{amplet+ A pattern on the tr-808 kit}}
composition "TR-808 kit" { ample 3  tempo 100  master-seed 20261017 }

drums groove at 1 for 2 {
  kit pack:free/tr-808/kit
  pattern kick:x...x...x..x.... snare:....x.......x... hat:x.x.x.x.x.x.x.x. clap:............x... cowbell:..............x.
}

master output {
  from groove.audio -> audio
}
{{/amplet}}

## The bass

`pack:free/tr-808/bass` is the 808 bass drum tuned to G1 (measured 49.0 Hz), one note with a 3 s tail. Other notes are this sample pitch-shifted; keep to about d1 to g2. Set it in a `piano` block.

{{amplet+ A bass line on the tr-808 bass}}
composition "TR-808 bass" { ample 3  tempo 100  master-seed 20261017 }

midi-clip line {
  melody "g1:1 g1:1 r:1 d2:1"
  bars 1
}

piano sub at 1 for 2 {
  set pack:free/tr-808/bass
  from line.notes -> notes
}

master output {
  from sub.audio -> audio
}
{{/amplet}}
