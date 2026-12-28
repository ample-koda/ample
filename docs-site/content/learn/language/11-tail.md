---
title: Tail
order: 110
lead: A block that rings on past its last note on purpose says so with tail.
---
## What tail is

A block with `for 4` plays 4 bars. When its notes are shorter, the block runs past them on purpose: a piano that rings out, a reverb after the last note. `tail` says how much longer than the notes the block runs, as a length: `1bar`, `2beats` or `500ms`. A block type with a `tail` of its own, such as the master and the plugin blocks, keeps that meaning. The sound does not change; the check can tell the difference between a ring-out and a mistake.

{{amplet+ A one-bar chord that rings on for one more bar}}
composition "Tail" { ample 3  tempo 100  master-seed 20261017 }

midi-clip chords {
  notes "1:0:2:48:80 1:0:2:55:75 1:0:2:64:90"
  bars 1
}

mda-piano keys at 1 for auto {
  tail 1bar
  from chords.notes -> notes
  gain -6 dB
}

master output {
  from keys.audio -> audio
}
{{/amplet}}

## Echoes

A `delay`, `reverb`, `convolution` or `galactic` without `at` and `for` needs no `tail`. From ample 4 it rings out after the sound that feeds it, until it is 60 dB down (at most 20 seconds). `ring-out ample-legacy-v0.3.2` stops it at the last bar of that sound, as ample 3 did. With `at` and `for` it ends with its placement.

## AMP2049

`AMP2049` is an info message: a block says `for N`, but the notes that feed it, plus the tail of the block, have another length. When the block runs past its notes on purpose, the quick fix adds `tail` with the exact difference (or corrects the one there is). The other suggestion, "Use auto span", writes `for auto` so the block follows the notes; it drops the ring-out.

| Written | Meaning |
|---|---|
| `tail 1bar`, `tail 2bars` | the block runs this long past its notes |
| `for auto` | the block is as long as its notes plus its tail |
