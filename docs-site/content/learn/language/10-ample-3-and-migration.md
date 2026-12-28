---
title: Ample 3 and migration
order: 100
lead: What ample 3 changes, how an older song keeps its sound, and what ample migrate writes.
---
## The version

`ample 3` came with AMPLE 0.3.0. New songs write `ample 4`, see [Ample 4 and migration](#/learn/ample/language/ample-4-and-migration). A song states its version: a song without `ample N` is the error `AMP1118` and does not build. A song of `ample 2` plays as before: the build, Pulse, the live chain and the browser carry its blocks to ample 3 in memory with the steps below. Where a block reads differently in ample 3, the song gets the note `AMP1150`.

## What ample 3 changes

| Area | In ample 3 | To keep the old sound |
|---|---|---|
| Maths | blocks whose samples go through a function that the platform and the engine compute differently in the last bit use AMPLE's own functions (`math exact`), so a song gives the same bits on Windows, Linux and arm64 | `math ample-legacy-v0.2.2` |
| Takes | float takes where a block has a float path, see [Float takes](#/learn/ample/language/float-takes) | `takes 16` |
| Drum feel | in a `drums` block of the sound of 0.1.32, `humanize` moves the hits of the built-in beats `beat-A` and `beat-B` too (`feel all`) | `feel ample-legacy-v0.2.2` |
| Meter | `midi`, `gm` and `midi-render` count notes in bars of the song's meter (`meter song`); before, four quarters in every meter. Only a song not in 4/4 differs | `meter ample-legacy-v0.2.2` |
| Tuning | in `bass`, `piano` and `guitar`, the sets `growlybass`, `black-and-blue-basses`, `black-and-green-guitars` and `osiris-piano/upright`, whose note names are an octave off, play at the pitch that sounds; `physical` strings and winds play at their note (`tuning exact`) | `tuning ample-legacy-v0.2.2` |
| Crop | an effect placed with `at` and `for` after an arranged sound (mixer, bus, master) hears only its own bars (`crop own`); before, the whole input | `crop ample-legacy-v0.2.2` |
| `delay-llama` | `limit clean`: a peak that would pass -0.5 dBFS turns the voice down for a moment | `limit ample-legacy-v0.2.2` |
| `distortion` | shapes at four times the rate (`oversample 4x`), so the clipping folds no fizz back; not with a saturation model | `oversample ample-legacy-v0.2.2` |

## The legacy words

A legacy word names the reading of an older release. `ample-legacy-v0.2.2` is the reading of AMPLE 0.2.2. The words are written by `ample migrate`; you can also write one by hand in a block.

{{amplet+ A block that keeps the 0.2.2 maths}}
composition "Legacy maths" { ample 3  tempo 100  master-seed 20261017 }

midi-clip chords {
  notes "1:0:2:48:80 1:0:2:55:75 1:0:2:64:90"
  bars 1
}

mda-piano keys {
  math ample-legacy-v0.2.2
  from chords.notes -> notes
  gain -6 dB
}

master output {
  from keys.audio -> audio
}
{{/amplet}}

## ample migrate

```
ample migrate song.amplet            shows the steps and the changed lines
ample migrate song.amplet --write    writes them
```

Migrating writes the old reading into every block it changes, so the song sounds the same before and after, then writes the current version. The editors offer the same as a quick fix. A component file has a migration too (`ample migrate file.amplec`); it writes the changes into the calls of the process, checks that the file builds to the same graph, never seals again and never removes the seal block.

## AMP1118: a file without a version

The quick fixes of `AMP1118`, in this order:

1. **Migrate to ample 4 (sound stays)**: the legacy words and `ample 4`.
2. **Add ample 4 (sound may change)**: only the line; a measured song changed from a peak of -9.6 to -1.0 dBFS this way.

For a very old file, write `ample 1`: it keeps its sound.

{{ample Related | /learn/ample/language/versions=Versions, /learn/ample/language/float-takes=Float takes}}
