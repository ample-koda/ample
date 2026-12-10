---
title: Miauw, a cat that sings your notes
order: 86
lead: A built-in instrument that meows: how a cat's mouth makes the sound, and every setting of the block.
---
## What it is

`miauw` is an instrument: notes go in, a meowing cat comes out. Every note is one "m-i-a-ou": the mouth opens, the vowel slides from a bright "i" to a round "ou", and the pitch scoops up a little at the start, just like a real cat. You can also write it as `meow`: `meow cat { ... }` is the same block and gives the same sound.

There are four cats, each with its own head and mouth: **Molly**, **Milo**, **Luna** and **Bruno**. With `say` the cat does not meow but says one of those names on the note.

{{pv {"title":"A cat on three notes (rough stand-in)","src":"voice","note":"Filters in the browser stand in for the mouth. The real block has the scoop, the vibrato and the four cats."}}}

## A first cat

```ample
composition "Miauw" { ample 2  tempo 104  master-seed 1 }

midi-clip melody at 1 for 1 {
  notes 1:0:1:72:100 1:1:1:69:100 1:2:2:72:100
}

miauw cat {
  voice Milo
  decay 0.3
  meow 0.8
  from melody.notes -> notes
}

master output {
  tail off
  from cat.audio -> audio
}
```

## Its settings

All levels are numbers from 0 to 1 unless the table says otherwise, and each one can be a curve over the song.

| Setting | Default | What it changes |
|---|---|---|
| voice | Molly | Which cat sings: Molly, Milo, Luna or Bruno (or 0 to 3) |
| say | nothing | A name the cat says instead of meowing |
| attack | 0.06 | How fast the sound comes up, in seconds (0.001 to 1) |
| decay | 0.9 | How long one meow lasts, in seconds (0.05 to 5) |
| meow | 0.7 | How strongly the mouth moves: low is a hum, high a full "miaaou" |
| resonance | 0.65 | How sharp the vowels are |
| bend | 0.4 | How much the pitch scoops at the start of a note |
| vibrato | 0.3 | How deep the vibrato is |
| vibratoDelay | 0.35 | When the vibrato comes in, in seconds (0 to 2) |
| speed | 2 | How fast the vibrato is, in step with the tempo: 0 fast to 4 slow |
| chorus | 0.35 | Makes the cat wider, as if a few cats sing together |
| noise | 0.04 | A hoarse voice |
| poly | on | On: several notes at once (chords). Off: one voice that glides |
| glide | 0.08 | How long the single voice slides between notes (only with `poly off`) |
| gain | 0.7 | The level of the cat, 0 to 1 (not in dB) |

{{try A lonely cat}}
Set `poly off`, `glide 0.4` and `decay 2`, and play a slow melody with notes that touch. The cat now slides from note to note like one long, sad song.
{{/try}}

{{try A cat choir}}
Make four `miauw` blocks with the four voices, give each its own line of a chord, and mix them in a `mixer`. Raise `chorus` on one of them for a crowd.
{{/try}}

{{deeper Why it sounds like a cat}}
A cat's meow is a formant sweep, like a vowel in speech (see the Delay Llama page): the mouth goes from nearly closed to wide open and back, so the strong frequency bands move from "i" over "a" to "ou" in a fraction of a second. `meow` sets how far that sweep goes, `resonance` how sharp the bands are. The scoop of the pitch (`bend`) and a vibrato that comes in late (`vibratoDelay`) make it sound alive rather than like a synth.
{{/deeper}}

{{ample Play notes into a `miauw` (or `meow`) block and pick a cat with `voice`. | miauw, delay-llama, /learn/music/expert/delay-llama=Singing voices and the Delay Llama}}
