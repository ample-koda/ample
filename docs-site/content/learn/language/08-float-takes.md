---
title: Float takes
order: 80
lead: From ample 3 on the sound between blocks is no longer rounded to 16 bits.
---
## What a take is

A take is the sound a block has built. Until ample 2, every take was 16 bit: a value is rounded to one of 65536 steps and a sound above full scale is cut. A float take has no steps and no cut between blocks, so a chain can go over 0 dBFS and come back down.

## From ample 3 on

A song of `ample 3` with no `takes` line has float takes for every block that has a float path: most blocks that make or change sound. Blocks that only carry notes, curves or text, and blocks that get 16-bit files from a model (`ace-music`, `ai-voice`, `voice-clone`, `choir`), stay 16 bit. The mixer and the bus add in float, without the soft knee of the 16-bit version. The master limits in float and keeps a float take. The 16-bit step, with dither, happens in the 16-bit export and in the player.

{{amplet+ A song with float takes}}
composition "Float takes" { ample 3  takes float  tempo 100  master-seed 20261017 }

midi-clip chords {
  notes "1:0:2:48:80 1:0:2:55:75 1:0:2:64:90 1:2:2:53:80 1:2:2:57:75 1:2:2:65:90"
  bars 1
}

mda-piano keys {
  from chords.notes -> notes
  gain -6 dB
}

master output {
  from keys.audio -> audio
}
{{/amplet}}

## Choose

| Line | Takes |
|---|---|
| none, in ample 3 or later | float where a block has a float path |
| `takes float` | float, written out (needs ample 2 or later, else `AMP1143`) |
| `takes 16` | 16 bit, in any version |
| `takes float ample-legacy-v0.2.2` | the four blocks of ample 2 in float, nothing more |

A song of ample 1 or ample 2 keeps its bytes. Any other word after `takes float` is `AMP1155`. `ample migrate` writes `takes 16` or the legacy word where a song would sound different otherwise.

## What changes

- A block that reads 16 bit reads a float take as the nearest step.
- Float takes are twice as large on disk.
- Pulse and the browser preview play float takes too, block by block.
- A song that is very loud inside a chain no longer clips there. The master decides what is heard, so check the level with the meter.

## Export

A song with float takes can be exported as 24-bit or 32-bit float WAV. The export reads the float mix before the 16-bit step. The export window offers the limiter and the dither. The limiter can be switched off only with 32-bit float.

{{ample Related | /learn/ample/language/ample-3-and-migration=Ample 3 and migration, /learn/ample/language/pulse-settings=Pulse settings}}
