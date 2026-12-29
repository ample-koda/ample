---
title: Float takes
summary: Keep the sound between blocks in 32-bit float, and choose 16 bit where you want the old sound.
---

# Float takes

A take is the sound a block has built. Until ample 2, every take was 16 bit: a value is rounded to one of 65536 steps and a sound above full scale is cut. A float take has no steps and no cut between blocks, so a chain can go over 0 dBFS and come back down.

## From ample 3 on

```
composition "song" { ample 3  tempo 120  master-seed 7 }
```

A song of `ample 3` with no `takes` line has float takes for every block that has a float path: `mixer`, `bus`, `volume` and a `synth` with sections, and most other blocks that make or change sound. In `ample 4` such a block is float also after a 16-bit input. The mixer and the bus add in float, without the soft knee of the 16-bit version. The master rounds the float mix to 16 bits once, with dither.

## Choose

| Line | Takes |
|---|---|
| none, in ample 3 or later | float where a block has a float path |
| `takes float` | float, written out (needs `ample 2` or later, else AMP1143) |
| `takes 16` | 16 bit, in any version |
| `takes float ample-legacy-v0.2.2` | the four blocks of ample 2 in float, nothing more |

A song of `ample 1` or `ample 2` keeps its bytes. Any other word after `takes float` is AMP1155. `ample migrate` writes `takes 16` or the legacy word where a song would sound different otherwise.

## What changes

- A block that reads 16 bit reads a float take as the nearest step.
- Float takes are twice as large on disk.
- Pulse and the browser preview play float takes too, block by block.
- A song that is very loud inside a chain no longer clips there. The master decides what is heard, so check the level with the meter.

## Export

A song with float takes can be exported as 24-bit or 32-bit float WAV. The export reads the float mix before the 16-bit step. The export window offers the limiter and the dither. An imported amplet brings in its float master as it was built.

Next: [Tracker music](tracker), or back to [Pulse and its modes](pulse) and [Plugins](plugins).
