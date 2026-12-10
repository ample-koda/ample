---
title: Note tools
lead: Chance, scale, swing, echo, strum and random curves for the notes of a clip.
---
## Tools that work on notes

A `midi-clip` can say where its notes come from with a pipeline: a source, then one tool after another, joined with `|>`. Each tool takes the notes it gets and gives notes back, so the clip stays plain text and the same text always gives the same notes.

```
notes hats.notes |> chance(70%, seed=stable("hats")) |> swing(30%, 1/16)
```

The tools below are the ones for feel and key. Every tool that draws by chance asks for a `seed`, so a take can be repeated.

## chance: keep a note, or not

`chance(p, seed=)` keeps each note with the chance `p` and drops the rest. `p` is a percent or a number from 0 to 1. With `per=step` the draw is made once per sixteenth step, and with `per=chord` once for every group of notes that start together, so a chord is kept or dropped as a whole.

{{amplet Hats that sometimes miss}}
composition "chance" { ample 2  tempo 110  master-seed 7 }

midi-clip hats {
  bars 2
  notes euclid(16, 16, pitch=72, step=0.5beat) |> chance(70%, seed=stable("hats"))
}

synth ticks {
  ties ample-legacy-v0.1.32
  wave square
  gain -14 dB
  from hats.notes -> notes
}

master master {
  tail off
  from ticks.audio -> audio
}
{{/amplet}}

`thin(p)` is the opposite: `p` is the chance to drop a note.

## scale: put every note in a key

`scale(root, mode)` moves every note to a tone of the scale. `snap=` says which way a note that is not on the scale goes: `nearest` (the default, a tie goes down), `up` or `down`. The modes include `major`, `minor`, `dorian`, `pentatonic-major`, `pentatonic-minor`, `blues` and `chromatic`.

{{amplet A chromatic run, put in D dorian}}
composition "scale" { ample 2  tempo 110  master-seed 7 }

midi-clip run {
  bars 1
  notes 1:0:1:60:100 1:1:1:61:100 1:2:1:63:100 1:3:1:66:100
}

midi-clip tuned {
  bars 1
  notes run.notes |> scale(D, dorian, snap=down)
}

synth lead {
  ties ample-legacy-v0.1.32
  wave triangle
  gain -10 dB
  from tuned.notes -> notes
}

master master {
  tail off
  from lead.audio -> audio
}
{{/amplet}}

When two notes of a chord land on the same pitch, `collide=` decides: `keep` leaves them as they are (the default), `drop` keeps the loudest, and `next` moves the later one to the next free tone of the scale above.

## swing: push the odd steps late

`swing(amount, grid)` plays the notes on the odd steps of the grid later by `amount`, a part of a step from 0 to 60 %. The grid is a note value such as `1/16` or `1/8`. A note that sits a little off the grid, such as a played or humanized one, still counts as the step it is nearest to.

{{amplet Eighth notes with 30 % swing}}
composition "swing" { ample 2  tempo 100  master-seed 7 }

midi-clip eighths {
  bars 2
  notes euclid(16, 16, pitch=48, step=0.5beat) |> swing(30%, 1/8)
}

synth bass {
  ties ample-legacy-v0.1.32
  wave saw
  gain -14 dB
  from eighths.notes -> notes
}

master master {
  tail off
  from bass.audio -> audio
}
{{/amplet}}

It is the same swing as the `swing` of a `drums` block, so a bass line and a drum grid can lean the same way.

## echo: a delay made of notes

`echo(time, count, decay=, transpose=)` follows every note with `count` repeats, one every `time` (a length such as `0.75beat` or `300ms`). Each repeat is softer: `decay` is the part of the velocity that is kept, `60%` when it is not written. `transpose` moves each repeat that many semitones higher, or lower when it is negative.

With the unit `step`, `transpose=1step` moves the repeats up in tones of a scale instead of semitones. The scale is named with `key=` and `mode=`.

{{amplet Echoes that climb the D dorian scale}}
composition "echo" { ample 2  tempo 100  master-seed 7 }

midi-clip lead {
  bars 2
  notes 1:0:0.5:67:100 1:2:0.5:71:100 2:0:0.5:74:100
}

midi-clip echoed {
  bars 2
  notes lead.notes |> echo(0.75beat, 3, decay=50%, transpose=1step, key=D, mode=dorian)
}

synth bell {
  ties ample-legacy-v0.1.32
  wave triangle
  gain -10 dB
  from echoed.notes -> notes
}

master master {
  tail off
  from bell.audio -> audio
}
{{/amplet}}

## strum: chords played, not struck

`strum(spread, direction=, seed=)` spreads the notes of every chord over `spread` (a length such as `90ms` or `0.25beat`, at most 4 beats). The first note is on time, the last is `spread` late and the others are evenly between. `direction` is `down` (lowest note first, the default), `up` (highest first) or `alternate`, which swaps at every chord. With a seed the timing is a little loose; without one it is exact.

{{amplet A pad strummed up and down}}
composition "strum" { ample 2  tempo 90  master-seed 7 }

midi-clip chords {
  bars 2
  chords Am F
}

midi-clip played {
  bars 2
  notes chords.notes |> strum(90ms, direction=alternate, seed=stable("pick"))
}

synth pad {
  ties ample-legacy-v0.1.32
  wave triangle
  gain -10 dB
  from played.notes -> notes
}

master master {
  tail off
  from pad.audio -> audio
}
{{/amplet}}

The same thing is also a block, for a chain that sits between a clip and an instrument. Its `spread` is in thousandths of a beat, `direction` is the same, and `loose on` makes the timing loose from the seed of the block.

{{amplet The strum block}}
composition "strum block" { ample 2  tempo 90  master-seed 7 }

midi-clip chords {
  bars 2
  chords Am F
}

strum hand {
  spread 120
  direction up
  loose on
  from chords.notes -> notes
}

synth pad {
  ties ample-legacy-v0.1.32
  wave triangle
  gain -10 dB
  from hand.notes -> notes
}

master master {
  tail off
  from pad.audio -> audio
}
{{/amplet}}

See the [`strum`](#/blocks/strum) block.

## unique: one note instead of two

`unique()` makes notes that have the same start, pitch and length into one note. The loudest one stays. It cleans up after a tool that can pile notes on each other, such as `scale`, `echo` or `merge`: two chord tones that land on one pitch would otherwise be played twice.

{{amplet Two chord tones become one}}
composition "unique" { ample 2  tempo 90  master-seed 7 }

midi-clip chords {
  bars 2
  chords C F
}

midi-clip tidy {
  bars 2
  notes chords.notes |> scale(C, pentatonic-major) |> unique()
}

synth pad {
  ties ample-legacy-v0.1.32
  wave triangle
  gain -10 dB
  from tidy.notes -> notes
}

master master {
  tail off
  from pad.audio -> audio
}
{{/amplet}}

## Random curves

A `curve` block can be drawn by chance too. `random(rate, low, high, seed=)` holds a new random value every `rate`, and `walk(rate, low, high, step, seed=)` wanders: every `rate` it moves by at most `step`, and stays between `low` and `high`. The rate is a number of bars (decimals work) or seconds such as `0.5s`. The seed is required.

{{amplet A filter that wanders}}
composition "random curves" { ample 2  tempo 100  master-seed 7 }

midi-clip phrase {
  chords Am F C G
  bars 4
}

synth source {
  wave saw
  gain -14 dB
  from phrase.notes -> notes
}

curve drift {
  value walk(1, 20, 80, 10, seed=3)
}

filter soften {
  cutoff 400 Hz + 40 Hz * drift.level
  from source.audio -> audio
}

master master {
  tail off
  from soften.audio -> audio
}
{{/amplet}}

Here the curve moves once a bar by at most 10 between 20 and 80, and the cutoff follows it. Only the `curve` block reads `random` and `walk`; other parameters take `auto`, `lfo` and `env`.

## The order matters

- Put `chance` after `ratchet` so single repeats of a roll can drop out; the other way round drops whole hits before they roll.
- `strum` and `chance(per=chord)` work in either order with `humanize` and `swing`: the notes of a chord remember they belong together.
- For an echo that stays in key, use `transpose=1step` with `key=` and `mode=`, or `echo` and then `scale`.
- After `scale`, `echo` or `merge`, add `unique()`.
