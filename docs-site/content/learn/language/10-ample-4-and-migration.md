---
title: Ample 4 and migration
order: 98
lead: What ample 4 changes, how an older song keeps its sound, and what migrating writes.
---
## The version

New songs write `ample 4` on the composition line. An older song keeps its version and its sound: AMPLE builds a song of `ample 1`, `2` or `3` as it did before. Nothing changes until you migrate the song.

## What ample 4 changes

| Area | In ample 4 | To keep the sound of ample 3 |
|---|---|---|
| Takes | float in every block that has a float path, also after a 16-bit input | `takes ample-legacy-v0.3.0` in the block |
| Echoes | a `delay`, `reverb`, `convolution` or `galactic` without a placement goes on until its echo is gone, at most 20 seconds | `ring-out ample-legacy-v0.3.2` |
| Chords | a chord symbol such as `Cmaj9` or `C13` plays all its tones | `chord-symbols ample-legacy-v0.3.1` |
| Bends | a bent note over a bar line is one glide, in every meter | `bends ample-legacy-v0.3.1` |
| Loops | `loop 2` in a clip whose notes come from a pipeline plays them twice | `loop-count ample-legacy-v0.3.1` |
| Meter | a `sequencer`, and lengths such as `4bars` in a helper, count the bars of the song. Only a song that is not in 4/4 differs | `meter ample-legacy-v0.3.0`, `helper-bars ample-legacy-v0.3.2` |
| Sound files | A stereo file at 48 kHz, or deeper than 16 bits in a loop, stays stereo | `file-read ample-legacy-v0.3.2` |
| Sample maps | `note_offset` and `octave_offset` of an `.sfz` file move its keys | `sfz-keys ample-legacy-v0.3.2` |
| Plugins | a VST3 plugin is hosted right, and a build tells a CLAP plugin that it renders | `vst3-host ample-legacy-v0.3.1`, `clap-render ample-legacy-v0.3.2` |

This is a choice of the changes. The language reference in the help of AMPLE has them all.

## Later tempos and meters

{{amplet A song that gets faster at bar 3}}
composition "Faster" { ample 4  tempo 100  tempo 140 at 3  master-seed 20261017 }

midi-clip riff {
  notes "1:0:1:60:90 1:1:1:64:85 1:2:1:67:85 1:3:1:72:90 2:0:1:60:90 2:1:1:64:85 2:2:1:67:85 2:3:1:72:90 3:0:1:60:90 3:1:1:64:85 3:2:1:67:85 3:3:1:72:90 4:0:4:60:90"
  bars 4
}

mda-piano keys {
  from riff.notes -> notes
  gain -6 dB
}

master output {
  from keys.audio -> audio
}
{{/amplet}}

Write `meter 7/8 at 9` in the same way. Every bar, note, curve and synced effect follows the change.

## Migrate a song

```
ample migrate song.amplet                       shows the steps and the changed lines
ample migrate song.amplet --write               writes them; every sound stays
ample migrate song.amplet --write --new-sound   writes them and takes the new sound
```

Migrating writes the old word into each block that would sound different, then writes `ample 4`. With `--new-sound a,b` only the blocks `a` and `b` take the new sound. The editors offer the same as "Migrate to ample 4", and show per block what changes and why.

Two things need a look. A `variants` block is taken out, because ample 4 has none (`AMP2118`). A `fail` in the process of an audio component is no longer caught by a `try`: the build stops with `AMP6002`.

{{ample Related | /learn/ample/language/versions=Versions, /learn/ample/language/ample-3-and-migration=Ample 3 and migration, /learn/ample/language/float-takes=Float takes}}
