# 12 - Note pipelines and note bake

Status: built (2026-10-28; added in spec 0.5): the pipelines, `for auto`, the bake stage and the live diagnostics are implemented in C# and in the browser. Nothing in this page changes the meaning of a file that parses today: a plain `notes` literal stays a literal.
The page is the contract for two evaluators (JavaScript in the browser, C# on the server) that must agree byte for byte; the shared test corpus is `spec-tests/note-pipelines/`, the operator catalog is `spec/note-ops.json`.

## 1. Idea

Note data is a value. A `midi-clip` can say where its notes come from with a pipeline instead of a literal:

```
midi-clip melody at 1 for auto {
  notes take.notes
    |> bars(1..=8)
    |> transpose(-12)
    |> bake lowered {
      input-hash "..."  notes-hash "..."  span 8bars
      notes 1:0:1:48:100 1:1:1:50:100
    }
    |> humanize(timing=20ms, seed=7)
}
```

The graph keeps its blocks (`transpose`, `quantize`, `midi-humanize`...) for live instrument chains. A pipeline step and the block of the same name do the same job with code of their own, and not every detail is equal:
- `transpose` gives the same pitches.
- `quantize(0.25beat)` moves a note that lies exactly between two steps to the even one, and a note near the end of a bar into the next bar; the block moves the first one later and keeps the
  second one just before the bar line.
- `humanize` has a seed per note and moves a note over a bar line; `midi-humanize` draws one row of numbers for the whole take and stays in the bar.

## 2. The `Notes` value

- Events: `at` (micro-beats from the origin of the value, may be negative inside a pipeline), `len`, `pitch` 0..127, `vel` 1..127 and the per-note extensions of the compact format (`;pan= ;bend= ...`), which every operator carries along untouched.
- **Span**: the length of the value, needed by `concat`, loops and window selection. Span is explicit when the source knows it (a bake records it, a window has the length of the window, a clip has its `for`); otherwise it is the end of the last note rounded up to a whole bar (minimum one bar).
- A value is never shorter than its notes: after `shift`, `merge` and `replace` the span grows (in whole bars) to cover the furthest note end.
- Output order is canonical: by `at`, then `pitch`, then the order of arrival (stable).
- Resolving to text: bars are 1-based, a note that crosses a bar line is written as consecutive pieces of the same pitch that share a `;tie=N` id (N from 1,000,000 up, unless the note has its own), so they play as one note instead of being struck again (the existing roll convention, see `splitAtBars`); beats are decimals with up to six places, trailing zeros removed. Notes that start before the origin are dropped with a warning (`before-origin`).

## 3. Time model

- One exact unit: the micro-beat (`1 beat = 1_000_000`; `1 bar` is 4 beats in 4/4 and the beats of the song's `meter` otherwise). No floating point anywhere: literals are exact decimals (BigInt rationals).
- From ample 4 this holds for every expression, also inside a helper. In ample 3 and older a helper, a constant, a sum or `Note()` counted bars of 4 beats in every meter: for lengths, steps, note
  literals, bakes and spans. Such a song keeps that; a clip of ample 4 does with `helper-bars ample-legacy-v0.3.2`, which migrating writes outside 4/4.
- Units on quantities: `bar`/`bars`, `beat`/`beats`, `s`, `ms`, `ticks` (ticks follow the clip's `ppq`). A unitless number is only legal where the operator says so (`transpose(+12)` semitones, bar coordinates inside `bars(...)`).
- **Coordinates and lengths.** Inside `bars(a..b)` / `beats(a..b)` the numbers are *coordinates*, 1-based like bar numbers (`1` is the start of the first bar, `1.5` the middle of it). Inside `time(a..b)` they are seconds from the origin (0-based). `shift`, `stretch` and other operators take *lengths* with a unit (`shift(+250ms)`).
- **Ranges are half-open**: `bars(1..5)` is four bars. `bars(1..=4)` is the inclusive spelling for whole bars (`..=` requires an integer end). A fractional position is legal but gives the warning `fractional-bar` (non-fatal, no automatic fix); `..=` with a fraction is read as `..` plus the same warning.
- Seconds and milliseconds convert with the song tempo: `micro-beats = round_half_even(seconds * tempo / 60 * 1_000_000)`, computed as one exact rational. The tempo is part of the hash of every stage that uses seconds. Placement (`at`, `for`) stays whole bars (see AMP1104); sub-bar offsets belong in the pipeline.

## 4. Operators (catalog: `spec/note-ops.json`)

| Kind | Operators | Meaning |
| --- | --- | --- |
| source | `block.port`, literal entries, `editable { ... }` | `take.notes` reads the `notes` output of a block (same spelling as `from take.notes -> notes`); a name that needs quotes has them here too: `"my take".notes`. A midi-clip written with `melody "..."` or `chords ...` (and no `notes`) is a source too: the pipeline reads exactly the notes the clip plays (bars of the clip from 1; the clip's `bars`, else the length of its first part, limits a melody and repeats chords; without either a melody runs to its end and chords play their list once) |
| select | `bars`, `beats`, `time`, `mask` (range arguments of `remove`, `cut`, `replace` and `mask` are written like the select steps: `bars(1..2)`, `beats(..)`, `time(..)`) | `bars/beats/time(range)` keep the notes that **start** inside the window, shorten those that run past its end, and move the window start to the origin; the span becomes the window length. `mask(range)` does the same but keeps positions and the span |
| delete/insert | `remove(range)`, `cut(range)`, `replace(range, notes)` | `remove` deletes the notes starting in the range and leaves a gap; `cut` also closes the gap (later notes move earlier, span shrinks); `replace` removes the range and puts the given notes there (rebased to the start of the range) |
| transform | `transpose(st)`, `shift(length)` | `transpose` clamps pitch to 0..127 and semitones to +-48, exactly like the block; `shift` moves every note (negative allowed; notes moved before the start are dropped with a warning). `shift(2beats, of=clip)` sounds the same and says that the shift is the place of a clip: the Playlist writes it for a clip that does not begin on a bar line, and reads it back |
| combine | `concat(notes)`, `merge(notes)` | `concat` puts the argument after the span of the value; `merge` layers both (span = the longer one) |
| freeze | `bake name { ... }` | see section 6 |

More operators (all in the catalog, all deterministic, all in both evaluators):

| Kind | Operators | Meaning |
| --- | --- | --- |
| transform | `reverse()`, `stretch(f)`, `legato()`, `quantize(grid)` | mirror inside the span; multiply starts, lengths and span by a factor between 1/64 and 64; every note lasts until the next start; snap starts to a grid (ties to even) |
| seeded | `humanize(timing=20ms, velocity=4, seed=7)` | small changes from a splitmix64 generator seeded by `seed` (required; the notes are taken in canonical order); the same notes in JavaScript and C#; `ties=join|restrike` as for `strum` |
| generate | `repeat(n)`, `arp(rate)`, `euclid(hits, steps, pitch=, step=, velocity=, rotate=)` | copies one after the other (n at most 1024); spread chords over their length; a Euclidean rhythm as a source (steps at most 256) |
| transform | `ratchet(n, where=, velocity=)` | split each picked note into `n` (at most 32) even repeats that fill its length; `where="x."` is a pattern of `x` (ratchet) and `.` (leave) cycling over the notes in time order, default every note; `velocity=-10` changes the velocity per repeat (clamped to 1..127); a tie is dropped so every repeat is struck. Example: `hats.notes |> ratchet(3, where="..x", velocity=-8)` |
| transform | `swing(amount, grid=1/16)` | swing on any notes: a note belongs to the grid point it is nearest to, when it is within a quarter of a step of it (a humanized or played note counts), and a note of an odd step (counted from 0) comes later by `amount`, a part of a step from 0 to 60% (rounded down to a micro-beat, computed exactly, so `1/12` works as well as `1/16`); notes on even steps and notes further from every grid point stay. `grid` is a note value (`1/16`, `1/8`) or a length (`0.25beat`). The same rule as the `swing` of a `drums` block (`Swing.Offset`, `web/lib/swing.mjs`). Example: `bass.notes |> swing(30%, 1/16)` |
| transform | `inversion(times)` | per chord (the notes with one `;chord=N` mark, or that start together): the lowest tone goes up an octave, `times` times (-12..12); a negative number takes the highest tone down. Example: `chords("C F G") |> inversion(1)` |
| transform | `drop(place, also=)` | per chord: the tone at `place` from the top (2..8) goes down an octave: `drop(2)` is drop-2, `drop(2, 4)` drops two tones; a chord with fewer tones stays |
| transform | `voicing(close|open)` | per chord: `close` moves every tone by octaves into the octave above the lowest tone, `open` raises the second, fourth, ... tone from the bottom an octave |
| transform | `scale(root, mode, snap=nearest|up|down)` | after a note source: put every note on a tone of the scale (`nearest` takes the closest tone and a tie goes down, `up` and `down` the next tone that way); a note pushed past 0 or 127 moves an octave back. The modes are one table (major, minor, harmonic-minor, melodic-minor, dorian, phrygian, lydian, mixolydian, locrian, pentatonic-major, pentatonic-minor, blues, whole-tone, both diminished scales, chromatic). Example: `melody.notes |> scale(D, dorian, snap=down)`. `collide=keep|drop|next` (also on `snap`) says what happens when two notes of a chord land on one pitch: `keep` as it is (the default), `drop` keeps the loudest, `next` moves the later one to the next free tone up. At the start of a pipeline `scale(...)` is a run up the scale |
| generate | `echo(time, count, decay=60%, transpose=0)` | a MIDI delay: every note is followed by `count` (at most 64) repeats, one every `time` (a length such as `0.75beat` or `300ms`); each repeat is softer by `decay` (the part of the velocity that is kept, rounded half up, never below 1) and `transpose` semitones higher per repeat (rising or falling echoes); a repeat lasts at most one `time`; the span grows to hold them. With the unit `step` (`transpose=1step, key=D, mode=dorian`) the repeats move in tones of that scale instead of semitones (the note first goes to the nearest tone). Example: `lead.notes |> echo(0.75beat, 3, decay=50%)` |
| transform | `strum(spread, direction=down|up|alternate, seed=, ties=join|restrike)` | spread the notes of every chord over `spread` (a length such as `0.25beat` or `60ms`, at most 4 beats): the first note is on time, the last is `spread` late, the others evenly between; a delayed note keeps its end. `down` starts with the lowest note, `up` with the highest, `alternate` swaps at every chord; a seed makes the timing loose (up to a quarter of the gap), no seed is exact. Example: `chords.notes |> strum(60ms, direction=alternate, seed=stable("pick"))`. A piece of a note tied over a bar line (`;tie=`): `ties=join` (the default from `ample 2`) leaves it with its note, so the note is held; `ties=restrike` (the default of `ample 1`) moves it like any other note |
| transform | `unique()` | notes with the same start, pitch and length become one note: the loudest stays with its own marks (the first when equally loud). Useful after `merge`, `echo` or `scale` (two chord tones landing on one pitch). Example: `chords.notes |> scale(C, major) |> unique()` |
| select | `where(pitch=lo..hi, velocity=lo..hi)` | keep notes whose pitch/velocity is in the range (half-open, `..=` includes the end) |
| seeded | `chance(p, seed=, per=note|step|chord)` | keep each note with the chance `p` (0..1 or a percent), drop the rest; `per=step` decides once per sixteenth step, `per=chord` once per group of notes that start together; `p=1` keeps all, `p=0` none; a seed is required. Example: `hats.notes |> chance(80%, seed=stable("hats"))`. `thin(p)` is the opposite (p is the chance to drop) and also has `per=bar` |

Notes keep their length when `shift`, `humanize` or `merge` move them, so a note can run past the end of the value (the span grows to cover it); `legato()` leaves the last note as it is. Cut the result with `bars(1..=n)` (or `mask`) when a pipeline must end on a bar line. Arguments may be positional or named (`name=value`). A `midi` block (a project MIDI file) is a valid source: `song.notes` reads all its notes (or the chosen track). Every operator declares: parameter types and units, whether it needs a seed, a version (part of every hash), and a cost class. Not yet: `chords`.

### 4b. The order of the note tools

The order of steps changes the music. The cases of `spec-tests/note-pipelines/note-tools-more.json` named "combo ..." pin the intended orders, in both evaluators:

- **Trap hats**: `ratchet` first, `chance` after it, so single repeats of a roll can drop out. The other way round drops whole hits before they roll.
- **A played pad**: `chance(per=chord)` and `strum` work in either order: the notes of a chord carry a chord mark (section 4d), so a chord that was already spread by `strum`, `humanize` or `swing` is still one chord.
- **A rising echo that stays in key**: `echo(transpose=1step, key=, mode=)`, or `echo` and then `scale`.
- **A cluster put in a scale**: `scale` and then `unique`, or `scale(collide=next)` to keep every tone.
- **An echo of an echo**: the two echoes put notes on the same start; `unique` makes them one.

### 4c. Which step made a note

The evaluators also say which step made or last moved each written note, next to the notes and the seeds (it is not written into the notes text, so takes do not change). C#: `PipeResult.NoteSteps`; JavaScript: `noteSteps` of the result of `evaluate`. It is a list of texts with one entry for every note entry of the notes text, in the same order (a note over a bar line is two entries with the same text); an empty text means that none of the steps below touched the note. `PipeNote.Step` (C#) and `step` (JavaScript) carry it from step to step in memory.

| Text | Set by | Meaning |
| --- | --- | --- |
| `echo#2` | `echo` | the second repeat |
| `ratchet 3/8` | `ratchet` | piece 3 of 8 |
| `strum +115000µb` | `strum` | started that many micro-beats late (the first note of a strum has none) |
| `chance kept` | `chance` | survived the draw |
| `scale -1` / `snap +2` | `scale`, `snap` | moved that many semitones (notes already on the scale have none) |

The last step that says something wins; steps that only move notes (`shift`, `transpose`, `humanize`) keep what the note had.

### 4d. The chord mark and the marks of a note

A note can carry marks: `;key=value` pairs after its entry (`;pan=5`, `;tie=1000000`, `;chord=3`). The one table of the marks the language knows (`NoteMarks.Known` in C#, `NOTE_MARKS` in JavaScript) says in which order they are written (pan, fine, rel, cut, slide, port, bend, chord, tie; a mark that is not in the table comes after them, in the order it stood) and what a copy of the note does with each: keep it, drop it (a tie: every copy is struck) or give it a new number (a chord). **A mark the table does not know is kept by every step**, also by a copy: a later feature can add `;x=3` and nothing has to learn it first.

`;chord=N` says which notes are one chord. The rules, the same in both evaluators (the cases are in `spec-tests/note-pipelines/note-tools-marks.json`):

- **Who sets it.** `chords(...)` (chord n gets `n`), and the entry rule: when notes enter a pipeline (the source of a `|>` chain), notes without a mark that start together (two or more) become a chord. The groups are numbered in the order of their start, after the highest number that is there already. A note that starts alone gets no mark. A reference without a step (`take.notes`) is not a pipeline and is not changed.
- **Steps that move or change notes keep it**: `strum`, `humanize`, `swing`, `shift`, `transpose`, `scale`, `snap`, `quantize`, `legato`, `stretch`, `unique`, `chance`, `where`, `set`, windows (`bars`, `beats`, `time`) and the rest.
- **`echo` and `ratchet`** give every repeat (piece) of a chord a chord of its own: the copies of all chords come after the highest number there was, copy by copy, each copy in the order of the chords (copy k of chord c is `max + (k-1)*count + rank(c)`, rank from 1). **`repeat`** gives every lap its own chords, **`merge`**, **`concat`** and **`replace`** move the chords of the notes they bring in above the chords there are, so two sources never share a number. **`arp`** plays a chord as a run: its notes have no chord mark afterwards.
- **Steps that work on chords** (`strum`, `arp`, `chance(per=chord)`, `collide` of `scale`/`snap`) use the mark when a note has one and the start when it has none (so a note list from a plain reference or an old file works as before). They give the same random draws as before for a chord that starts where it started.
- A song whose notes enter a pipeline with chords gets `;chord=N` in the resolved text of its notes once; the sound is the same (the engine ignores the mark). The piano roll, the MIDI import and export and the editors that rewrite notes text must keep the marks they do not know.

The chord steps `inversion`, `drop` and `voicing` change only pitches: every mark stays, a chord of one note stays, a tied piece takes the move of the first note of its tie (so a held tone does not jump at a bar line), and a tone that would leave 0..127 stays where it was (cases: `spec-tests/note-pipelines/chord-voicings.json`).

## 5. Where each kind of error is found

| Time | Examples |
| --- | --- |
| Live, static (no evaluation) | syntax, unknown operator (with "did you mean"), arity, argument and unit types, reversed constant range, fractional bar, unknown reference, reference to a non-notes port, reference cycle, invalid literal note, missing seed, stale or dirty bake (hash compare), static upper bound of the event count against the project cap, `for auto` without a known span |
| Bake time | real note count, empty result, span, fuel and wall-clock use, memory, cap hit, source take missing, notes before the origin, cancellation |
| Build time | rendering, instruments, pinned files, downstream rebuilds |

Symbolic ids used by the corpus until codes are allocated: `unknown-operator`, `unknown-reference`, `reference-cycle`, `range-reversed`, `fractional-bar` (warning), `missing-unit`, `wrong-unit`, `bad-argument`, `before-origin` (warning), `stale-bake`, `dirty-bake`, `cap-events`, `evaluators-disagree`. Codes come from the free ranges (AMP11xx syntax, AMP20xx semantic, AMP57xx runtime) when the parser lands; every static code needs an invalid case in `spec-tests/invalid`.

## 6. Bake

`|> bake name { ... }` stores the output of everything before it in the pipeline.

```
|> bake lowered {
     strict                      # optional: a manual change is an error instead of a warning
     input-hash "sha256:..."     # recipe hash up to this stage
     notes-hash "sha256:..."     # signature of the stored notes
     span 8bars
     notes 1:0:1:48:100 ...      # or:  file "bakes/melody-lowered.notes"   (any file you choose)
   }
```

- **Recipe (Merkle) hash.** `input-hash` = hash of the normalized expression up to this stage + operator versions + tempo (when seconds are used) + seeds + the hashes of what it reads: a baked block or stage contributes its stored `notes-hash`, an unbaked formula its own recipe hash, a MIDI file its file hash. Staleness therefore needs no evaluation and is visible while typing.
- **Signature.** `notes-hash` signs the stored data (inline or in the file). A manual change makes the stage `dirty`: warning, or error with `strict`. Fixes: Accept (re-sign; the stage becomes `editable` or is detached into a literal) or Re-bake (revert).
- **States:** fresh, stale (recipe changed), dirty (data changed), editable (owned by hand), detached (bake removed, notes kept as a literal).
- **Build policy:** a bake is authoritative: downstream uses the stored notes (reproducible); a stale bake warns and offers Re-bake, Detach, Use live formula. Unbaked pipelines are evaluated by the build (pure, capped) and their resolved-notes hash goes into the plan id.
- **Edits live only in literals** (`editable { notes ... }` or a detached bake), never as a patch over derived output.
- Naming: the block header flag `bake` (freeze a take) and the plan intent `bake` keep their meaning; this feature is called *note bake*.

## 6b. Randomness

Seeds, forks, streams and every seeded operator share one model, described in `13-randomness.md`. The recipe hash of a pipeline contains the master-seed when it uses `stable(...)`.

## 7. Limits

Three numbers guard a pipeline: the limit of the **server** (2,000,000 notes, fixed), the limit of the **project** (default 200,000 when building and 100,000 in the editor; raise it on purpose with `settings { notes.maxEvents 500000 }`, never past the server's limit) and a **time budget** of 30 seconds. A static upper bound (a repeat multiplies, a concat adds) warns before anything runs (AMP2037); `repeat`, `arp` and every step check the real size before they build it (AMP5701).

Server hard cap (configuration only) > project setting (lower default, raisable up to the hard cap on purpose) > file or section directive (may use what the project allows). Counters: events, fuel steps, wall clock, memory. Every loop has a bound: a constant for `repeat` and `for`, and the `max` or the while-default for `while` (doc 14), so an endless loop cannot be written. A bake is evaluated into a temporary result, validated, then committed in one journaled write; cancel or failure leaves the source untouched.

## 8. Two evaluators

The JavaScript evaluator (`web/lib/note-pipeline.mjs`) serves the live editor, Jam and the preview. The C# evaluator is authoritative: it runs on save, on "Verify", before a bake commit and in the build. Both run the same corpus; a disagreement is the diagnostic `evaluators-disagree` with both hashes and never silently picks one. Builds never depend on the JavaScript result.

## 9. Compatibility

- A `notes` value that starts with a digit entry (`1:0:...`) or `{` is the literal it always was; a value that starts with an identifier or `(` is an expression. Existing songs, demos and plan ids do not change, and the midi-clip renderer keeps its version: the build resolves an expression to the same notes JSON the literal path produces.
- New syntax is additive in a minor spec version; older tools see an unknown parameter value, never a changed meaning.
