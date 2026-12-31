# Language changelog

## Unreleased

### Added
- **A note of a `midi-clip` may run over the bar line, from ample 4.** `1:3:2:60:100` is one note of two beats from beat 3 of bar 1, in the compact notes and in the notes one to a line. It
  sounds as its tied pieces do. A song of ample 1 to 3 keeps the error, and its hint names ample 4 and gives the tied form.

### Changed
- A new `delay`, `distortion`, `reverb`, `sequencer`, `plugin-effect` or `plugin-instrument` no longer starts with `curves follow`, `meter song` or `vst3-host fixed`, and a new `master`
  no longer with `true-peak off`. The block plays the reading of its song's version: in `ample 4` the same as with the line, in an older song the older one, as every other
  option of ample 4 did already. No existing song changes. A template marks such an option with `unwritten: true`.
- A lane of the pattern of a `drum-voice` may play a voice of the kit the block starts from (`kit 909`, `kit synth:base`), also when the block has no `voice` section of that
  name. It gave `AMP2109`. A song that could be read before does not change.
- A `compressor` with `mode nectar`, `reduction db` or a knee plays live in the Studio, with the sound of the build. It played its take, so a song with one on its master was
  silent until that take was built. The live chain of the web page still plays its take.
- In the Studio these play live too, with the sound of the build: a curve on a band of `peq` or `eq`, a curve on `left_gain` or `right_gain` of `volume`, and a `shift` of up to 0.1 s
  earlier. A `volume` with a moving fader follows it live in a song with float takes; it played at its gain alone.
- A `mixer` or `bus` written from bar 1 to the end of the song (`mixer x at 1 for 104`) plays live in the Studio, as one without a place does. It played its take.
- The version of the language definition is `4.0` (it was `1.1`): its first number is now the `ample N` of the songs. No song changes. An `.ampletx` package made before this gives the notice that its language data has another version.

### Fixed
- A value that begins with a control steers its parameter: `cutoff sweep.level * 3000` is what `cutoff 3000 * sweep.level` was. It was refused with
  `AMP2024` (no property "level"). A formula that reads a property of a block keeps its meaning. No song that built sounds differently.
- New warning `AMP2121` at a `let` whose name is a word of the note language (`major`, `up`, `A`, `C4`): a step that reads the word reads the constant.
  It stays a warning in a strict song.
- A formula reads the name of a block in quotes, as a cable does: `notes "my riff".notes |> transpose(12)`, `cutoff 600 Hz + 3000 * "my curve".level`. It was an error, so a
  component could not read a clip whose name needs quotes, and a rename to such a name broke the formulas that read the block.
- A block that is renamed to a name with an accent or a mark such as `&` keeps that name; `mélodie` became `mu00E9lodie`.
- Inside a text a backslash takes the next character along, always (`text "He said \"hello"`), and now every reader of a song reads it so: sections,
  comments, the formatter, the hovers, the file names of a package and the hints of the web. They used to end the text at every quote. In a section,
  the closing brace after such a text was read as a part of it and the next line as an option of the section; a comment after it was kept as text.
  What changes for a line that was read the old way: `text "5\" disk" # note` loses its comment from the value (a speech block said the comment
  too), and in a section a path that ends in one backslash (`file "C:\kits\"`) is a text that is not closed, as it already was in a block. Write
  `\\` for a backslash, or `/`. A line of the note language (a `helper` or `let`, the notes of a midi-clip) has no escape and reads as before. No
  song of the repository reads differently.
  **From ample 4.** A song or a component file that says `ample 1` to `ample 3` keeps the reading it had in the readers that decide what the
  build gets: it sounds as it did. The rule holds where the version is known to be ample 4 (the parse, a component file, an audio graph, a
  reader of the whole song); a reader of one line outside those reads as before, for every song, until it is told the version. `ample migrate`
  to 4 (and the migration of the Studio) writes a block comment that the old reading took out of such a text as the spaces it read, and refuses a
  song with another text whose reading would move: it names the block and both readings, and leaves the song as it is. A component file
  is migrated by the same rule, and one that says `ample 4` is read by the new rule everywhere.
- A word of a choice (`scale(E, major, snap=down)`) gave the warning `AMP2082` inside a helper.
- A block on one line that cannot be read (see Added) is still `AMP1100`; the message now says what is wrong, and its fix writes the block over several lines.
- Migrating gives the same song from `ample migrate`, the dialog and the quick fix of the editor. The quick fix refused a song with a `variants` block, a caught `fail` or an imported component, and left old port names.
- Migrating writes the old words into the process of a component that the song itself declares, so its blocks keep their sound. It used to write them in blocks of the song and in component files only.
  An eq, filter, bitcrusher, deesser, width, duck, stretch or pitch in a process takes the word `takes="ample-legacy-v0.3.0"`, so a component file with one can be migrated too.
- Migrating keeps a comment after the composition line; such a song was refused.
- Migrating refuses a song that would get an error it did not have, also when the song has the same error elsewhere, and a `from` line that reads a `variants` block which nothing feeds.
- Migrating refuses to rename a block named `default` that draws from its name (drums without a `seed`, `midi-humanize`): under another name it sounds different. Rename it yourself first.
- More than 1,000 constants that read each other in a row (`let a = b`, `let b = c` and so on) always give `AMP5712`. Before, the same song passed or failed as the evaluator happened to be optimized.
- A lone `|` in the `melody` of a midi-clip is a bar line that takes no time from `ample 4` (it used to shift everything after it by one beat). `AMP1159` warns when it is not on a bar line of the clip and names the bar. Any other word that is not a note, a rest or a dynamics marker (`c` without an octave) is the error `AMP1158`. Ample 3 and older keep the sound, a rest of one beat, and get the warning `AMP1160`; migrating writes `r` for the `|`. The build, `ample check` and the melody editor read a word with one function (`ClipShorthand.WordKind`).
- A `|> bake` stage writes its notes as bars of the song's meter (3 beats in 3/4) from `ample 4`. Ample 3 and older keep 4/4 bars.

### Added
- `offset -2bars` on a `midi-clip`: the first two bars of its notes are hidden and stay in the text, and the clip begins with the third, as when the start of a pattern clip is
  drawn in. A note that begins in a hidden bar is not heard, also when it sounds on. Whole bars only; anything else is `AMP2269`. An older AMPLE does not know the word.
  A curve of the clip (`bend`, `volume`) begins as many bars later too, and `AMP2264` counts the hidden bars in.
- A block may stand on one line, in every version: `midi-clip a at 1 for 4 { notes "1:0:1:60:100" }`. Between two settings stands a `;` or two spaces. A body with a text of its
  own (`sequence`, `source`, `pattern { }`, `notes { }`, `scratch`) and a comment between the braces stay an error, and so does a line where it is not clear if a word starts a new
  setting. No song that could be read before changes ([03](03-syntax.md#a-block-on-one-line)). An older AMPLE refuses the form with `AMP1100`.
- `delay`: `sync` takes the dotted notes `1/2d`, `1/4d`, `1/8d` and `1/16d`, also with `step`. An older AMPLE refuses them with `AMP2104`; `ample 1` reads them as `off`, as before.
- `import-audio` and `ambience`: `file-read`. From `ample 4` a stereo file stays stereo at every sample rate and in every format, and a file at another rate is resampled cleanly. Older songs keep their
  sound, and migrating writes `file-read ample-legacy-v0.3.2` into each such block, or nothing for one that takes the new sound. A WAV with an extensible header is now read at
  another rate and in a loop too; before that was an error.
- `master`: `true-peak on` makes the ceiling of `limiter` hold the peaks between the samples too, as a true-peak meter reads them. In every version, `off` unless written. An older
  AMPLE does not know the parameter and refuses it.
- `limiter`: `true-peak-filter`. From `ample 4` the peaks between the samples (`detector { true-peak on }`) are found with a filter that is twice as long. Older songs keep their
  sound, and migrating writes `true-peak-filter ample-legacy-v0.3.2` into a limiter with `true-peak on`, or nothing for one that takes the new sound.
- `synth`, `sampler`, `macro`, `modal`, `physical`, `drum-voice`, `delay-llama`, `mda-dx10`, `mda-epiano`, `mda-piano`, `plugin-instrument` and `sequencer`: `gap-notes`. From `ample 4`
  no note begins in a bar between two clips of the block in which it has no clip. Older songs keep their sound, and migrating writes `gap-notes ample-legacy-v0.3.2` into a block with
  such a gap that gets notes, or nothing for one that takes the new sound. `bass`, `gm`, `midi-render` and `piano` have it for a glide (`port`) behind such a gap,
  and a `guitar` for its last strum before a gap of its own or of the clip that gives its chords, which stops at the bar line.
  `midi-clip`, `transpose`, `chord`, `quantize`, `midi-humanize`, `arpeggiator`, `strum`, `marbles` and `fire` give no notes in a gap of their own ([05](05-blocks-and-templates.md)).
- `send`: `input-place`. From `ample 4` a send without a placement plays every sound at its own bar, also when it begins later than bar 1. Older songs keep their sound, and
  migrating writes `input-place ample-legacy-v0.3.2` into a send that gets such a sound, or nothing for one that takes the new sound.
- `crossfade`: `input-place`. From `ample 4` a crossfade without a placement begins with the earlier of `a` and `b`, plays each at its own bar and lasts until both end; `start` counts from
  its first bar. With a placement it reads a sound that comes through a mixer or a bus at its own bars too. Older songs keep their sound, and migrating writes
  `input-place ample-legacy-v0.3.2` where that is heard.
- `vocoder`: `input-place`. From `ample 4` a vocoder without a placement begins with its `carrier` and lasts as long, and hears its `modulator` at the same bars of the song. With a
  placement it reads a sound that comes through a mixer or a bus at its own bars too. Older songs keep their sound, and migrating writes `input-place ample-legacy-v0.3.2` where that is heard.
- `compressor`, `gate`, `limiter`, `plugin-effect`, `talkbox`, `synth`, `modal` and `macro`: `input-place`. From `ample 4` a key, a modulator or a sound input is read at the bars of the
  song where it lies, also when the block begins at another bar, is behind a mixer, or gets it through a bus. Older songs keep their sound, and migrating writes
  `input-place ample-legacy-v0.3.2` into a block where that is heard.
- `drum-voice`: `gain` in a `voice` section, in dB, on top of the level the voice has; `level` keeps replacing that of the preset. An older AMPLE refuses it with `AMP1125`.
- `drum-voice` and `drums`: `voice-peaks`. From `ample 4` a synthesized voice louder than full scale keeps its peaks up to the output of the block, so more level is louder and not
  more distorted. Older songs keep their sound: migrating writes `voice-peaks ample-legacy-v0.3.2` into such a block.
- `kit 909 balanced`: the 909 at levels that make a beat without a mixer. An older AMPLE warns with `AMP1149` and plays its own default 909.
- From `ample 4` `kit 909` without a name is `909 balanced` (`ample 2` and `3`: `modern`, `ample 1`: `classic`). Older songs keep their sound: migrating writes `909 modern` in `kit`,
  `fallback`, `map` and the `source` of a `voice`. A song that already says `ample 4` and has a plain `kit 909` sounds different; `kit 909 modern` gives the sound it had.
- `source` in a `voice` section takes one voice of a kit with a name: `source 909 modern.kick`.
- `synth`: `pulse-offset`. From `ample 4` a pulse that is not 50 % wide lies around zero, so its notes have no low thump at the start and the end. Older songs keep their sound, and
  migrating writes `pulse-offset ample-legacy-v0.3.2` into such a synth, or nothing for one that takes the new sound.
- View block: `track 2 "Ideas"` names a free track of the Playlist, `on 2 bass 5` puts the clip of `bass` at bar 5 on it, and `color beat kick lightcoral` gives a voice of a `drums` block a
  colour. They change no sound. An older AMPLE refuses these lines with `AMP1114`.
- View block: `marker "Drop" at 33` names a bar on the ruler of the Playlist. It changes no sound. An older AMPLE refuses the line with `AMP1114`.
- `drums` and `guitar`: `rest` in a `song` line is a bar without a hit or a strum (`song pattern*4 rest*2 fill`). A block with a pattern of its own that is called rest plays that one, as before. An older AMPLE refuses the word with `AMP5351`.
- `tint`: a colour of your own, in quotes (`tint "#ff8800"`), next to the names. An older AMPLE refuses it with `AMP2022`.
- `mixer` and `bus`: up to 512 inputs (it was 16). `audio17` to `audio512` are inputs, `inputs` takes up to 512, and `gain17` to `gain512` and `pan17` to `pan512` are the level and the place of those inputs. A mixer grows by one input for every sound that is connected to it. `audio513` is an error (`AMP2006`) and `gain513` an unknown parameter (`AMP2003`); `gain17` on a mixer that has fewer inputs gives the warning `AMP2120`, as `gain9` does on a mixer of four. A song with 16 inputs or fewer keeps its text, its sound and its takes; the `send` still has 4 inputs and the `join` 8.
- `ample check` reads more with the readers of the build, so it says these before a build does: an option of a section that cannot be read (`AMP5351`), a drum grid (`AMP5351`), the text or the file of a sequence (`AMP5380`) and
  the points of a `curve` block (`AMP5371`). New warnings: `AMP2293` (bars after bar 8 are not played), `AMP2294` (sections of a module block are left out), `AMP2295` (a parameter does not follow the control it
  reads), `AMP2296` (a melody note stops at its bar line), `AMP2297` (a `fire` block that never fires) and `AMP2298` (a wave that a sequence channel does not have).
- A point of `auto(...)` takes `%` where the parameter is in `%`, the time of an envelope point takes `ms` and `s`, and the vowel of a formant filter may be its letter (`vowel a`). The build stopped on them.
- `AMP1161` (info): all points of a curve lie on or after the bar where the placed block before it starts, so they may be meant as bars of the song. The message names the bar of the song; the fix rewrites the points.
- `AMP2021` also looks at `vowel`, `voice` and `mouth` of a `delay-llama`. The points of a `pitch` curve have their own scale: -100 to 100 with `range`, else -48 to 48 semitones.
- `AMP2299` (warning): a row in a pattern of a sequence for a channel that does not exist (`leed` for `lead`). The row is silent, in the build too.
- `L016` says for `Em:3` that a chord takes no length.
- `AMP2292` (error): a value of `lfo(...)` or `env(...)` with a unit other than dB (`lfo(4, -12 %, 0)`; `%`, `Hz`, `ms`, `st`). The build already refused it (`AMP5371`); `ample check` now says so first, from the same rule (`CurveUnits`). A song of an earlier `ample N` that now fails the check did not build either.
- `AMP2291` (error): a compressor, chorus, gate or limiter without sections in an ample 2 song or later, with a plain value outside its 1.x range (`chorus c { depth 25 }`). The build already refused it (`AMP5351`); `ample check` now says so first.
- `import-audio`: `placements continue | restart` (default `continue`). With `restart` the file begins again at every placement (`at 4 for 4, 10 for 4`), with its `offset` and its `loop`. A song without
  the word keeps its text, its sound and its takes. An older AMPLE refuses the word with `AMP2003`.
- `import-audio`: `tail-bars <bars>` (default 0): the file sounds on after its placement, into the tail of the master, and the song is not longer for it. A Derived package writes it for a baked
  reverb that rings past the last bar. A song without the word keeps its text, its sound and its takes. An older AMPLE refuses the word with `AMP2003`.
- `import-audio` with `placements restart`: two placements may overlap (`at 1 for 4, 4 for 4`). The first flows into the second over the bars they share, with `crossfade_curve`. `L004` stays for three at the same time and for one inside another.
- `midi-clip`, `midi`, `sequencer` and `drums`: `placements continue | restart` (default `continue`), the word the tracker has. With `restart` the notes, the melody, the chords, the file, the song of patterns or the playlist, and the curves of a clip, begin again at every placement
  (`at 1 for 4, 15 for 4`), with their loop, so a change of the pattern is heard at each. A song without it keeps its text, its sound and its takes. An older AMPLE refuses the word with `AMP2003`.
- `shift(length, of=clip)` in a note pipeline and `of clip` on a `shift` block mark a shift as the place of a clip. The sound is that of a plain shift. The Playlist writes it.
- `L015 clip-without-notes`: a clip of an instrument lies where its notes are over.
- `L016 chord-not-built`: a name in the `chords` line of a midi-clip that is not a chord symbol.
- `midi-clip` `chords` and the `chords(...)` helper know more qualities: 5, M, -, +, sus, 7sus4, 9sus4, 69, m69, madd9, add11, M7, min7, mMaj7, 7b5, 7#5, aug7, maj9,
  m9, 7b9, 7#9, maj7#11, 11, m11, 13, maj13, m13.
- `AMP2264` counts the notes of a block with several placements up to the end of the last one, not of the longest.

### Changed
- `midi-clip`: new `chord-symbols full | ample-legacy-v0.3.1` (default `full` in ample 4). A chord symbol builds its whole chord: Cmaj9, Gm11, D7sus4, C13 and Ab5 play
  all their tones. Ample 3 knew the qualities up to 9 and played any other as a triad without a word, and a quality that starts with m as minor (Cmaj9 played C Eb G).
  Migrating to ample 4 writes `chord-symbols ample-legacy-v0.3.1` into a clip whose chords the two readings play differently.
- A length in bars written in a helper (`4bars`, a default of a parameter, a returned duration) is a bar of the song's meter from ample 4: in 6/8 or 3/4 `place(src.notes, 4bars)` lands where `src.notes |> shift(4bars)` does. Ample 3 and older counted such a bar as 4 beats and keep that result (issue #3360).
  The steps in a helper (`bars`, `repeat`, `concat`), notes written or baked there and the span of `Note()` and `emptyNotes()` count the same bars.
  `midi-clip`: new `helper-bars meter | ample-legacy-v0.3.2` (default `meter` in ample 4). Outside 4/4, migrating to ample 4 writes `helper-bars ample-legacy-v0.3.2` into every clip whose notes a
  helper, a constant or a sum works out, unless the author takes the new sound. An `assert` in an ample 3 song counts these bars as its build does.
- `sequencer`: new `meter song | ample-legacy-v0.3.0 | ample-legacy-v0.2.2` (default `song` in ample 4). The notes, bends and formula rows of its channels now count
  in bars of the song's meter: in 3/4 beat 1 comes one quarter after the bar line. Ample 3 squeezed four quarters into every bar of a tone, sample or llama channel,
  so those notes came too early and drifted from the `gm` channels of the same pattern. In 4/4 nothing changes, and drum steps and strums always followed the meter.
  Migrating to ample 4 writes `meter ample-legacy-v0.3.0` (from ample 1 and 2: `ample-legacy-v0.2.2`) into a sequencer without `meter`, only in a song that is not in 4/4.
- From ample 4 the old spellings `builtin` and `kit/tape` of the 0.1.32 drum kit give the warning `AMP1156` (an error under `strict on`), with the fix "Write kit ample-circuit". `ample-legacy-v0.1.32` stays quiet, and ample 1 to 3 songs are not warned. The assistants are told that the old kit exists, is discouraged and is not used in new work.
- A `fail` is not caught from ample 4: a `try` in the process of an audio component no longer handles it, the build fails with `AMP6002`. In ample 3 and older it is still caught, with the new warning `AMP6023` (an error under `strict on`). Migrating to ample 4 writes `require false, ...` for such a `fail`. A `try` in a Notes helper never caught a `fail`. Use `require` for an error that a `catch` handles.
- The current version is `ample 4`; new songs, modules and the starter songs write it. An `ample 3` song plays as before: the build, Pulse, the live chain and the browser carry its blocks to ample 4 in memory with the steps below. "Migrate to ample 4" (`ample migrate <file> --write`) keeps every sound by default; per block the author may take the new sound instead (the migrate dialog, `ample migrate --new-sound [a,b]`).
- `eq`, `bitcrusher`, `filter`, `deesser`, `width` and `duck` (and `stretch` and `pitch` with an automated value) keep a float take for the block type alone in ample 4, also after a 16-bit input. In `ample 3` they keep the take of 0.3.0: float only after a float input, a 16-bit take after a 16-bit one. The new block word `takes ample-legacy-v0.3.0` keeps that rule in ample 4; migrating writes it into every such block without sections and without its own `takes`, unless the author takes the new sound.
- A `bass`, `piano` or `guitar` block (and a sequencer channel with `tuning=exact`) that plays `pack:free/vsco-2-ce/violin-pizzicato` or a copy of it plays it one octave higher in ample 4, at the pitch its files hold (G3 to D6; the files are named g2 to d5, issue #2576). `tuning ample-legacy-v0.3.0` keeps the names as written, as ample 3 reads them; migrating writes it into such a block (and a block that plays a project folder) without `tuning`, unless the author takes the new sound.
- A curve call with whitespace before its bracket (`gain auto (1:-3, 5:-6)`; also `lfo`, `env`, `fadein` and `fadeout`) is read as the call without it from ample 4. Ample 3 gave no error and played the spaced form as no curve (a volume gain stayed at its default); an `ample 3` song keeps its text and so its sound. `curve-calls ample-legacy-v0.3.0` keeps that reading in a block of ample 4; migrating writes it into every block with a spaced call (a sound choice: with the new sound the migration writes the call without the space instead). Only a parameter or section option that can take a curve is read that way (`spec/templates`: a number, an automatable one, a number option of a section, or a text option the template marks `"curve": true`), never a text, a lyric or a file name. `curve-calls` takes exactly the word `ample-legacy-v0.3.0`: another word, a typo or no word is the error `AMP2119` (a quick fix writes the right word when it is a near miss), never a silent reading as the new sound; with the line written twice the last one counts, and a line inside a section is not a line of the block. `ample migrate` and the Studio migration window list, for every sound choice and block, the lines that change when the old sound is kept and when the new one is taken; the line diff of `ample migrate` is a real diff now (an inserted line does not shift the lines after it).
- A VST3 plugin in a `plugin-instrument` or `plugin-effect` is hosted right from ample 4: it is the instrument or the effect it says it is, its sound output is switched on, its two halves are connected and
  a changed knob reaches it. Ample 3 had the numbers for notes and sound the wrong way round; an `ample 3` song keeps that host, its block types and its stored takes. `vst3-host ample-legacy-v0.3.1` keeps
  it in a block of ample 4 and `vst3-host fixed` takes the right one in an older song; migrating writes the legacy word into every such block, unless the author takes the new sound. CLAP and VST2 plugins
  are as before.
- `midi-clip`: new `loop-count exact | ample-legacy-v0.3.1` (default `exact` in ample 4). `loop 2` in a clip whose notes are a pipeline (`notes riff.notes |> transpose(5)`) plays the notes twice.
  A build of ample 3 looped them two times over, so they played four times when the clip was long enough; `loop on`, `loop until` and written notes were right. Migrating to ample 4 writes
  `loop-count ample-legacy-v0.3.1` into such a clip, unless the author takes the new sound; an `ample 3` song plays as before.
- `delay`, `reverb`, `convolution` and `galactic`: new `ring-out on | ample-legacy-v0.3.2` (default `on` in ample 4). Without a placement such a block goes on after the sound that feeds it, in whole bars, until it
  is 60 dB down and at most 20 seconds; ample 3 built it as long as its input and cut the echo off. The end does not change for a block with `at/for`, after a mixer, or when a reader works with the whole
  length of its sound (`join`, `crossfade`, `reverse`, `stretch`, `fade`, a `fadeout`). An `ample 3` song keeps its sound and its takes; migrating writes `ring-out ample-legacy-v0.3.2` where the end can be
  heard, unless the author takes the new sound.
- `import-audio`: new `file-start exact | ample-legacy-v0.3.2` (default `exact` in ample 4). `offset 1 s` waits a second before the sound for every file. Ample 3 counted it the other way for a WAV of 24 bits
  or more at 44.1 kHz without `loop` (it cut the first second off), and began further on in such a file when the first written placement is not the earliest. An `ample 3` song keeps its sound and its takes;
  migrating writes `file-start ample-legacy-v0.3.2` into a block where that can be heard, unless the author takes the new sound. A block with `placements restart` is right in every version.
- New words for readings that change with ample 4. Each is a **sound choice** with a word of its own. The word of the block decides, else the version of the song. An older song keeps its sound and its takes; migrating writes
  `ample-legacy-v0.3.2` into each block where the difference can be heard, or nothing for a block that takes the new sound.
  - `long-time exact` (`delay` with sections): the echo comes at the written `time`. Ample 3 played a time above 486.95 ms at once, without an echo.
  - `open-length content` (`midi-clip`, `drums`, `send`): a block without a placement and without `bars` is as long as what it holds, at least 8 bars: its notes, its `song` line, or the whole song for a send behind a mixer or a
    bus. Ample 3 stopped it after 8 bars; `AMP2293` says so where something is lost.
  - `note-steps exact` (`midi-clip` with a pipeline): `repeat`, `shift` in bars and `bars(a..b)` count the bars of the song, also after a change of the meter, and every pass of `repeat` strikes a tied note again.
  - `long-notes full` (`midi-clip` with a `melody`): a note sounds as long as it says, also over a bar line, at most to the end of the clip. Ample 3 stopped it at the bar line (`AMP2296`).
  - `key-input used` (`gate` and `limiter` without sections): a connected `key` decides, as in a compressor. Ample 3 ignored it.
  - `step-grid beat` (`chop`): every step starts on its own place on the beat. In ample 3 all steps had the length of the first in whole samples, so a long pattern drifted.
  - `width-control follow` (`width` without sections): `width 90 + 70 * k.level` follows its control. Ample 3 played the first number.
  - `bow-loop steady` (`modal`, model `modal`): every note dies out. In ample 3 some pitches with some geometries went on as a tone near 10 kHz.
  - `high-notes held` (`physical`, flute presets `velvet` and `velvet-pure`): held notes above g5 keep their tone.
  - `tone-level headroom` (`sequencer`): the built-in tones are 6 dB softer, so a note at velocity 127 stays below full scale.
  - `last-notes ring` (`master` with its `tail`): an instrument without a placement that plays to the end of the song sounds on with its release. A drum pattern, a sequence, a tracker and a placed block stop at their end.
  - `free-phase song` (`synth` and `sampler` with sections): a free LFO (`retrigger free`), oscillator or operator (`phase-mode free`) runs on the clock of the song, from bar 1, also with later tempos and meters, so a clip that begins in bar 4 meets it a few bars on and a range of the song has the phase of the whole. Ample 3 counted from the first bar of the block, so a clip in bar 4 sounded as one in bar 1.
  - `tied-notes same-pitch` (`midi-clip` and `sequencer`): a piece of a tied note goes on only with a piece of the same tie number, pitch and channel that ends where it starts. In ample 3 the number was enough,
    so where clips that both count their ties from 0 were merged, a `choke` input missed a cut and a plugin missed the `pressure` of a note.
    In a `gm` channel of a sequencer the second of two notes with one tie number was struck again at the bar line.
  - `clap-render offline` (`plugin-instrument` and `plugin-effect` with a CLAP plugin): a build tells the plugin that it renders, so it may take the time for a better sound. Ample 3 told it nothing.
  - `sfz-keys control` (`sampler`, `drums`, `bass`, `piano`, `guitar` and `sequencer` with an `.sfz` file): `note_offset` and `octave_offset` in
    the `<control>` of the file move its keys, and hold until a later `<control>` writes another value, as in sfizz. With `sfz-keys linuxsampler` a
    new `<control>` begins without them, as in LinuxSampler. Ample 3 played the keys as they are written.
- The sections of a block in a module (`osc`, `amp`, `filter`) play when the module file says `ample 4`. An older module file plays without them, and `AMP2294` says which are left out.
- A formula in a module (`notes riff.notes`, `cutoff 600 Hz + 3000 * sweep.level`, `kit synth:snap`) reads the block of the module when the module file says `ample 4`, also an input
  (`in.chords`) and an instance inside it. It read a block of the song with that name without a word, or was an error. An older module file still does, and the new warning `AMP2300`
  names both blocks. The `helper`, `let`, `type` and `error` of a module are its own in the same way, a copy for each instance. A formula of the song may read an output of an instance (`notes intro.tune |> transpose(12)`); that was an error.
  A module of `ample 4` that names a block, a helper or a constant that only the song has gets `AMP2302`, with what to write instead. Two modules with a different `error` of one name: the
  second gets another name and the warning `AMP2301`.
- `strict on` leaves `AMP2294` and `AMP2300`, about an older module file, as warnings, so a strict song with an older module still builds.
- A block cannot get a name with a quote (`"`) in it any more: a formula could not name it.
- The preview in the browser makes a value that begins with a name in quotes itself (`speed "my curve".level * 50 + 75` of a stretch); it asked the server for the block.
- `opl`: the block is 20 dB louder, as loud as the other instruments at the same `gain`. This holds for every version; the block is not in a release yet.
- `midi-clip` and `sequencer`: new `bends joined | ample-legacy-v0.3.1` (default `joined` in ample 4). A bent note over a bar line (tied pieces with the same `;bend=`) is one glide
  over the whole note; ample 3 began the bend again in every piece. An `ample 3` song keeps its sound; migrating writes `bends ample-legacy-v0.3.1` where such a note may be,
  unless the author takes the new sound. The same choice holds the place of a bend outside 4/4: in ample 4 the bend of a note of a `midi-clip` lies on its note in every meter; ample 3 counted
  four quarters in every bar for it (in 3/4 it came too early and was too short).
- A `volume` or `expression` with decimals in a `midi-clip` (`volume -3.5`, `auto(1:-3.5, 2:0)`) counts for a `gm` and a `midi-render` from ample 4, as it did for every other instrument. Ample 3 read
  whole numbers there: it skipped such a number without a message (also `-3.0`), so the clip played at 0 dB, and stopped the build on such a curve (`AMP5371`). An `ample 3` song keeps that reading and
  its takes, and gets the note `AMP1157`. `level-decimals ample-legacy-v0.3.1` keeps it in a clip of ample 4 and `level-decimals exact` takes the right one in an older song. Migrating asks per clip:
  keep the sound (it writes `volume 0`, or the legacy word when another block follows the level) or keep the number.
- `random(...)` and `walk(...)` as the `volume`, `expression` or `pan` of a `midi-clip` move every instrument from ample 4, with the values a `gm` gets. Ample 3 followed them in a `gm` and a `midi-render` only;
  the others played 0 dB, or in the centre. A call that is no curve (`volume wobble(2)`, `cc "74=wobble(2)"`, a malformed `random`) is the error `AMP5506` from ample 4 in every controller of the
  clip; it did nothing before. An `ample 3` song keeps its sound and its takes,
  with the note `AMP1157`. `level-curves ample-legacy-v0.3.1` keeps that reading in a clip of ample 4, `level-curves exact` takes the new one in an older song. Migrating asks per clip: keep the sound
  (`0`, or the legacy word when a `gm` followed the curve) or keep the curve. A call that is no curve is taken
  out with both answers (`0`, `""`, or its entry out of `cc`).
- The `variants` block is gone in ample 4 (`AMP2118`, an error; it built nothing). Migrating to ample 4 deletes it and links what read its pick to what fed it.
- A file without `ample N` (`AMP1118`): the first quick fix is now "Migrate to ample 3 (sound stays)"; "Add ample 3 (sound may change)" is the second. Writing the current version alone changed the sound of a measured song (peak -9.6 to -1.0 dBFS). A component file now has a migration too: the first fix is "Migrate to ample 3 (sound stays)" (`ample migrate <file.amplec>` does the same). It writes what the steps change into the calls of the process (an added `math="ample-legacy-v0.2.2"`, a cut `ratio=40` as `ratio=20`) and the `ample 3` line, and it checks that the file builds to the same graph; it never seals again and never removes the seal block (a changed call makes the seal Invalid). The first fix is "Add ample 1 (sound stays)" only when the migration is refused (a processor called twice in one statement, a call over several lines, or a file that does not build as it stands); the second is always "Add ample 3 (sound may change)".
- 36 block types (effects that compute their own curves, instruments, `import-audio`, `master`): new `math exact | ample-legacy-v0.2.2` (default `exact` in ample 3). `exact` makes the samples with AMPLE's own functions, so a song gives the same bits on Windows, Linux and arm64; `ample-legacy-v0.2.2` keeps the C library of the platform, as ample 1 and 2 played it. Migrating writes `math ample-legacy-v0.2.2` into every such block that says nothing (#2515).
- `drums`: new `feel all | ample-legacy-v0.2.2` (default `all` in ample 3). With the kit `ample-legacy-v0.1.32`, `humanize` now moves the hits of the built-in `beat-A` and `beat-B` too, as it moves a grid; ample 1 and 2 kept those beats on the step (#2601). `swing` follows the same rule, but every hit of the two beats is on an even step, so swing moves none of them. Migrating writes `feel ample-legacy-v0.2.2` into every drums block of that sound that humanizes; the song sounds the same.
- AMP2264 also warns for a curve point beyond a block that has no placement of its own and follows a placed one (an effect after an `import-audio ... at 3 for 1`): such a block is made on the bars of that block and counts from 1 where it starts (#2597). The build is as before; the language page now says so.

### Added
- `bend` of a `midi-clip` takes values with two decimals: `bend auto(1:0, 2:33.33)`, also in `lfo` and `env`. A step of 0.01 percent is 0.02 cents at a
  `bend_range` of 2, 0.12 at 12 and 0.48 at 48; a third decimal is rounded, half away from zero. Before, the build refused a decimal with `AMP5371`, in every
  `ample N`, so no song that built changes and the form holds for every version. Migration: none. A bend of whole numbers is worked out in whole cents as
  before and gives the same samples.
- `sequencer`: `swing 30%` in the block for every channel, and `swing=30` on a channel for that one, 0 to 60 percent as in a `drums` block. Without it nothing changes and stored takes stay.
- `mixer` and `bus`: the level and the pan of one input as parameters of their own, `gain1` to `gain16` and `pan1` to `pan16` (`gain2 auto(1:-4 dB, 9:-12 dB)`). They can follow a curve, with a value at every sample, and go before the
  item of `gains` or `pan`. A song without them gives the same samples and keeps its takes. An older AMPLE refuses them with `AMP2003`. See [05](05-blocks-and-templates.md).
- `send`: the level of one input as a parameter of its own, `level1` to `level4`, with the same rules; it goes before the item of `levels`.
- All of these take a control, by a cable (`from sweep.level -> gain2`) or in an expression.
- New warning `AMP2120`: `gain9`, `pan9` or `level4` names an input that the block does not have.
- Later tempos and meters in ample 4: `tempo 140 at 17`, `tempo 90 at 33 over 4`, `meter 7/8 at 9` on the composition line, or one per line in a `timeline { }` block. Every bar, note, curve, synced effect,
  loop, plugin and export follows them. See "Later tempos and meters" in [03](03-syntax.md). Codes `AMP7130` to `AMP7133` and `AMP5820`. A song without `at` gives the same samples as before.
- `tracker`: a block that plays a module (MOD, S3M, XM, IT, MPTM), an `.ampletracker` text file, or tracker text in the song between the braces of `source { }`. Outputs: the mix, eight lanes, notes and
  values; a `notes` input plays its instruments. See [Tracker](../tracker.md) and [language page 21](21-tracker-text.md). It always reads as ample 4. Codes `AMP7000` to `AMP7135` and `AMP5800` to `AMP5820`.
- `opl`: an instrument of the OPL3 FM chip with twelve presets, `.sbi` and `.s3i` files, or operators written as `op 1 { }` to `op 4 { }`. It always reads as ample 4.
- `synth` and `sampler`: `new-note`, `duplicate`, `duplicate-action` and `fade-out` in the `voice` section, `sustain-loop { }` in a sampler, and `tuning` with a Scala file (also in `opl`). A block that writes one of
  them reads as ample 4; without them nothing changes. `AMP7135` when `mode mono` or `legato` meets `new-note` or `duplicate`.
- The `import-amplet` block builds another song of the project as that song builds alone (its own `ample N`, tempo, meter and seeds) and plays its master or the output a block of it gives (`output pads.audio`). A change in that song gives a new take. Loops (`AMP5403`), more than 4 levels or 32 imports (`AMP5404`), a missing song (`AMP5400`), a song that cannot be built (`AMP5401`) and an output it does not have (`AMP5402`) are errors. See language page 07.
- `import-amplet` with `tempo song` builds the song at this song's tempo.
- `import-amplet` plays two outputs of the song as a stereo pair with `left` and `right`.
- `import-amplet` plays a part of the song: `bars a..b` or `section "Name"` of its view, cut from the whole song with no tail after the cut.
- A baked `import-amplet` block checks its `recipe` against the song it imports, without building it: a changed song gives `AMP5405` (info-like with `override`), a missing one `AMP5400`; the baked take plays in both cases.
- An imported song of an older `ample N` builds as it builds alone and the block says so (`AMP5407`, with the block types a step reads differently). The take keeps the song, its text hash, version, steps, seed, tempo and inner take as provenance.

### Float takes in ample 3

### Breaking
- A song must state its version: a composition line without `ample N` is now the error `AMP1118`, no longer a warning (owner, 2026-12-14). Such a song does not build until it states one. The first quick fix writes the current version; the message says to write `ample 1` for a very old file, so it keeps its sound, and the second quick fix migrates it to the current version. Module and component files must state theirs too, on a line of their own (`ample 3`); the quick fixes are the same (the current version first, `ample 1` second, their reading until now). Every component file of the repository, the starter components and the demos now start with `ample 1`; a new component (Remix) or a module from MIDI writes the current version.

## AMPLE 3 (2026-12-13)
- The current version is `ample 3`; new songs, modules and the starter songs write it. An `ample 2` song plays as before: the build, Pulse,
  the live chain and the browser carry its blocks to ample 3 in memory with the steps below. Where a block reads differently in ample 3, the song
  gets the note `AMP1150` with the quick fix "Migrate to ample 3"; `ample migrate <file> --write` does the same.
- A block with sections reads as ample 2 or later, so the steps from ample 2 on reach it too (the ample 1 steps still do not).
- Migration: `ample migrate` writes the old reading into every block it changes, so the song sounds the same before and after.

### Sounds different from before
- `delay-llama`: new `limit clean | ample-legacy-v0.2.2` (default `clean` in ample 3). `clean` turns the voice down for a moment when a peak would
  pass -0.5 dBFS (at once, held 50 ms, back up over 400 ms), so the waveform keeps its shape. Ample 1 and 2 passed the output through a soft knee from
  -1.9 dBFS (tanh), which bent every loud peak and was heard as distortion on loud and high notes; `limit ample-legacy-v0.2.2` keeps that sound.
  A llama below -1.9 dBFS sounds the same in both. Migrating writes `limit ample-legacy-v0.2.2` into every delay-llama without `limit`, also one that is
  `enabled off` (whether the knee bends a peak is only known by rendering). An ample 2 llama whose peaks the knee bends by more than 1 dB gets the build
  warning `AMP5942`. A llama channel of a sequencer keeps the knee in every version (its sequence file is not migrated) until it says `limit=clean`.
- `distortion`: new `oversample 4x | ample-legacy-v0.2.2` (default `4x` in ample 3). `4x` shapes at four times the rate between two 97-tap
  low-pass filters, so the clipping folds far less back below 20 kHz (about 27 dB less on a sine). The block is 24 samples late; the build, the live
  chain and the browser preview compensate for that. Ample 1 and 2 shaped four points on a line without filters; `oversample ample-legacy-v0.2.2`
  keeps that sound sample for sample. Migrating writes `oversample ample-legacy-v0.2.2` into every distortion without a saturation model; the
  saturation models (density3, purestdrive, mackity, tube2, desk4, peaksonly) are not oversampled and sound as before.
- `midi`, `gm`, `midi-render`: new `meter song | ample-legacy-v0.2.2` (default `song` in ample 3). `song` counts MIDI notes in bars of the song's meter:
  the `notes` output of a midi block cuts its notes at the song's bar lines (three quarters in 3/4, three and a half in 7/8), so an instrument after
  `midi.notes` plays each note at its time, and a gm (or a midi-render fed notes) plays beat 2 of a 3/4 bar on beat 2. Ample 1 and 2 counted bars of
  four quarters in every meter: the notes of a midi block moved a beat later each 3/4 bar (and could land in the wrong bar), a gm squeezed four quarters
  of notes into a 3/4 bar. `meter ample-legacy-v0.2.2` keeps that. The same in 4/4, and the midi block's own audio is the same either way.
  Migrating writes `meter ample-legacy-v0.2.2` into every midi, gm and midi-render block without `meter`, only in a song that is not in 4/4.
- `bass`, `piano`, `guitar`: new `tuning exact | ample-legacy-v0.2.2` (default `exact` in ample 3). The sets growlybass/sustain, black-and-blue-basses (babyblue,
  darkblack) and black-and-green-guitars/green-electric hold a pitch 12 semitones under their file names (growlybass a2.wav is A1, 54.9 Hz); osiris-piano/upright holds a
  pitch 12 semitones above them (a4.wav is A5). `exact` plays the names at
  the pitch they hold: a piano block sounds a written note where it is written, a bass block one octave under it (as for every set). Ample 1 and 2 read the names as
  written, so a bass block sounded two octaves under the written note. A copy of such a pack in a folder of the project is known by the content of its wav files.
  Migrating writes `tuning ample-legacy-v0.2.2` into every bass, piano and guitar of such a set, and into every one that plays a folder of the project (the migration
  cannot read the files; the word keeps the old pitch for a folder that is not a copy). A sequencer channel keeps the old pitch until it says `tuning=exact`.
- Effects with `at`/`for`: new `crop own | ample-legacy-v0.2.2` (default `own` in ample 3). An effect placed `at 5 for 2` after a mixer, a bus, the master
  or a block they feed (an arranged sound, on the song's time) hears only bars 5 and 6 of it: its take is those 2 bars, and the mixer or master
  places it at bar 5. Ample 1 and 2 ignored the placement there and played over the whole input; `crop ample-legacy-v0.2.2` keeps that
  sound sample for sample. The window is part of the plan, so moving the effect makes a new take. Migrating writes `crop ample-legacy-v0.2.2` into
  every effect with a placement that reads an arranged sound; any other effect gets no line. An effect after a sound that is not arranged was
  already cut to its bars on 2026-12-09 and is not changed. Pulse plays it as the build does, except key, reverse, convolution, vocoder and follow, which it refuses with
  a reason; the browser preview plays the window of an effect it runs live (a gate on its input and output) and refuses one it plays from its built take.

## Block option `tail` (2026-12-13)
- `tail <length>` on any block: how far it runs on past its last note on purpose (bars, beats, s or ms; a time follows the song tempo). With `for N`,
  AMP2049 compares N with the notes plus the tail; with `for auto` the length is the notes plus the tail, rounded up to whole bars (also for a
  `midi-clip ... for auto`). It never changes the sound. A tail that is not a length is the error AMP2268. The master keeps its own `tail on|off`.
- AMP2049: the autofix writes the exact difference as `tail`; `for auto` is a suggestion, not an autofix. A span is derived through a pipeline over
  other clips (plain notes, chords or melody clips); a MIDI file, a component instance or anything dynamic stays unresolved and gives no hint.
- Migration: none. A song without `tail` parses and builds as before; a block with `for N` that differed from its notes keeps its AMP2049 info.

## New block `marbles` (2026-12-13)
- `marbles`: a MIDI effect after Marbles of Mutable Instruments (MIT). Optional input `notes` (each chord is a window to play in, its lowest note
  the root), output `notes`. Parameters `model` (coin, clusters, drums, independent, divider, three-states, markov), `rate` (1/4, 1/8, 1/16, 1/32),
  `t-bias`, `jitter`, `deja-vu`, `spread`, `x-bias`, `steps` (0 to 100), `deja-vu-on` (both, t, x), `length` (1 to 16), `scale` (major, minor,
  pentatonic, pelog, bhairav, shri), `range` (narrow, positive, full), `root` (0 to 127), `voices` (t1+t3, t1, t2, t3, all), `gate` (10 to 100),
  `velocity` (1 to 127) and `seed`. Strict choices (AMP2104). The same in every language version.
- Migration: none.

## An ignored option is a warning (2026-12-10)
- An option that exists in its block but has no effect in the chosen configuration is a warning, not an error: `speech { engine humanico  brightness 3 }`
  (AMP2103: the flite settings next to another engine), and the flat 1.x options or the 2.0 words that do nothing next to sections or without a model
  (AMP2106). The song builds and renders as if the line were not there. Under `strict` every such warning is an error. An option name that the
  block does not have at all is still an error.
- Migration: a song that had one of these lines was refused before; it now builds, and the line does nothing. Remove the line or make it work (see the hint).

## Sections inside a block are shipped (2026-12-10)
- The owner decided on 2026-12-10, until further notice, to ship without experimental gates: every implemented syntax feature is on in every
  build, also Remix. Sections inside a block (synth, sampler, drum-voice and the 2.0 effects) and the filter `model` no longer need
  `AMPLE_EXPERIMENTAL=sections` and give neither AMP6020 nor the note AMP6021. The older entries below that say "Experimental" describe how it was then.
- `AMPLE_EXPERIMENTAL` and the project setting `experimental` still work for a later feature; `sections` (or another shipped name) there is accepted
  and changes nothing, an unknown name is still the warning AMP6022.
- Migration: none. A song that already used sections sounds the same; a block without sections is its 1.x block as before.

## `bitcrusher` 2.0: `crusher { model ... }` (2026-12-10)
- The `bitcrusher` block takes sections: `crusher { model ample|bitglitter|derez5|pockey2 }` (default `ample`: the plain bitcrusher) and one section per model with the knobs of the Airwindows plugin of the same name, all 0 to 1: `bitglitter { input glitter output dry-wet }`, `derez5 { derez trim square bright bassis output }`, `pockey2 { defreq derez dry-wet }`.
- With a model, the flat `bits`, `downsample` and `mix` and the sections of other models are AMP2106; a model section without its model is AMP2106 too.
- Migration: none. A bitcrusher without sections, and one with `model ample`, sounds as before.

## `distortion` 2.0: `saturation { model ... }` (2026-12-10)
- The `distortion` block takes sections (instrument-depth switch): `saturation { model ample|density3|purestdrive|mackity|tube2|desk4|peaksonly }` (default `ample`: the plain distortion) and one section per model with the knobs of the Airwindows plugin of the same name, all 0 to 1: `density3 { density highpass output dry-wet }`, `purestdrive { drive }`, `mackity { in-trim out-pad }`, `tube2 { input tube }`, `desk4 { overdrive hi-choke power-sag frequency output-trim dry-wet }`.
- With a model, the flat `drive`, `mode`, `tone`, `level` and `mix` and the sections of the other models are AMP2106; a model section without its model is AMP2106 too.
- Migration: none. A distortion without sections, and one with `model ample`, sounds as before.

## `chorus` 2.0: `voices { model stereo-ensemble }` (2026-12-10)
- New choice `model` in the `voices` section of a chorus with sections: `ample` (the default, the moving chorus as before) or `stereo-ensemble`
  (the Airwindows StereoEnsemble). New section `stereo-ensemble` with `depth` (0 to 100 %, default 50 %) and `level` (0 to 100 %, default 100 %).
- With the model, the flat `depth`, `period` and `mix` and every other section are not read: writing one is AMP2106. A `stereo-ensemble` section
  without the model is AMP2106 too.
- Migration: none; the default model is unchanged, so every song plays as before.

## `reverb` 2.0: `room { model kcybercity }` (2026-12-10)
- `room { model kcybercity }` is the Airwindows kCyberCity, a 3264 seat arena (a 3 by 3 early-reflection network and a 6 by 6 feedback matrix), with a
  `kcybercity` section of the plugin's own knobs, each 0 to 1: `regen` (default 0.5), `position` (1) and `dry-wet` (0.5).
- With `model kcybercity` every other room option, every other section and the flat `size` and `mix` are the error AMP2106; so is a `kcybercity`
  section without the model.
- Migration: none.

## `reverb` 2.0: `room { model alien-spaceship }` (2026-12-10)
- `room { model ample|nectar|freeverb|alien-spaceship }`: `alien-spaceship` is the Airwindows kAlienSpaceship, with an `alien-spaceship` section of the
  plugin's knobs, each 0 to 1 (default 0.5): `regen`, `derez`, `filter`, `early`, `position`, `wet`.
- With `model alien-spaceship` every other room option, every other section and the flat `size` and `mix` are the error AMP2106; so is an
  `alien-spaceship` section without the model.

## `reverb` 2.0: `freeverb { flavour stk }` (2026-12-10)
- The `freeverb` section has `flavour jezar|stk` (default `jezar`) and `mix` (0 to 1, default 0.75). `stk` is the FreeVerb of the Synthesis
  ToolKit; it reads `mix` instead of `wet` and `dry`, and starts at room-size 0.75 and damping 0.25 when they are not written.
- `wet` or `dry` with `flavour stk`, and `mix` without it, are the error AMP2106.
- Migration: none.

## `reverb` 2.0: `room { model freeverb }` (2026-12-10)
- `room { model ample|nectar|freeverb }`: `freeverb` is Jezar's Freeverb, with a `freeverb` section of the original's knobs, each 0 to 1: `room-size`,
  `damping`, `width`, `wet`, `dry`, and `freeze` (off, on, a percent or a curve; from 50 % the room holds). Experimental (`AMPLE_EXPERIMENTAL=sections`).
- With `model freeverb` every other room option, every other section and the flat `size` and `mix` are the error AMP2106; so is a `freeverb` section
  without the model.
- Migration: none.

## `ample 1` is a warning (2026-12-10)
- A song that says `ample 1` always gets the warning `AMP1133` (it was an info, and only when some blocks read differently); a song without `ample N` gets `AMP1118` as a warning (was an info). Both are most likely a mistake. The quick fix "Migrate to ample 2" stays; a second fix writes `# ample-ignore <code>` above the composition line, which silences the warning. The sound and the build do not change; the warnings never fail `ample check`, also under `strict`.
- Migration: none.

## A placed effect reads the bars of its placement (2026-12-09)
- An effect (or any block that reads audio) with a placement of its own that starts at another bar than its input (`filter f at 17 for 8` on a sound from bar 1) now processes song bars 17 to 24 of its input and lasts its 8 bars. Before, it read the first 8 bars of its input's take (often silence) and ran as long as that take, so a song could run on at a loud level for the whole master tail.
- Migration: none in the text. Takes of such effects are made again (the shift is part of their plan); an effect placed where its input starts is unchanged.

## New block type `macro` (2026-12-09)
- `macro`: notes in, Plaits of Mutable Instruments out (stereo audio). Parameters `engine` (the 24 engines of the module: analog-filter, phase-distortion, six-op-1 to six-op-3, wave-terrain, string-machine, chiptune, analog, waveshaping, fm, grain, additive, wavetable, chords, speech, swarm, noise, particles, string, modal, bass-drum, snare, hi-hat), `harmonics`, `timbre`, `morph`, `decay` and `colour` (%), `pitch-env`, `timbre-env` and `morph-env` (-100 to 100 %, the attenuverters on the internal envelope), `mode` (ping, gate, drone, free), `output` (main, aux, mix, stereo), `voices` (1-8), `velocity` (%), `tune` (cents), `octave` (-9 to 4), `chord-set` (module, extended), the files `wavetable-bank`, `terrain` and `six-op-bank`, and `gain` (dB). `harmonics`, `timbre` and `morph` can be a curve. Inputs `engine-in`, `fm-in`, `harmonics-in`, `timbre-in`, `morph-in`, `trigger-in`, `level-in` (audio, optional).
- Migration: none (a new block).

## `speech` `level peak` (2026-12-09)
- New choice `peak` for `level` of `speech`: the loudest sample is brought to -3 dBFS before `gain`, for every engine. `matched` stays the default and `engine` is unchanged, so no song changes. Making `peak` the default would change every existing speech block and needs a new `ample N`; it is not done.

## `talkbox` (2026-12-09)
- New effect block `talkbox` (stable@1.0, category Effects): the sound on `audio` is made to speak by the voice on `modulator`. The voice is the output of any block, for example `from voice.audio -> modulator`; a block that feeds only the modulator is not heard. Options: `wet` (0 to 400 %, default 100, linear in amplitude), `dry` (0 to 400 %, default 0, linear: 100 % is 0.5), `swap` (`off` or `on`: the two inputs change roles), `quality` (0 to 100 %, default 100, the order of the analysis), `gain` (-36 to 24 dB, default 0), `level` (`matched`, the default: the voice is brought to a fixed average level first, pauses and single bursts not counted; `raw`: as it is), `limit` (`off` or `on`) with `ceiling` (0 to 30 dB above the average voice level, default 9 dB), `enabled`. The result lags the voice by about 16 ms.
- A missing `audio` or `modulator` input is the runtime error AMP5482. A talkbox that is its own voice is the cycle error AMP5250. The live preview and the segment planner refuse the block ("built, not live"); the block plays from its take.
- Migration: none.

## `speech` `tuning` (2026-12-09)
- New option `tuning concert|voice` for words mode. `concert` (default from ample 2): `reference_midi` is tuned to equal temperament with A4 = 440 Hz (note 69 = 440 Hz, note 60 = 261.63 Hz) unless `reference_hz` is written. `voice`: `reference_midi` is `reference_hz`, else `pitch_hz` (95 Hz for flite, 105 Hz for the other engines), as before. Notes outside the range of the voice are still sung an octave or more away.
- Migration: an ample 1 song gets `tuning voice` in each `speech` block with `mode words`, so it sounds the same. Text mode is not touched.
- Migration: an ample 1 song gets `tail off` in each `master` block without `tail`, so it ends at its last bar. From ample 2 a master without `tail` runs on until the sound is quiet.

## Names and versions of the built-in kits (2026-12-08)
- `kit 808 classic`, `kit 808 modern`, `kit 808 modern { version 2 }`, and for one voice inside the braces: `kit 808 modern { crash classic }`,
  `kit 808 { ride modern { version 2 } }`. The same text works in `fallback` and in the folders of `map`.
- `ample-circuit`, `808` and `909` have `classic` (the crash and ride of ample 1, version 1) and `modern` (the drum-voice presets `crash` and
  `ride-bow` at the loudness of the old ones, version 2). `chip` has only `classic`.
- No name: `classic` in ample 1, `modern` in ample 2 (chip: `classic`). No version: the version of that name for the song's ample N. A version alone picks
  the name that has it (`kit 808 { version 1 }` is classic). A name, version or voice the kit does not have is the warning `AMP1149` and plays the default.
- Migration: an ample 1 block writes the name it played (`kit 808` becomes `kit 808 classic`, also in fallback and map), so the song sounds the same.

## The expanded drum pattern: `pattern { }` (2026-12-08)
- In a `drums` block of an `ample 2` song, `pattern { }` holds one voice per line: `kick   x... .... x... ....  level -2 dB`. The steps come in groups
  (spaces or one `|` between them, no meaning), the options are words (`level`, `pan`, `swing`, `tune`, `muted`), `;` starts another voice on the line.
  It reads into the one-line pattern text, so both forms build the same bytes.
- New errors: `AMP1145` (two `|` in a row, with a fix), `AMP1146` (a line that cannot be read, an empty or unclosed pattern), `AMP1148` (`ample 1`).
- Migration: none; the one-line form stays as it is.

## `bus` and `mixer`: `fader` and `fader-curve` (2026-12-08)
- `fader` (0 to 100 %, default 100 %) and `fader-curve linear | nectar`, as on `volume`, on the sum of a bus or mixer; on a bus it multiplies `gain`.
  54 of 128 (42.19 %) with nectar is -15.14 dB. A curve or a control moves it in a straight line in knob space at every sample; a fade is AMP5371.
- A block without `fader` sounds as before; `fader 100 %` and `fader-curve` alone change nothing. Both work in `ample 1` and `ample 2`.
- Migration: none.

## A number without a unit where two kinds of unit are possible (2026-12-08)
- The start and length of `fade` and `crossfade` and of `fadein`/`fadeout` (bars or seconds), the import-audio `offset` and `crossfade`
  (seconds, beats, bars), trim `fadein`/`fadeout` (ms or %), the delay `echo` and `taps` times, the sampler `play` fit (ms, note value or bars),
  the chorus `lfo` rate (Hz, note value or bars) and the times of rewind events: a number without a unit keeps its meaning and gets the warning
  `AMP2116`, in ample 1 and 2, with a fix that writes the unit (`start 5 bars`). The fades now take `bar` and `bars`.
- Migration: none; the songs of the repository have their units written.

## `volume`: `fader` and `fader-curve` (2026-12-08)
- `fader` (0 to 100 %, default 100 %) multiplies `gain`; `fader-curve linear` (default) or `nectar` ((11^x - 1) / 10). Automation runs in a straight line in knob space at every sample; a fade on `fader` is an error (AMP5371).
- A block without `fader` sounds as before; `fader 100 %` and `fader-curve` alone change nothing.
- Migration: none.

## Check directives and `strict` (2026-12-08)
- `#ample-check: disable-line CODE`, `disable-next-line CODE`, `disable CODE` ... `enable CODE` switch warnings and notes off by code, with an optional reason after ` -- `.
  Errors are never switched off. New warnings: `AMP1010` (unknown verb), `AMP1011` (no code), `AMP1012` (an error or unknown code), `AMP1013` (switches nothing off).
- `strict on|off` in the composition line, `"strict": true` in the project settings (the song goes first): every warning counts as an error, and a directive needs
  a reason (`AMP1014`). A wrong value is `AMP1144`. A component or module file says `strict on|off` on a line of its own.
- `disable-next-line` covers the next line of code: blank lines and comment lines in between are skipped.
- Both work in `ample 1` and `ample 2`: they are comments or an opt-in setting. Migration: none; a song without them reads and sounds the same.

## Text after a number is refused in ample 2 (2026-12-08)
- `pan 20 30`, `pan 20abc!`, `pan 12.5.3`, `threshold -20 dB extra`, `cutoff 1 kHz 3`: the build read the number at the start and dropped the rest.
  In `ample 2` it is the error `AMP2114`; in `ample 1` the warning `AMP2115`. The options of sections are checked the same way, also for a unit
  they do not take (`AMP2113`, `AMP2099`).
- Migration: the number that was played is written, cut to the range (`pan 20 30` becomes `pan 20`), so the song sounds the same.

## A unit the parameter does not take is refused in ample 2 (2026-12-08)
- `pan 60 %` (pan has no unit) or `threshold -20 Hz` (threshold is in dB): the build read the number and dropped the unit. In `ample 2` it is the
  error `AMP2113`, with a fix that writes the number. In `ample 1` it builds as before, with the warning `AMP2099`.
- Migration: the unit is removed and a number outside the range is written as the limit the build played (`pan 60 %` becomes `pan 32`), so the
  song sounds the same. A number outside the range without a unit stays the warning `AMP2021` in both versions.
- The parameters that count in percent take the unit `%`: the mix of chorus, flanger, phaser and bitcrusher, flanger feedback, swing and humanize of drums and drum-voice, synth sustain, arpeggiator gate and quantize strength. `mix 50 %` and `mix 50` are the same sound.

## `sampler` 2.0: formant and shaper destinations (2026-12-08)
- `tracking { formant keep }`: a note away from the recorded pitch keeps its formants and its length (pitch synchronous overlap-add), also in loops, slices, zones and release zones. The default `move` reads the file faster or slower as before. Bends of the matrix and of a pitch curve still read faster or slower.
- With a `shaper` section, `mod N` can move `shaper.drive`, `shaper.bias` and `shaper.mix`, as in the synth 2.0; a shaper written at `mix 0 %` runs when a slot opens it.
- Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none. A song without these options sounds the same.

## `sampler` 2.0: `play` next to zones is refused in ample 2 (2026-12-07)
- A `play` section in a sampler with `zone N` or `sfz` sections did nothing: each zone plays its own file whole. In `ample 2` it is the error `AMP2106`;
  the browser preview refuses it too. In `ample 1` it is read as before (ignored). Migration: none, the sound does not change.

## Float takes between blocks: `takes float` (ample 2, 2026-12-08)
- A song asks for float takes on its composition line: `composition "song" { ample 2  takes float  tempo 120  master-seed 7 }`. Without it every take
  is 16-bit, also under `ample 2`, and the song sounds as before float takes. `takes float` needs `ample 2` (AMP1143); float is the only format (AMP1142).
- With `takes float` the takes of `mixer`, `bus`, `volume` and a `synth` with sections are 32-bit float: no 16-bit step and no clipping between those blocks. A quiet block followed by gain keeps the noise floor of one block at that level, and a peak above full scale between two blocks is kept for the next one.
- The mixer and bus of such a song add in float without the soft knee; only the master limits. The master rounds the float mix to 16 bits once, with TPDF dither (the same noise for a range as for the whole song).

## drums and drum-voice: one choke rule per line, self (2026-12-08)
- `choke` may be written on several lines, one rule each (`choke open: self, hat, pedal` and `choke crash: self`); they add up in their order, as the same rules in quotes separated by `;`. Spaces after `:` and `,` are allowed.
- `self` after the colon names the voice of its rule (`crash: self` is `crash:crash`). Before the colon it is an error (AMP2290); a voice with a rule on two lines is an error (AMP1109).
- A single unquoted rule and the quoted form read as before; the Studio writes the rules back on one line. The browser preview reads `self` as the build does.

## Float takes between blocks (ample 2, 2026-12-08)
- In `ample 2` the takes of `mixer`, `bus`, `volume` and a `synth` with sections are 32-bit float: no 16-bit step and no clipping between those blocks. A quiet block followed by gain keeps the noise floor of one block at that level, and a peak above full scale between two blocks is kept for the next one.
- The mixer and bus of `ample 2` add in float without the soft knee; only the master limits. The master rounds the float mix to 16 bits once, with TPDF dither (the same noise for a range as for the whole song).
- A block that reads 16 bits (most effects) reads a float take as the nearest 16-bit step.
- The browser preview of a `takes float` song mixes, sets volume and masters in float as the build does.
- Live play in the Studio (Fuse, Pulse): with `takes float` a `mixer`, `bus` and `volume` run live in float and a `master` limits and dithers a float mix
  as the build does, so their knobs turn live and the live sound is the build's, bit for bit when played from the start. Other songs play live as before.
- Migration: none. A song migrated to `ample 2` keeps 16-bit takes; adding `takes float` changes the sound at the level of the last bit (the dither) unless a
  take went past full scale or was quiet and raised later.

## A helper wins over a built-in step of the same name (2026-12-08)
- A call `voicing(0)` runs the song's own helper `voicing` when there is one, in every ample version: alone, as an argument of a step and as a
  range of `bars`, `beats` or `time`. The type check of a step does not read it, and the browser preview does the same.
- AMP2112 (warning) names the built-in step a helper hides. `bake` is a keyword and keeps its meaning.
- Migration: none. The ample 1 step that writes `ties=restrike` into `strum` and `humanize` leaves a call of a helper with that name alone.

## Curves on envelope and release times (2026-12-07)
- A curve (`auto`, `lfo`, `env`) on `synth` `attack`, `decay`, `sustain` and `release`, `sampler` `release` and `duck` `release` is read at the start of each note (for `duck`: each step of its pattern). `limiter` `release` is read every 512 samples. These no longer give the warning AMP2265.
- The live chain plays a `duck` with a release curve from its take. The live synth plays the plain values only, as for `cutoff`.
- Migration: none. A song without these curves sounds the same.

## Curves on feedback, ratio, threshold and knee (2026-12-07)
- A curve (`auto`, `lfo`, `env`) on `flanger` `feedback`, `ringmod` `ratio` (with `follow notes`), `deesser` `threshold` and `ratio` and `compressor` `knee` is read at every sample. These no longer give the warning AMP2265.
- A knee curve that leaves 0 dB uses the compressor law of a written knee for the whole take; a knee curve that stays at 0 is the plain compressor.
- The live chain plays such a block from its take. The browser preview of a ring mod that follows notes comes from the build, as before.
- Migration: none. A song without these curves sounds the same.

## `sampler` 2.0: slices from transients (2026-12-07)
- `slices { mode transients  sensitivity 60 %  gap 80 ms }`: a part starts at each hit of the played part (a drum loop), found on both sides of the file mixed. A hit is a rise of the energy in 5 ms over the 20 ms before it (7 dB at sensitivity 0, 1 dB at 100) no more than 40 dB under the loudest moment; `gap` is the shortest part; `count` is the most parts (the strongest hits win, 0: up to 36). Not with `points`, zones or `sfz`.
- Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: tune (2026-12-07)
- `tracking { tune -20 cents }`: cents added to the pitch of every note of the sampler, also to slices (which otherwise play at the recorded pitch) and on top of the `tune` of a zone. -2400 to 2400 cents, default 0.
- Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## Master target without normalize (2026-12-07)
- `target` on a `master` that no `normalize` block feeds is the warning AMP2111: target does not change the level. A `normalize` block that is off or behind a disabled `from` line does not count; a component that feeds the master does (its inside is not read). Every ample version.
- Migration: none; the sound does not change.


## `tremolo` autopan: saw shapes, dotted and triplet sync, pan law, width (2026-12-07)
- `shape saw-up` and `saw-down`; `sync 1/32`, dotted (`1/2d` to `1/16d`) and triplet (`1/2t` to `1/16t`) note values, also for the gate steps.
- `law linear` (the default, as before) or `law equal-power`: the square root of the linear gains, so the power of the two sides stays the same over the cycle (-3 dB in the middle at depth 100).
- `width` 0 to 100 % (default 100): a stereo input is narrowed to that width before it moves; 0 sums it to mono so the whole sound moves. A curve is followed at every sample.
- The wave follows the song: a range build has the phase of the whole song at its first bar.
- In `ample 1` the new words play as before (`saw-up` as `sine`, `1/8d` and `1/8t` as `off`).
- Migration: none.

## `delay` 2.0: `echo { mode alternate }` (2026-12-07)
- `mode alternate`: the first echo has the sides swapped, each further echo goes to the other side than the one before (a sound on one side: right, left, right). Experimental (sections).
- Other modes sound as before.
- Migration: none.

## `reverb` 2.0: `room { model nectar }` (2026-12-07)
- `room { model ample|nectar }` (default `ample`, the room as before) and a `nectar` section with the knobs of the measured reverb, each 0 to 1: `low-cut high-cut predelay size diffusion colour decay damping dry wet`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- Above `size 0.402` an early fill sounds between the first reflection and the first pass of the network, and the highs decay slower and start brighter (damping per pass), as measured at size 0.8; up to 0.402 nothing changes.
- With `model nectar` every other room option, every other section and the flat `size` and `mix` are the error AMP2106; so is a `nectar` section without the model.
- Migration: none.

## `compressor` mode nectar is the measured law (2026-12-07)
- `mode nectar` follows the compressor law measured in kit 38: a 0.4 ms power detector, the threshold read 1.25 dB lower, a 5.5 dB knee, and the gain smoothed with the attack and release (90 % back at the written release).
- With sections, `curve { type }`, `curve { range }`, the `detector` section and the `time` section are errors with `mode nectar`; a ratio under 1 is an error.
- A compressor with `mode nectar`, `reduction db` or a knee plays from its take in the live chain of the Studio and of the web page; the live compressor follows only the plain law.
- The browser preview of such a compressor high-passes its key above `keyFilter`, as the build does (it read the whole key before).
- Migration: a block with `mode nectar` sounds different and is built again. A block that also wrote a detector or time section must drop it.

## AMPLE 2: statements, quotes and `default` (2026-12-07)
- A `;` ends a statement (followed by a space, a tab, `}`, `;` or the end of the line): `mix 30 %; size 0.5` on one line, in a block body, a `use` body, a section and the composition line. In every version. Note marks (`60:100;tie=1`), a drum map (`36=kick;38=snare`), quoted text and the note language keep their `;`.
- In `ample 2` a `}` ends a statement: the text after it on the same line is read (issue 1815). In `ample 1` the text after a section's `}` is not read, as before, with the warning `AMP1140` and a quick fix.
- In `ample 2` free text (`direction`, `text`, files, patterns and the other free-text settings) is split at a `;` too; in `ample 1` it takes the rest of its line.
- In `ample 2` quotes around a whole value are not part of the value (`text "a; b"` is `a; b`).
- `default` is a reserved word in `ample 2`: `name default` is the template's default for that setting or section option. `"default"` in quotes is the plain word. It names no block and no section (`AMP1141`).
- `peq` band `type default` is now `type auto` (still the default); `type default` in `ample 2` reads as `auto` through the keyword.
- Migration: "Migrate to ample 2" writes text after a section's `}` as a comment, quotes free text that holds a `;` or a `}`, and quotes once more a quoted value of a block that passes its values on as written (`mood-scene` direction, the AI blocks), and renames a block or section named `default` to `default-1` with every line that reads it, and writes a value written `default` as `"default"` (the word ample 1 read), so the song sounds the same.

## `delay` 2.0: `taps` section (2026-12-07)
- `taps { count time gain-step pan pan-step pitch-step }`: exactly `count` copies of the sound, one every `time`, each `gain-step` lower, `pan-step` further (clamped at the side) and `pitch-step` higher than the one before; no feedback. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- A delay without a `taps` section, or with `count 0`, sounds as before.
- With taps, `feedback` and the `echo` options `mode`, `left`, `right`, `pan` and `count` are an error (taps does not use them); `echo { dry }` stays.
- Migration: none.

## `compressor` mode nectar keeps a written knee (2026-12-07)
- `mode nectar` used a knee of 3 dB whatever the block wrote. A written `knee` (1.x) or `curve { knee }` (2.0) now counts; `knee 0 dB` is a hard corner.
- A block with `mode nectar` and no knee sounds as before.
- **Sounds different from before:** the build read a written `knee` of the 1.x compressor as hundredths of a dB (`knee 3 dB` was 0.03 dB), while the browser preview read it in dB. Both now read dB. The flat `knee` is in no release, so there is no legacy option.
- Migration: none. A block that wrote both `mode nectar` and a knee other than 3 dB sounds different and is built again.

## Strum, drum voice lines and random curves (2026-12-07)
- `strum` keeps to the meter: a note it delays past the end of its bar moves into the next bar (before, every note was held below beat 4, so in 5/4 a delayed note moved earlier and in 3/4 it ran past the bar line).
- A drums voice line on a voice the pattern writes twice (`kick:x... kick:..x.`) replaces both lanes; a line that follows such a voice is AMP2102 (before, the check stopped with an internal error).
- `random` and `walk` take low and high from -2147483648 to 2147483647 in the build and the browser alike, and the middle of a very wide range is right.
- Migration: none.

## `synth` 2.0: a sample plays at the rate of its file (2026-12-07)
- **Sounds different from before:** a WAV of a `sample` oscillator or operator plays at the rate it was recorded at, whatever the rate of the song (#1839); before, a file at another rate played too high or too low. A file at the rate of the song sounds byte for byte as before. Never released: the synth 2.0 is not in ample-v0.1.32, so there is no legacy option.
- Migration: none.

## Convolution mix and level, and the gain of piano, sampler and sequencer, follow curves in the browser preview (2026-12-07)
- A curve on the `mix` or `level` of `convolution` and on the `gain` of `piano`, `sampler` and `sequencer` is now heard in the browser preview (and the live chain for convolution), as the build plays it.
- A curve that holds one value over the whole block gives exactly the samples of that value, in the build and in the preview.
- The browser preview of the built-in piano plays its fixed `gain` too (it was left out).
- Parity cases `convolution`, `convolution~curves`, `convolution~flat` and `piano~gain*`, `sampler~gain*`, `sequencer~gain*`. gm, bass and guitar have no browser twin.
- Migration: none.

## `duck`, `follow`, `trim`, `granular` and `distortion` follow curves (2026-12-07)
- These parameters can be `auto(...)`, `lfo(...)` or `env(...)` curves, in the build and in the browser preview: the `depth` of `duck`, the `threshold` of `trim` and the `tone` of `distortion` at every sample; the `threshold` of `follow` at every value of its gate (1000 a second); the `grain`, `density` and `scatter` of `granular` at the start of each grain.
- Parity cases `duck~curves`, `trim~curve`, `granular~curves` and `distortion~tone-curve`. In the live chain a duck with a depth curve plays from its take, as a curve on distortion or granular already did.
- Without a curve every block sounds byte for byte as before.
- Migration: none.

## AMPLE 2 (2026-12-07)
- The current version is `ample 2`; new songs write it. A song without `ample N` is read as AMPLE 1 and plays as before (info `AMP1118`). An `ample 1` song plays as before; when some of its blocks read differently in AMPLE 2 it gets the info `AMP1133`.
- Drum grids: in `ample 2` a digit right after `x`, `X`, `o` or `f` is the strength of that step (`x7` is one step at level 7). In `ample 1` the digit is a step of its own, as in 0.1.32 (`x7` is two steps). The check, the build, Pulse, the live chain, the browser preview and the step editors of Serendipity and the web read a grid in the version of its song.
- Drums kit: in `ample 2` a drums block without `kit` (and without `set`) plays `ample-circuit` (info `AMP1127`); in `ample 1` it plays the sound of 0.1.32, `kit ample-legacy-v0.1.32`, as it did.
- Humanize and quantize: new setting `meter` (`song`, the default, or `ample-legacy-v0.1.32`). In `ample 2` a moved note stays inside the song's bar; `ample 1` keeps four beats, as 0.1.32 did, whatever the meter.
- Choice words: in `ample 2` every block refuses a word that a choice does not take (AMP2104); in `ample 1` it plays as 0.1.32 read it (`spec/old-choices.json`), and fade, gm, guitar, miauw, midi and midi-render no longer refuse such a word in `ample 1`. Blocks and choices that came after 0.1.32 (drum-voice, ringmod, strum, sampler `ties`, filter `model`) refuse it in both.
- Sampler ties: in `ample 2` a sampler joins the pieces of a note tied over a bar line (`ties join`); in `ample 1` every piece strikes again, as in 0.1.32.
- Piano ties: `piano` has the choice `ties` (`join` or `restrike`). In `ample 2` the piano, built-in and from a sample set, joins the pieces of a note tied over a bar line (one strike, held for all the pieces, also when the note starts off the beat); in `ample 1` every piece strikes again, as in 0.1.32. A sample-set `bass` with slides plays every note as written, so it has `ties` (`join` or `restrike`) too and holds a tied note in `ample 2`; without slides the bass and the guitar play patterns (a note per beat, strums), so a tie changes nothing there.
- Synth ties: `synth` has the choice `ties` (`join` or `ample-legacy-v0.1.32`). In `ample 2` a tied piece goes on with the note when it starts within two samples of the note's end, so a note that starts off the beat holds over the bar line; in `ample 1` (and with `ties ample-legacy-v0.1.32`) only on the exact sample, as in 0.1.32. The same holds for a tied slide of the synth, a sample set, `gm` and `midi-render` (the last two have the same `ties` choice).
- Arpeggiator ties: `arpeggiator` has the choice `ties` (`restrike`, the default, or `join`). In `ample 2` a note tied over a bar line is one held note: the run goes on over the bar line and every step is struck. With `ties join`, and in `ample 1`, each piece is arpeggiated on its own and the steps of the tied piece carry the tie, as in 0.1.32.
- Strum and humanize ties: `strum` and `midi-humanize` have the choice `ties` (`join`, the default, or `restrike`). In `ample 2` the piece of a note tied over a bar line stays with its note: a strum does not strum it again and a humanize leaves it in place (the note before it keeps its end), so the note is held. With `ties restrike`, and in `ample 1`, the piece is moved like any other note and struck again, as in 0.1.32. The note pipeline steps `strum(...)` and `humanize(...)` take `ties=join|restrike` with the same rule.
- 1.x ranges: a compressor, chorus, gate or limiter without sections refuses a value outside its 1.x range in `ample 2` (AMP5351); in `ample 1` it is cut to the limit with the warning AMP2021, as in 0.1.32. The ranges: compressor ratio 1 to 20, attack 1 to 500 ms, release 5 to 2000 ms, makeup 0 to 12 dB; gate attack 1 to 200 ms, hold 0 to 1000 ms, release 5 to 2000 ms; limiter release 10 to 1000 ms, lookahead 1 to 20 ms; chorus depth 1 to 15 ms.
- Melody lengths: in `ample 2` a fraction after a melody note is a note value (`c4:1/8` is half a beat); in `ample 1` it is one beat, as in 0.1.32.
- Migration: `ample migrate <file>` (`--write` to write it) or the quick fix "Migrate to ample 2" of `AMP1118` and `AMP1133`. It writes `meter ample-legacy-v0.1.32` into humanize and quantize of a song whose bar is not four beats, the choice an unknown word was read as, `ties restrike` into a sampler, piano or bass without `ties` that a tied note can reach, `ties ample-legacy-v0.1.32` into a synth, gm or midi-render without `ties` that a note tied from after the first beat of its bar can reach, `ties join` into an arpeggiator without `ties` that a tied note can reach, `ties restrike` into a strum or humanize without `ties` that a tied note can reach, `ties=restrike` into the strum and humanize steps of a note pipeline in a song that can hold a tied piece, the limit for a 1.x value outside its range, `melody-lengths ample-legacy-v0.1.32` into a midi-clip whose melody has a fraction that is not one beat, `kit ample-legacy-v0.1.32` into a drums block that names no kit, and each such digit as `x` and the digit (`kick:x7..` becomes `kick:xx7..`, the same steps and levels) and sets `ample 2`. The song sounds the same before and after.

## `gate` 2.0 (2026-12-06)
- A `gate` with sections: `curve { ratio knee range hysteresis }`, `detector { mode window link lookahead }`, `key { low-cut high-cut listen }`, `output { mix }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- A key input and a `reduction` output (`control<dB>`, 1000 values per second). The threshold can be a curve; attack 0 to 200 ms, hold 0 to 4000 ms and release 1 to 4000 ms with sections.
- A gate without sections sounds as before. Its template version is 2.0, so an unpinned gate block is built once more.
- Migration: none.

## `limiter` 2.0 (2026-12-06)
- A `limiter` with sections: `input { gain }`, `time { attack hold auto-release curve }`, `curve { knee }`, `detector { true-peak oversample link }`, `clip { amount shape }`, `key { low-cut high-cut listen }`, `output { mix auto-gain }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- A key input and a `reduction` output (`control<dB>`, 1000 values per second). Release 1 to 4000 ms and look-ahead 0 to 100 ms with sections.
- A limiter without sections sounds as before. Its template version is 2.0, so an unpinned limiter block is built once more.
- Migration: none.

## `compressor` options mode, reduction and knee (2026-12-06)
- `mode standard|nectar`, `reduction linear|db` and `knee <dB>` on the block itself. Nectar: RMS level, reduction in dB, a knee of 3 dB, the threshold read 1.5 dB lower, an attack that is half way at half its time. With sections `mode nectar` sets `detector { mode rms }`, `curve { knee 3 dB }` and the lower threshold.
- A `detector` option on a `compressor` is an error (AMP2266) with a quick fix for `detector peak` and for `detector rms` with `reduction db` and `knee 3 dB`; any other detector is the `detector` section of version 2.0.
- Migration: write `mode nectar` for an RMS compressor with reduction in dB and a 3 dB knee.

## `eq` 2.0 (2026-12-06)
- An `eq` with sections: a section per band, `low { gain hz q }`, `mid { gain hz q }`, `high { gain hz q }`, and `output { gain }`. Experimental (`AMPLE_EXPERIMENTAL=sections`). The three bands are biquads (low shelf, peak, high shelf) with a Q each. The gain and the corner of a band are also the flat options `low`, `low_hz`, `mid`, `high`, `high_hz`; writing a value in both places is an error (AMP2267, the quick fix removes the flat option).
- An eq without sections sounds as before. Its template version is 2.0, so an unpinned eq block is built once more.
- Migration: none.

## `peq` 2.0 (2026-12-06)
- A `peq` with sections: `band N { type hz gain q enabled slope stereo dynamic threshold ratio attack release }` for N from 1 to 8, and `output { gain }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- New band types bandpass and tilt, slopes of 6 to 48 dB per octave for the cuts, bands 7 and 8, a stereo part per band (mid, side, left, right), dynamic bands, an output gain.
- `phase { mode quality }`: a linear-phase mode (a symmetric FIR filter, delayed by half its length; the build moves the output back so it lines up). Curves and dynamic bands need `follow-curves on` (a filter on a grid of the song clock, crossfaded; the cost is counted first, AMP5351 over the cap).
- A peq without sections sounds as before. Its template version is 2.0, so an unpinned peq block is built once more.
- Migration: none.

## `compressor` 2.0 (2026-12-05)
- A `compressor` with sections: `curve { type knee range }`, `detector { mode window link stereo lookahead }`, `time { hold auto-release }`, `key { low-cut high-cut listen }`, `output { mix auto-gain }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- With sections: ratio 0.4 to 30, attack from 0 ms, release to 4000 ms, makeup -30 to 30 dB. Without sections the 1.x ranges stay; a value outside them is an error.
- A compressor with sections has the output `reduction` (`control<dB>`, 1000 values per second, thousandths of a dB, positive: turned down). A compressor without sections has none.
- A compressor without sections sounds as before. Its template version is 2.0, so an unpinned compressor block is built once more.
- Migration: none.

## `chorus` 2.0 (2026-12-05)
- A `chorus` with sections: `voices { count delay dry }`, `lfo { rate shape }`, `stereo { spread phase }`, `feedback { amount }`, `tone { low-cut high-cut }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- With sections: depth 0 to 30 ms. Without sections the 1.x range (1 to 15 ms) stays; a value outside it is an error.
- A chorus without sections sounds as before. Its template version is 2.0, so an unpinned chorus block is built once more.
- Without `dry` the sound itself is 100 % minus `mix`, the law of the 1.x chorus; `dry` changes it only when written. A value outside the range of the block (1.x: depth 1 to 15 ms; compressor ratio 1 to 20, attack 1 to 500, release 5 to 2000, makeup 0 to 12; 2.0: depth 0 to 30, ratio 0.4 to 30, attack 0 to 500, release 1 to 4000, makeup -30 to 30) is refused with AMP5351 in the build and in the browser preview, not clamped.
- Migration: none.
## `drum-voice`: the notes are summed before the clip (2026-12-06)
- The hits of the `notes` input are added up first and clipped once, so the level of overlapping loud hits no longer depends on the order of the notes. **Sounds different from before** only where a mix clipped. drum-voice came after 0.1.32, so no released song had the old mix and there is no option for it.
## `midi-clip` melody: a fraction is a note value (2026-12-06)
- `melody "c4:1/8 d4:1/2"`: a fraction after the colon is a part of a whole note: 1/4 is one beat, 1/8 half a beat, 1/2 two beats, 3/8 one and a half. A plain number is beats, as before. A fraction that is zero or not a number is one beat.
- **Sounds different from before:** a fraction was read as one beat (AMPLE 0.1.32 and before). `/4` songs sound the same; `/8`, `/2`, `/16` and other fractions change the length of their notes and of the melody. The old reading: `melody-lengths ample-legacy-v0.1.32` (new `midi-clip` parameter, default `note-values`).

## `auto(...)`: the shape of a segment (2026-12-05)
- A point may carry a word after its value: `auto(1:0 exp 40, 3:100 hold, 4:20 s 30, 5:80 sine 4, 7:0 pulse 4 25, 9:100 stairs 5, 11:0 saw 3, 13:50 square 2)`. The word says how the value goes from that point to the next: `linear` (the default), `hold`, `exp` and `s` with a tension of -100 to 100 %, and the repeating `sine`, `square`, `saw`, `pulse` and `stairs` with a count. A text without a word reads and renders as before (pinned by tests in C# and in the browser twin). A word that is not one is refused with AMP5371. Migration: none.

## `drums`: built-in kits, ample-circuit is the default (2026-12-05)
- `kit ample-circuit | 808 | 909 | chip | ample-legacy-v0.1.32 | pack:big-rusty`. The first four are kits made of drum-voice voices (kick, snare, clap, rim, hat, open, three toms, crash, ride; a lane name the kit does not have plays the voice it means: `oh`, `pedal`, `tom-low`). `ample-legacy-v0.1.32` is the sound of the drums block before kits, byte for byte (`builtin` and `kit/tape` still mean it). `pack:big-rusty` is the CC0 Big Rusty set of the installed free pack (`pack:free/big-rusty-drums/kit`) with a fixed gain of 13 dB applied when it plays, so it sits like the other kits (all five kits are within 0.2 LU for the same groove); it has five voices, so a song that plays more writes `fallback ample-circuit`. A built-in kit also works in `fallback` and in `map` (`snare:808/snare`).
- **Sounds different from before:** every drums block without a `kit` line plays `ample-circuit` instead of the old built-in sound, in an `ample 2` song (since AMPLE 2; an `ample 1` song plays the old sound, see "AMPLE 2" above). A song that names a kit, a sample folder, `builtin` or `kit/tape` sounds as before. To keep the old sound, write `kit ample-legacy-v0.1.32` in the block.
- A drums block without `kit` now plays `ample-circuit`; the drums renderer is version 9. The suggestion AMP1127 on such a block has two quick fixes: write `kit ample-circuit`, or `kit ample-legacy-v0.1.32` for the old sound.
- A lane named like a note (`c0:x...` with a kit file `c0.wav`) plays that file; a lane the kit does not have is AMP5350 with the lane and the voices of the kit (it was a NullReferenceException).
- Migration: a song that wrote `kit builtin`, `kit kit/tape` or a sample folder sounds as before. A song without `kit` sounds different: write `kit ample-legacy-v0.1.32` to keep the old sound.

## `drum-voice`: modes, metal and a moving noise cutoff (2026-12-05)
- Behind the instrument-depth switch. A `voice` takes three more layers. `mode N { ratio 1.59  level 60 %  decay 160 ms }` (N from 1 to 6) adds a sine at a multiple of the pitch of the tone, following its pitch drop. `metal { base 349Hz  ratios "1 1.483 1.8"  highpass 7000Hz  bandpass 10000Hz }` adds up to 8 detuned squares (the classic six ratios by default) through a high-pass and a band-pass, with its own level, attack, decay and punch; a decay of 0 leaves the end to the amp decay. `cutoff 2200Hz..190Hz  cutoff-decay 80ms` moves the noise filter cutoff from a start to an end, as `pitch` does.
- Migration: none. A voice without these options renders as before, byte for byte.

## `sampler` 2.0: SFZ regions with their own filter, envelopes, LFOs and velocity response (2026-12-05)
- `sfz { file kit.sfz }` reads `cutoff`, `fil_type`, `resonance`, `fil_keytrack`, `fil_keycenter`, `fil_veltrack`, `fil_gain`, `fileg_*`, `ampeg_*`, `pitcheg_*`, `pitchlfo_*`, `amplfo_*`, `fillfo_*`, `amp_veltrack` and `amp_velcurve_N` of each region. A region that writes one of them replaces that part of the block for that region; the table is in docs/samples.md. Experimental (`AMPLE_EXPERIMENTAL`). Migration: none; regions without these opcodes sound as before.

## Note marks: x, y, pressure, timbre, gain and curves inside a note (2026-12-06)
- A note takes the marks `;x= ;y= ;pressure=` (0 to 100), `;timbre=` (0 to 100, 50 is the middle), `;gain=` (-240 to 120, tenths of a dB) and the curves `;pitchcurve= ;xcurve= ;ycurve= ;pressurecurve= ;timbrecurve=` with `auto(beats:value,...)` from the start of the note. `set(...)` writes them, `stretch` and `ratchet` move the curves with the notes. The synth 2.0 and the sampler 2.0 read them as mod sources `x`, `y`, `pressure`, `timbre` (the last in the list of sources, so older routes keep their numbers). MPE files give notes their curves on import; `midi-clip` takes `pressure_events` (channel or key). Migration: none, a song without the marks sounds as before.

## `normalize`: limit, and a message when the loudness target is missed (2026-12-06)
- `normalize` in loudness mode has the option `limit off|on` (default off). Off is as before: the peak (-0.1 dBFS) stops the gain, so a mix with high peaks stays below the target. On: a look-ahead limiter (ceiling -0.1 dBFS) follows the gain and the gain is corrected until the target is reached or `max_gain` stops it. In loudness mode the block now reports "-9.0 LUFS asked, -11.9 reached; the peak stops it" (or "max_gain stops it") when it ends 0.1 LU or more short. Migration: none; a song without `limit` builds the same bytes.

## One setting per line (2026-12-06)
- A value that goes on with the name of another setting of the same block (`time 250 mix 40`, `direction in start 0s length 1.5s`) is the error AMP2110 (AMP2104 on a block that checks its choices, such as `fade`), with a fix that puts each setting on its own line. Before, the block read the whole text as one value (a fade in became a fade out) and said nothing. Free text, files, patterns and sections are not covered; a section may keep its options on one line. Migration: no song of this repository had such a line.

## `sampler` 2.0: a loop per zone (2026-12-05)
- `zone N { ... }` takes a `loop` section of its own (mode, start, end, crossfade, release as in the block loop). It replaces the loop of the block for that zone; a zone without one, or with mode off, takes the loop of the block. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: pan per zone (2026-12-05)
- `zone N { pan 50 % }` places the notes of that zone in the stereo image (-100 % left, 100 % right), added to the `pan` of `amp`. An SFZ region `pan` opcode does the same. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: SFZ release regions, round robin, random ranges, loops, one-shot (2026-12-05)
- `sfz { file kit.sfz }` now plays regions with `trigger=release` (at the end of each note), round robin (`seq_length`, `seq_position`), random ranges (`lorand`, `hirand`, from the seeded random of each note), `loop_mode` `loop_continuous` and `loop_sustain` with `loop_start`, `loop_end`, `loop_crossfade`, and `loop_mode=one_shot`. `off_by` is read in the same SFZ reader. `trigger=first` plays a region only when no other note sounds as the note starts, `trigger=legato` only when another note does. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: pan and amp.pan (2026-12-05)
- `amp { pan 30 % }` and the matrix destination `amp.pan` (`mod 1 { from lfo1  to amp.pan }`) place the sampler in the stereo image; the output is then stereo. A mono file pans with equal power, a stereo file as a balance (its channels stay apart). Without a pan nothing changes. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: multisamples, SFZ zones and choke groups (2026-12-05)
- `zone 1 { file kick-soft.wav  keys 36-36  velocity 1-90  root 36  tune 0 cents  gain -3 dB  group 3  cuts 4 }`: a sampler with zones plays the zone (or zones, as layers) that answers the key and the velocity of each note, at the root of the zone; the `file` of the block is not used. A new note of a group cuts the sounding notes of the group named by `cuts` (the `choke` fade applies), across zones. `sfz { file kit.sfz }` takes the regions of an SFZ file as zones (keys, velocities, `pitch_keycenter`, tuning, level, `group` and `off_by`); release regions are not played. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: slices and release samples (2026-12-05)
- `slices { count 8  first-key 36 }` cuts the played part into equal parts (up to 36), each played at its recorded pitch by its own key from `first-key` up; `slices { points 250 600 1100 }` cuts at the given ms instead. Notes outside the parts are silent. `release-sample { file tick.wav  gain -6 dB  velocity 50 % }` plays a second file where each note ends. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: filters, envelopes, LFOs and the modulation matrix (2026-12-05)
- A sampler takes `filter 1` and `filter 2` (one after the other, the options of the synth filter), `env 1-8`, `lfo 1-8` and `mod N { from lfo1  to filter1.cutoff }`. Destinations of the sampler: `filterN.cutoff`, `filterN.resonance`, `lfoN.depth`, `amp.level` and `amp.pitch`. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.
- **Sounds different from before:** a pitch bend (bend, `amp.pitch` modulation, pitch curves) follows the bent playing speed of the sample. Never released: the sampler 2.0 is not in ample-v0.1.32 (checked in its tag), so there is no legacy option.

## `sampler` 2.0: key tracking and velocity routes (2026-12-05)
- `tracking { pitch 50 % }`: how far the pitch follows the key (100 % normal, 0 % every key at the recorded pitch, negative goes the other way). `velocity { pitch 20 cents  start 30 ms }`: cents added at velocity 127 (0 at velocity 1) and how far a soft note starts into the part (0 at velocity 127). Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: loops (2026-12-05)
- `loop { mode forward  start 600 ms  end 1400 ms  crossfade 100 ms  release play-on }`: the part between start and end repeats while a note is held. Modes: forward, ping-pong, backward. `crossfade` blends the end of the loop into its start. `release loop` keeps looping while the release sounds, `play-on` leaves the loop at the end of the note and plays the rest of the part. Times count from the start of the played part. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `synth` 2.0 FM: operators and links as targets of the matrix (2026-12-05)
- `mod { from lfo1  to op2.ratio }`: `opN.level`, `output`, `ratio`, `feedback` and `detune` of an FM operator, and `linkN.index` and `linkN.depth` of an FM link section, are destinations of the modulation matrix, so LFOs, envelopes, velocity and the other sources move them. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `reverb` 2.0: types, colour, early and late, width, modulation, freeze (2026-12-05)
- `room { type hall }` (room, hall, plate, chamber, spring), `tone { colour -40 % }`, `reflections { early 60 %  late 70 % }`, `image { width 150 % }`, `modulation { rate 0.7 Hz  depth 1.5 ms }` and `room { freeze on }` (also a percent or a curve). The defaults give the sound of the 2.0 reverb before. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `synth` 2.0 FM: high quality under modulation (2026-12-05)
- `quality high` in an `op` runs all operators of the synth four times oversampled and filters the result, so strong modulation aliases less. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `synth` 2.0 FM: a drawn wave per operator (2026-12-05)
- `op 1 { wave drawn  points 0 80 100 60 0 -60 -100 -80 }`: one cycle of 2 to 2048 values from -100 to 100, joined by straight lines and band-limited. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `synth` 2.0 FM: DX7 algorithms, coarse, fine and detune (2026-12-05)
- `algorithm { number 1  index 1 }` connects operators 1 to 6 as one of the 32 schemes of a DX7 and lets its carriers be heard (an operator that writes its own `output` keeps it). The feedback of an operator is its `feedback`; in the algorithms where it comes from another operator, that value is the depth of the connection.
- `coarse` and `fine` in an `op` (DX7 style, instead of `ratio`): coarse 3, fine 50 is 4.5 times the note; coarse 0 is a half. `detune` moves an operator by cents.
- Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `delay` 2.0: freeze (2026-12-05)
- `loop { freeze on }` (also a percent or a curve): no new sound goes into the echoes and what is going round is held. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- **Sounds different from before:** a frozen loop holds without loss (whole-sample reads, no wobble while frozen). Never released: the delay 2.0 is not in ample-v0.1.32 (checked in its tag), so there is no legacy option.
- Migration: none.

## `width` 2.0: middle and side levels, mono below (2026-12-05)
- `image { mid 80  side 120  mono-below 200 Hz }`: the level of the middle (0 to 400 %), the level of the side signal on top of `width` (0 to 400 %), and a frequency below which the side signal is taken out (0 to 1000 Hz). Experimental (`AMPLE_EXPERIMENTAL=sections`).
- Migration: none.

## `width` 2.0: up to 1000 % (2026-12-05)
- `image { width 400 }` in a `width` block, also as a curve. Experimental (`AMPLE_EXPERIMENTAL=sections`). The flat `width` next to it is the error AMP2106.
- A width block without sections sounds as before and stops at 200. Its template version is 2.0, so an unpinned width block is built once more.
- Migration: none.

## drums and drum-voice: choke groups of voices (2026-12-07)
- `voice open { choke { group hats } }` and `voice pedal { choke { cuts hats  self on } }`: voices join the choke groups of the song, across drum blocks and
  samplers 2.0, with the group reader of the sampler. Two drum blocks that cut each other's groups are refused (AMP5351). Migration: none.

## `sampler` 2.0: choke groups between blocks; drums: choke-fade (2026-12-07)
- `choke { group hats  cuts hats }`: samplers whose `cuts` names the `group` of another cut its sounding notes where their notes start; a group is a number
  from 1 to 128 or a name, also for `group` and `cuts` of a zone. `group` and `cuts` with the same value cut the own notes (as `self on`).
- `choke-fade 12 ms` on `drums` and `drum-voice`: the fade of a cut hit (0 to 1000 ms; default the SFZ `off_time`, else 7 ms). Migration: none.

## `sampler` 2.0: choke (2026-12-05)
- `choke { self on  fade 5 ms }` and the input `choke`: `from closed_notes.notes -> choke` cuts what the sampler plays where those notes start. Migration: none.

## `sampler` 2.0: fit to a length (2026-12-05)
- `play { fit 2 bars  stretch keep-pitch }`: the played part gets that length at the root note, by resampling or by a time stretch. Migration: none.

## `synth` 2.0: curves on the filter cutoff and resonance (2026-12-05)
- `filter N { cutoff auto(1:200, 5:4000) }` and the same for `resonance`, with `auto`, `lfo` or `env`. The key tracking, envelope and matrix work on top of the curve.
- Named controls and fades are not read inside a section. Migration: none.

## `reverb` 2.0 (2026-12-05)
- A `reverb` with sections: `room { time predelay damping diffusion dry }` and `tone { low-cut high-cut }`; `time` is the decay in seconds, from 0.1 s. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- The flat `decay` and `rounding` next to sections are the error AMP2106. A reverb without sections sounds as before. Its template version is 2.0, so an unpinned reverb block is built once more.
- Migration: none.

## `delay` 2.0 (2026-12-05)
- A `delay` with sections: `echo { mode left right pan count dry }`, `loop { input low-cut high-cut saturation }`, `wobble { rate depth }`, `duck { amount release }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- A delay without sections sounds as before. Its template version is 2.0, so an unpinned delay block is built once more.
- Migration: none.

## `synth` 2.0: FM operators, basis (2026-12-05)
- Sections `op N` (1 to 8: any oscillator `wave`, `ratio` or `fixed`, `level`, `output`, `feedback`, an envelope) and `link N` (`from`, `to`, `type` phase, frequency, ring or amplitude,
  `index` or `depth`) in a `synth` block. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- The operators sound beside the oscillators and go through the same filters (`filter 1|2|off` per operator) and amplifier envelope. A synth with operators and no `osc` has no oscillator.
- The `sample` and `table` WAVs a synth names are part of its take now: change the file and the block is built again.
- Per operator: `velocity` (how much a soft note lowers it) and keyboard scaling of the level (`key-break`, `key-low`, `key-high` and their curves).
- Migration: none.

## `sampler` 2.0 basis: start and end point, reverse, an envelope per note (2026-12-05)
- A `sampler` block with sections (`play { start end reverse }`, `amp { attack decay sustain release ... }`) plays that part of the file with that envelope. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- In a oneshot note the envelope never releases; in a hold note it releases where the note ends. The flat `release` next to sections is the error AMP2106.
- A sampler without sections sounds as before. Its template version is 2.0, so an unpinned sampler block is built once more (same bytes).
- Migration: none.

## `vocoder` peaks bend instead of clipping (2026-12-02)
- **Sounds different from before:** where the result of a vocoder went above 95 % of full scale (a voice with long s or whispered passages against a loud carrier peaked up to some 2.7 times the carrier peak and was cut off flat), the peaks now bend softly towards full scale. Everything below 95 % is byte for byte as before.
- Migration: none.

## Curves that were ignored are heard now (2026-12-01 to 2026-12-02)
- **Sounds different from before:** a song that wrote an `auto(...)`, `lfo(...)` or `env(...)` curve on an option that did not follow curves got the warning AMP2265, and the build read that option as one fixed value. The options of the entries below (compressor, delay, reverb, eq, peq, filter, deesser, distortion, convolution, chorus, flanger, phaser, tremolo, ringmod, scratch, vocoder, autotune, the synth cutoff and the gain of the instruments) now follow their curves, so such a song moves where it stood still before. A song without curves on these options sounds byte for byte as before.
- How to check a song: `ample check` before the update listed every such curve as AMP2265; those are the places that now sound different. To keep the old sound, write the fixed value instead of the curve.
- Migration: none.

## `synth` 2.0: oscillators, filters, envelopes, LFOs, modulation matrix, macros and accent (2026-12-02)
- A `synth` block that has sections (`voice`, `accent`, `osc N` with `unison`, `filters`, `filter N`, `amp`, `env N`, `lfo N`, `macro N`, `mod N`) plays on the voice engine: several oscillators with unison, up to three filters (clean, ladder, diode), multi-point envelopes, LFOs, a modulation matrix with macros, an accent and legato glide. Behind the instrument-depth switch (`AMPLE_EXPERIMENTAL=sections`); see docs/synth-2.md.
- A flat 1.x option (`wave`, `attack`, `decay`, `sustain`, `release`, `detune`, `cutoff`) next to sections is the error AMP2106. The synth block has an optional audio input `key`; the source `follow` of a synth 2.0 is the level of the sound connected to it (without one the slot is an error). A synth without a key behaves as before.
- A synth without sections is the 1.x synth and sounds exactly as before; `ample synth upgrade` shows and writes the 2.0 form of a 1.x synth and says what is not the same.
- Migration: none (the template version is 2.0; a block without sections reads as before).

## `vocoder` sibilance is heard again (2026-12-02)
- **Sounds different from before:** every vocoder gets its s, t and f sounds back at the default `sibilance` of 35 %. The hiss that follows the highest band of the voice was added some 10,000 times too quietly, so `sibilance` (and a curve on it) did nothing. It is now noise on the level of the carrier, and an unvoiced detector opens it: only when the share of the voice above 5 kHz (a steep 24 dB per octave high-pass) is between 5 and 25 % of its power. So it sounds on the s, t and f of the voice and not under the vowels. A spoken demo has about 5 dB more energy above 5 kHz at the default; the vowels keep their level.
- Takes made by the old vocoder are built again (the renderer version changed); the template and its default are unchanged.
- Migration: none. For the old sound, write `sibilance 0`.

## `autotune` amount follows curves (2026-12-02)
- The `amount` of the autotune can be an `auto(...)`, `lfo(...)` or `env(...)` curve, so a voice can go from natural to hard-tuned over a song. The curve is read at every step of the pitch track (10 ms) and glides with a one-pole of 50 ms, so a jump of the curve never steps the correction. A fixed amount sounds exactly as before. The browser preview follows the same curve (shared case `spec-tests/curves/autotune.json`).
- Migration: none.

## `scratch` mix and depth follow curves (2026-12-01)
- The `mix` of the scratch block can be an `auto(...)`, `lfo(...)` or `env(...)` curve, followed at every sample, and its `depth` too, read at the start of each step of the pattern (so it changes from step to step). Build and browser preview agree exactly (parity cases `scratch` and `scratch~curves`; the plain `scratch` case is new in the table too). Autotune amount follows in a later change.
- Migration: none.

## `delay` and `reverb` follow curves (2026-12-02)
- `time` and `feedback` of the delay can be an `auto(...)`, `lfo(...)` or `env(...)` curve. The echo is read through a moving pointer between two samples, so a moving time bends the pitch of the echo as a tape echo does and never clicks; once the time stops moving the echo is back at the pitch of the sound. With `sync` the time is not read.
- `size` and `decay` of the reverb can be curves. The decay follows every sample; the size gives each comb of the room a new length every 512 samples, and the comb fades from its old length to the new one, so the room grows and shrinks without a click. While the size moves, the tail drifts in pitch a little (measured: a full sweep from 10 to 100 in two bars of a second lowers a 440 Hz tail by about 5 %).
- Migration: none (a curve that holds one value gives the fixed sound, sample for sample).

## `peq` q follows curves (2026-12-02)
- The `q` of every band of the peq (`band1_q` ... `band6_q`) can be an `auto(...)`, `lfo(...)` or `env(...)` curve, like its frequency and gain: the coefficients are worked out again every 32 samples, so a wide bell can narrow into a sharp peak while it sweeps.
- Migration: none.

## `vocoder` follows curves (2026-12-02)
- `low`, `high`, `width` and `shift` of the vocoder can be an `auto(...)`, `lfo(...)` or `env(...)` curve: the bands are tuned again every 32 samples and keep their state, so a moving band does not click. `sibilance`, `mix` and `gain` follow their curves at every sample.
- The level of the vocoded sound is still matched to the carrier over the whole take; a curve of `gain` is put on top of that.
- Migration: none (without a curve the vocoder is byte for byte as before).

## `ringmod` mix, wobble_rate and wobble_depth follow curves (2026-12-01)
- The `mix`, `wobble_rate` and `wobble_depth` of the ringmod block can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample, in the build and in the browser preview (parity case `ringmod~curves`, exact). The wobble adds up its rate from the start of the song, so a range builds like the whole song and the wobble changes speed without a jump. The `frequency` curve was followed by the build already and still is (the preview leaves that to the build). Autotune amount and scratch follow in a later change.
- Migration: none.

## `eq`, `peq`, `filter` and `deesser` follow curves (2026-12-02)
- `eq`: `low`, `mid` and `high` can be an `auto(...)`, `lfo(...)` or `env(...)` curve, followed at every sample; `low_hz` and `high_hz` too, read every 32 samples.
- `peq`: the frequency and the gain of every band (`band1_hz` ... `band6_gain`) can be curves; the coefficients of a band are worked out again every 32 samples.
- `filter`: `lfo_depth` can be a curve (every sample); with a `model` (the filter 2.0) `drive`, `gain` and `vowel` can be curves too (every 32 samples).
- `deesser`: `frequency` can be a curve (every 32 samples).
- The state of every filter is kept while its values move, so a sweep has no steps and no clicks.
- Migration: none (without a curve every block sounds byte for byte as before).

## `gate` threshold, attack, hold and release follow curves (2026-12-02)
- The `threshold`, `attack`, `hold` and `release` of the gate block can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample, in the build and in the browser preview (parity case `gate~curves`). Without a curve the gate sounds byte for byte as before. Follow, trim, duck and granular follow in later changes.
- Migration: none.

## `compressor` ratio, attack, release and makeup follow curves (2026-12-02)
- The `ratio`, `attack`, `release` and `makeup` of the compressor block can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample, in the build and in the browser preview (parity case `compressor~curves`). Without a curve the compressor sounds byte for byte as before. The threshold already followed curves. Gate, follow, trim, duck and granular follow in later changes.
- Migration: none.

## `chorus`, `flanger` and `phaser` depth and period follow curves (2026-12-01)
- The `depth` and `period` of chorus and flanger and the `period` of phaser can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample, in the build and in the browser preview (parity cases `chorus~curves`, `flanger~curves`, `phaser~curves`, all exact). With a period curve the sweep adds up 1 / period per sample from the start of the render, so it speeds up and slows down without a jump; without a curve the sweep is as before, byte for byte. Ringmod, autotune amount and scratch follow in a later change.
- Migration: none.

## `tremolo` rate, depth and phase follow curves (2026-12-01)
- The `rate`, `depth` and `phase` of the tremolo block can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample, in the build and in the browser preview (parity case `tremolo~curves`, exact). The phase adds up the rate from the start of the song, so a range builds like the whole song and the pulse changes speed without a jump. With a tempo `sync` the rate stays the note value. Chorus, flanger, phaser, ringmod, autotune amount and scratch follow in later changes.
- Migration: none.

## The browser preview follows the curves of volume, width and distortion (2026-12-01)
- `left_gain`/`right_gain` of `volume`, `width` of `width` and `drive`, `level` and `mix` of `distortion` follow `auto`, `lfo` and `env` curves in the browser preview as in the build (`web/lib/curve-reader.mjs`); the conformance table of the preview (`dsp-vectors.json`) has a case for each (volume `-77.6 dB`, width `-85.2 dB` exact, distortion `-43.4 dB` close). Still without a curve in the preview: convolution mix/level and the gain of piano, sampler and sequencer.
- Migration: none.

## `distortion` drive and level, `convolution` mix and level follow curves (2026-12-01)
- The `drive` and `level` of the distortion block and the `mix` and `level` of the convolution block can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample (the drive is worked out again only where its hundredth of a dB changes). AMP2265 no longer warns for them. The browser previews of these blocks do not follow the curves yet.
- Migration: none.

## The gain of the instruments follows curves (2026-12-01)
- The `gain` of `gm`, `piano`, `bass`, `guitar`, `sampler` and `sequencer` can be an `auto(...)`, `lfo(...)` or `env(...)` curve, followed at every sample (`GainCurve`: the instrument is rendered at the default gain and the curve is applied to its audio afterwards, in dB relative to that default, so a curve that stays at the default gives the same sound). Before, such a curve was ignored. `synth`, `delay-llama`, `miauw`, `speech` and `volume` followed it already. AMP2265 no longer warns for these. Also `left_gain` and `right_gain` of `volume`, `width` of `width` and `mix` of `distortion` follow curves (per sample). `level` and `drive` of effects and the mix of convolution, ringmod and vocoder are not done yet.
- Migration: none.

## `speech` `pitch_range` and `pause_scale` follow curves per phrase (2026-12-01)
- With a curve on `pitch_range` or `pause_scale` (flite engine, text mode) the text is split into phrases at `. , ? ! ; :` and line breaks, and the curve is read at the start of each phrase (`"follows": "phrase"` in the template): a rising `pitch_range` makes later phrases more sing-song, a rising `pause_scale` makes the gaps between later phrases longer. The phrases are spoken one after the other, so the intonation starts again at each of them; a plain number is spoken as one text as before.
- Migration: none (without a curve the speech is byte for byte as before).

## `speech` follows curves (2026-12-01)
- The `gain` of the speech block can be an `auto(...)`, `lfo(...)` or `env(...)` curve, followed at every sample. `rate`, `pitch_hz`, `brightness` and `fit_max_rate` can be curves too, read where the speech starts (text mode) and at the start of each word (words mode; `pitch_hz` is the reference of the notes). `pitch_range` and `pause_scale` follow in the next change (per phrase). They change through the song, not inside one word. Before, such a curve was a number error (AMP5351) or ignored. AMP2265 no longer warns for them. Speech is made on the server: no browser twin.
- Migration: none (songs without a curve are byte for byte as before).

## `miauw` follows curves (2026-12-01)
- The number parameters `resonance`, `vibrato`, `gain`, `meow`, `bend`, `speed`, `chorus` and `noise` of the miauw block can be an `auto(...)`, `lfo(...)` or `env(...)` curve, followed at every sample; `glide`, `attack` and `decay` are read at the start of each note, so they change through the song and not inside one note. Before, such a curve was written but never heard. AMP2265 no longer warns for them. The cat is made on the server, so there is no browser twin.
- Migration: a song that wrote such a curve now sounds as written; a song without a curve is byte for byte as before.

## `delay-llama` follows curves (2026-12-01)
- Every number parameter of the delay-llama block can be an `auto(...)`, `lfo(...)` or `env(...)` curve, in the build and in the browser preview: `vibrato`, `vibrato_rate`, `breath`, `detune`, `spread`, `echo`, `gain` and `leveler` follow every sample; `glide`, `attack`, `decay`, `sustain` and `release` are read at the start of each note, so they change through the song and not inside one note. Before, these curves were written but never heard (a song such as Meowtal writes them). AMP2265 no longer warns for them.
- Migration: a song that wrote such a curve now sounds as written; a song without a curve is byte for byte as before.

## The `follows` key of a template parameter (2026-12-01)
- A number parameter that follows `auto`, `lfo` or `env` declares it in its template with `"follows": "sample"`, `"block"` or `"note"` (how often the curve is read; `note` means at the start of each note, so it changes through the song and not inside one note). AMP2265 now reads this declared table. One curve reader (`CurveReader`, `web/lib/curve-reader.mjs`) turns the text into a value per sample, with a shared corpus. Declared today: `synth` `cutoff` and `gain`.
- Migration: none.

## `synth` cutoff and gain follow `auto`, `lfo` and `env` curves (2026-12-01)
- The low pass of the synth block takes its cutoff from an `auto(1:200, 5:6000)`, `lfo(2, 400, 4000)` or `env(...)` curve at every sample, and the `gain` of the synth follows a curve in dB the same way (applied to the sum of the notes), in the build and in the browser preview. Before, both were read as one fixed number and the curve was ignored. AMP2265 still warns for the other synth parameters (`attack`, `decay`, `sustain`, `release`, `detune`) and for a control expression.
- Migration: a song that wrote a curve on a synth cutoff or gain now sounds as written; a song without a curve is byte for byte as before.

## A curve on a parameter that does not follow curves: AMP2265 (2026-12-01)
- New warning: `auto(...)`, `lfo(...)`, `env(...)` or a control on a number parameter whose template does not say `automatable` is ignored by the build (the sound never moves). Found by it: `cutoff` and `gain` of `synth`, and `vibrato`, `breath` and `detune` of `delay-llama`. For a cutoff the hint says to put a filter block after the synth. The table is the `automatable` flag of the templates: 13 of 264 number parameters follow curves today.
- Migration: none (a warning).

## A note, a curve point or a drum song beyond its block: AMP2264 (2026-12-01)
- New warning: a block placed with `at` and `for` counts bars from 1 inside itself, so `auto(5:200, 7:2000, 9:200)` in a filter at bar 5 for 4 bars has its points outside the block, and a clip at bar 5 for 4 bars whose notes are in bars 5 to 8 is cut. The warning names the bar and the length of the block, for the notes of a clip (or of the clip that feeds the block), the points of an `auto(...)` curve of any parameter, the `song` of a drums or drum-voice block and a pattern lane with more steps than the block has. A point on bar length + 1 closes the curve and is fine.
- Migration: none (a warning; the build is as before).

## `drum-voice` and `.ampledrum` (2026-12-01)
- Behind the instrument-depth switch: the `drum-voice` block makes drums from oscillators and noise. Each `voice <name> { preset ... }` section starts from a preset (808, 909, chip and odd ones) and changes what differs; its pattern plays as `drums` plays a kit. Its voices can live in a `.ampledrum` file (`file drums/kit.ampledrum`; a song voice wins over one of the same name); `ample drum-voice extract` writes them to a new file and `ample drum-voice embed` brings them back, to the same text. A lane without its voice is AMP2109; a word a section option does not take is AMP1125.
- Migration: none (a new block).

## Sections in the editors (2026-12-01)
- Behind the instrument-depth switch: hover, completion and go-to know the section at the cursor. Hover shows the path of a section or an option (`osc1.unison.voices`) and its doc; completion inside a section offers only its options and inner sections (and the next number, `osc 3 {  }`); go-to jumps from a path written as a value (`to filter1.cutoff`) to the section or the option. A template may list the options of a section (`"options"` in `"sections"`, now in the template schema with `sectionsSince`); an option the list does not hold is AMP1125.
- Migration: none (no shipped template takes sections yet).

## `filter` 2.0: models, types, slopes (2026-12-01)
- Behind the instrument-depth switch: `filter` takes `model clean|ladder|diode` and with it the filters of the voice engine: the types `peak`, `allpass`, `lowshelf`, `highshelf`, `comb+`, `comb-`, `formant`, the slopes 6 and 18, and `drive`, `gain`, `vowel`. The template is at version 2.0. New errors: AMP2106 (a 2.0 word in a filter without a model, or a model in a block pinned to 1.x) and AMP2107 (a type the model cannot do, or an unknown model).
- Migration: none; a filter without a model is the 1.x filter, byte for byte.
- Level at high resonance (owner decision, 2026-12-01): every model stays below full scale on a loud full sweep at resonance 100 %. The clean model stays linear and still rings by itself at 100 %, but a resonant low-pass or high-pass is turned down as the resonance rises, to about -2 dBFS at 100 % (it was up to +21 dBFS); the ladder gives back half of its feedback loss and the diode none of it as the resonance rises. The peak above the passband is unchanged.

## Drum roll velocity (2026-12-01)
- A roll step of a drum grid takes a velocity step: `r3-10` (every next hit 10 softer), `r3+10`; the drum helper `ratchet(n, where=, velocity=)` writes it (the ratchet rule of the note pipelines).
- Migration: none.

## `sampler` ties join|restrike (2026-12-02)
- New parameter `ties` of `sampler`: `join` (the default) makes the pieces of a note tied over a bar line one strike (#1648, a bug fix of the documented `;tie=` notation, so no new block version); `restrike` strikes every piece again, the sound before the fix. Browser preview: the same.
- Migration: none (`ties restrike` keeps the old sound of a song).

## Drum chance with a percent sign (2026-12-01)
- A step of a drum grid writes its chance with a percent sign: `x?30%` (owner decision); `x?` alone is 50 %; `x?30` without `%` is the error AMP2105.
- Migration: write `%` after the number; no song in the repository used a number after `?`.

## `swing` on played notes and triplet grids (2026-12-01)
- `swing(amount, grid)` now swings a note that is near a grid point (within a quarter of a step, for example after `humanize`) by the parity of that point, and computes a note value like `1/12` exactly; before, only notes exactly on a grid point were swung and `1/12` was rounded to whole micro-beats, so most triplet notes were missed.
- Migration: a pipeline that swings notes near (not on) the grid now gives other notes; nothing in the repository did.

## AMP2103: a flite setting next to another engine (2026-12-01)
- The speech block refuses `voice`, `pitch_range`, `lead_trim`, `pause_scale`, `brightness`, `lexicon` and `spell` when its engine is not `flite` (the engine is `humanico` when none is written); the build says AMP5351. The check now says it as the static error AMP2103, at the line of the setting. A value that equals the default of the template (a new block carries `voice kal16`, `pitch_range 11`) is no setting. Nothing else changes.
- Migration: none.

## The chord mark `;chord=N` and one table of note marks (2026-12-01)
- Note tools plan NT19a. Notes that start together carry `;chord=N` (set by `chords(...)` and by the entry rule of a pipeline); the steps that group by chord use it and fall back to equal start when it is missing. Rules for every step are in section 4d of the note pipelines page. The marks are one table per language (`NoteMarks.Known` / `NOTE_MARKS`: written order and what a copy does: keep, drop, renumber); a mark that is not in the table is kept by every step and by copies. `NoteMarks` (C#, new file) and the functions in `web/lib/note-pipeline.mjs` are the one place; `SetExt` and the tie of a copy use the table too.
- Changed once: the resolved notes text of a pipeline whose notes start together gets `;chord=N` (a `chords(...)` source too), so a take that is made from such a text is rebuilt once; the sound is the same because the engine ignores marks it does not read. Corpus cases that changed: only that text (44 cases), and the cases of the AMP2101 hint, which now keep the chord together instead of warning.
- Retired: the hint AMP2101 (NT15) said to put a chord step before `strum`, `humanize` or `swing`. With the mark the order does not matter, so the code is retired (a reserved entry in the catalogue, the invalid example is removed).
- Migration: none.

## Per note step provenance (2026-12-01)
- Note tools plan NT18, part 1. `PipeResult.NoteSteps` (C#) and `noteSteps` (JavaScript) list, for every written note entry of the result, the step that made or last moved it; see section 4c of the note pipelines page for the texts. Set by `echo`, `ratchet`, `strum`, `chance`, `scale` and `snap`; the shared corpus has an optional `steps` expectation that both evaluators check. In memory only (`PipeNote.Step`, like the note origin): not written, hashed or compared.
- Migration: none.

## Hint AMP2101: a chord step after a step that moved the chord (2026-12-01)
- Note tools plan NT15. In a pipeline, `strum`, `arp` or `chance(..., per=chord)` after `strum`, `humanize` or `swing` gets the info diagnostic AMP2101 (symbolic id `chord-order`) with the advice to put the chord step first: those three change when the notes of a chord start, so a later step reads the moved notes as separate chords. It is a static check of the order of the steps (no evaluation), done in both evaluators (`NotePipeline.CheckChordOrder`, `checkChordOrder`) and in the shared corpus (`warnings`). It only looks at the steps of one pipeline written in a clip; a helper that applies steps on its own is not followed. Nothing changes in the notes.
- Migration: none.

## Drum voice lines (2026-12-01)
- In a `drums` block, a line `voice = helpers` (note tools plan NT12) makes the steps of a voice: `grid`, `euclid`, `every`, `on`, `off`, `roll`, `rotate`, `shift`, `reverse`, `invert`, `density`, `mutate`, `humanize`, `accent`, `strength`, `crescendo`, `decrescendo`, `swing`, `chance`, `ratchet`, `flam`, `choose`, `variation`, combined with `|`, `+` and `then`. It is evaluated into the grid of NT11; AMP2102 when it cannot be.
- Migration: none (such a line was an unknown parameter, AMP2003).

## `echo` transposes in scale steps (2026-12-01)
- `echo(time, count, decay=, transpose=Nstep, key=, mode=)` (note tools plan NT16). Written with the unit `step` (or `steps`) `transpose` counts tones of a scale and the scale is named by `key=` and `mode=` (the same words as `scale(root, mode)`): the pitch of the note first goes to the nearest tone of the scale (a tie goes down), repeat k then sounds `k*N` tones away; the octave follows (7 steps are an octave in a seven tone scale). Without the unit it is semitones as before, and `key`/`mode` without the unit are refused. The result is clamped to 0..127. Why a unit and two named arguments: the language has no scale context to reuse, a unit says plainly what the number counts, and `key`/`mode` are the words `scale` and `snap` already use. One shared rule: `NoteTheory.StepPitch` (C#) and `stepPitch` (JavaScript).
- Migration: none.

## `collide=` on `scale` and `snap` (2026-12-01)
- `scale(root, mode, snap=, collide=keep|drop|next)` and `snap(root, mode, collide=)` (note tools plan NT14). The chord is the notes with the same start. `keep` (the default, and what happened before: the same notes, so existing takes do not change) leaves two notes that landed on one pitch; `drop` keeps the loudest of them (the first when equally loud); `next` goes through the chord from its lowest original pitch up, and a note that lands on a taken pitch moves to the next free tone of the scale above, or is dropped when that would pass 127. One shared rule on top of `NoteTheory.SnapDelta`: `NotePipeline.ResolveCollisions` (C#) and `resolveCollisions` (JavaScript).
- Migration: none.

## Note tool `unique` (2026-12-01)
- `notes |> unique()` (note tools plan NT13): notes with the same start, pitch and length are one note. The loudest stays with its own marks (pan, tie, bend ...); with equal loudness the first one in the order it came in. The other notes keep their order. One shared rule: `NotePipeline.Unique` (C#) and `uniqueNotes` (JavaScript).
- Migration: none.

## Embed and extract of a sequence in the native Studio (2026-12-01)
- The text edits of `sequence { }` (embed a file, read, replace, extract to a file) are `EmbeddedSequence`, which both Studios use since 2026-12-22 (`docs/song-edits.md`, the cases are in `spec-tests/song-edits/kept.json`). One difference was closed: a sequence file with Windows line endings no longer brings a carriage return into the song when it is embedded. Nothing in the language changes.
- Migration: none.

## Random curves in `curve` (2026-12-01)
- `curve` accepts `random(rate, low, high, seed=N)` (sample and hold) and `walk(rate, low, high, step, seed=N)` (a wandering value; every `rate` it moves by at most `step`, kept from `low` to `high`) next to `auto`, `lfo` and `env` (note tools plan NT7). `rate` is a number of bars (decimals allowed) or seconds (`0.5s`), at most 8192 points up to bar 257; `low`, `high` and `step` are whole numbers in the unit of the curve; the seed is required (AMP5371 when missing or malformed). Every value is an addressed draw of the seed model (`curve.random` / `curve.walk`, the explicit seed), so the engine (`RandomCurves.Points`) and the browser (`web/lib/random-curves.mjs`) give the same curve. Only the `curve` block reads these; other parameters still take auto, lfo and env.
- Migration: none.

## New block `strum` (2026-12-01)
- `strum` (MIDI effects, note tools plan NT5): notes in, notes out, like `arpeggiator`. Parameters `enabled`, `spread` (0 to 4000 thousandths of a beat, default 120), `direction` (`down`, `up`, `alternate`) and `loose` (`off`, `on`: a seeded wobble of up to a quarter of the gap, from the seed of the block). The delays come from the same function as the pipeline step (`NotePipeline.StrumDelays`); the browser preview is `web/lib/clientside-midi-strum.mjs`, tested against the engine with the same expectations.
- Migration: none.

## Note tool `strum` step (2026-12-01)
- `notes |> strum(spread, direction=down|up|alternate, seed=)` (note tools plan NT5): the notes that start together (a chord) start one after the other. The first note is not delayed, the last is delayed by `spread` (0 to 4 beats), the others evenly in between; a delayed note keeps its end (its length shrinks, to 1 micro-beat at least). `down` starts with the lowest pitch, `up` with the highest, `alternate` swaps for every chord that has more than one note. Without `seed` the strum is exact; with a seed every note but the first moves by up to a quarter of the gap either way (never before the first note). One shared rule: `NotePipeline.StrumDelays` (C#) and `strumDelays` (JavaScript), which the `strum` block uses too.
- Migration: none.

## Note tool `swing` (2026-12-01)
- `notes |> swing(amount, grid=1/16)` (note tools plan NT3): a note on an odd step of the grid comes later by `amount` (0 to 60% of a step); the swing of a `drums` block (`swing` and the voice option `@s`) now calls the same function, with the same bytes as before (pinned by the drum digests of `ToneHitTests` and `SampleSetHitTests`).
- Migration: `swing` is now an operator name, so a helper called `swing` is refused: rename it. No song in the repository used the name.

## Note tool `echo` (2026-12-01)
- `notes |> echo(time, count, decay=60%, transpose=0)` (note tools plan NT4): after every note, `count` (1 to 64) repeats follow, one every `time` (a length). Repeat k keeps the note's length but at most `time`, has the velocity of the one before times `decay` (0 to 1 or a percent; rounded half up, never below 1) and sounds `k * transpose` semitones away (clamped to 0..127); a tie of the note is dropped. The span grows to whole bars to hold the repeats. Refused before it runs when the result would pass the note limit. One shared rule: `NotePipeline.Echo` (C#) and `echoNotes` (JavaScript).
- Migration: `echo` is now an operator name, so a helper called `echo` is refused: rename it. The examples and tests that used it now call their helper `cascade`; no song in the repository used the name.

## Note tool `scale` as a step (2026-12-01)
- `notes |> scale(root, mode, snap=nearest|up|down)` (note tools plan NT2) puts every note on a tone of the scale. nearest: the closest tone, a tie goes down (the same as `snap(root, mode)`); up: the first tone at or above; down: the first at or below. A note pushed past 0 or 127 moves one octave back, so it stays on the scale. At the start of a pipeline `scale(...)` is unchanged (a run up a scale). The modes come from the one table `NoteTheory.Scales` / `SCALES`, so a new mode is one row. One shared rule: `NoteTheory.SnapDelta` (C#) and `snapDelta` (JavaScript); `snap` uses it too, with the same results as before.
- Migration: none.

## Note tool `ratchet` (2026-12-01)
- Pipeline step `notes |> ratchet(n, where=, velocity=)` (note tools plan NT6): split each picked note into `n` (1 to 32) even repeats that fill its length exactly; `where` is a pattern of `x` and `.` that cycles over the notes in time order; `velocity` is the change per repeat (-126 to 126, result kept in 1..127). A tie of the note is dropped so every repeat is struck; a note shorter than `n` micro-beats stays as it is. Refused before it runs when the result would pass the note limit. One shared rule: `NotePipeline.Ratchet` (C#) and `ratchetNote` (JavaScript), also used by the roll step of a drums grid.
- Migration: none.

## Note tool `chance` (2026-12-01)
- Pipeline step `notes |> chance(p, seed=, per=note|step|chord)` (note tools plan NT1): keep each note with the chance `p` (0 to 1 or in percent), drop it otherwise. `per=step` decides once for all notes that start in the same sixteenth, `per=chord` once for all notes that start together. A seed is required. `chance(p, seed=)` as a value (1 or 0) is unchanged. One shared decision function: `NoteRandom.ChanceHit` (C#) and `chanceHit` (JavaScript); `thin` and the value `chance` use it too, with the same results as before.
- Migration: none.

## Other names for a block type: `meow` is `miauw` (2026-11-29)
- A template may list other names a song can write for its type (`"aliases"`); the parser reads them as the type, so everything after it (the build, the takes, the editors) sees one type. `meow cat { ... }` is the same block as `miauw cat { ... }` and gives the same take. The help card says "Also written as", and the editor completes both. Migration: none.

## New block type `miauw` (2026-11-28)
- `miauw`: notes in, a meowing cat out. Parameters `voice` (Molly, Milo, Luna, Bruno), `say` (nothing or one of the names), `attack` and `decay` (seconds), `meow`, `resonance`, `bend`, `vibrato`, `vibratoDelay`, `speed`, `chorus`, `noise`, `poly` (on/off), `glide` and `gain` (a level from 0 to 1, not dB). Migration: none.

## `private property` in audio components, and `dynamic property` (2026-11-19)
- A `private property` works in an audio component too (AMP2263 is retired): it is worked out when the instance is built, in the order written, and an instance cannot set it.
- `dynamic property name: Type = value` (also `private dynamic property`) marks a property whose value may differ between builds. A Notes component whose process reads one is a dynamic helper; the mark is in the semantic hash of a component that has it, and a component without it keeps its hash.
- The editor: the hover shows `private` and `dynamic` and says what they mean, the completion offers `private property` and `dynamic property`.

## A melody or chords clip is a note pipeline source (2026-11-17)
- `theme.notes |> shift(3beats)` and other pipelines may read a midi-clip written with `melody "..."` or `chords ...` (no `notes`): the source is the notes the clip plays, made by the same code as the build (`ClipShorthand`). Before, such a clip was AMP2028 ("has no notes to read"). A clip with neither notes, melody nor chords is still AMP2028. Songs that already checked clean are unchanged.

## Per-input mute and solo on mixer and bus (2026-11-13)
- New optional parameters `mutes` and `solos` on `mixer` and `bus`: one `on` or `off` per input, like `gains` and `pan` (`mutes off on`, `solos off off on`). A muted input is silent and keeps its gain; when any input has solo on, only the soloed inputs are heard; a mute wins over a solo. Songs without them are unchanged (migration: none). The block-wide `mute` and `solo` of `bus` are unchanged.

## Note pipelines and note bake (2026-10-26, draft)
- Musical types (docs/language/15-musical-types.md): every note operator parameter has a type (PitchClass, ScaleMode, Count, Octave, Velocity, Pitch, Probability, Interval, Duration, Window, Range, RandomSource); the typed catalogue is spec/note-ops.json v2. New spellings +7st, -1oct, 50cents, 25% and note names (C2) mean the same as the plain numbers (same recipe). New codes AMP2044 (wrong type), AMP2045 (quoted word), AMP2046 (missing unit), AMP2048 (fractional interval), AMP2049 (fixed span differs from the notes), AMP2050 (not whole), AMP2051 (unit of the wrong kind); AMP2047 is reserved. An instrument may say for auto and follows the notes that feed it.
- Seeds and randomness (docs/language/13-randomness.md): `stable("name")` namespaces derived by hashing from the master-seed, `.fork(...)`, explicit seeds, `random-seed()` that must be picked, addressed draws, `random`, `choose`, `chance`, declared `random-stream` clip lines with `name.next()`, the seeded operators humanize, randomize, thin, scramble and the generator walk, the generators chords and scale, the helpers clamp, fold, snap, keep and avoid; new codes AMP2038-AMP2043. Humanize now draws per note (addressed) instead of in order, so it gives other numbers than the first draft.
- More operators (reverse, stretch, legato, quantize, seeded humanize, repeat, arp, where, euclid as a source), named arguments, MIDI file blocks as a source, the limit of the song (settings notes.maxEvents) under the limit of the server, and AMP2037 (the pipeline may be too large).
- A midi-clip `notes` value may be a pipeline expression (`notes take.notes |> bars(1..=4) |> transpose(+12)`), with `editable { }` literals and `bake name { }` stages that store signed notes (inline or in a file). A part may be written `for auto` (the length of the notes). Plain literals are unchanged; new codes AMP1111, AMP2023-AMP2036, AMP5701. See docs/language/12-note-pipelines.md.

## Piano-roll ties (2026-10-18)
- Compact notes accept `;tie=0..2000000` to join bar-split sustains while keeping instrument routing inherited. Legacy nine-field ties remain valid;
  duplicate or conflicting tie identities are rejected. Expanded `tie-id` also works without explicit channel/bank/program.
- The built-in midi-clip renderer is version 4 so cached note output includes the new tie semantics.

## Render stream extension (implementation in progress; verification paused)
- Added the `render` port type, render outputs on audio sources, and `render_in` inputs on built-in audio effects. Effects may use their existing audio input or the render recipe input; both may be connected when one or both connections are disabled.
- Added AMP2020 for connecting both effect input modes while both are active. Source variants now retain ordered render recipes, materialize at audio boundaries, and record effect parameters and seeds in the plan. Full build, cache, UI and conformance acceptance remains in progress; testing is paused at the owner's request.
- Added `docs/examples/16-audio-vs-render/`, a self-contained song with matching EQ/reverb chains on ordinary audio and render paths, mixed for direct comparison.

## Added in MIDI M03 (2026-10-04)
- midi-clip is version 1.1 and accepts optional structured polyphonic notes as bar:beat:length:pitch:velocity entries. Beat values use integer microbeats internally with up to six decimal places in source; ties crossing bars are split. Existing chord and melody songs are unchanged.
- Added static diagnostic AMP2012 for malformed structured MIDI note entries. Migration: none; the new parameter defaults to empty.

## Added in MIDI M13 (2026-10-04)
- midi-clip retains imported note onset and duration in source PPQ ticks, including output metadata, while preserving readable beat fields.

## Added in MIDI M15 (2026-10-04)
- The MIDI file template exposes note, typed sequence and audio outputs. The midi-render template accepts sequence or note input and provides a SoundFont-backed audio conversion path.

## Added in MIDI M02 (2026-10-04)
- Added the `midi` source template for bounded `.mid`/`.midi` project files, deterministic track selection and `notes:midi` rendering, with a text warnings output.
- Added build diagnostics AMP5501–AMP5503 for invalid assets, unsupported exact note timing and missing track indices.

## 0.1 draft (2026-10-03)
- Added `mood-scene` (a stable `style:data` source) and `ace-music` (a live ACE-Step block with optional `lyrics:text`, optional `melody:midi`, optional `style:data` and `audio:audio`). `ai-voice` remains a live ACE-Step block with required lyrics and a vocal-only contract.
- Template parameters can now describe `modalEditor` and `multiline` property editing behavior. The display label and short documentation are also template data.
- Migration: existing `ai-voice voice` values retain their parameter name, but the UI calls it Vocal direction. Existing inline `lyrics text` values still render only when the linked file has no content; move new work into the Lyrics editor file.

## 0.1 draft (2026-10-02)
- First written specification: lexical rules, grammar, error recovery, types and ports, template rules, seeds and determinism, references, diagnostics and lint, formatting, versioning, maintenance.
- Data seeded from the clickable sketch: 14 templates, 31 static diagnostic codes (AMP1xxx, AMP2xxx, AMP5001, AMP5002), 9 lint rules, plus the runtime notices AMP5101 and AMP5102 (regeneration safety).
- Conformance corpus: 15 valid, 42 invalid (one per code and lint rule), 8 recovery, 10 format pairs, 7 round trip.
- Known gaps: the statement-style syntax of `../examples/`, `include` and imports, `.amplelrc`, inner graphs of groups, defining new block types (all in `../open-questions.md`).

## Added in chunk 94 (2026-10-03)
- New statement `use <module>[@version] as <name> { ... }` and the module file format (`module`, `param`, `input`, `output`); new static code AMP1110 and runtime codes AMP5320 to AMP5328; keyword `use`. Nothing that parsed before changes meaning (a block type called `use` did not exist). Migration: none.

## Added after chunk 98 (2026-10-03)
- `drums` is now 1.3 (S07): optional `choke` parameter (`open:hat,pedal`; rules separated by `;`) cuts a voice when a closing voice is hit, with a 7 ms fade. Sample folders may hold a `set.json` with `gain` (dB) and `tune` (semitones) for the whole set. Songs that say `drums ... stable@1.2` stay valid (the class is stable, not pinned). Migration: none.
- Sampler velocity layers (S05): sample files `name_v<L>_r<R>.wav` are layer L, round robin R; accents, strokes and note velocity choose the layer. `melody` notes take an optional third field, the MIDI velocity (`c4:1:110`, default 96, unchanged output). Round robins (S06) are chosen per hit from a separate seeded stream (no change to humanize bytes). Built-in drums, bass, piano and guitar renderers are version 2. Migration: none, folders without layer files sound the same.
- Template parameters can say how the property panel edits them: `kind` (text, number, choice, combo, seed, sampleset, file, pattern, channels) with `options`, `min`, `max`, `step`, `unit`, `placeholder`, `accept` and `count`. Parameters no longer start with made-up text; an empty value shows a placeholder. Migration: none, old values keep their meaning.
- Six audio effect templates (category Effects, `stable@1.0`): `eq`, `distortion`, `delay`, `reverb`, `compressor` and `filter`. Each has one required `in:audio`, one `out:audio` and an `enabled on|off` bypass. Integer arithmetic only, so they are bit-reproducible. Migration: none.
- `midi-clip` has an optional `melody` parameter (note name, octave, length in beats; `r` is a rest). When it is set, the clip plays the melody instead of the chords. Notes now carry `beat` and `beats`; the built-in piano plays them at that place and length (notes without them still last the whole bar). Migration: none.
- `lyrics` is now 1.1: the legacy inline `text` parameter is gone. The words live in the lyrics file, which the lyrics editor creates and names (`lyrics/<block name>.lyr`) the first time you open it. Migration: move old inline text into a lyrics file (`[bar N] words` per line) and set `file`; songs that still say `text` get AMP2003.
- `piano` is now 2.1 and `bass` 1.2: `set` can name a sample folder of the project (note-named WAV files, like the guitar), and both have a `gain` in dB. The built-in sounds are unchanged. Migration: none.
- `ai-voice` is now 0.10: the optional parameter `sing` (bars) says how long the voice sings. ACE fills all the time it is given, so a voice longer than its words repeats the last sounds; with `sing` the voice is made that long and the rest of the block stays silent (short fade at the end). Empty means the whole block, as before. Migration: none.
- `ai-voice` `sing` also takes the word `auto`: the voice is as long as the linked lyrics file needs (from the start of the block to the end of the last timed line; the last line gets as many bars as the one before it). The build replaces the word by the number, so the plan holds the real length.
- The lyrics file can hold section tags as lines of their own (`[Verse]`, `[Chorus]`, `[Outro]`). They have no bar, are not timed, are passed to ACE with the words and show as heading rows in the lyrics editor. Migration: none (such lines used to be reported as unreadable).
- `ai-voice` is now 0.11: the optional parameter `fit` (`off` or `stretch`). ACE tends to sing a little faster than the music and then runs out; `stretch` slows the voice down without changing its pitch so it ends where the lyrics end (at most 1.6 times as long). The factor is written into the take (`voiceStretch`). Default `off`. Migration: none.
- `ai-voice` 0.12 and `ace-music` 0.2: `steps` is empty by default, which takes the number of steps the chosen ACE model wants (turbo 8, sft and base 50). A block that says `steps` itself keeps that number. The model is a plugin setting (`synthModel`). Migration: none.
- New statement `settings { plugin.name value ... }` for the plugin settings of one song (new static code AMP1112 for a malformed line). The settings of a song are part of the plan of the blocks of that plugin, so choosing another ACE model or isolation gives a new take instead of the cached one. The plugin settings that were stored once per project (`.ample/plugin-settings.json`) are now only the defaults for new songs: a build reads the settings of the song, not those of the project. Migration: a song that relied on project-level settings needs a settings line (the plugin settings screen has "Use the project defaults" and "Apply and back" writes it).
- Plugins can report progress with sub-steps (`ctx.progress(fraction, step, stepFraction)`), shown as bars in the node editor; the server sends the event `build.block`. No change to songs.
- A song that lacks a setting its plugin marks as required fails its blocks with `AMP5370`, which names the setting and the project default; the node menu offers "Use the project default" (writes it into the song's settings line and builds again). New songs are made with **+ New song** (`POST /api/songs`) and start with the project defaults in their settings line. No change to existing songs.
- New effect block `duck` (stable@1.0, category Effects): the sound dips at every hit of a 16-step `pattern` (default every beat) by `depth` dB and comes back over `release` ms, like a sidechain pumping effect. Integer gain, deterministic. Migration: none.
- `ai-voice` `sing auto` also looks at the words: the length is the smaller of the lyrics timeline and an estimate from the text (about four syllables a second plus a breath per line), so a short text is no longer stretched over a long block. Voices with `sing auto` get a new take once.
- ACE plugin 0.5.1: a voice or music block that sits later in the song (`at 5 for 4`) is now made as long as its own bars and placed where the block starts; before, the sound began at the start of the song. Voice takes are made again once.
- ACE plugin 0.6.0: the setting `backend` (`server`, `cli`, `server-then-cli`) with `aceBinFolder` and `cliLmModel`. A plugin can mark settings every song must state itself (`x-songRequired`); a song that does not gets the editor warning `AMP2013` with a quick fix (the project default) and `AMP5370` when it is built. The example songs now state `acestep.backend server`. Migration: songs that use `ai-voice` or `ace-music` need `settings { acestep.backend server }` (the quick fix writes it).

# 2026-10-04
- Added the `midi` file block with project-contained inputs, deterministic track selection, canonical notes output and unsupported-event warnings.

# Language changelog

## Unreleased

### Changed
- A file without `ample N` (`AMP1118`): the first quick fix is now "Migrate to ample 3 (sound stays)"; "Add ample 3 (sound may change)" is the second. Writing the current version alone changed the sound of a measured song (peak -9.6 to -1.0 dBFS). A component file now has a migration too: the first fix is "Migrate to ample 3 (sound stays)" (`ample migrate <file.amplec>` does the same). It writes what the steps change into the calls of the process (an added `math="ample-legacy-v0.2.2"`, a cut `ratio=40` as `ratio=20`) and the `ample 3` line, and it checks that the file builds to the same graph; it never seals again and never removes the seal block (a changed call makes the seal Invalid). The first fix is "Add ample 1 (sound stays)" only when the migration is refused (a processor called twice in one statement, a call over several lines, or a file that does not build as it stands); the second is always "Add ample 3 (sound may change)".
- 36 block types (effects that compute their own curves, instruments, `import-audio`, `master`): new `math exact | ample-legacy-v0.2.2` (default `exact` in ample 3). `exact` makes the samples with AMPLE's own functions, so a song gives the same bits on Windows, Linux and arm64; `ample-legacy-v0.2.2` keeps the C library of the platform, as ample 1 and 2 played it. Migrating writes `math ample-legacy-v0.2.2` into every such block that says nothing (#2515).
- `drums`: new `feel all | ample-legacy-v0.2.2` (default `all` in ample 3). With the kit `ample-legacy-v0.1.32`, `humanize` now moves the hits of the built-in `beat-A` and `beat-B` too, as it moves a grid; ample 1 and 2 kept those beats on the step (#2601). `swing` follows the same rule, but every hit of the two beats is on an even step, so swing moves none of them. Migrating writes `feel ample-legacy-v0.2.2` into every drums block of that sound that humanizes; the song sounds the same.
- AMP2264 also warns for a curve point beyond a block that has no placement of its own and follows a placed one (an effect after an `import-audio ... at 3 for 1`): such a block is made on the bars of that block and counts from 1 where it starts (#2597). The build is as before; the language page now says so.

### Added
- The `import-amplet` block builds another song of the project as that song builds alone (its own `ample N`, tempo, meter and seeds) and plays its master or the output a block of it gives (`output pads.audio`). A change in that song gives a new take. Loops (`AMP5403`), more than 4 levels or 32 imports (`AMP5404`), a missing song (`AMP5400`), a song that cannot be built (`AMP5401`) and an output it does not have (`AMP5402`) are errors. See language page 07.
- `import-amplet` with `tempo song` builds the song at this song's tempo.
- `import-amplet` plays two outputs of the song as a stereo pair with `left` and `right`.
- `import-amplet` plays a part of the song: `bars a..b` or `section "Name"` of its view, cut from the whole song with no tail after the cut.
- A baked `import-amplet` block checks its `recipe` against the song it imports, without building it: a changed song gives `AMP5405` (info-like with `override`), a missing one `AMP5400`; the baked take plays in both cases.
- An imported song of an older `ample N` builds as it builds alone and the block says so (`AMP5407`, with the block types a step reads differently). The take keeps the song, its text hash, version, steps, seed, tempo and inner take as provenance.

### Breaking
- A song must state its version: a composition line without `ample N` is now the error `AMP1118`, no longer a warning (owner, 2026-12-14). Such a song does not build until it states one. The first quick fix writes the current version; the message says to write `ample 1` for a very old file, so it keeps its sound, and the second quick fix migrates it to the current version. Module and component files must state theirs too, on a line of their own (`ample 3`); the quick fixes are the same (the current version first, `ample 1` second, their reading until now). Every component file of the repository, the starter components and the demos now start with `ample 1`; a new component (Remix) or a module from MIDI writes the current version.

## AMPLE 3 (2026-12-13)
- The current version is `ample 3`; new songs, modules and the starter songs write it. An `ample 2` song plays as before: the build, Pulse,
  the live chain and the browser carry its blocks to ample 3 in memory with the steps below. Where a block reads differently in ample 3, the song
  gets the note `AMP1150` with the quick fix "Migrate to ample 3"; `ample migrate <file> --write` does the same.
- A block with sections reads as ample 2 or later, so the steps from ample 2 on reach it too (the ample 1 steps still do not).
- Migration: `ample migrate` writes the old reading into every block it changes, so the song sounds the same before and after.

### Sounds different from before
- `delay-llama`: new `limit clean | ample-legacy-v0.2.2` (default `clean` in ample 3). `clean` turns the voice down for a moment when a peak would
  pass -0.5 dBFS (at once, held 50 ms, back up over 400 ms), so the waveform keeps its shape. Ample 1 and 2 passed the output through a soft knee from
  -1.9 dBFS (tanh), which bent every loud peak and was heard as distortion on loud and high notes; `limit ample-legacy-v0.2.2` keeps that sound.
  A llama below -1.9 dBFS sounds the same in both. Migrating writes `limit ample-legacy-v0.2.2` into every delay-llama without `limit`, also one that is
  `enabled off` (whether the knee bends a peak is only known by rendering). An ample 2 llama whose peaks the knee bends by more than 1 dB gets the build
  warning `AMP5942`. A llama channel of a sequencer keeps the knee in every version (its sequence file is not migrated) until it says `limit=clean`.
- `distortion`: new `oversample 4x | ample-legacy-v0.2.2` (default `4x` in ample 3). `4x` shapes at four times the rate between two 97-tap
  low-pass filters, so the clipping folds far less back below 20 kHz (about 27 dB less on a sine). The block is 24 samples late; the build, the live
  chain and the browser preview compensate for that. Ample 1 and 2 shaped four points on a line without filters; `oversample ample-legacy-v0.2.2`
  keeps that sound sample for sample. Migrating writes `oversample ample-legacy-v0.2.2` into every distortion without a saturation model; the
  saturation models (density3, purestdrive, mackity, tube2, desk4, peaksonly) are not oversampled and sound as before.
- `midi`, `gm`, `midi-render`: new `meter song | ample-legacy-v0.2.2` (default `song` in ample 3). `song` counts MIDI notes in bars of the song's meter:
  the `notes` output of a midi block cuts its notes at the song's bar lines (three quarters in 3/4, three and a half in 7/8), so an instrument after
  `midi.notes` plays each note at its time, and a gm (or a midi-render fed notes) plays beat 2 of a 3/4 bar on beat 2. Ample 1 and 2 counted bars of
  four quarters in every meter: the notes of a midi block moved a beat later each 3/4 bar (and could land in the wrong bar), a gm squeezed four quarters
  of notes into a 3/4 bar. `meter ample-legacy-v0.2.2` keeps that. The same in 4/4, and the midi block's own audio is the same either way.
  Migrating writes `meter ample-legacy-v0.2.2` into every midi, gm and midi-render block without `meter`, only in a song that is not in 4/4.
- `bass`, `piano`, `guitar`: new `tuning exact | ample-legacy-v0.2.2` (default `exact` in ample 3). The sets growlybass/sustain, black-and-blue-basses (babyblue,
  darkblack) and black-and-green-guitars/green-electric hold a pitch 12 semitones under their file names (growlybass a2.wav is A1, 54.9 Hz); osiris-piano/upright holds a
  pitch 12 semitones above them (a4.wav is A5). `exact` plays the names at
  the pitch they hold: a piano block sounds a written note where it is written, a bass block one octave under it (as for every set). Ample 1 and 2 read the names as
  written, so a bass block sounded two octaves under the written note. A copy of such a pack in a folder of the project is known by the content of its wav files.
  Migrating writes `tuning ample-legacy-v0.2.2` into every bass, piano and guitar of such a set, and into every one that plays a folder of the project (the migration
  cannot read the files; the word keeps the old pitch for a folder that is not a copy). A sequencer channel keeps the old pitch until it says `tuning=exact`.
- Effects with `at`/`for`: new `crop own | ample-legacy-v0.2.2` (default `own` in ample 3). An effect placed `at 5 for 2` after a mixer, a bus, the master
  or a block they feed (an arranged sound, on the song's time) hears only bars 5 and 6 of it: its take is those 2 bars, and the mixer or master
  places it at bar 5. Ample 1 and 2 ignored the placement there and played over the whole input; `crop ample-legacy-v0.2.2` keeps that
  sound sample for sample. The window is part of the plan, so moving the effect makes a new take. Migrating writes `crop ample-legacy-v0.2.2` into
  every effect with a placement that reads an arranged sound; any other effect gets no line. An effect after a sound that is not arranged was
  already cut to its bars on 2026-12-09 and is not changed. Pulse plays it as the build does, except key, reverse, convolution, vocoder and follow, which it refuses with
  a reason; the browser preview plays the window of an effect it runs live (a gate on its input and output) and refuses one it plays from its built take.

## Block option `tail` (2026-12-13)
- `tail <length>` on any block: how far it runs on past its last note on purpose (bars, beats, s or ms; a time follows the song tempo). With `for N`,
  AMP2049 compares N with the notes plus the tail; with `for auto` the length is the notes plus the tail, rounded up to whole bars (also for a
  `midi-clip ... for auto`). It never changes the sound. A tail that is not a length is the error AMP2268. The master keeps its own `tail on|off`.
- AMP2049: the autofix writes the exact difference as `tail`; `for auto` is a suggestion, not an autofix. A span is derived through a pipeline over
  other clips (plain notes, chords or melody clips); a MIDI file, a component instance or anything dynamic stays unresolved and gives no hint.
- Migration: none. A song without `tail` parses and builds as before; a block with `for N` that differed from its notes keeps its AMP2049 info.

## New block `marbles` (2026-12-13)
- `marbles`: a MIDI effect after Marbles of Mutable Instruments (MIT). Optional input `notes` (each chord is a window to play in, its lowest note
  the root), output `notes`. Parameters `model` (coin, clusters, drums, independent, divider, three-states, markov), `rate` (1/4, 1/8, 1/16, 1/32),
  `t-bias`, `jitter`, `deja-vu`, `spread`, `x-bias`, `steps` (0 to 100), `deja-vu-on` (both, t, x), `length` (1 to 16), `scale` (major, minor,
  pentatonic, pelog, bhairav, shri), `range` (narrow, positive, full), `root` (0 to 127), `voices` (t1+t3, t1, t2, t3, all), `gate` (10 to 100),
  `velocity` (1 to 127) and `seed`. Strict choices (AMP2104). The same in every language version.
- Migration: none.

## An ignored option is a warning (2026-12-10)
- An option that exists in its block but has no effect in the chosen configuration is a warning, not an error: `speech { engine humanico  brightness 3 }`
  (AMP2103: the flite settings next to another engine), and the flat 1.x options or the 2.0 words that do nothing next to sections or without a model
  (AMP2106). The song builds and renders as if the line were not there. Under `strict` every such warning is an error. An option name that the
  block does not have at all is still an error.
- Migration: a song that had one of these lines was refused before; it now builds, and the line does nothing. Remove the line or make it work (see the hint).

## Sections inside a block are shipped (2026-12-10)
- The owner decided on 2026-12-10, until further notice, to ship without experimental gates: every implemented syntax feature is on in every
  build, also Remix. Sections inside a block (synth, sampler, drum-voice and the 2.0 effects) and the filter `model` no longer need
  `AMPLE_EXPERIMENTAL=sections` and give neither AMP6020 nor the note AMP6021. The older entries below that say "Experimental" describe how it was then.
- `AMPLE_EXPERIMENTAL` and the project setting `experimental` still work for a later feature; `sections` (or another shipped name) there is accepted
  and changes nothing, an unknown name is still the warning AMP6022.
- Migration: none. A song that already used sections sounds the same; a block without sections is its 1.x block as before.

## `bitcrusher` 2.0: `crusher { model ... }` (2026-12-10)
- The `bitcrusher` block takes sections: `crusher { model ample|bitglitter|derez5|pockey2 }` (default `ample`: the plain bitcrusher) and one section per model with the knobs of the Airwindows plugin of the same name, all 0 to 1: `bitglitter { input glitter output dry-wet }`, `derez5 { derez trim square bright bassis output }`, `pockey2 { defreq derez dry-wet }`.
- With a model, the flat `bits`, `downsample` and `mix` and the sections of other models are AMP2106; a model section without its model is AMP2106 too.
- Migration: none. A bitcrusher without sections, and one with `model ample`, sounds as before.

## `distortion` 2.0: `saturation { model ... }` (2026-12-10)
- The `distortion` block takes sections (instrument-depth switch): `saturation { model ample|density3|purestdrive|mackity|tube2|desk4|peaksonly }` (default `ample`: the plain distortion) and one section per model with the knobs of the Airwindows plugin of the same name, all 0 to 1: `density3 { density highpass output dry-wet }`, `purestdrive { drive }`, `mackity { in-trim out-pad }`, `tube2 { input tube }`, `desk4 { overdrive hi-choke power-sag frequency output-trim dry-wet }`.
- With a model, the flat `drive`, `mode`, `tone`, `level` and `mix` and the sections of the other models are AMP2106; a model section without its model is AMP2106 too.
- Migration: none. A distortion without sections, and one with `model ample`, sounds as before.

## `chorus` 2.0: `voices { model stereo-ensemble }` (2026-12-10)
- New choice `model` in the `voices` section of a chorus with sections: `ample` (the default, the moving chorus as before) or `stereo-ensemble`
  (the Airwindows StereoEnsemble). New section `stereo-ensemble` with `depth` (0 to 100 %, default 50 %) and `level` (0 to 100 %, default 100 %).
- With the model, the flat `depth`, `period` and `mix` and every other section are not read: writing one is AMP2106. A `stereo-ensemble` section
  without the model is AMP2106 too.
- Migration: none; the default model is unchanged, so every song plays as before.

## `reverb` 2.0: `room { model kcybercity }` (2026-12-10)
- `room { model kcybercity }` is the Airwindows kCyberCity, a 3264 seat arena (a 3 by 3 early-reflection network and a 6 by 6 feedback matrix), with a
  `kcybercity` section of the plugin's own knobs, each 0 to 1: `regen` (default 0.5), `position` (1) and `dry-wet` (0.5).
- With `model kcybercity` every other room option, every other section and the flat `size` and `mix` are the error AMP2106; so is a `kcybercity`
  section without the model.
- Migration: none.

## `reverb` 2.0: `room { model alien-spaceship }` (2026-12-10)
- `room { model ample|nectar|freeverb|alien-spaceship }`: `alien-spaceship` is the Airwindows kAlienSpaceship, with an `alien-spaceship` section of the
  plugin's knobs, each 0 to 1 (default 0.5): `regen`, `derez`, `filter`, `early`, `position`, `wet`.
- With `model alien-spaceship` every other room option, every other section and the flat `size` and `mix` are the error AMP2106; so is an
  `alien-spaceship` section without the model.

## `reverb` 2.0: `freeverb { flavour stk }` (2026-12-10)
- The `freeverb` section has `flavour jezar|stk` (default `jezar`) and `mix` (0 to 1, default 0.75). `stk` is the FreeVerb of the Synthesis
  ToolKit; it reads `mix` instead of `wet` and `dry`, and starts at room-size 0.75 and damping 0.25 when they are not written.
- `wet` or `dry` with `flavour stk`, and `mix` without it, are the error AMP2106.
- Migration: none.

## `reverb` 2.0: `room { model freeverb }` (2026-12-10)
- `room { model ample|nectar|freeverb }`: `freeverb` is Jezar's Freeverb, with a `freeverb` section of the original's knobs, each 0 to 1: `room-size`,
  `damping`, `width`, `wet`, `dry`, and `freeze` (off, on, a percent or a curve; from 50 % the room holds). Experimental (`AMPLE_EXPERIMENTAL=sections`).
- With `model freeverb` every other room option, every other section and the flat `size` and `mix` are the error AMP2106; so is a `freeverb` section
  without the model.
- Migration: none.

## `ample 1` is a warning (2026-12-10)
- A song that says `ample 1` always gets the warning `AMP1133` (it was an info, and only when some blocks read differently); a song without `ample N` gets `AMP1118` as a warning (was an info). Both are most likely a mistake. The quick fix "Migrate to ample 2" stays; a second fix writes `# ample-ignore <code>` above the composition line, which silences the warning. The sound and the build do not change; the warnings never fail `ample check`, also under `strict`.
- Migration: none.

## A placed effect reads the bars of its placement (2026-12-09)
- An effect (or any block that reads audio) with a placement of its own that starts at another bar than its input (`filter f at 17 for 8` on a sound from bar 1) now processes song bars 17 to 24 of its input and lasts its 8 bars. Before, it read the first 8 bars of its input's take (often silence) and ran as long as that take, so a song could run on at a loud level for the whole master tail.
- Migration: none in the text. Takes of such effects are made again (the shift is part of their plan); an effect placed where its input starts is unchanged.

## New block type `macro` (2026-12-09)
- `macro`: notes in, Plaits of Mutable Instruments out (stereo audio). Parameters `engine` (the 24 engines of the module: analog-filter, phase-distortion, six-op-1 to six-op-3, wave-terrain, string-machine, chiptune, analog, waveshaping, fm, grain, additive, wavetable, chords, speech, swarm, noise, particles, string, modal, bass-drum, snare, hi-hat), `harmonics`, `timbre`, `morph`, `decay` and `colour` (%), `pitch-env`, `timbre-env` and `morph-env` (-100 to 100 %, the attenuverters on the internal envelope), `mode` (ping, gate, drone, free), `output` (main, aux, mix, stereo), `voices` (1-8), `velocity` (%), `tune` (cents), `octave` (-9 to 4), `chord-set` (module, extended), the files `wavetable-bank`, `terrain` and `six-op-bank`, and `gain` (dB). `harmonics`, `timbre` and `morph` can be a curve. Inputs `engine-in`, `fm-in`, `harmonics-in`, `timbre-in`, `morph-in`, `trigger-in`, `level-in` (audio, optional).
- Migration: none (a new block).

## `speech` `level peak` (2026-12-09)
- New choice `peak` for `level` of `speech`: the loudest sample is brought to -3 dBFS before `gain`, for every engine. `matched` stays the default and `engine` is unchanged, so no song changes. Making `peak` the default would change every existing speech block and needs a new `ample N`; it is not done.

## `talkbox` (2026-12-09)
- New effect block `talkbox` (stable@1.0, category Effects): the sound on `audio` is made to speak by the voice on `modulator`. The voice is the output of any block, for example `from voice.audio -> modulator`; a block that feeds only the modulator is not heard. Options: `wet` (0 to 400 %, default 100, linear in amplitude), `dry` (0 to 400 %, default 0, linear: 100 % is 0.5), `swap` (`off` or `on`: the two inputs change roles), `quality` (0 to 100 %, default 100, the order of the analysis), `gain` (-36 to 24 dB, default 0), `level` (`matched`, the default: the voice is brought to a fixed average level first, pauses and single bursts not counted; `raw`: as it is), `limit` (`off` or `on`) with `ceiling` (0 to 30 dB above the average voice level, default 9 dB), `enabled`. The result lags the voice by about 16 ms.
- A missing `audio` or `modulator` input is the runtime error AMP5482. A talkbox that is its own voice is the cycle error AMP5250. The live preview and the segment planner refuse the block ("built, not live"); the block plays from its take.
- Migration: none.

## `speech` `tuning` (2026-12-09)
- New option `tuning concert|voice` for words mode. `concert` (default from ample 2): `reference_midi` is tuned to equal temperament with A4 = 440 Hz (note 69 = 440 Hz, note 60 = 261.63 Hz) unless `reference_hz` is written. `voice`: `reference_midi` is `reference_hz`, else `pitch_hz` (95 Hz for flite, 105 Hz for the other engines), as before. Notes outside the range of the voice are still sung an octave or more away.
- Migration: an ample 1 song gets `tuning voice` in each `speech` block with `mode words`, so it sounds the same. Text mode is not touched.
- Migration: an ample 1 song gets `tail off` in each `master` block without `tail`, so it ends at its last bar. From ample 2 a master without `tail` runs on until the sound is quiet.

## Names and versions of the built-in kits (2026-12-08)
- `kit 808 classic`, `kit 808 modern`, `kit 808 modern { version 2 }`, and for one voice inside the braces: `kit 808 modern { crash classic }`,
  `kit 808 { ride modern { version 2 } }`. The same text works in `fallback` and in the folders of `map`.
- `ample-circuit`, `808` and `909` have `classic` (the crash and ride of ample 1, version 1) and `modern` (the drum-voice presets `crash` and
  `ride-bow` at the loudness of the old ones, version 2). `chip` has only `classic`.
- No name: `classic` in ample 1, `modern` in ample 2 (chip: `classic`). No version: the version of that name for the song's ample N. A version alone picks
  the name that has it (`kit 808 { version 1 }` is classic). A name, version or voice the kit does not have is the warning `AMP1149` and plays the default.
- Migration: an ample 1 block writes the name it played (`kit 808` becomes `kit 808 classic`, also in fallback and map), so the song sounds the same.

## The expanded drum pattern: `pattern { }` (2026-12-08)
- In a `drums` block of an `ample 2` song, `pattern { }` holds one voice per line: `kick   x... .... x... ....  level -2 dB`. The steps come in groups
  (spaces or one `|` between them, no meaning), the options are words (`level`, `pan`, `swing`, `tune`, `muted`), `;` starts another voice on the line.
  It reads into the one-line pattern text, so both forms build the same bytes.
- New errors: `AMP1145` (two `|` in a row, with a fix), `AMP1146` (a line that cannot be read, an empty or unclosed pattern), `AMP1148` (`ample 1`).
- Migration: none; the one-line form stays as it is.

## `bus` and `mixer`: `fader` and `fader-curve` (2026-12-08)
- `fader` (0 to 100 %, default 100 %) and `fader-curve linear | nectar`, as on `volume`, on the sum of a bus or mixer; on a bus it multiplies `gain`.
  54 of 128 (42.19 %) with nectar is -15.14 dB. A curve or a control moves it in a straight line in knob space at every sample; a fade is AMP5371.
- A block without `fader` sounds as before; `fader 100 %` and `fader-curve` alone change nothing. Both work in `ample 1` and `ample 2`.
- Migration: none.

## A number without a unit where two kinds of unit are possible (2026-12-08)
- The start and length of `fade` and `crossfade` and of `fadein`/`fadeout` (bars or seconds), the import-audio `offset` and `crossfade`
  (seconds, beats, bars), trim `fadein`/`fadeout` (ms or %), the delay `echo` and `taps` times, the sampler `play` fit (ms, note value or bars),
  the chorus `lfo` rate (Hz, note value or bars) and the times of rewind events: a number without a unit keeps its meaning and gets the warning
  `AMP2116`, in ample 1 and 2, with a fix that writes the unit (`start 5 bars`). The fades now take `bar` and `bars`.
- Migration: none; the songs of the repository have their units written.

## `volume`: `fader` and `fader-curve` (2026-12-08)
- `fader` (0 to 100 %, default 100 %) multiplies `gain`; `fader-curve linear` (default) or `nectar` ((11^x - 1) / 10). Automation runs in a straight line in knob space at every sample; a fade on `fader` is an error (AMP5371).
- A block without `fader` sounds as before; `fader 100 %` and `fader-curve` alone change nothing.
- Migration: none.

## Check directives and `strict` (2026-12-08)
- `#ample-check: disable-line CODE`, `disable-next-line CODE`, `disable CODE` ... `enable CODE` switch warnings and notes off by code, with an optional reason after ` -- `.
  Errors are never switched off. New warnings: `AMP1010` (unknown verb), `AMP1011` (no code), `AMP1012` (an error or unknown code), `AMP1013` (switches nothing off).
- `strict on|off` in the composition line, `"strict": true` in the project settings (the song goes first): every warning counts as an error, and a directive needs
  a reason (`AMP1014`). A wrong value is `AMP1144`. A component or module file says `strict on|off` on a line of its own.
- `disable-next-line` covers the next line of code: blank lines and comment lines in between are skipped.
- Both work in `ample 1` and `ample 2`: they are comments or an opt-in setting. Migration: none; a song without them reads and sounds the same.

## Text after a number is refused in ample 2 (2026-12-08)
- `pan 20 30`, `pan 20abc!`, `pan 12.5.3`, `threshold -20 dB extra`, `cutoff 1 kHz 3`: the build read the number at the start and dropped the rest.
  In `ample 2` it is the error `AMP2114`; in `ample 1` the warning `AMP2115`. The options of sections are checked the same way, also for a unit
  they do not take (`AMP2113`, `AMP2099`).
- Migration: the number that was played is written, cut to the range (`pan 20 30` becomes `pan 20`), so the song sounds the same.

## A unit the parameter does not take is refused in ample 2 (2026-12-08)
- `pan 60 %` (pan has no unit) or `threshold -20 Hz` (threshold is in dB): the build read the number and dropped the unit. In `ample 2` it is the
  error `AMP2113`, with a fix that writes the number. In `ample 1` it builds as before, with the warning `AMP2099`.
- Migration: the unit is removed and a number outside the range is written as the limit the build played (`pan 60 %` becomes `pan 32`), so the
  song sounds the same. A number outside the range without a unit stays the warning `AMP2021` in both versions.
- The parameters that count in percent take the unit `%`: the mix of chorus, flanger, phaser and bitcrusher, flanger feedback, swing and humanize of drums and drum-voice, synth sustain, arpeggiator gate and quantize strength. `mix 50 %` and `mix 50` are the same sound.

## `sampler` 2.0: formant and shaper destinations (2026-12-08)
- `tracking { formant keep }`: a note away from the recorded pitch keeps its formants and its length (pitch synchronous overlap-add), also in loops, slices, zones and release zones. The default `move` reads the file faster or slower as before. Bends of the matrix and of a pitch curve still read faster or slower.
- With a `shaper` section, `mod N` can move `shaper.drive`, `shaper.bias` and `shaper.mix`, as in the synth 2.0; a shaper written at `mix 0 %` runs when a slot opens it.
- Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none. A song without these options sounds the same.

## `sampler` 2.0: `play` next to zones is refused in ample 2 (2026-12-07)
- A `play` section in a sampler with `zone N` or `sfz` sections did nothing: each zone plays its own file whole. In `ample 2` it is the error `AMP2106`;
  the browser preview refuses it too. In `ample 1` it is read as before (ignored). Migration: none, the sound does not change.

## Float takes between blocks: `takes float` (ample 2, 2026-12-08)
- A song asks for float takes on its composition line: `composition "song" { ample 2  takes float  tempo 120  master-seed 7 }`. Without it every take
  is 16-bit, also under `ample 2`, and the song sounds as before float takes. `takes float` needs `ample 2` (AMP1143); float is the only format (AMP1142).
- With `takes float` the takes of `mixer`, `bus`, `volume` and a `synth` with sections are 32-bit float: no 16-bit step and no clipping between those blocks. A quiet block followed by gain keeps the noise floor of one block at that level, and a peak above full scale between two blocks is kept for the next one.
- The mixer and bus of such a song add in float without the soft knee; only the master limits. The master rounds the float mix to 16 bits once, with TPDF dither (the same noise for a range as for the whole song).

## drums and drum-voice: one choke rule per line, self (2026-12-08)
- `choke` may be written on several lines, one rule each (`choke open: self, hat, pedal` and `choke crash: self`); they add up in their order, as the same rules in quotes separated by `;`. Spaces after `:` and `,` are allowed.
- `self` after the colon names the voice of its rule (`crash: self` is `crash:crash`). Before the colon it is an error (AMP2290); a voice with a rule on two lines is an error (AMP1109).
- A single unquoted rule and the quoted form read as before; the Studio writes the rules back on one line. The browser preview reads `self` as the build does.

## Float takes between blocks (ample 2, 2026-12-08)
- In `ample 2` the takes of `mixer`, `bus`, `volume` and a `synth` with sections are 32-bit float: no 16-bit step and no clipping between those blocks. A quiet block followed by gain keeps the noise floor of one block at that level, and a peak above full scale between two blocks is kept for the next one.
- The mixer and bus of `ample 2` add in float without the soft knee; only the master limits. The master rounds the float mix to 16 bits once, with TPDF dither (the same noise for a range as for the whole song).
- A block that reads 16 bits (most effects) reads a float take as the nearest 16-bit step.
- The browser preview of a `takes float` song mixes, sets volume and masters in float as the build does.
- Live play in the Studio (Fuse, Pulse): with `takes float` a `mixer`, `bus` and `volume` run live in float and a `master` limits and dithers a float mix
  as the build does, so their knobs turn live and the live sound is the build's, bit for bit when played from the start. Other songs play live as before.
- Migration: none. A song migrated to `ample 2` keeps 16-bit takes; adding `takes float` changes the sound at the level of the last bit (the dither) unless a
  take went past full scale or was quiet and raised later.

## A helper wins over a built-in step of the same name (2026-12-08)
- A call `voicing(0)` runs the song's own helper `voicing` when there is one, in every ample version: alone, as an argument of a step and as a
  range of `bars`, `beats` or `time`. The type check of a step does not read it, and the browser preview does the same.
- AMP2112 (warning) names the built-in step a helper hides. `bake` is a keyword and keeps its meaning.
- Migration: none. The ample 1 step that writes `ties=restrike` into `strum` and `humanize` leaves a call of a helper with that name alone.

## Curves on envelope and release times (2026-12-07)
- A curve (`auto`, `lfo`, `env`) on `synth` `attack`, `decay`, `sustain` and `release`, `sampler` `release` and `duck` `release` is read at the start of each note (for `duck`: each step of its pattern). `limiter` `release` is read every 512 samples. These no longer give the warning AMP2265.
- The live chain plays a `duck` with a release curve from its take. The live synth plays the plain values only, as for `cutoff`.
- Migration: none. A song without these curves sounds the same.

## Curves on feedback, ratio, threshold and knee (2026-12-07)
- A curve (`auto`, `lfo`, `env`) on `flanger` `feedback`, `ringmod` `ratio` (with `follow notes`), `deesser` `threshold` and `ratio` and `compressor` `knee` is read at every sample. These no longer give the warning AMP2265.
- A knee curve that leaves 0 dB uses the compressor law of a written knee for the whole take; a knee curve that stays at 0 is the plain compressor.
- The live chain plays such a block from its take. The browser preview of a ring mod that follows notes comes from the build, as before.
- Migration: none. A song without these curves sounds the same.

## `sampler` 2.0: slices from transients (2026-12-07)
- `slices { mode transients  sensitivity 60 %  gap 80 ms }`: a part starts at each hit of the played part (a drum loop), found on both sides of the file mixed. A hit is a rise of the energy in 5 ms over the 20 ms before it (7 dB at sensitivity 0, 1 dB at 100) no more than 40 dB under the loudest moment; `gap` is the shortest part; `count` is the most parts (the strongest hits win, 0: up to 36). Not with `points`, zones or `sfz`.
- Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: tune (2026-12-07)
- `tracking { tune -20 cents }`: cents added to the pitch of every note of the sampler, also to slices (which otherwise play at the recorded pitch) and on top of the `tune` of a zone. -2400 to 2400 cents, default 0.
- Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## Master target without normalize (2026-12-07)
- `target` on a `master` that no `normalize` block feeds is the warning AMP2111: target does not change the level. A `normalize` block that is off or behind a disabled `from` line does not count; a component that feeds the master does (its inside is not read). Every ample version.
- Migration: none; the sound does not change.


## `tremolo` autopan: saw shapes, dotted and triplet sync, pan law, width (2026-12-07)
- `shape saw-up` and `saw-down`; `sync 1/32`, dotted (`1/2d` to `1/16d`) and triplet (`1/2t` to `1/16t`) note values, also for the gate steps.
- `law linear` (the default, as before) or `law equal-power`: the square root of the linear gains, so the power of the two sides stays the same over the cycle (-3 dB in the middle at depth 100).
- `width` 0 to 100 % (default 100): a stereo input is narrowed to that width before it moves; 0 sums it to mono so the whole sound moves. A curve is followed at every sample.
- The wave follows the song: a range build has the phase of the whole song at its first bar.
- In `ample 1` the new words play as before (`saw-up` as `sine`, `1/8d` and `1/8t` as `off`).
- Migration: none.

## `delay` 2.0: `echo { mode alternate }` (2026-12-07)
- `mode alternate`: the first echo has the sides swapped, each further echo goes to the other side than the one before (a sound on one side: right, left, right). Experimental (sections).
- Other modes sound as before.
- Migration: none.

## `reverb` 2.0: `room { model nectar }` (2026-12-07)
- `room { model ample|nectar }` (default `ample`, the room as before) and a `nectar` section with the knobs of the measured reverb, each 0 to 1: `low-cut high-cut predelay size diffusion colour decay damping dry wet`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- Above `size 0.402` an early fill sounds between the first reflection and the first pass of the network, and the highs decay slower and start brighter (damping per pass), as measured at size 0.8; up to 0.402 nothing changes.
- With `model nectar` every other room option, every other section and the flat `size` and `mix` are the error AMP2106; so is a `nectar` section without the model.
- Migration: none.

## `compressor` mode nectar is the measured law (2026-12-07)
- `mode nectar` follows the compressor law measured in kit 38: a 0.4 ms power detector, the threshold read 1.25 dB lower, a 5.5 dB knee, and the gain smoothed with the attack and release (90 % back at the written release).
- With sections, `curve { type }`, `curve { range }`, the `detector` section and the `time` section are errors with `mode nectar`; a ratio under 1 is an error.
- A compressor with `mode nectar`, `reduction db` or a knee plays from its take in the live chain of the Studio and of the web page; the live compressor follows only the plain law.
- The browser preview of such a compressor high-passes its key above `keyFilter`, as the build does (it read the whole key before).
- Migration: a block with `mode nectar` sounds different and is built again. A block that also wrote a detector or time section must drop it.

## AMPLE 2: statements, quotes and `default` (2026-12-07)
- A `;` ends a statement (followed by a space, a tab, `}`, `;` or the end of the line): `mix 30 %; size 0.5` on one line, in a block body, a `use` body, a section and the composition line. In every version. Note marks (`60:100;tie=1`), a drum map (`36=kick;38=snare`), quoted text and the note language keep their `;`.
- In `ample 2` a `}` ends a statement: the text after it on the same line is read (issue 1815). In `ample 1` the text after a section's `}` is not read, as before, with the warning `AMP1140` and a quick fix.
- In `ample 2` free text (`direction`, `text`, files, patterns and the other free-text settings) is split at a `;` too; in `ample 1` it takes the rest of its line.
- In `ample 2` quotes around a whole value are not part of the value (`text "a; b"` is `a; b`).
- `default` is a reserved word in `ample 2`: `name default` is the template's default for that setting or section option. `"default"` in quotes is the plain word. It names no block and no section (`AMP1141`).
- `peq` band `type default` is now `type auto` (still the default); `type default` in `ample 2` reads as `auto` through the keyword.
- Migration: "Migrate to ample 2" writes text after a section's `}` as a comment, quotes free text that holds a `;` or a `}`, and quotes once more a quoted value of a block that passes its values on as written (`mood-scene` direction, the AI blocks), and renames a block or section named `default` to `default-1` with every line that reads it, and writes a value written `default` as `"default"` (the word ample 1 read), so the song sounds the same.

## `delay` 2.0: `taps` section (2026-12-07)
- `taps { count time gain-step pan pan-step pitch-step }`: exactly `count` copies of the sound, one every `time`, each `gain-step` lower, `pan-step` further (clamped at the side) and `pitch-step` higher than the one before; no feedback. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- A delay without a `taps` section, or with `count 0`, sounds as before.
- With taps, `feedback` and the `echo` options `mode`, `left`, `right`, `pan` and `count` are an error (taps does not use them); `echo { dry }` stays.
- Migration: none.

## `compressor` mode nectar keeps a written knee (2026-12-07)
- `mode nectar` used a knee of 3 dB whatever the block wrote. A written `knee` (1.x) or `curve { knee }` (2.0) now counts; `knee 0 dB` is a hard corner.
- A block with `mode nectar` and no knee sounds as before.
- **Sounds different from before:** the build read a written `knee` of the 1.x compressor as hundredths of a dB (`knee 3 dB` was 0.03 dB), while the browser preview read it in dB. Both now read dB. The flat `knee` is in no release, so there is no legacy option.
- Migration: none. A block that wrote both `mode nectar` and a knee other than 3 dB sounds different and is built again.

## Strum, drum voice lines and random curves (2026-12-07)
- `strum` keeps to the meter: a note it delays past the end of its bar moves into the next bar (before, every note was held below beat 4, so in 5/4 a delayed note moved earlier and in 3/4 it ran past the bar line).
- A drums voice line on a voice the pattern writes twice (`kick:x... kick:..x.`) replaces both lanes; a line that follows such a voice is AMP2102 (before, the check stopped with an internal error).
- `random` and `walk` take low and high from -2147483648 to 2147483647 in the build and the browser alike, and the middle of a very wide range is right.
- Migration: none.

## `synth` 2.0: a sample plays at the rate of its file (2026-12-07)
- **Sounds different from before:** a WAV of a `sample` oscillator or operator plays at the rate it was recorded at, whatever the rate of the song (#1839); before, a file at another rate played too high or too low. A file at the rate of the song sounds byte for byte as before. Never released: the synth 2.0 is not in ample-v0.1.32, so there is no legacy option.
- Migration: none.

## Convolution mix and level, and the gain of piano, sampler and sequencer, follow curves in the browser preview (2026-12-07)
- A curve on the `mix` or `level` of `convolution` and on the `gain` of `piano`, `sampler` and `sequencer` is now heard in the browser preview (and the live chain for convolution), as the build plays it.
- A curve that holds one value over the whole block gives exactly the samples of that value, in the build and in the preview.
- The browser preview of the built-in piano plays its fixed `gain` too (it was left out).
- Parity cases `convolution`, `convolution~curves`, `convolution~flat` and `piano~gain*`, `sampler~gain*`, `sequencer~gain*`. gm, bass and guitar have no browser twin.
- Migration: none.

## `duck`, `follow`, `trim`, `granular` and `distortion` follow curves (2026-12-07)
- These parameters can be `auto(...)`, `lfo(...)` or `env(...)` curves, in the build and in the browser preview: the `depth` of `duck`, the `threshold` of `trim` and the `tone` of `distortion` at every sample; the `threshold` of `follow` at every value of its gate (1000 a second); the `grain`, `density` and `scatter` of `granular` at the start of each grain.
- Parity cases `duck~curves`, `trim~curve`, `granular~curves` and `distortion~tone-curve`. In the live chain a duck with a depth curve plays from its take, as a curve on distortion or granular already did.
- Without a curve every block sounds byte for byte as before.
- Migration: none.

## AMPLE 2 (2026-12-07)
- The current version is `ample 2`; new songs write it. A song without `ample N` is read as AMPLE 1 and plays as before (info `AMP1118`). An `ample 1` song plays as before; when some of its blocks read differently in AMPLE 2 it gets the info `AMP1133`.
- Drum grids: in `ample 2` a digit right after `x`, `X`, `o` or `f` is the strength of that step (`x7` is one step at level 7). In `ample 1` the digit is a step of its own, as in 0.1.32 (`x7` is two steps). The check, the build, Pulse, the live chain, the browser preview and the step editors of Serendipity and the web read a grid in the version of its song.
- Drums kit: in `ample 2` a drums block without `kit` (and without `set`) plays `ample-circuit` (info `AMP1127`); in `ample 1` it plays the sound of 0.1.32, `kit ample-legacy-v0.1.32`, as it did.
- Humanize and quantize: new setting `meter` (`song`, the default, or `ample-legacy-v0.1.32`). In `ample 2` a moved note stays inside the song's bar; `ample 1` keeps four beats, as 0.1.32 did, whatever the meter.
- Choice words: in `ample 2` every block refuses a word that a choice does not take (AMP2104); in `ample 1` it plays as 0.1.32 read it (`spec/old-choices.json`), and fade, gm, guitar, miauw, midi and midi-render no longer refuse such a word in `ample 1`. Blocks and choices that came after 0.1.32 (drum-voice, ringmod, strum, sampler `ties`, filter `model`) refuse it in both.
- Sampler ties: in `ample 2` a sampler joins the pieces of a note tied over a bar line (`ties join`); in `ample 1` every piece strikes again, as in 0.1.32.
- Piano ties: `piano` has the choice `ties` (`join` or `restrike`). In `ample 2` the piano, built-in and from a sample set, joins the pieces of a note tied over a bar line (one strike, held for all the pieces, also when the note starts off the beat); in `ample 1` every piece strikes again, as in 0.1.32. A sample-set `bass` with slides plays every note as written, so it has `ties` (`join` or `restrike`) too and holds a tied note in `ample 2`; without slides the bass and the guitar play patterns (a note per beat, strums), so a tie changes nothing there.
- Synth ties: `synth` has the choice `ties` (`join` or `ample-legacy-v0.1.32`). In `ample 2` a tied piece goes on with the note when it starts within two samples of the note's end, so a note that starts off the beat holds over the bar line; in `ample 1` (and with `ties ample-legacy-v0.1.32`) only on the exact sample, as in 0.1.32. The same holds for a tied slide of the synth, a sample set, `gm` and `midi-render` (the last two have the same `ties` choice).
- Arpeggiator ties: `arpeggiator` has the choice `ties` (`restrike`, the default, or `join`). In `ample 2` a note tied over a bar line is one held note: the run goes on over the bar line and every step is struck. With `ties join`, and in `ample 1`, each piece is arpeggiated on its own and the steps of the tied piece carry the tie, as in 0.1.32.
- Strum and humanize ties: `strum` and `midi-humanize` have the choice `ties` (`join`, the default, or `restrike`). In `ample 2` the piece of a note tied over a bar line stays with its note: a strum does not strum it again and a humanize leaves it in place (the note before it keeps its end), so the note is held. With `ties restrike`, and in `ample 1`, the piece is moved like any other note and struck again, as in 0.1.32. The note pipeline steps `strum(...)` and `humanize(...)` take `ties=join|restrike` with the same rule.
- 1.x ranges: a compressor, chorus, gate or limiter without sections refuses a value outside its 1.x range in `ample 2` (AMP5351); in `ample 1` it is cut to the limit with the warning AMP2021, as in 0.1.32. The ranges: compressor ratio 1 to 20, attack 1 to 500 ms, release 5 to 2000 ms, makeup 0 to 12 dB; gate attack 1 to 200 ms, hold 0 to 1000 ms, release 5 to 2000 ms; limiter release 10 to 1000 ms, lookahead 1 to 20 ms; chorus depth 1 to 15 ms.
- Melody lengths: in `ample 2` a fraction after a melody note is a note value (`c4:1/8` is half a beat); in `ample 1` it is one beat, as in 0.1.32.
- Migration: `ample migrate <file>` (`--write` to write it) or the quick fix "Migrate to ample 2" of `AMP1118` and `AMP1133`. It writes `meter ample-legacy-v0.1.32` into humanize and quantize of a song whose bar is not four beats, the choice an unknown word was read as, `ties restrike` into a sampler, piano or bass without `ties` that a tied note can reach, `ties ample-legacy-v0.1.32` into a synth, gm or midi-render without `ties` that a note tied from after the first beat of its bar can reach, `ties join` into an arpeggiator without `ties` that a tied note can reach, `ties restrike` into a strum or humanize without `ties` that a tied note can reach, `ties=restrike` into the strum and humanize steps of a note pipeline in a song that can hold a tied piece, the limit for a 1.x value outside its range, `melody-lengths ample-legacy-v0.1.32` into a midi-clip whose melody has a fraction that is not one beat, `kit ample-legacy-v0.1.32` into a drums block that names no kit, and each such digit as `x` and the digit (`kick:x7..` becomes `kick:xx7..`, the same steps and levels) and sets `ample 2`. The song sounds the same before and after.

## `gate` 2.0 (2026-12-06)
- A `gate` with sections: `curve { ratio knee range hysteresis }`, `detector { mode window link lookahead }`, `key { low-cut high-cut listen }`, `output { mix }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- A key input and a `reduction` output (`control<dB>`, 1000 values per second). The threshold can be a curve; attack 0 to 200 ms, hold 0 to 4000 ms and release 1 to 4000 ms with sections.
- A gate without sections sounds as before. Its template version is 2.0, so an unpinned gate block is built once more.
- Migration: none.

## `limiter` 2.0 (2026-12-06)
- A `limiter` with sections: `input { gain }`, `time { attack hold auto-release curve }`, `curve { knee }`, `detector { true-peak oversample link }`, `clip { amount shape }`, `key { low-cut high-cut listen }`, `output { mix auto-gain }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- A key input and a `reduction` output (`control<dB>`, 1000 values per second). Release 1 to 4000 ms and look-ahead 0 to 100 ms with sections.
- A limiter without sections sounds as before. Its template version is 2.0, so an unpinned limiter block is built once more.
- Migration: none.

## `compressor` options mode, reduction and knee (2026-12-06)
- `mode standard|nectar`, `reduction linear|db` and `knee <dB>` on the block itself. Nectar: RMS level, reduction in dB, a knee of 3 dB, the threshold read 1.5 dB lower, an attack that is half way at half its time. With sections `mode nectar` sets `detector { mode rms }`, `curve { knee 3 dB }` and the lower threshold.
- A `detector` option on a `compressor` is an error (AMP2266) with a quick fix for `detector peak` and for `detector rms` with `reduction db` and `knee 3 dB`; any other detector is the `detector` section of version 2.0.
- Migration: write `mode nectar` for an RMS compressor with reduction in dB and a 3 dB knee.

## `eq` 2.0 (2026-12-06)
- An `eq` with sections: a section per band, `low { gain hz q }`, `mid { gain hz q }`, `high { gain hz q }`, and `output { gain }`. Experimental (`AMPLE_EXPERIMENTAL=sections`). The three bands are biquads (low shelf, peak, high shelf) with a Q each. The gain and the corner of a band are also the flat options `low`, `low_hz`, `mid`, `high`, `high_hz`; writing a value in both places is an error (AMP2267, the quick fix removes the flat option).
- An eq without sections sounds as before. Its template version is 2.0, so an unpinned eq block is built once more.
- Migration: none.

## `peq` 2.0 (2026-12-06)
- A `peq` with sections: `band N { type hz gain q enabled slope stereo dynamic threshold ratio attack release }` for N from 1 to 8, and `output { gain }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- New band types bandpass and tilt, slopes of 6 to 48 dB per octave for the cuts, bands 7 and 8, a stereo part per band (mid, side, left, right), dynamic bands, an output gain.
- `phase { mode quality }`: a linear-phase mode (a symmetric FIR filter, delayed by half its length; the build moves the output back so it lines up). Curves and dynamic bands need `follow-curves on` (a filter on a grid of the song clock, crossfaded; the cost is counted first, AMP5351 over the cap).
- A peq without sections sounds as before. Its template version is 2.0, so an unpinned peq block is built once more.
- Migration: none.

## `compressor` 2.0 (2026-12-05)
- A `compressor` with sections: `curve { type knee range }`, `detector { mode window link stereo lookahead }`, `time { hold auto-release }`, `key { low-cut high-cut listen }`, `output { mix auto-gain }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- With sections: ratio 0.4 to 30, attack from 0 ms, release to 4000 ms, makeup -30 to 30 dB. Without sections the 1.x ranges stay; a value outside them is an error.
- A compressor with sections has the output `reduction` (`control<dB>`, 1000 values per second, thousandths of a dB, positive: turned down). A compressor without sections has none.
- A compressor without sections sounds as before. Its template version is 2.0, so an unpinned compressor block is built once more.
- Migration: none.

## `chorus` 2.0 (2026-12-05)
- A `chorus` with sections: `voices { count delay dry }`, `lfo { rate shape }`, `stereo { spread phase }`, `feedback { amount }`, `tone { low-cut high-cut }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- With sections: depth 0 to 30 ms. Without sections the 1.x range (1 to 15 ms) stays; a value outside it is an error.
- A chorus without sections sounds as before. Its template version is 2.0, so an unpinned chorus block is built once more.
- Without `dry` the sound itself is 100 % minus `mix`, the law of the 1.x chorus; `dry` changes it only when written. A value outside the range of the block (1.x: depth 1 to 15 ms; compressor ratio 1 to 20, attack 1 to 500, release 5 to 2000, makeup 0 to 12; 2.0: depth 0 to 30, ratio 0.4 to 30, attack 0 to 500, release 1 to 4000, makeup -30 to 30) is refused with AMP5351 in the build and in the browser preview, not clamped.
- Migration: none.
## `drum-voice`: the notes are summed before the clip (2026-12-06)
- The hits of the `notes` input are added up first and clipped once, so the level of overlapping loud hits no longer depends on the order of the notes. **Sounds different from before** only where a mix clipped. drum-voice came after 0.1.32, so no released song had the old mix and there is no option for it.
## `midi-clip` melody: a fraction is a note value (2026-12-06)
- `melody "c4:1/8 d4:1/2"`: a fraction after the colon is a part of a whole note: 1/4 is one beat, 1/8 half a beat, 1/2 two beats, 3/8 one and a half. A plain number is beats, as before. A fraction that is zero or not a number is one beat.
- **Sounds different from before:** a fraction was read as one beat (AMPLE 0.1.32 and before). `/4` songs sound the same; `/8`, `/2`, `/16` and other fractions change the length of their notes and of the melody. The old reading: `melody-lengths ample-legacy-v0.1.32` (new `midi-clip` parameter, default `note-values`).

## `auto(...)`: the shape of a segment (2026-12-05)
- A point may carry a word after its value: `auto(1:0 exp 40, 3:100 hold, 4:20 s 30, 5:80 sine 4, 7:0 pulse 4 25, 9:100 stairs 5, 11:0 saw 3, 13:50 square 2)`. The word says how the value goes from that point to the next: `linear` (the default), `hold`, `exp` and `s` with a tension of -100 to 100 %, and the repeating `sine`, `square`, `saw`, `pulse` and `stairs` with a count. A text without a word reads and renders as before (pinned by tests in C# and in the browser twin). A word that is not one is refused with AMP5371. Migration: none.

## `drums`: built-in kits, ample-circuit is the default (2026-12-05)
- `kit ample-circuit | 808 | 909 | chip | ample-legacy-v0.1.32 | pack:big-rusty`. The first four are kits made of drum-voice voices (kick, snare, clap, rim, hat, open, three toms, crash, ride; a lane name the kit does not have plays the voice it means: `oh`, `pedal`, `tom-low`). `ample-legacy-v0.1.32` is the sound of the drums block before kits, byte for byte (`builtin` and `kit/tape` still mean it). `pack:big-rusty` is the CC0 Big Rusty set of the installed free pack (`pack:free/big-rusty-drums/kit`) with a fixed gain of 13 dB applied when it plays, so it sits like the other kits (all five kits are within 0.2 LU for the same groove); it has five voices, so a song that plays more writes `fallback ample-circuit`. A built-in kit also works in `fallback` and in `map` (`snare:808/snare`).
- **Sounds different from before:** every drums block without a `kit` line plays `ample-circuit` instead of the old built-in sound, in an `ample 2` song (since AMPLE 2; an `ample 1` song plays the old sound, see "AMPLE 2" above). A song that names a kit, a sample folder, `builtin` or `kit/tape` sounds as before. To keep the old sound, write `kit ample-legacy-v0.1.32` in the block.
- A drums block without `kit` now plays `ample-circuit`; the drums renderer is version 9. The suggestion AMP1127 on such a block has two quick fixes: write `kit ample-circuit`, or `kit ample-legacy-v0.1.32` for the old sound.
- A lane named like a note (`c0:x...` with a kit file `c0.wav`) plays that file; a lane the kit does not have is AMP5350 with the lane and the voices of the kit (it was a NullReferenceException).
- Migration: a song that wrote `kit builtin`, `kit kit/tape` or a sample folder sounds as before. A song without `kit` sounds different: write `kit ample-legacy-v0.1.32` to keep the old sound.

## `drum-voice`: modes, metal and a moving noise cutoff (2026-12-05)
- Behind the instrument-depth switch. A `voice` takes three more layers. `mode N { ratio 1.59  level 60 %  decay 160 ms }` (N from 1 to 6) adds a sine at a multiple of the pitch of the tone, following its pitch drop. `metal { base 349Hz  ratios "1 1.483 1.8"  highpass 7000Hz  bandpass 10000Hz }` adds up to 8 detuned squares (the classic six ratios by default) through a high-pass and a band-pass, with its own level, attack, decay and punch; a decay of 0 leaves the end to the amp decay. `cutoff 2200Hz..190Hz  cutoff-decay 80ms` moves the noise filter cutoff from a start to an end, as `pitch` does.
- Migration: none. A voice without these options renders as before, byte for byte.

## `sampler` 2.0: SFZ regions with their own filter, envelopes, LFOs and velocity response (2026-12-05)
- `sfz { file kit.sfz }` reads `cutoff`, `fil_type`, `resonance`, `fil_keytrack`, `fil_keycenter`, `fil_veltrack`, `fil_gain`, `fileg_*`, `ampeg_*`, `pitcheg_*`, `pitchlfo_*`, `amplfo_*`, `fillfo_*`, `amp_veltrack` and `amp_velcurve_N` of each region. A region that writes one of them replaces that part of the block for that region; the table is in docs/samples.md. Experimental (`AMPLE_EXPERIMENTAL`). Migration: none; regions without these opcodes sound as before.

## Note marks: x, y, pressure, timbre, gain and curves inside a note (2026-12-06)
- A note takes the marks `;x= ;y= ;pressure=` (0 to 100), `;timbre=` (0 to 100, 50 is the middle), `;gain=` (-240 to 120, tenths of a dB) and the curves `;pitchcurve= ;xcurve= ;ycurve= ;pressurecurve= ;timbrecurve=` with `auto(beats:value,...)` from the start of the note. `set(...)` writes them, `stretch` and `ratchet` move the curves with the notes. The synth 2.0 and the sampler 2.0 read them as mod sources `x`, `y`, `pressure`, `timbre` (the last in the list of sources, so older routes keep their numbers). MPE files give notes their curves on import; `midi-clip` takes `pressure_events` (channel or key). Migration: none, a song without the marks sounds as before.

## `normalize`: limit, and a message when the loudness target is missed (2026-12-06)
- `normalize` in loudness mode has the option `limit off|on` (default off). Off is as before: the peak (-0.1 dBFS) stops the gain, so a mix with high peaks stays below the target. On: a look-ahead limiter (ceiling -0.1 dBFS) follows the gain and the gain is corrected until the target is reached or `max_gain` stops it. In loudness mode the block now reports "-9.0 LUFS asked, -11.9 reached; the peak stops it" (or "max_gain stops it") when it ends 0.1 LU or more short. Migration: none; a song without `limit` builds the same bytes.

## One setting per line (2026-12-06)
- A value that goes on with the name of another setting of the same block (`time 250 mix 40`, `direction in start 0s length 1.5s`) is the error AMP2110 (AMP2104 on a block that checks its choices, such as `fade`), with a fix that puts each setting on its own line. Before, the block read the whole text as one value (a fade in became a fade out) and said nothing. Free text, files, patterns and sections are not covered; a section may keep its options on one line. Migration: no song of this repository had such a line.

## `sampler` 2.0: a loop per zone (2026-12-05)
- `zone N { ... }` takes a `loop` section of its own (mode, start, end, crossfade, release as in the block loop). It replaces the loop of the block for that zone; a zone without one, or with mode off, takes the loop of the block. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: pan per zone (2026-12-05)
- `zone N { pan 50 % }` places the notes of that zone in the stereo image (-100 % left, 100 % right), added to the `pan` of `amp`. An SFZ region `pan` opcode does the same. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: SFZ release regions, round robin, random ranges, loops, one-shot (2026-12-05)
- `sfz { file kit.sfz }` now plays regions with `trigger=release` (at the end of each note), round robin (`seq_length`, `seq_position`), random ranges (`lorand`, `hirand`, from the seeded random of each note), `loop_mode` `loop_continuous` and `loop_sustain` with `loop_start`, `loop_end`, `loop_crossfade`, and `loop_mode=one_shot`. `off_by` is read in the same SFZ reader. `trigger=first` plays a region only when no other note sounds as the note starts, `trigger=legato` only when another note does. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: pan and amp.pan (2026-12-05)
- `amp { pan 30 % }` and the matrix destination `amp.pan` (`mod 1 { from lfo1  to amp.pan }`) place the sampler in the stereo image; the output is then stereo. A mono file pans with equal power, a stereo file as a balance (its channels stay apart). Without a pan nothing changes. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: multisamples, SFZ zones and choke groups (2026-12-05)
- `zone 1 { file kick-soft.wav  keys 36-36  velocity 1-90  root 36  tune 0 cents  gain -3 dB  group 3  cuts 4 }`: a sampler with zones plays the zone (or zones, as layers) that answers the key and the velocity of each note, at the root of the zone; the `file` of the block is not used. A new note of a group cuts the sounding notes of the group named by `cuts` (the `choke` fade applies), across zones. `sfz { file kit.sfz }` takes the regions of an SFZ file as zones (keys, velocities, `pitch_keycenter`, tuning, level, `group` and `off_by`); release regions are not played. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: slices and release samples (2026-12-05)
- `slices { count 8  first-key 36 }` cuts the played part into equal parts (up to 36), each played at its recorded pitch by its own key from `first-key` up; `slices { points 250 600 1100 }` cuts at the given ms instead. Notes outside the parts are silent. `release-sample { file tick.wav  gain -6 dB  velocity 50 % }` plays a second file where each note ends. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: filters, envelopes, LFOs and the modulation matrix (2026-12-05)
- A sampler takes `filter 1` and `filter 2` (one after the other, the options of the synth filter), `env 1-8`, `lfo 1-8` and `mod N { from lfo1  to filter1.cutoff }`. Destinations of the sampler: `filterN.cutoff`, `filterN.resonance`, `lfoN.depth`, `amp.level` and `amp.pitch`. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.
- **Sounds different from before:** a pitch bend (bend, `amp.pitch` modulation, pitch curves) follows the bent playing speed of the sample. Never released: the sampler 2.0 is not in ample-v0.1.32 (checked in its tag), so there is no legacy option.

## `sampler` 2.0: key tracking and velocity routes (2026-12-05)
- `tracking { pitch 50 % }`: how far the pitch follows the key (100 % normal, 0 % every key at the recorded pitch, negative goes the other way). `velocity { pitch 20 cents  start 30 ms }`: cents added at velocity 127 (0 at velocity 1) and how far a soft note starts into the part (0 at velocity 127). Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `sampler` 2.0: loops (2026-12-05)
- `loop { mode forward  start 600 ms  end 1400 ms  crossfade 100 ms  release play-on }`: the part between start and end repeats while a note is held. Modes: forward, ping-pong, backward. `crossfade` blends the end of the loop into its start. `release loop` keeps looping while the release sounds, `play-on` leaves the loop at the end of the note and plays the rest of the part. Times count from the start of the played part. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `synth` 2.0 FM: operators and links as targets of the matrix (2026-12-05)
- `mod { from lfo1  to op2.ratio }`: `opN.level`, `output`, `ratio`, `feedback` and `detune` of an FM operator, and `linkN.index` and `linkN.depth` of an FM link section, are destinations of the modulation matrix, so LFOs, envelopes, velocity and the other sources move them. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `reverb` 2.0: types, colour, early and late, width, modulation, freeze (2026-12-05)
- `room { type hall }` (room, hall, plate, chamber, spring), `tone { colour -40 % }`, `reflections { early 60 %  late 70 % }`, `image { width 150 % }`, `modulation { rate 0.7 Hz  depth 1.5 ms }` and `room { freeze on }` (also a percent or a curve). The defaults give the sound of the 2.0 reverb before. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `synth` 2.0 FM: high quality under modulation (2026-12-05)
- `quality high` in an `op` runs all operators of the synth four times oversampled and filters the result, so strong modulation aliases less. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `synth` 2.0 FM: a drawn wave per operator (2026-12-05)
- `op 1 { wave drawn  points 0 80 100 60 0 -60 -100 -80 }`: one cycle of 2 to 2048 values from -100 to 100, joined by straight lines and band-limited. Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `synth` 2.0 FM: DX7 algorithms, coarse, fine and detune (2026-12-05)
- `algorithm { number 1  index 1 }` connects operators 1 to 6 as one of the 32 schemes of a DX7 and lets its carriers be heard (an operator that writes its own `output` keeps it). The feedback of an operator is its `feedback`; in the algorithms where it comes from another operator, that value is the depth of the connection.
- `coarse` and `fine` in an `op` (DX7 style, instead of `ratio`): coarse 3, fine 50 is 4.5 times the note; coarse 0 is a half. `detune` moves an operator by cents.
- Experimental (`AMPLE_EXPERIMENTAL=sections`). Migration: none.

## `delay` 2.0: freeze (2026-12-05)
- `loop { freeze on }` (also a percent or a curve): no new sound goes into the echoes and what is going round is held. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- **Sounds different from before:** a frozen loop holds without loss (whole-sample reads, no wobble while frozen). Never released: the delay 2.0 is not in ample-v0.1.32 (checked in its tag), so there is no legacy option.
- Migration: none.

## `width` 2.0: middle and side levels, mono below (2026-12-05)
- `image { mid 80  side 120  mono-below 200 Hz }`: the level of the middle (0 to 400 %), the level of the side signal on top of `width` (0 to 400 %), and a frequency below which the side signal is taken out (0 to 1000 Hz). Experimental (`AMPLE_EXPERIMENTAL=sections`).
- Migration: none.

## `width` 2.0: up to 1000 % (2026-12-05)
- `image { width 400 }` in a `width` block, also as a curve. Experimental (`AMPLE_EXPERIMENTAL=sections`). The flat `width` next to it is the error AMP2106.
- A width block without sections sounds as before and stops at 200. Its template version is 2.0, so an unpinned width block is built once more.
- Migration: none.

## drums and drum-voice: choke groups of voices (2026-12-07)
- `voice open { choke { group hats } }` and `voice pedal { choke { cuts hats  self on } }`: voices join the choke groups of the song, across drum blocks and
  samplers 2.0, with the group reader of the sampler. Two drum blocks that cut each other's groups are refused (AMP5351). Migration: none.

## `sampler` 2.0: choke groups between blocks; drums: choke-fade (2026-12-07)
- `choke { group hats  cuts hats }`: samplers whose `cuts` names the `group` of another cut its sounding notes where their notes start; a group is a number
  from 1 to 128 or a name, also for `group` and `cuts` of a zone. `group` and `cuts` with the same value cut the own notes (as `self on`).
- `choke-fade 12 ms` on `drums` and `drum-voice`: the fade of a cut hit (0 to 1000 ms; default the SFZ `off_time`, else 7 ms). Migration: none.

## `sampler` 2.0: choke (2026-12-05)
- `choke { self on  fade 5 ms }` and the input `choke`: `from closed_notes.notes -> choke` cuts what the sampler plays where those notes start. Migration: none.

## `sampler` 2.0: fit to a length (2026-12-05)
- `play { fit 2 bars  stretch keep-pitch }`: the played part gets that length at the root note, by resampling or by a time stretch. Migration: none.

## `synth` 2.0: curves on the filter cutoff and resonance (2026-12-05)
- `filter N { cutoff auto(1:200, 5:4000) }` and the same for `resonance`, with `auto`, `lfo` or `env`. The key tracking, envelope and matrix work on top of the curve.
- Named controls and fades are not read inside a section. Migration: none.

## `reverb` 2.0 (2026-12-05)
- A `reverb` with sections: `room { time predelay damping diffusion dry }` and `tone { low-cut high-cut }`; `time` is the decay in seconds, from 0.1 s. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- The flat `decay` and `rounding` next to sections are the error AMP2106. A reverb without sections sounds as before. Its template version is 2.0, so an unpinned reverb block is built once more.
- Migration: none.

## `delay` 2.0 (2026-12-05)
- A `delay` with sections: `echo { mode left right pan count dry }`, `loop { input low-cut high-cut saturation }`, `wobble { rate depth }`, `duck { amount release }`. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- A delay without sections sounds as before. Its template version is 2.0, so an unpinned delay block is built once more.
- Migration: none.

## `synth` 2.0: FM operators, basis (2026-12-05)
- Sections `op N` (1 to 8: any oscillator `wave`, `ratio` or `fixed`, `level`, `output`, `feedback`, an envelope) and `link N` (`from`, `to`, `type` phase, frequency, ring or amplitude,
  `index` or `depth`) in a `synth` block. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- The operators sound beside the oscillators and go through the same filters (`filter 1|2|off` per operator) and amplifier envelope. A synth with operators and no `osc` has no oscillator.
- The `sample` and `table` WAVs a synth names are part of its take now: change the file and the block is built again.
- Per operator: `velocity` (how much a soft note lowers it) and keyboard scaling of the level (`key-break`, `key-low`, `key-high` and their curves).
- Migration: none.

## `sampler` 2.0 basis: start and end point, reverse, an envelope per note (2026-12-05)
- A `sampler` block with sections (`play { start end reverse }`, `amp { attack decay sustain release ... }`) plays that part of the file with that envelope. Experimental (`AMPLE_EXPERIMENTAL=sections`).
- In a oneshot note the envelope never releases; in a hold note it releases where the note ends. The flat `release` next to sections is the error AMP2106.
- A sampler without sections sounds as before. Its template version is 2.0, so an unpinned sampler block is built once more (same bytes).
- Migration: none.

## `vocoder` peaks bend instead of clipping (2026-12-02)
- **Sounds different from before:** where the result of a vocoder went above 95 % of full scale (a voice with long s or whispered passages against a loud carrier peaked up to some 2.7 times the carrier peak and was cut off flat), the peaks now bend softly towards full scale. Everything below 95 % is byte for byte as before.
- Migration: none.

## Curves that were ignored are heard now (2026-12-01 to 2026-12-02)
- **Sounds different from before:** a song that wrote an `auto(...)`, `lfo(...)` or `env(...)` curve on an option that did not follow curves got the warning AMP2265, and the build read that option as one fixed value. The options of the entries below (compressor, delay, reverb, eq, peq, filter, deesser, distortion, convolution, chorus, flanger, phaser, tremolo, ringmod, scratch, vocoder, autotune, the synth cutoff and the gain of the instruments) now follow their curves, so such a song moves where it stood still before. A song without curves on these options sounds byte for byte as before.
- How to check a song: `ample check` before the update listed every such curve as AMP2265; those are the places that now sound different. To keep the old sound, write the fixed value instead of the curve.
- Migration: none.

## `synth` 2.0: oscillators, filters, envelopes, LFOs, modulation matrix, macros and accent (2026-12-02)
- A `synth` block that has sections (`voice`, `accent`, `osc N` with `unison`, `filters`, `filter N`, `amp`, `env N`, `lfo N`, `macro N`, `mod N`) plays on the voice engine: several oscillators with unison, up to three filters (clean, ladder, diode), multi-point envelopes, LFOs, a modulation matrix with macros, an accent and legato glide. Behind the instrument-depth switch (`AMPLE_EXPERIMENTAL=sections`); see docs/synth-2.md.
- A flat 1.x option (`wave`, `attack`, `decay`, `sustain`, `release`, `detune`, `cutoff`) next to sections is the error AMP2106. The synth block has an optional audio input `key`; the source `follow` of a synth 2.0 is the level of the sound connected to it (without one the slot is an error). A synth without a key behaves as before.
- A synth without sections is the 1.x synth and sounds exactly as before; `ample synth upgrade` shows and writes the 2.0 form of a 1.x synth and says what is not the same.
- Migration: none (the template version is 2.0; a block without sections reads as before).

## `vocoder` sibilance is heard again (2026-12-02)
- **Sounds different from before:** every vocoder gets its s, t and f sounds back at the default `sibilance` of 35 %. The hiss that follows the highest band of the voice was added some 10,000 times too quietly, so `sibilance` (and a curve on it) did nothing. It is now noise on the level of the carrier, and an unvoiced detector opens it: only when the share of the voice above 5 kHz (a steep 24 dB per octave high-pass) is between 5 and 25 % of its power. So it sounds on the s, t and f of the voice and not under the vowels. A spoken demo has about 5 dB more energy above 5 kHz at the default; the vowels keep their level.
- Takes made by the old vocoder are built again (the renderer version changed); the template and its default are unchanged.
- Migration: none. For the old sound, write `sibilance 0`.

## `autotune` amount follows curves (2026-12-02)
- The `amount` of the autotune can be an `auto(...)`, `lfo(...)` or `env(...)` curve, so a voice can go from natural to hard-tuned over a song. The curve is read at every step of the pitch track (10 ms) and glides with a one-pole of 50 ms, so a jump of the curve never steps the correction. A fixed amount sounds exactly as before. The browser preview follows the same curve (shared case `spec-tests/curves/autotune.json`).
- Migration: none.

## `scratch` mix and depth follow curves (2026-12-01)
- The `mix` of the scratch block can be an `auto(...)`, `lfo(...)` or `env(...)` curve, followed at every sample, and its `depth` too, read at the start of each step of the pattern (so it changes from step to step). Build and browser preview agree exactly (parity cases `scratch` and `scratch~curves`; the plain `scratch` case is new in the table too). Autotune amount follows in a later change.
- Migration: none.

## `delay` and `reverb` follow curves (2026-12-02)
- `time` and `feedback` of the delay can be an `auto(...)`, `lfo(...)` or `env(...)` curve. The echo is read through a moving pointer between two samples, so a moving time bends the pitch of the echo as a tape echo does and never clicks; once the time stops moving the echo is back at the pitch of the sound. With `sync` the time is not read.
- `size` and `decay` of the reverb can be curves. The decay follows every sample; the size gives each comb of the room a new length every 512 samples, and the comb fades from its old length to the new one, so the room grows and shrinks without a click. While the size moves, the tail drifts in pitch a little (measured: a full sweep from 10 to 100 in two bars of a second lowers a 440 Hz tail by about 5 %).
- Migration: none (a curve that holds one value gives the fixed sound, sample for sample).

## `peq` q follows curves (2026-12-02)
- The `q` of every band of the peq (`band1_q` ... `band6_q`) can be an `auto(...)`, `lfo(...)` or `env(...)` curve, like its frequency and gain: the coefficients are worked out again every 32 samples, so a wide bell can narrow into a sharp peak while it sweeps.
- Migration: none.

## `vocoder` follows curves (2026-12-02)
- `low`, `high`, `width` and `shift` of the vocoder can be an `auto(...)`, `lfo(...)` or `env(...)` curve: the bands are tuned again every 32 samples and keep their state, so a moving band does not click. `sibilance`, `mix` and `gain` follow their curves at every sample.
- The level of the vocoded sound is still matched to the carrier over the whole take; a curve of `gain` is put on top of that.
- Migration: none (without a curve the vocoder is byte for byte as before).

## `ringmod` mix, wobble_rate and wobble_depth follow curves (2026-12-01)
- The `mix`, `wobble_rate` and `wobble_depth` of the ringmod block can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample, in the build and in the browser preview (parity case `ringmod~curves`, exact). The wobble adds up its rate from the start of the song, so a range builds like the whole song and the wobble changes speed without a jump. The `frequency` curve was followed by the build already and still is (the preview leaves that to the build). Autotune amount and scratch follow in a later change.
- Migration: none.

## `eq`, `peq`, `filter` and `deesser` follow curves (2026-12-02)
- `eq`: `low`, `mid` and `high` can be an `auto(...)`, `lfo(...)` or `env(...)` curve, followed at every sample; `low_hz` and `high_hz` too, read every 32 samples.
- `peq`: the frequency and the gain of every band (`band1_hz` ... `band6_gain`) can be curves; the coefficients of a band are worked out again every 32 samples.
- `filter`: `lfo_depth` can be a curve (every sample); with a `model` (the filter 2.0) `drive`, `gain` and `vowel` can be curves too (every 32 samples).
- `deesser`: `frequency` can be a curve (every 32 samples).
- The state of every filter is kept while its values move, so a sweep has no steps and no clicks.
- Migration: none (without a curve every block sounds byte for byte as before).

## `gate` threshold, attack, hold and release follow curves (2026-12-02)
- The `threshold`, `attack`, `hold` and `release` of the gate block can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample, in the build and in the browser preview (parity case `gate~curves`). Without a curve the gate sounds byte for byte as before. Follow, trim, duck and granular follow in later changes.
- Migration: none.

## `compressor` ratio, attack, release and makeup follow curves (2026-12-02)
- The `ratio`, `attack`, `release` and `makeup` of the compressor block can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample, in the build and in the browser preview (parity case `compressor~curves`). Without a curve the compressor sounds byte for byte as before. The threshold already followed curves. Gate, follow, trim, duck and granular follow in later changes.
- Migration: none.

## `chorus`, `flanger` and `phaser` depth and period follow curves (2026-12-01)
- The `depth` and `period` of chorus and flanger and the `period` of phaser can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample, in the build and in the browser preview (parity cases `chorus~curves`, `flanger~curves`, `phaser~curves`, all exact). With a period curve the sweep adds up 1 / period per sample from the start of the render, so it speeds up and slows down without a jump; without a curve the sweep is as before, byte for byte. Ringmod, autotune amount and scratch follow in a later change.
- Migration: none.

## `tremolo` rate, depth and phase follow curves (2026-12-01)
- The `rate`, `depth` and `phase` of the tremolo block can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample, in the build and in the browser preview (parity case `tremolo~curves`, exact). The phase adds up the rate from the start of the song, so a range builds like the whole song and the pulse changes speed without a jump. With a tempo `sync` the rate stays the note value. Chorus, flanger, phaser, ringmod, autotune amount and scratch follow in later changes.
- Migration: none.

## The browser preview follows the curves of volume, width and distortion (2026-12-01)
- `left_gain`/`right_gain` of `volume`, `width` of `width` and `drive`, `level` and `mix` of `distortion` follow `auto`, `lfo` and `env` curves in the browser preview as in the build (`web/lib/curve-reader.mjs`); the conformance table of the preview (`dsp-vectors.json`) has a case for each (volume `-77.6 dB`, width `-85.2 dB` exact, distortion `-43.4 dB` close). Still without a curve in the preview: convolution mix/level and the gain of piano, sampler and sequencer.
- Migration: none.

## `distortion` drive and level, `convolution` mix and level follow curves (2026-12-01)
- The `drive` and `level` of the distortion block and the `mix` and `level` of the convolution block can be `auto(...)`, `lfo(...)` or `env(...)` curves, followed at every sample (the drive is worked out again only where its hundredth of a dB changes). AMP2265 no longer warns for them. The browser previews of these blocks do not follow the curves yet.
- Migration: none.

## The gain of the instruments follows curves (2026-12-01)
- The `gain` of `gm`, `piano`, `bass`, `guitar`, `sampler` and `sequencer` can be an `auto(...)`, `lfo(...)` or `env(...)` curve, followed at every sample (`GainCurve`: the instrument is rendered at the default gain and the curve is applied to its audio afterwards, in dB relative to that default, so a curve that stays at the default gives the same sound). Before, such a curve was ignored. `synth`, `delay-llama`, `miauw`, `speech` and `volume` followed it already. AMP2265 no longer warns for these. Also `left_gain` and `right_gain` of `volume`, `width` of `width` and `mix` of `distortion` follow curves (per sample). `level` and `drive` of effects and the mix of convolution, ringmod and vocoder are not done yet.
- Migration: none.

## `speech` `pitch_range` and `pause_scale` follow curves per phrase (2026-12-01)
- With a curve on `pitch_range` or `pause_scale` (flite engine, text mode) the text is split into phrases at `. , ? ! ; :` and line breaks, and the curve is read at the start of each phrase (`"follows": "phrase"` in the template): a rising `pitch_range` makes later phrases more sing-song, a rising `pause_scale` makes the gaps between later phrases longer. The phrases are spoken one after the other, so the intonation starts again at each of them; a plain number is spoken as one text as before.
- Migration: none (without a curve the speech is byte for byte as before).

## `speech` follows curves (2026-12-01)
- The `gain` of the speech block can be an `auto(...)`, `lfo(...)` or `env(...)` curve, followed at every sample. `rate`, `pitch_hz`, `brightness` and `fit_max_rate` can be curves too, read where the speech starts (text mode) and at the start of each word (words mode; `pitch_hz` is the reference of the notes). `pitch_range` and `pause_scale` follow in the next change (per phrase). They change through the song, not inside one word. Before, such a curve was a number error (AMP5351) or ignored. AMP2265 no longer warns for them. Speech is made on the server: no browser twin.
- Migration: none (songs without a curve are byte for byte as before).

## `miauw` follows curves (2026-12-01)
- The number parameters `resonance`, `vibrato`, `gain`, `meow`, `bend`, `speed`, `chorus` and `noise` of the miauw block can be an `auto(...)`, `lfo(...)` or `env(...)` curve, followed at every sample; `glide`, `attack` and `decay` are read at the start of each note, so they change through the song and not inside one note. Before, such a curve was written but never heard. AMP2265 no longer warns for them. The cat is made on the server, so there is no browser twin.
- Migration: a song that wrote such a curve now sounds as written; a song without a curve is byte for byte as before.

## `delay-llama` follows curves (2026-12-01)
- Every number parameter of the delay-llama block can be an `auto(...)`, `lfo(...)` or `env(...)` curve, in the build and in the browser preview: `vibrato`, `vibrato_rate`, `breath`, `detune`, `spread`, `echo`, `gain` and `leveler` follow every sample; `glide`, `attack`, `decay`, `sustain` and `release` are read at the start of each note, so they change through the song and not inside one note. Before, these curves were written but never heard (a song such as Meowtal writes them). AMP2265 no longer warns for them.
- Migration: a song that wrote such a curve now sounds as written; a song without a curve is byte for byte as before.

## The `follows` key of a template parameter (2026-12-01)
- A number parameter that follows `auto`, `lfo` or `env` declares it in its template with `"follows": "sample"`, `"block"` or `"note"` (how often the curve is read; `note` means at the start of each note, so it changes through the song and not inside one note). AMP2265 now reads this declared table. One curve reader (`CurveReader`, `web/lib/curve-reader.mjs`) turns the text into a value per sample, with a shared corpus. Declared today: `synth` `cutoff` and `gain`.
- Migration: none.

## `synth` cutoff and gain follow `auto`, `lfo` and `env` curves (2026-12-01)
- The low pass of the synth block takes its cutoff from an `auto(1:200, 5:6000)`, `lfo(2, 400, 4000)` or `env(...)` curve at every sample, and the `gain` of the synth follows a curve in dB the same way (applied to the sum of the notes), in the build and in the browser preview. Before, both were read as one fixed number and the curve was ignored. AMP2265 still warns for the other synth parameters (`attack`, `decay`, `sustain`, `release`, `detune`) and for a control expression.
- Migration: a song that wrote a curve on a synth cutoff or gain now sounds as written; a song without a curve is byte for byte as before.

## A curve on a parameter that does not follow curves: AMP2265 (2026-12-01)
- New warning: `auto(...)`, `lfo(...)`, `env(...)` or a control on a number parameter whose template does not say `automatable` is ignored by the build (the sound never moves). Found by it: `cutoff` and `gain` of `synth`, and `vibrato`, `breath` and `detune` of `delay-llama`. For a cutoff the hint says to put a filter block after the synth. The table is the `automatable` flag of the templates: 13 of 264 number parameters follow curves today.
- Migration: none (a warning).

## A note, a curve point or a drum song beyond its block: AMP2264 (2026-12-01)
- New warning: a block placed with `at` and `for` counts bars from 1 inside itself, so `auto(5:200, 7:2000, 9:200)` in a filter at bar 5 for 4 bars has its points outside the block, and a clip at bar 5 for 4 bars whose notes are in bars 5 to 8 is cut. The warning names the bar and the length of the block, for the notes of a clip (or of the clip that feeds the block), the points of an `auto(...)` curve of any parameter, the `song` of a drums or drum-voice block and a pattern lane with more steps than the block has. A point on bar length + 1 closes the curve and is fine.
- Migration: none (a warning; the build is as before).

## `drum-voice` and `.ampledrum` (2026-12-01)
- Behind the instrument-depth switch: the `drum-voice` block makes drums from oscillators and noise. Each `voice <name> { preset ... }` section starts from a preset (808, 909, chip and odd ones) and changes what differs; its pattern plays as `drums` plays a kit. Its voices can live in a `.ampledrum` file (`file drums/kit.ampledrum`; a song voice wins over one of the same name); `ample drum-voice extract` writes them to a new file and `ample drum-voice embed` brings them back, to the same text. A lane without its voice is AMP2109; a word a section option does not take is AMP1125.
- Migration: none (a new block).

## Sections in the editors (2026-12-01)
- Behind the instrument-depth switch: hover, completion and go-to know the section at the cursor. Hover shows the path of a section or an option (`osc1.unison.voices`) and its doc; completion inside a section offers only its options and inner sections (and the next number, `osc 3 {  }`); go-to jumps from a path written as a value (`to filter1.cutoff`) to the section or the option. A template may list the options of a section (`"options"` in `"sections"`, now in the template schema with `sectionsSince`); an option the list does not hold is AMP1125.
- Migration: none (no shipped template takes sections yet).

## `filter` 2.0: models, types, slopes (2026-12-01)
- Behind the instrument-depth switch: `filter` takes `model clean|ladder|diode` and with it the filters of the voice engine: the types `peak`, `allpass`, `lowshelf`, `highshelf`, `comb+`, `comb-`, `formant`, the slopes 6 and 18, and `drive`, `gain`, `vowel`. The template is at version 2.0. New errors: AMP2106 (a 2.0 word in a filter without a model, or a model in a block pinned to 1.x) and AMP2107 (a type the model cannot do, or an unknown model).
- Migration: none; a filter without a model is the 1.x filter, byte for byte.
- Level at high resonance (owner decision, 2026-12-01): every model stays below full scale on a loud full sweep at resonance 100 %. The clean model stays linear and still rings by itself at 100 %, but a resonant low-pass or high-pass is turned down as the resonance rises, to about -2 dBFS at 100 % (it was up to +21 dBFS); the ladder gives back half of its feedback loss and the diode none of it as the resonance rises. The peak above the passband is unchanged.

## Drum roll velocity (2026-12-01)
- A roll step of a drum grid takes a velocity step: `r3-10` (every next hit 10 softer), `r3+10`; the drum helper `ratchet(n, where=, velocity=)` writes it (the ratchet rule of the note pipelines).
- Migration: none.

## `sampler` ties join|restrike (2026-12-02)
- New parameter `ties` of `sampler`: `join` (the default) makes the pieces of a note tied over a bar line one strike (#1648, a bug fix of the documented `;tie=` notation, so no new block version); `restrike` strikes every piece again, the sound before the fix. Browser preview: the same.
- Migration: none (`ties restrike` keeps the old sound of a song).

## Drum chance with a percent sign (2026-12-01)
- A step of a drum grid writes its chance with a percent sign: `x?30%` (owner decision); `x?` alone is 50 %; `x?30` without `%` is the error AMP2105.
- Migration: write `%` after the number; no song in the repository used a number after `?`.

## `swing` on played notes and triplet grids (2026-12-01)
- `swing(amount, grid)` now swings a note that is near a grid point (within a quarter of a step, for example after `humanize`) by the parity of that point, and computes a note value like `1/12` exactly; before, only notes exactly on a grid point were swung and `1/12` was rounded to whole micro-beats, so most triplet notes were missed.
- Migration: a pipeline that swings notes near (not on) the grid now gives other notes; nothing in the repository did.

## AMP2103: a flite setting next to another engine (2026-12-01)
- The speech block refuses `voice`, `pitch_range`, `lead_trim`, `pause_scale`, `brightness`, `lexicon` and `spell` when its engine is not `flite` (the engine is `humanico` when none is written); the build says AMP5351. The check now says it as the static error AMP2103, at the line of the setting. A value that equals the default of the template (a new block carries `voice kal16`, `pitch_range 11`) is no setting. Nothing else changes.
- Migration: none.

## The chord mark `;chord=N` and one table of note marks (2026-12-01)
- Note tools plan NT19a. Notes that start together carry `;chord=N` (set by `chords(...)` and by the entry rule of a pipeline); the steps that group by chord use it and fall back to equal start when it is missing. Rules for every step are in section 4d of the note pipelines page. The marks are one table per language (`NoteMarks.Known` / `NOTE_MARKS`: written order and what a copy does: keep, drop, renumber); a mark that is not in the table is kept by every step and by copies. `NoteMarks` (C#, new file) and the functions in `web/lib/note-pipeline.mjs` are the one place; `SetExt` and the tie of a copy use the table too.
- Changed once: the resolved notes text of a pipeline whose notes start together gets `;chord=N` (a `chords(...)` source too), so a take that is made from such a text is rebuilt once; the sound is the same because the engine ignores marks it does not read. Corpus cases that changed: only that text (44 cases), and the cases of the AMP2101 hint, which now keep the chord together instead of warning.
- Retired: the hint AMP2101 (NT15) said to put a chord step before `strum`, `humanize` or `swing`. With the mark the order does not matter, so the code is retired (a reserved entry in the catalogue, the invalid example is removed).
- Migration: none.

## Per note step provenance (2026-12-01)
- Note tools plan NT18, part 1. `PipeResult.NoteSteps` (C#) and `noteSteps` (JavaScript) list, for every written note entry of the result, the step that made or last moved it; see section 4c of the note pipelines page for the texts. Set by `echo`, `ratchet`, `strum`, `chance`, `scale` and `snap`; the shared corpus has an optional `steps` expectation that both evaluators check. In memory only (`PipeNote.Step`, like the note origin): not written, hashed or compared.
- Migration: none.

## Hint AMP2101: a chord step after a step that moved the chord (2026-12-01)
- Note tools plan NT15. In a pipeline, `strum`, `arp` or `chance(..., per=chord)` after `strum`, `humanize` or `swing` gets the info diagnostic AMP2101 (symbolic id `chord-order`) with the advice to put the chord step first: those three change when the notes of a chord start, so a later step reads the moved notes as separate chords. It is a static check of the order of the steps (no evaluation), done in both evaluators (`NotePipeline.CheckChordOrder`, `checkChordOrder`) and in the shared corpus (`warnings`). It only looks at the steps of one pipeline written in a clip; a helper that applies steps on its own is not followed. Nothing changes in the notes.
- Migration: none.

## Drum voice lines (2026-12-01)
- In a `drums` block, a line `voice = helpers` (note tools plan NT12) makes the steps of a voice: `grid`, `euclid`, `every`, `on`, `off`, `roll`, `rotate`, `shift`, `reverse`, `invert`, `density`, `mutate`, `humanize`, `accent`, `strength`, `crescendo`, `decrescendo`, `swing`, `chance`, `ratchet`, `flam`, `choose`, `variation`, combined with `|`, `+` and `then`. It is evaluated into the grid of NT11; AMP2102 when it cannot be.
- Migration: none (such a line was an unknown parameter, AMP2003).

## `echo` transposes in scale steps (2026-12-01)
- `echo(time, count, decay=, transpose=Nstep, key=, mode=)` (note tools plan NT16). Written with the unit `step` (or `steps`) `transpose` counts tones of a scale and the scale is named by `key=` and `mode=` (the same words as `scale(root, mode)`): the pitch of the note first goes to the nearest tone of the scale (a tie goes down), repeat k then sounds `k*N` tones away; the octave follows (7 steps are an octave in a seven tone scale). Without the unit it is semitones as before, and `key`/`mode` without the unit are refused. The result is clamped to 0..127. Why a unit and two named arguments: the language has no scale context to reuse, a unit says plainly what the number counts, and `key`/`mode` are the words `scale` and `snap` already use. One shared rule: `NoteTheory.StepPitch` (C#) and `stepPitch` (JavaScript).
- Migration: none.

## `collide=` on `scale` and `snap` (2026-12-01)
- `scale(root, mode, snap=, collide=keep|drop|next)` and `snap(root, mode, collide=)` (note tools plan NT14). The chord is the notes with the same start. `keep` (the default, and what happened before: the same notes, so existing takes do not change) leaves two notes that landed on one pitch; `drop` keeps the loudest of them (the first when equally loud); `next` goes through the chord from its lowest original pitch up, and a note that lands on a taken pitch moves to the next free tone of the scale above, or is dropped when that would pass 127. One shared rule on top of `NoteTheory.SnapDelta`: `NotePipeline.ResolveCollisions` (C#) and `resolveCollisions` (JavaScript).
- Migration: none.

## Note tool `unique` (2026-12-01)
- `notes |> unique()` (note tools plan NT13): notes with the same start, pitch and length are one note. The loudest stays with its own marks (pan, tie, bend ...); with equal loudness the first one in the order it came in. The other notes keep their order. One shared rule: `NotePipeline.Unique` (C#) and `uniqueNotes` (JavaScript).
- Migration: none.

## Embed and extract of a sequence in the native Studio (2026-12-01)
- The text edits of `sequence { }` (embed a file, read, replace, extract to a file) are `EmbeddedSequence` in the native Studio and `web/lib/embedded-seq.mjs` in the browser; both run the cases of `spec-tests/embedded-seq/cases.json`. One difference was closed: a sequence file with Windows line endings no longer brings a carriage return into the song when it is embedded. Nothing in the language changes.
- Migration: none.

## Random curves in `curve` (2026-12-01)
- `curve` accepts `random(rate, low, high, seed=N)` (sample and hold) and `walk(rate, low, high, step, seed=N)` (a wandering value; every `rate` it moves by at most `step`, kept from `low` to `high`) next to `auto`, `lfo` and `env` (note tools plan NT7). `rate` is a number of bars (decimals allowed) or seconds (`0.5s`), at most 8192 points up to bar 257; `low`, `high` and `step` are whole numbers in the unit of the curve; the seed is required (AMP5371 when missing or malformed). Every value is an addressed draw of the seed model (`curve.random` / `curve.walk`, the explicit seed), so the engine (`RandomCurves.Points`) and the browser (`web/lib/random-curves.mjs`) give the same curve. Only the `curve` block reads these; other parameters still take auto, lfo and env.
- Migration: none.

## New block `strum` (2026-12-01)
- `strum` (MIDI effects, note tools plan NT5): notes in, notes out, like `arpeggiator`. Parameters `enabled`, `spread` (0 to 4000 thousandths of a beat, default 120), `direction` (`down`, `up`, `alternate`) and `loose` (`off`, `on`: a seeded wobble of up to a quarter of the gap, from the seed of the block). The delays come from the same function as the pipeline step (`NotePipeline.StrumDelays`); the browser preview is `web/lib/clientside-midi-strum.mjs`, tested against the engine with the same expectations.
- Migration: none.

## Note tool `strum` step (2026-12-01)
- `notes |> strum(spread, direction=down|up|alternate, seed=)` (note tools plan NT5): the notes that start together (a chord) start one after the other. The first note is not delayed, the last is delayed by `spread` (0 to 4 beats), the others evenly in between; a delayed note keeps its end (its length shrinks, to 1 micro-beat at least). `down` starts with the lowest pitch, `up` with the highest, `alternate` swaps for every chord that has more than one note. Without `seed` the strum is exact; with a seed every note but the first moves by up to a quarter of the gap either way (never before the first note). One shared rule: `NotePipeline.StrumDelays` (C#) and `strumDelays` (JavaScript), which the `strum` block uses too.
- Migration: none.

## Note tool `swing` (2026-12-01)
- `notes |> swing(amount, grid=1/16)` (note tools plan NT3): a note on an odd step of the grid comes later by `amount` (0 to 60% of a step); the swing of a `drums` block (`swing` and the voice option `@s`) now calls the same function, with the same bytes as before (pinned by the drum digests of `ToneHitTests` and `SampleSetHitTests`).
- Migration: `swing` is now an operator name, so a helper called `swing` is refused: rename it. No song in the repository used the name.

## Note tool `echo` (2026-12-01)
- `notes |> echo(time, count, decay=60%, transpose=0)` (note tools plan NT4): after every note, `count` (1 to 64) repeats follow, one every `time` (a length). Repeat k keeps the note's length but at most `time`, has the velocity of the one before times `decay` (0 to 1 or a percent; rounded half up, never below 1) and sounds `k * transpose` semitones away (clamped to 0..127); a tie of the note is dropped. The span grows to whole bars to hold the repeats. Refused before it runs when the result would pass the note limit. One shared rule: `NotePipeline.Echo` (C#) and `echoNotes` (JavaScript).
- Migration: `echo` is now an operator name, so a helper called `echo` is refused: rename it. The examples and tests that used it now call their helper `cascade`; no song in the repository used the name.

## Note tool `scale` as a step (2026-12-01)
- `notes |> scale(root, mode, snap=nearest|up|down)` (note tools plan NT2) puts every note on a tone of the scale. nearest: the closest tone, a tie goes down (the same as `snap(root, mode)`); up: the first tone at or above; down: the first at or below. A note pushed past 0 or 127 moves one octave back, so it stays on the scale. At the start of a pipeline `scale(...)` is unchanged (a run up a scale). The modes come from the one table `NoteTheory.Scales` / `SCALES`, so a new mode is one row. One shared rule: `NoteTheory.SnapDelta` (C#) and `snapDelta` (JavaScript); `snap` uses it too, with the same results as before.
- Migration: none.

## Note tool `ratchet` (2026-12-01)
- Pipeline step `notes |> ratchet(n, where=, velocity=)` (note tools plan NT6): split each picked note into `n` (1 to 32) even repeats that fill its length exactly; `where` is a pattern of `x` and `.` that cycles over the notes in time order; `velocity` is the change per repeat (-126 to 126, result kept in 1..127). A tie of the note is dropped so every repeat is struck; a note shorter than `n` micro-beats stays as it is. Refused before it runs when the result would pass the note limit. One shared rule: `NotePipeline.Ratchet` (C#) and `ratchetNote` (JavaScript), also used by the roll step of a drums grid.
- Migration: none.

## Note tool `chance` (2026-12-01)
- Pipeline step `notes |> chance(p, seed=, per=note|step|chord)` (note tools plan NT1): keep each note with the chance `p` (0 to 1 or in percent), drop it otherwise. `per=step` decides once for all notes that start in the same sixteenth, `per=chord` once for all notes that start together. A seed is required. `chance(p, seed=)` as a value (1 or 0) is unchanged. One shared decision function: `NoteRandom.ChanceHit` (C#) and `chanceHit` (JavaScript); `thin` and the value `chance` use it too, with the same results as before.
- Migration: none.

## Other names for a block type: `meow` is `miauw` (2026-11-29)
- A template may list other names a song can write for its type (`"aliases"`); the parser reads them as the type, so everything after it (the build, the takes, the editors) sees one type. `meow cat { ... }` is the same block as `miauw cat { ... }` and gives the same take. The help card says "Also written as", and the editor completes both. Migration: none.

## New block type `miauw` (2026-11-28)
- `miauw`: notes in, a meowing cat out. Parameters `voice` (Molly, Milo, Luna, Bruno), `say` (nothing or one of the names), `attack` and `decay` (seconds), `meow`, `resonance`, `bend`, `vibrato`, `vibratoDelay`, `speed`, `chorus`, `noise`, `poly` (on/off), `glide` and `gain` (a level from 0 to 1, not dB). Migration: none.

## `private property` in audio components, and `dynamic property` (2026-11-19)
- A `private property` works in an audio component too (AMP2263 is retired): it is worked out when the instance is built, in the order written, and an instance cannot set it.
- `dynamic property name: Type = value` (also `private dynamic property`) marks a property whose value may differ between builds. A Notes component whose process reads one is a dynamic helper; the mark is in the semantic hash of a component that has it, and a component without it keeps its hash.
- The editor: the hover shows `private` and `dynamic` and says what they mean, the completion offers `private property` and `dynamic property`.

## A melody or chords clip is a note pipeline source (2026-11-17)
- `theme.notes |> shift(3beats)` and other pipelines may read a midi-clip written with `melody "..."` or `chords ...` (no `notes`): the source is the notes the clip plays, made by the same code as the build (`ClipShorthand`). Before, such a clip was AMP2028 ("has no notes to read"). A clip with neither notes, melody nor chords is still AMP2028. Songs that already checked clean are unchanged.

## Per-input mute and solo on mixer and bus (2026-11-13)
- New optional parameters `mutes` and `solos` on `mixer` and `bus`: one `on` or `off` per input, like `gains` and `pan` (`mutes off on`, `solos off off on`). A muted input is silent and keeps its gain; when any input has solo on, only the soloed inputs are heard; a mute wins over a solo. Songs without them are unchanged (migration: none). The block-wide `mute` and `solo` of `bus` are unchanged.

## Note pipelines and note bake (2026-10-26, draft)
- Musical types (docs/language/15-musical-types.md): every note operator parameter has a type (PitchClass, ScaleMode, Count, Octave, Velocity, Pitch, Probability, Interval, Duration, Window, Range, RandomSource); the typed catalogue is spec/note-ops.json v2. New spellings +7st, -1oct, 50cents, 25% and note names (C2) mean the same as the plain numbers (same recipe). New codes AMP2044 (wrong type), AMP2045 (quoted word), AMP2046 (missing unit), AMP2048 (fractional interval), AMP2049 (fixed span differs from the notes), AMP2050 (not whole), AMP2051 (unit of the wrong kind); AMP2047 is reserved. An instrument may say for auto and follows the notes that feed it.
- Seeds and randomness (docs/language/13-randomness.md): `stable("name")` namespaces derived by hashing from the master-seed, `.fork(...)`, explicit seeds, `random-seed()` that must be picked, addressed draws, `random`, `choose`, `chance`, declared `random-stream` clip lines with `name.next()`, the seeded operators humanize, randomize, thin, scramble and the generator walk, the generators chords and scale, the helpers clamp, fold, snap, keep and avoid; new codes AMP2038-AMP2043. Humanize now draws per note (addressed) instead of in order, so it gives other numbers than the first draft.
- More operators (reverse, stretch, legato, quantize, seeded humanize, repeat, arp, where, euclid as a source), named arguments, MIDI file blocks as a source, the limit of the song (settings notes.maxEvents) under the limit of the server, and AMP2037 (the pipeline may be too large).
- A midi-clip `notes` value may be a pipeline expression (`notes take.notes |> bars(1..=4) |> transpose(+12)`), with `editable { }` literals and `bake name { }` stages that store signed notes (inline or in a file). A part may be written `for auto` (the length of the notes). Plain literals are unchanged; new codes AMP1111, AMP2023-AMP2036, AMP5701. See docs/language/12-note-pipelines.md.

## Piano-roll ties (2026-10-18)
- Compact notes accept `;tie=0..2000000` to join bar-split sustains while keeping instrument routing inherited. Legacy nine-field ties remain valid;
  duplicate or conflicting tie identities are rejected. Expanded `tie-id` also works without explicit channel/bank/program.
- The built-in midi-clip renderer is version 4 so cached note output includes the new tie semantics.

## Render stream extension (implementation in progress; verification paused)
- Added the `render` port type, render outputs on audio sources, and `render_in` inputs on built-in audio effects. Effects may use their existing audio input or the render recipe input; both may be connected when one or both connections are disabled.
- Added AMP2020 for connecting both effect input modes while both are active. Source variants now retain ordered render recipes, materialize at audio boundaries, and record effect parameters and seeds in the plan. Full build, cache, UI and conformance acceptance remains in progress; testing is paused at the owner's request.
- Added `docs/examples/16-audio-vs-render/`, a self-contained song with matching EQ/reverb chains on ordinary audio and render paths, mixed for direct comparison.

## Added in MIDI M03 (2026-10-04)
- midi-clip is version 1.1 and accepts optional structured polyphonic notes as bar:beat:length:pitch:velocity entries. Beat values use integer microbeats internally with up to six decimal places in source; ties crossing bars are split. Existing chord and melody songs are unchanged.
- Added static diagnostic AMP2012 for malformed structured MIDI note entries. Migration: none; the new parameter defaults to empty.

## Added in MIDI M13 (2026-10-04)
- midi-clip retains imported note onset and duration in source PPQ ticks, including output metadata, while preserving readable beat fields.

## Added in MIDI M15 (2026-10-04)
- The MIDI file template exposes note, typed sequence and audio outputs. The midi-render template accepts sequence or note input and provides a SoundFont-backed audio conversion path.

## Added in MIDI M02 (2026-10-04)
- Added the `midi` source template for bounded `.mid`/`.midi` project files, deterministic track selection and `notes:midi` rendering, with a text warnings output.
- Added build diagnostics AMP5501–AMP5503 for invalid assets, unsupported exact note timing and missing track indices.

## 0.1 draft (2026-10-03)
- Added `mood-scene` (a stable `style:data` source) and `ace-music` (a live ACE-Step block with optional `lyrics:text`, optional `melody:midi`, optional `style:data` and `audio:audio`). `ai-voice` remains a live ACE-Step block with required lyrics and a vocal-only contract.
- Template parameters can now describe `modalEditor` and `multiline` property editing behavior. The display label and short documentation are also template data.
- Migration: existing `ai-voice voice` values retain their parameter name, but the UI calls it Vocal direction. Existing inline `lyrics text` values still render only when the linked file has no content; move new work into the Lyrics editor file.

## 0.1 draft (2026-10-02)
- First written specification: lexical rules, grammar, error recovery, types and ports, template rules, seeds and determinism, references, diagnostics and lint, formatting, versioning, maintenance.
- Data seeded from the clickable sketch: 14 templates, 31 static diagnostic codes (AMP1xxx, AMP2xxx, AMP5001, AMP5002), 9 lint rules, plus the runtime notices AMP5101 and AMP5102 (regeneration safety).
- Conformance corpus: 15 valid, 42 invalid (one per code and lint rule), 8 recovery, 10 format pairs, 7 round trip.
- Known gaps: the statement-style syntax of `../examples/`, `include` and imports, `.amplelrc`, inner graphs of groups, defining new block types (all in `../open-questions.md`).

## Added in chunk 94 (2026-10-03)
- New statement `use <module>[@version] as <name> { ... }` and the module file format (`module`, `param`, `input`, `output`); new static code AMP1110 and runtime codes AMP5320 to AMP5328; keyword `use`. Nothing that parsed before changes meaning (a block type called `use` did not exist). Migration: none.

## Added after chunk 98 (2026-10-03)
- `drums` is now 1.3 (S07): optional `choke` parameter (`open:hat,pedal`; rules separated by `;`) cuts a voice when a closing voice is hit, with a 7 ms fade. Sample folders may hold a `set.json` with `gain` (dB) and `tune` (semitones) for the whole set. Songs that say `drums ... stable@1.2` stay valid (the class is stable, not pinned). Migration: none.
- Sampler velocity layers (S05): sample files `name_v<L>_r<R>.wav` are layer L, round robin R; accents, strokes and note velocity choose the layer. `melody` notes take an optional third field, the MIDI velocity (`c4:1:110`, default 96, unchanged output). Round robins (S06) are chosen per hit from a separate seeded stream (no change to humanize bytes). Built-in drums, bass, piano and guitar renderers are version 2. Migration: none, folders without layer files sound the same.
- Template parameters can say how the property panel edits them: `kind` (text, number, choice, combo, seed, sampleset, file, pattern, channels) with `options`, `min`, `max`, `step`, `unit`, `placeholder`, `accept` and `count`. Parameters no longer start with made-up text; an empty value shows a placeholder. Migration: none, old values keep their meaning.
- Six audio effect templates (category Effects, `stable@1.0`): `eq`, `distortion`, `delay`, `reverb`, `compressor` and `filter`. Each has one required `in:audio`, one `out:audio` and an `enabled on|off` bypass. Integer arithmetic only, so they are bit-reproducible. Migration: none.
- `midi-clip` has an optional `melody` parameter (note name, octave, length in beats; `r` is a rest). When it is set, the clip plays the melody instead of the chords. Notes now carry `beat` and `beats`; the built-in piano plays them at that place and length (notes without them still last the whole bar). Migration: none.
- `lyrics` is now 1.1: the legacy inline `text` parameter is gone. The words live in the lyrics file, which the lyrics editor creates and names (`lyrics/<block name>.lyr`) the first time you open it. Migration: move old inline text into a lyrics file (`[bar N] words` per line) and set `file`; songs that still say `text` get AMP2003.
- `piano` is now 2.1 and `bass` 1.2: `set` can name a sample folder of the project (note-named WAV files, like the guitar), and both have a `gain` in dB. The built-in sounds are unchanged. Migration: none.
- `ai-voice` is now 0.10: the optional parameter `sing` (bars) says how long the voice sings. ACE fills all the time it is given, so a voice longer than its words repeats the last sounds; with `sing` the voice is made that long and the rest of the block stays silent (short fade at the end). Empty means the whole block, as before. Migration: none.
- `ai-voice` `sing` also takes the word `auto`: the voice is as long as the linked lyrics file needs (from the start of the block to the end of the last timed line; the last line gets as many bars as the one before it). The build replaces the word by the number, so the plan holds the real length.
- The lyrics file can hold section tags as lines of their own (`[Verse]`, `[Chorus]`, `[Outro]`). They have no bar, are not timed, are passed to ACE with the words and show as heading rows in the lyrics editor. Migration: none (such lines used to be reported as unreadable).
- `ai-voice` is now 0.11: the optional parameter `fit` (`off` or `stretch`). ACE tends to sing a little faster than the music and then runs out; `stretch` slows the voice down without changing its pitch so it ends where the lyrics end (at most 1.6 times as long). The factor is written into the take (`voiceStretch`). Default `off`. Migration: none.
- `ai-voice` 0.12 and `ace-music` 0.2: `steps` is empty by default, which takes the number of steps the chosen ACE model wants (turbo 8, sft and base 50). A block that says `steps` itself keeps that number. The model is a plugin setting (`synthModel`). Migration: none.
- New statement `settings { plugin.name value ... }` for the plugin settings of one song (new static code AMP1112 for a malformed line). The settings of a song are part of the plan of the blocks of that plugin, so choosing another ACE model or isolation gives a new take instead of the cached one. The plugin settings that were stored once per project (`.ample/plugin-settings.json`) are now only the defaults for new songs: a build reads the settings of the song, not those of the project. Migration: a song that relied on project-level settings needs a settings line (the plugin settings screen has "Use the project defaults" and "Apply and back" writes it).
- Plugins can report progress with sub-steps (`ctx.progress(fraction, step, stepFraction)`), shown as bars in the node editor; the server sends the event `build.block`. No change to songs.
- A song that lacks a setting its plugin marks as required fails its blocks with `AMP5370`, which names the setting and the project default; the node menu offers "Use the project default" (writes it into the song's settings line and builds again). New songs are made with **+ New song** (`POST /api/songs`) and start with the project defaults in their settings line. No change to existing songs.
- New effect block `duck` (stable@1.0, category Effects): the sound dips at every hit of a 16-step `pattern` (default every beat) by `depth` dB and comes back over `release` ms, like a sidechain pumping effect. Integer gain, deterministic. Migration: none.
- `ai-voice` `sing auto` also looks at the words: the length is the smaller of the lyrics timeline and an estimate from the text (about four syllables a second plus a breath per line), so a short text is no longer stretched over a long block. Voices with `sing auto` get a new take once.
- ACE plugin 0.5.1: a voice or music block that sits later in the song (`at 5 for 4`) is now made as long as its own bars and placed where the block starts; before, the sound began at the start of the song. Voice takes are made again once.
- ACE plugin 0.6.0: the setting `backend` (`server`, `cli`, `server-then-cli`) with `aceBinFolder` and `cliLmModel`. A plugin can mark settings every song must state itself (`x-songRequired`); a song that does not gets the editor warning `AMP2013` with a quick fix (the project default) and `AMP5370` when it is built. The example songs now state `acestep.backend server`. Migration: songs that use `ai-voice` or `ace-music` need `settings { acestep.backend server }` (the quick fix writes it).

# 2026-10-04
- Added the `midi` file block with project-contained inputs, deterministic track selection, canonical notes output and unsupported-event warnings.

## ample 3: float takes by default (2026-12-15)
- `Current` is 4. A song that says nothing about takes has float takes in every block with a float path; `takes 16` keeps 16 bits; `takes float ample-legacy-v0.2.2` keeps the four blocks of ample 2. AMP1155: an unknown legacy word.
- Migration: ample 2 to 3 writes `takes 16` (nothing written), the legacy word (`takes float`) and `plugins off` (plugins not written). The sound stays.
