# Real instruments: sample drums and guitar

General MIDI tracks can also use the `gm` block and the licensed MuseScore General SF2 pack. Fetch the full GM bank with `node tools/fetch-gm-soundfont.mjs --download`; verify its pinned digest with `--verify`. The `gm` block supports project-contained SoundFonts and `pack:musescore-general`; converted MIDI modules use the pack alias. The SF2 renderer reads only samples selected by the requested bank, program, key and velocity zones and keeps all pitch, envelope and loop arithmetic integer-based. Modulators and SF3 are not yet supported.

Status (2026-10-03): built as part of chunk 98 follow-up. Tested in `tests/Ample.Core.Tests/SamplerTests.cs` (21 tests), `web/lib/test/stepseq.test.mjs` (the pattern grammar of the editors), `web/lib/test/numfield.test.mjs` (number fields) and in the browser (`spec-tests/parity/samples.spec.ts` for building, `samples-ui.spec.ts` for the editors).

The built-in drums, bass and piano are small synthesised sounds. The **drums** block (with a sample kit) and the **guitar** block play **recordings** that you keep in the project, and every knob stays text: the pattern, the strum, the chords, the swing.

## Built-in drum kits

`kit` on a drums block takes a name without a folder:

| Kit | Sound |
|---|---|
| `ample-circuit` | AMPLE's own kit: tight kick, dark hats, open toms, stick ride, thin crash. The default. |
| `808`, `909` | Analog drum machine sounds from the drum-voice presets. From `ample 4` the 909 is `909 balanced`, at levels that make a beat without a mixer; `909 modern` is that of `ample 2` and `3` ([the levels](drum-voice.md#the-909-in-balance)). |
| `chip` | Square-wave kick and snare, short noise hats. |
| `ample-legacy-v0.1.32` | The built-in sound of AMPLE 0.1.32 and before, byte for byte. `builtin` and `kit/tape` mean the same, and warn from ample 4 (AMP1156). For old songs only: do not use it in new work. |
| `pack:big-rusty` | The CC0 Big Rusty Drums samples of the free pack, with a gain of 13 dB applied when it plays (the pack files stay as fetched; a `gain` in the pack's `set.json` wins). Five voices: kick, snare, hat, open, tom. |

The first four are made of drum-voice voices, so they need no files; their voices are one table in `src/Ample.Audio/Engine/DrumKits.cs`. A lane the kit does not have plays the voice it means (`oh` is the open hat, `pedal` a hat). A block without `kit` plays `ample-circuit` in an `ample 2` song (an `ample 1` song plays `ample-legacy-v0.1.32`, the sound of 0.1.32); the suggestion AMP1127 offers `kit ample-circuit` and `kit ample-legacy-v0.1.32`. A built-in kit takes a name and a version: `kit 808 classic` (the crash and ride of ample 1, version 1), `kit 808 modern` (the drum-voice presets `crash` and `ride-bow`, version 2), `kit 808 modern { version 2 }`, and for one voice `kit 808 modern { crash classic }`. `ample-circuit`, `808` and `909` have both names, `909` also `balanced`, and `chip` only `classic`. Without a name an `ample 1` song plays `classic`, an `ample 2` or `3` song `modern`, and an `ample 4` song `modern` too but `balanced` for the `909`; without a version the name plays the version of the song's ample N, and `kit 808 { version 1 }` is `classic`. A name, version or voice the kit does not have is the warning AMP1149 and plays the default. The names are in `spec/drum-kits.json`. A built-in kit also works as `fallback` and in `map` (`snare:808/snare`, `crash:808 classic/crash`). The browser preview plays the four kits made of voices and the legacy kit for `beat-A`, `beat-B` and their `song`, sample for sample as the build; `pack:big-rusty`, sample folders, `.ampledrum` files and other grids are built by the server.

## Sample sets

A sample set is a folder of WAV files inside the project, for example `samples/rusty-kit/` or `samples/emily-guitar/`. A block names it with `kit` (drums) or `set` (guitar); a name with a `/` that is a folder holding WAV files is a sample set, anything else (the built-in `kit/tape`, `felt-piano`) is the old synthesised sound.

- **Formats:** 8, 16, 24 or 32-bit PCM and 32-bit float WAV, mono or stereo (a set with a stereo file plays stereo, each side from its own channel), any sample rate (converted to the build rate with a fixed-point linear interpolation).
- **Where they come from:** your own recordings or free ones. The demo project uses two CC0 sets by Karoryfer Samples (Swirly Drums and Emilyguitar, from the sfzinstruments collection on GitHub). Keep a `samples/README.txt` with the sources and licences; the credits sheet only knows what the library knows.
- **Layers and round robins on disk (2026-10-03):** one flat folder stays. `name.wav` is layer 1, round robin 1; other files are `name_v<L>_r<R>.wav` (1-based, at most 3 digits, `_` as separator because notes contain `#`; `name_v2.wav` and `name_r2.wav` alone are allowed; anything else is a plain name). `NoteOf` and the voice lookup read the base name. The engine still plays layer 1, round robin 1 only (a folder with extra files builds the same bytes as before), but every file is hashed into the plan, so adding one makes a new take. An optional `set.json` next to the WAVs (`layersOffered`, `layersTaken`, `roundRobinsTaken`) records what the source had and what the fetch took. `GET /api/samples` groups by base name and returns `layers`, `roundRobins`, `offered` and per voice `voices`; the picker says "N layers on disk, engine plays M".
- **In plans and the cache:** the hash of every file of the set is part of the plan of the take (input kind `sample`, with the project path). Replace a sample and the block makes a new take; all other blocks stay cached. A take's plan says exactly which files made it.

## AMPLE's audio packs

AMPLE's own sample packs (CC0; `tr-808` is "free to use": its author only says the samples are free, with no licence text; a few CC BY packs in the tier `licensed`) are installed with `ample packs install <id>` (or `all`) into the user's `audio-packs` folder; `ample packs available` lists them and `ample packs info <id>` shows the sets of one pack. A song names a set of a pack as `pack:<tier>/<pack>/<set>`: `kit pack:free/unruly-drums/kit` on a `drums` block, `set pack:free/meatbass/pizzicato-deep` on a `bass`, `piano` or `guitar` block. `pack:big-rusty` is a short name for the Big Rusty kit.

**Tips (2026-12-09).** Every set below has a tip: its voices or range, how loud it is and what to watch. The tip lives in the catalog the program carries (`audio-packs/packs-index.json`, made from `tip` in `audio-packs/packs.json`), not in the set's `set.json`, so packs that are already installed show it without a new download, and a tip never changes a plan or the sound. `ample packs info`, `ample packs available --json`, the sample folder listing of the web UI (`/api/sampleset/list`, field `tip`) and the assistant (`audioPacks` in `ample_project`) show it. A gain in a tip is a suggestion to write in the song; it is not applied. The levels were measured on 2026-12-09 with the free packs of release `audio-packs-1`.

| Value | Tip |
|---|---|
| `pack:free/big-rusty-drums/kit` or `pack:big-rusty` | Drums: kit pack:big-rusty (short alias). Voices kick snare hat open tom. Loudest pack (+13 dB applied automatically); open and tom near 0 dBFS alone, keep other lanes @l-3 when stacking. |
| `pack:free/black-and-blue-basses/babyblue` | Pitched: set pack:free/black-and-blue-basses/babyblue in a bass or piano block. Electric bass, b1-eb5 every semitone, single hit. Gain 0. |
| `pack:free/black-and-blue-basses/darkblack` | Pitched: set pack:free/black-and-blue-basses/darkblack in a bass or piano block. Dark aggressive bass, b1-e5 natural notes only, 4 layers x 4 RR. Hot at velocity 127. |
| `pack:free/black-and-green-guitars/green-electric` | Pitched: set pack:free/black-and-green-guitars/green-electric in a guitar or piano block. Electric guitar, e3-d7 every semitone. Quiet: gain 8 to 12 dB. |
| `pack:free/emilyguitar/emily` | Pitched: set pack:free/emilyguitar/emily in a guitar or piano block. Electric guitar, db2-d6 every 3rd semitone. Gain 0. |
| `pack:free/frankensnare/snare` | Drums: kit pack:free/frankensnare/snare. Snare only (11 layers x 4 RR, very dynamic). Use it in another kit with map snare:pack:free/frankensnare/snare/snare. |
| `pack:free/growlybass/sustain` | Pitched: set pack:free/growlybass/sustain in a bass or piano block. Aggressive bass, only 7 notes (e2 a2 c3 a3 c4 a4 c5; others pitch-shifted), 4 layers x 4 RR. Hot: gain -3 dB for headroom. |
| `pack:free/meatbass/pizzicato` | Pitched: set pack:free/meatbass/pizzicato in a bass or piano block. Double bass pizzicato, a0-c4 every 3rd semitone, single layer. Prefer pizzicato-deep. |
| `pack:free/meatbass/pizzicato-deep` | Pitched: set pack:free/meatbass/pizzicato-deep in a bass or piano block. Double bass pizzicato, a0-c4 every 3rd semitone, 4 layers x 4 RR. Gain 0. |
| `pack:free/osiris-piano/upright` | Pitched: set pack:free/osiris-piano/upright in a piano block. Upright piano, a-1 to c7 natural notes only (sharps shifted from a neighbour). Gain +6 dB. |
| `pack:free/shinyguitar/electric` | Pitched: set pack:free/shinyguitar/electric in a guitar or piano block. Electric guitar, 9 notes e2-c6 (others pitch-shifted), 4 layers x 4 RR. Hot (peak about -2 dBFS). |
| `pack:free/swirly-drums/kit` | Drums: kit pack:free/swirly-drums/kit. Voices kick snare hat open crash ride tom; percussive (kick is a cajon, tom a djembe). Cymbals quiet at x: write X or @l+6. Long tails. |
| `pack:free/the-hat-with-the-phat/hihat` | Drums: kit pack:free/the-hat-with-the-phat/hihat. Voices hat open only. Use in another kit with map hat:pack:free/the-hat-with-the-phat/hihat/hat. Add choke open: self, hat if open must stop the hat. |
| `pack:free/tr-808/bass` | Pitched: set pack:free/tr-808/bass in a piano or bass block. The 808 bass drum tuned to G1, one note g1 (measured 49.0 Hz), 3 s tail; other notes are this sample pitch-shifted, keep to about d1-g2. A piano block plays the note as written (g1 sounds at 49 Hz); a bass block sounds one octave under the written note (write g2). Quiet in a piano block: gain 6 to 9 dB. |
| `pack:free/tr-808/kit` | Drums: kit pack:free/tr-808/kit. Voices kick (also kickshort, kicklong) snare hat open clap rim cowbell clave maracas cymbal, toms lowtom tom hightom, congas lowconga conga highconga. One sample per voice (mid knob positions), so vary with step strength; peaks about -3 dBFS, hat and cymbal are quiet. Kick and cymbal ring long: use choke open: self, hat. |
| `pack:free/unruly-drums/kit` | Drums: kit pack:free/unruly-drums/kit. Voices kick snare hat open crash ride (no tom). Full-dynamic acoustic kit, good default for rock. Write crash/ride as X (quiet at x). |
| `pack:free/virtuosity-drums/jazz-kit` | Drums: kit pack:free/virtuosity-drums/jazz-kit. Voices kick snare hat open crash ride tom floor pedal rim. Single samples and quiet: use X and @l+12 (hat about -35 dBFS at x). |
| `pack:free/virtuosity-drums/studio-kit` | Drums: kit pack:free/virtuosity-drums/studio-kit. Voices kick snare hat open crash ride tom floor. Known issue: snare, tom and floor play only their softest layer (files have _vN but no _rN); for a loud snare copy the folder into the project and rename those files to name_vN_r1.wav. Hats are quiet: X and @l+12. |
| `pack:free/vsco-2-ce/upright-piano` | Pitched: set pack:free/vsco-2-ce/upright-piano in a piano block. Upright piano, a0-c#8 every 3rd semitone. Quiet: gain 12 dB. |
| `pack:free/vsco-2-ce/violin-pizzicato` | Pitched: set pack:free/vsco-2-ce/violin-pizzicato in a piano block. Violin ensemble pizzicato, 11 notes g2-d5; use short notes. Gain 6 to 12 dB. |
| `pack:free/vsco-2-ce/violin` | Pitched: set pack:free/vsco-2-ce/violin in a piano block. Solo violin arco with vibrato, g3-c7 (15 notes), p and f layers, looped sustain, stereo. Quiet: gain 6 dB. |
| `pack:free/vsco-2-ce/violin-short` | Pitched: set pack:free/vsco-2-ce/violin-short in a piano block. Solo violin spiccato, g3-c7 (15 notes), 2 layers x 2 RR, stereo; use short notes. Quiet: gain 6 to 9 dB. |

## Drums

```
drums beat at 1 for 8 {
  kit samples/rusty-kit
  pattern kick:x.......x.....x. snare:....X.......X..o hat:x.x.x.x.x.x.x.x.
  swing 12
  humanize 25
}
```

- **The kit folder** holds one file per voice, named after the voice: `kick.wav`, `snare.wav`, `hat.wav` (and any other name you use in a pattern: `tom.wav`, `crash.wav`, `hat-open.wav`).
- **The pattern** is a name (`beat-A`, `beat-B`, which still work and use `kick`, `snare`, `hat`) or one grid per voice, `voice:steps`, separated by spaces. **16 steps make a bar** (12 in 3/4, or the **steps** of the block, see below); a shorter grid repeats inside the bar (`kick:x...` is four on the floor of sixteenths), a longer grid goes on over the next bars (32 steps are two bars, 48 three). `x` is a hit, `X` an accent, `o` a ghost note, `.` a rest.
- **steps** (1 to 64, drums 1.5): the steps in a bar. Without it a bar has four steps for every beat (16 in 4/4, 12 in 3/4). A step lasts a bar divided by this number, so the same pattern plays at another speed whatever the tempo of the song is: `steps 8` makes every step twice as long (the pattern of 16 steps now lasts two bars, at half the speed), `steps 32` half as long. This is how a drum layer keeps its speed in a song of another tempo. A grid that does not fit the bars (a 20-step grid in a bar of 16) gets the warning AMP2095.
- **swing** (0 to 60): how far the odd steps are pushed later, as a percentage of a step.
- **humanize** (0 to 100): a little deterministic variation in volume (up to 20 %) and timing (up to 5 ms), drawn from the seed of the block: the same song always sounds the same, another seed sounds different.
- **choke** (optional text, template drums 1.3): one rule per `choke` line, each `voice: closer, closer`; `self` names the voice itself:
  ```
  choke open: self, hat, pedal
  choke crash: self
  ```
  Several lines add up in their order; a voice has one rule (a second one for it is an error, AMP1109). `self` before the colon is an error (AMP2290). The older forms read the same: one rule unquoted (`choke open:hat,pedal`) or several in quotes separated by `;` (`choke "open:hat; crash:crash"`). A hit of a closer voice cuts the sounding hits of the first voice from that moment, with a 7 ms fade. The hits are collected first and mixed in the order they were made, so no rule gives the same bytes as before. A voice that names itself (`choke crash:crash`) is cut by its own next hit, also in a sample folder or a kit of voices (ample 2; in an ample 1 song a kit leaves the self name out, the sound of 0.1.32 keeps it); hits that start together do not cut each other. A rule without a colon or closers fails with AMP5351.
- **choke-fade** (optional, drums and drum-voice): how long a cut hit takes to fall silent, 0 to 1000 ms (`choke-fade 12 ms`; 0 is a hard cut). Not written:
  the `off_time` of an SFZ kit, else 7 ms. `ample-legacy-v0.1.32` cuts without a fade and refuses it (AMP5351).
- **choke groups of voices** (drums and drum-voice, ample 2): `voice open { choke { group hats } }` puts a voice in a group of the song, `voice pedal { choke { cuts hats } }`
  cuts it where its hits start, also from another drums or drum-voice block or from a sampler 2.0 with `choke { cuts hats }` (and a voice cuts such a sampler).
  A group is a number from 1 to 128 or a name, read as the sampler reads it. `self on` (or `group` and `cuts` with the same value) cuts the voice by its own
  next hit. Hits that start together do not cut each other; the cut fades over `choke-fade`. Two drum blocks whose voices cut each other's groups are refused
  (AMP5351: the voices of one group belong in one block), so are the kit `ample-legacy-v0.1.32` and a drum-voice block with a notes input. Such a block plays
  from its take in the live modes, and the browser preview leaves it to the server.
- **step velocity** (drums renderer version 4): besides `x` (hit), `X` (accent) and `o` (ghost) a step may be a digit 1 (softest) to 9 (loudest), for example `kick:9...5...9...3...`. In the studio, shift+click on a step cycles through the digits 3, 5, 7 and 9, and the velocity lane under each voice sets any digit by clicking or dragging the bars.
- **voice options in the pattern** (drums renderer version 4): a voice grid shorter than 16 steps repeats (a grid of 12 steps is a bar of three beats repeated; the step editor's length box writes this). A voice grid may end with `@` and options separated by commas: `m` mutes the voice, `l<dB>` sets its level (-24 to 12), `p<pan>` pans it (-32 left to 32 right), `s<swing>` gives the voice its own swing in percent (0 to 60), `t<semitones>` tunes the voice up or down (-24 to 24, for toms and percussion), for example `kick:x...x...@l-3,p-8,s30`. A pattern with any panned voice renders stereo (equal-power pan table); without pan the output stays mono. An unknown option fails with AMP5351.
- **full steps** (note tools NT11, 2026-12-01): a step can say more, and every addition is optional. After `x`, `X`, `o` or `f` a **strength** digit 0 to 9 (`x7` is the old `7`, `x0` is silent); this is from `ample 2` on: in an `ample 1` song such a digit is a step of its own, as in 0.1.32 (`x7` is two steps), and migrating writes it as `xx7` (see [AMPLE versions](language/03-syntax.md#ample-versions)); `<` or `<<` plays it a little earlier and `>` or `>>` later, by the block's **nudge** (percent of a step, 10 % when it is not written); `f` in place of the `x` is a **flam** (a soft grace hit a quarter step before); `r2` to `r32` in place of the `x` is a **roll** (`x...r3..` is 8 steps, `xr3` is two) (that many even hits inside the step, the ratchet rule of the note pipelines; `r3-10` makes every next hit 10 softer, `r3+10` louder); `?` or `?30%` plays the hit with a **chance** in percent (50 without a number; the number is always written with its percent sign), drawn from the block's **seed** (a whole number; the same seed gives the same hits, as `seed=7` in a note pipeline; each voice draws apart); `_` per extra step makes the hit **last longer** (the built-in sound; a sample always plays in full). They combine: `hat:x7>?80%_`. One reading for the build, the check (AMP2095 counts steps, not characters) and both step editors, which keep the text of every step they do not change. Note: a digit right after `x` was two steps before (`x9` was x then 9) and is one step now; no song in the repository wrote that.
- **programmed voices** (note tools NT12, 2026-12-01): a line `voice = helpers` in the block (for example `kick = euclid(5, 16)` or `hat = every(1/8) | accent(every 4) | chance(85%)`) is turned into a grid when the song is checked and built; it replaces the voice of the same name in `pattern` (every lane of it, when the pattern writes the voice twice) or adds a voice; a line cannot follow a voice the pattern writes twice (AMP2102). The helpers (make, change, strength and feel, combine) are listed in `spec/note-ops.json` under `drumOps` and on the learn page about drum steps; random helpers need `seed=`, and `chance(p)` writes `?p` on the hits so the block's `seed` decides. A line that cannot be evaluated is AMP2102. The step editors show the lines read-only and **Bake to grid** writes them into the pattern.
- **map** (optional text, template drums 1.4): replaces voices of the kit by samples of other kit folders, entries separated by `;`, each `voice:folder/sample` (for example `map kick:samples/other/kick2;snare:samples/other/clap`). An entry can also add a voice that the kit does not have; `note-82` to `note-127` are the sound files of the pads (View > MIDI panels > Pad Mapping > Choose sound): the pads play them on that note. The mapped kit folders go into the plan of the take. A malformed entry fails with AMP5351, a sample that is not in the folder with AMP5350.
- **fallback** (optional text, template drums 1.4): a kit folder used for pattern voices the kit does not have. Without it a missing voice is an error (AMP5350); with it the voice plays from the fallback kit and the build warns with AMP5256.
- A voice that has no file, or a grid with other characters, fails the block with AMP5350 or AMP5351 and says what the folder has or what is allowed.

## Named patterns and sections (2026-10-08)

A drums block (and a guitar block, for its strum) can hold several **named patterns** and a **song** that puts them in order:

```
drums beat at 1 for 16 {
  kit samples/rusty-kit
  pattern kick:x.......x....... snare:....x.......x... hat:x.x.x.x.x.x.x.x.
  patterns verse=kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x. / fill=kick:xxxxxxxx snare:xxxxxxxx hat:xxxxxxxx
  song pattern*3 fill verse*4 fill
}
```

- `patterns`: `name=voice grids` entries separated by ` / `. Names are letters, digits, `-` and `_`; `pattern`, `beat-A` and `beat-B` are taken. The grids are the same as in `pattern`, with all voice options.
- `song`: the sections in order, each a pattern name and optionally `*bars` (one bar when it is left out). The word `pattern` is the plain pattern of the block; `beat-A` and `beat-B` work too, and `rest` is a bar without a hit (`pattern*4 rest*2`; a pattern of the block that is called rest goes before it). Bar k of the block plays entry k of the sequence; the sequence repeats when the block is longer. Without `song` the plain pattern plays on every bar, as before.
- A name in `song` that is not a pattern, a repeat that is not a whole number from 1 to 999 and a pattern defined twice are AMP5351. The built-in sound (no kit) takes `patterns` and `song` too.
- For the guitar the entries are strums (`verse=D...D.u.D.u. / fill=DdDdDdDd...`) and the word `pattern` means the plain `strum`.
- In the properties panel the grid has a pattern chooser (New, Duplicate, Rename, Delete) and a strip of sections (chips with their bars, move, remove, drag to reorder); the **Patterns view** (the button in the panel, the block menu) shows the lanes with the samples, the grid and the sections full width. Bass and piano have no pattern grammar of their own; they get one in the planned sequencer block.

## Velocity layers

A voice or note may have several recordings for soft and hard playing. `name.wav` is layer 1, round robin 1; `name_v<L>_r<R>.wav` is layer L, round robin R (`kick_v2_r1.wav`, `c3_v3_r1.wav`). `name_v<L>.wav` without `_r<R>` is layer L, round robin 1 (`snare_v2.wav` = `snare_v2_r1.wav`), and `name_r<R>.wav` is layer 1, round robin R. With N the highest layer number of a voice or note, a velocity v (0 to 32768) plays layer `min(N-1, v*N/32769)` (0 based, integer arithmetic); a layer without a file is played by the nearest layer that has one (the lower on a tie). A folder without layer files sounds exactly as before.

- **Drums:** `o` is velocity 14000, `x` 26000, `X` 32768 (humanize changes it a little first).
- **Guitar:** `D` 32768, `U` 26000, `d` 20000, `u` 16000.
- **Piano and bass:** every note of the `midi-clip` has a MIDI velocity (1 to 127, default 96) that is scaled to 0..32768 for the layer and also scales the gain (96 is the old level). In a `melody` write it as a third field: `c4:1:110`. The bass uses the velocity of the lowest note of the bar.
- Every layer file is hashed into the plan, so replacing `kick_v2_r1.wav` makes a new take.

## SFZ sets (2026-10-15, Phase 1 "basis" of `plan/sfz-import/README.md`)

A `set` (not yet `kit`) value may name an `.sfz` file instead of a folder of note-named WAVs, for example `set samples/karoryfer/unruly-drums.sfz`. AMPLE reads the file's own opcodes instead of a filename convention, so a pack's own mapping is used as-is — no manual fetch-and-rename step is needed for a pitched instrument.

- **What is read today:** `<global>`/`<master>`/`<group>`/`<region>` header inheritance, `#include` (verbatim, nested, relative to the *root SFZ file's folder*, also from a nested include), `#define` (textual substitution), `sample` (with `default_path`), `lokey`/`hikey`/`key`, `pitch_keycenter` (default: `key`, else `lokey`), `lovel`/`hivel` (0-127, scaled to AMPLE's 0-32768 velocity range the same way MIDI velocity is), `tune` (cents) and `transpose` (semitones, both rounded to AMPLE's whole-semitone `Region.Tune`), `volume`/`gain` (dB), `seq_position` (round robin position), `group`/`off_by` (SFZ03, drum kits only, see below), `amp_velcurve_000`..`amp_velcurve_127` (a static velocity-to-amplitude table, linearly interpolated between the points given, holding the nearest point's level outside its range; applied on top of `volume`/`gain` at note time, replacing the default linear velocity response for that region only — layer/round-robin selection itself stays linear), and `cutoff`/`fil_type`/`fil_veltrack` (a static or velocity-tracked low-pass only: `lpf_1p` one stage, `lpf_2p` — the SFZ default when `fil_type` is left out — two stages in series, reusing the engine's existing integer one-pole filter; `fil_veltrack` (cents, -9600 to 9600) moves the cutoff at max velocity relative to velocity 0, using the same cents-to-ratio math pitch-shifting already uses; any other `fil_type` and `resonance` are kept-and-warned, no filter envelope yet).
- **`default_path` in `<control>`** is text put before every `sample` that follows, as the SFZ format has it: write the slash
  (`default_path=../Samples/`). A new `<control>` replaces it. In a `<global>`, `<master>`, `<group>` or `<region>` it is a folder, and goes before the
  one of the `<control>`. A file whose samples are all found without the `<control>` keeps those, because AMPLE did not read it there before.
  Every path stays in the project (or the pack); a sample outside it is refused (AMP5395), so copy it into the project first.
  A path, with its `default_path`, is at most 4,096 characters. When the samples are in both places, the build says so (AMP5394): AMPLE plays the ones
  without the `<control>`, another player the other ones.
- **`note_offset` and `octave_offset` in `<control>`** (from `ample 4`) are added to the keys that are written in the regions below it: `key`, `lokey`,
  `hikey` and `pitch_keycenter` move `note_offset` + 12 x `octave_offset` semitones up. So with `note_offset=12` a region with `key=60` plays on 72.
  When a file has more than one `<control>`, the word of the block decides:
  - `sfz-keys control` (the default from `ample 4`): an offset holds until a later `<control>` writes another value for it, each of the two on its own;
    a new `<control>` clears only the `default_path`. sfizz plays it so, and ARIA by the description on sfzformat.com (not tried here).
  - `sfz-keys linuxsampler`: a new `<control>` begins without offsets, as in LinuxSampler.
  - `sfz-keys ample-legacy-v0.3.2`: no offset moves a key, as in `ample 3`, with a warning. A song of `ample 3` or older has this reading without the word.

  The offsets go from -127 to 127 semitones and from -10 to 10 octaves; a larger one counts as the largest. A
  range that goes past 0 or 127 stops there; a region that is wholly past it is skipped, and the build says so (AMP5394). A value that is not a whole
  number moves nothing and ends the offset from before, and gives a warning too. `fil_keycenter` stays as it is written. For a `kit` the moved key names the voice.
- **Other opcodes of a `<control>`** (`set_ccN` and others) are not read, and the build says so (AMP5394), also on the sampler 2.0.
  `label_*` and `hint_*` are left out without a warning: they have no sound.
- **Also read today (2026-10-15):** `lfo01_freq`/`lfo01_pitch`/`lfo01_delay` (a pitch LFO, triangle wave only - forces the whole block through the per-frame expressive playback path); `fileg_attack`/`decay`/`sustain`/`release`/`hold`/`depth` (a filter envelope, same force-expressive note); `trigger=release` (a release-triggered companion region, see "SFZ sets and release samples" below) and, for a pitched `set` rendered by the `piano` block only, `trigger=first`/`legato`; `xfin_lovel`/`xfin_hivel`/`xfout_lovel`/`xfout_hivel` (a one-sided velocity-edge gain taper on the region `RegionResolver.Choose` already picked, not a true two-region crossfade); `resonance` (dB, an approximation - a gain bump just below the cutoff, not a true resonant filter pole); and, for a drums kit, `off_time` (overrides the block's choke fade) and `polyphony`/`note_polyphony` (caps simultaneous hits of one voice, first-come-first-served).
- **What is not read yet, and is kept-and-warned (AMP5394) rather than silently dropped:** `pan` (no per-region pan field exists yet), `offset`/`end` (sample trimming), `pitch_keytrack` other than 100, non-low-pass filter types, `trigger=first`/`legato` for bass/guitar (see below), `off_mode=normal`, the `<curve>`-block form of curves, LFOs beyond the first/pitch-only, and every `*_onccN` opcode.
- **Controllers (`*_onccN`):** on the sampler 2.0 a region follows the controllers of the clip (`cc "74=auto(1:20, 2:100)"` and so on) per sample; see "Controllers of the clip" below. A 1.x set (`set`, `zone`) does not read them: they are kept and reported with AMP5394.
- **Loops and amplitude envelopes:** `loop_mode=loop_continuous` and `loop_sustain` both use AMPLE's sustain-loop playback; `no_loop`, `one_shot` and an absent mode do not loop. `loop_start`/`loop_end` are sample-native frame positions, rescaled to the build rate; an omitted end uses the whole decoded sample. `loop_crossfade` is in seconds. AMPLE does not distinguish continuous from sustain looping after note-off. `ampeg_attack`/`decay`/`release`/`hold` (seconds) and `ampeg_sustain` (percent) configure the region's integer ADSR (`hold` is a plateau at full level between attack and decay); an absent envelope leaves the old fixed fade. These apply to pitched `set` regions; filter envelopes and release-triggered samples remain open. See `plan/sfz-import/README.md`.
- **A `kit` (drums) value may also name an `.sfz` file (SFZ05):** each region's key is mapped to a voice name through the General MIDI percussion map (`36`→`kick`, `38`→`snare`, `42`/`44`→`hat`, `46`→`hat-open`, `49`/`52`/`55`/`57`→`crash`, `51`/`53`/`59`→`ride`, every other tom key→`tom`, ...) instead of becoming a pitched region — this is a real, documented standard, not a guess, but several related GM keys deliberately collapse onto one AMPLE voice name (every tom key becomes `tom`). A key the map does not know becomes `key<N>` (still addressable in a `pattern`, just without a friendly name) and warns (AMP5394). A region needs `key`/`pitch_keycenter`/`lokey` to be read at all.
- **`group`/`off_by` (SFZ03, drum kits only):** every region sharing a `group` number is closed by a hit of any region declaring that number as its `off_by` — checked at region precision (SFZ12, 2026-10-16): the choke-and-fade mixing pass looks at each hit's own resolved `Region.Group`/`Region.OffBy`, so when one AMPLE voice name covers more than one region with different group membership (for example a soft, ungrouped articulation layered with a hard, grouped one on the same key), only the hit whose own region is actually in the group gets cut — not every hit of that voice name. `SfzReader` still also derives the older `voice:closer1,closer2` text form into its result (for the documented wire format), but the `drums` block's own hand-written `choke` parameter and the SFZ-sourced region choke are now two independent checks feeding the one mixing pass, not one merged into the other. `off_mode=normal` is not read yet (kept-and-warned); `off_time` overrides the block's whole-block choke fade (see above).
- **In the browser preview (2026-12-07):** an `.sfz` kit of the project plays in the browser too (`sfzDrumKit` in `web/lib/sfz-twin.mjs`, the file and its includes and samples through `/api/project/audio`), with the same names, layers, round robins, tune, volume, ampeg envelope, polyphony, `group`/`off_by` and `off_time`; vector cases `sfz-kit` and `sfz-kit-map`. An `.sfz` of a pack (`pack:...sfz`), an `#include` that is not an `.sfz` file, and stereo samples in a block that another set makes stereo are built by the server.
- **Paths are root-jailed, one level wider than the `.sfz` file itself (SFZ06):** every `#include` and `sample=` path must resolve inside the whole project (a project-relative `set`/`kit` value) or inside the matched pack's own folder (a `pack:` value) — never anywhere else on disk. This is wider than just the `.sfz` file's own folder tree on purpose: a real pack's programs and samples commonly sit in sibling folders (confirmed against Karoryfer's "Frankensnare", whose `Programs/*.sfz` reach `../Samples/...`), which a same-folder-only jail would reject outright.
- **Only WAV (PCM or float) samples are read, same as a plain folder set** — a real pack's samples are often FLAC; `fetch-audio-packs.mjs`'s own ffmpeg conversion is still the only path to use a FLAC-only pack's audio with AMPLE today.
- **In plans and the cache:** the `.sfz` file itself, every file it `#include`s and every sample it references are each hashed into the plan (`kind: sample`), exactly like every WAV of a folder-based set today — change any one of them and the block makes a new take, changing an unrelated file next to them does not.
- **Stereo samples:** in an `ample 2` song a `set` or `kit` whose `.sfz` file names a stereo sample plays stereo: the block is rendered once per side, each sample from its own channel (a mono sample plays the same on both sides). An `ample 1` song plays only the left channel of a stereo sample, as 0.1.32 did; its output stays mono and does not change. The reading is part of the plan (`sfz-reading:3`).
- A damaged or missing `.sfz` file, or one with no usable region, fails the block with AMP5350 (wrapping the underlying AMP5395 detail).

## SFZ regions on the sampler 2.0

A `sampler` with sections that names an `.sfz` file (`sfz { file x.sfz }`) plays each region with its own sound. A region that writes none of the opcodes below uses the `filter`, `env`, `lfo`, `mod` and `amp` sections of the block; a region that writes any of them replaces the part it writes (its filter, its amplifier envelope, its LFOs) for that region only. The twin in the browser (`web/lib/sfz-voice.mjs`) and the engine (`Sfz/SfzVoice.cs`) read the same table, `spec-tests/sfz-voice/cases.json`. A stereo sample of the file plays stereo, each side from its own channel. A block with sections is read as `ample 2` in every song, also in an `ample 1` song, so the sampler 2.0 always plays an SFZ stereo sample in stereo.

| Opcodes | What it does |
| --- | --- |
| `cutoff`, `fil_type`, `resonance` | One filter. `fil_type` default `lpf_2p`; `lpf_1p`, `hpf_1p`, `bpf_1p`, `brf_1p`, `apf_1p`, `lpf_2p`, `hpf_2p`, `bpf_2p`, `brf_2p`, the `_sv` forms of the 2-pole types, `lpf_4p`, `hpf_4p`, `lpf_6p`, `hpf_6p`, `pkf_2p`, `peq`, `lsh`, `hsh` and `comb` map to the clean filter of the voice with that type and slope. `resonance` is the peak in dB (0 to 40). No `cutoff` means no filter. |
| `fil_keytrack`, `fil_keycenter` | Cents per key from the centre key (default 60); the filter follows at most 100 cents per key. |
| `fil_veltrack`, `fil_gain` | Cents at velocity 127 (up to four octaves; a negative value is left out), and the gain of a shelf or peak in dB (-24 to 24). |
| `fileg_delay`, `fileg_attack`, `fileg_hold`, `fileg_decay`, `fileg_sustain`, `fileg_release`, `fileg_depth` | The filter envelope (envelope 1 of the region) and its depth in cents (4800 cents is 100 %). Seconds; sustain in percent (default 100). Linear segments. |
| `ampeg_delay`, `ampeg_attack`, `ampeg_hold`, `ampeg_decay`, `ampeg_sustain`, `ampeg_release` | The amplifier envelope of the region, as above; release at least 1 ms. |
| `pitcheg_*`, `pitcheg_depth` | A pitch envelope (envelope 2), depth in cents, routed to the pitch (48 semitones is the full span of the route). |
| `pitchlfo_freq`, `pitchlfo_depth`, `amplfo_freq`, `amplfo_depth`, `fillfo_freq`, `fillfo_depth`, each with `_delay` and `_fade` | Triangle LFOs on the pitch (cents), the level (dB) and the cutoff (cents; needs a `cutoff`). One LFO of each kind per region. |
| `lfoNN_freq`, `lfoNN_wave`, `lfoNN_phase`, `lfoNN_delay`, `lfoNN_fade`, `lfoNN_pitch`, `lfoNN_cutoff`, `lfoNN_volume` | The SFZ 2 LFOs: one LFO each (slots 4 to 8 of the voice, so at most five), with the targets pitch (cents), cutoff (cents; needs a `cutoff`) and volume (dB). `lfoNN_wave` 0 triangle, 1 sine, 2 pulse 75 %, 3 square, 4 pulse 25 %, 5 pulse 12.5 %, 6 saw up, 7 saw down. An LFO without a target, or with a frequency of 0, is left out. Another target, `lfoNN_cutoff2` (the second filter) and `lfoNN_pan` (percent), are read too. |
| `egNN_time0` to `egNN_time31`, `egNN_level0` to `egNN_level31`, `egNN_sustain`, `egNN_loop`, `egNN_loop_count`, and the targets of the table below | The SFZ 2 envelopes: envelope slots 3 to 8, so at most six. Point M takes `egNN_timeM` seconds to reach `egNN_levelM` (-1 to 1; point 0 is where it starts, default level 0); `egNN_sustain` is the point it holds while the key is down, the later points play after the release. `egNN_loop` is the point the envelope goes back to when it reaches the sustain point, while the key is down (it needs a sustain point after it); `egNN_loop_count` is how many times that section plays in all (the first pass included); after that the envelope holds the level of the sustain point while the key is down. Without it the loop repeats while the key is held. A level below 0 makes the envelope bipolar. An envelope without a target is left out. |
| `lfoNN_<target>` and `egNN_<target>` | `pitch` (cents), `cutoff` and `cutoff2` (cents), `resonance` and `resonance2` (dB), `volume` (dB), `amplitude` (percent), `pan` (percent), `eqNfreq` (Hz), `eqNbw` (octaves) and `eqNgain` (dB). Each is added in the unit of the opcode (dB of resonance, percent of amplitude, Hz, octaves of bandwidth) and then converted, so a sum of several sources is exact. A band that a target moves exists even at a gain of 0. |
| `cutoff2`, `fil2_type`, `resonance2`, `fil2_keytrack`, `fil2_keycenter`, `fil2_veltrack`, `fil2_gain` | A second filter after the first, read like `cutoff`, `fil_type`, ... (no `fileg_depth`: move it with `egNN_cutoff2` or `lfoNN_cutoff2`). |
| `eqN_freq`, `eqN_bw`, `eqN_gain`, `eqN_type` (N 1 to 3) | Three bands after the filters: a peak (`peak`) or a shelf (`lshelf`, `hshelf`) of `eqN_gain` dB (-24 to 24; a band without gain that nothing moves is left out) at `eqN_freq` Hz (default 50, 500 and 5000), `eqN_bw` octaves wide (default 1). `eqN_vel2gain` (dB) and `eqN_vel2freq` (Hz) are what the full velocity adds, linearly with the velocity. |
| `amp_veltrack`, `amp_velcurve_N` | The level by velocity: `amp_veltrack` in percent (default 100: linear, as before; negative turns it over), `amp_velcurve_N` points between which the level is interpolated. |

Not read on the sampler 2.0 (the opcode is ignored without a warning): `lfoNN_*` and `egNN_*` targets other than the ones above, `pitch_veltrack`, `amp_keytrack`, `amp_keycenter`, `amp_random`, `pitch_random`, `fil_random`, `offset`, `end`, `count`, `delay`, `delay_random`, `ampeg_vel2*`, `fileg_vel2*`, `pitcheg_vel2*`, `ampeg_dynamic`, `ampeg_start`, the `<effect>` header, `sw_*` key switches, `bend_up` and `bend_down`, `locc`/`hicc`, `lochan`/`hichan`, `polyphony`, `note_polyphony`, `sustain_cc`, `xfin_*`/`xfout_*` (read by the 1.x sets only), `loop_type`, `loop_count`, `output`, `bend_step`, `rt_decay`, `sostenuto_*` and `waveguide`. Controller opcodes that are not read: `*_onccN` of opcodes this table does not list (`ampeg_start`, `ampeg_vel2*`), and built-in curves above 6 (without a `<curve>` block).

### Controllers of the clip

The clip of the notes (`from m.notes -> notes`) writes controllers with `cc "74=auto(1:20, 2:100)"`. A sampler 2.0 region reads them as the sources `cc0` to `cc127`, once per sample: the value is the clip value at that sample (the last event, held between events; the value of `set_ccN` or 0 where the clip writes none, 0 to 1 for 0 to 127). Smoothing follows the take, so the same song renders the same bytes.

| Opcode | Meaning |
| --- | --- |
| `X_onccN`, `X_ccN`, `XccN` | The controller N moves X by the amount of the opcode at full value (the unit of X: cents for `pitch`, `tune` and `cutoff`, dB for `volume`, `gain` and `resonance`, percent for `pan` and `amplitude`, Hz, octaves and dB for `eqNfreq`, `eqNbw`, `eqNgain`). X is `pitch`, `tune`, `cutoff`, `cutoff2`, `resonance`, `resonance2`, `volume`, `gain`, `pan`, `amplitude` or an EQ target. The `volume` of the region and every `volume_onccN` add up in dB and are applied once (up to +48 dB, down to -144 dB); the 12 dB limit of the generic level slot of a sampler 2.0 does not apply. |
| `X_curveccN` | The shape of the controller for X: a `<curve>` block of the file with that `curve_index` wins; otherwise 0 is the controller as it is, 1 is bipolar (-1 to 1), 2 inverted (1 to 0), 3 inverted bipolar, 4 squared, 5 square root and 6 the square root of what is left (1 down to 0). Another index is reported and the controller stays as it is. |
| `X_smoothccN` | Smoothing of the controller for X in milliseconds, applied after the curve. |
| `X_stepccN` | The controller is rounded down to a multiple of this many controller units (0 to 127) before the curve. |
| `pitchlfo_depth_onccN`, `amplfo_depth_onccN`, `fillfo_depth_onccN`, `fileg_depth_onccN`, `pitcheg_depth_onccN`, `lfoNN_X_onccN`, `egNN_X_onccN` | The controller scales the depth of the LFO or envelope, or moves the target of an `lfoNN` or `egNN`. |
| `ampeg_X_onccN`, `fileg_X_onccN`, `pitcheg_X_onccN` (X is `delay`, `attack`, `hold`, `decay`, `sustain`, `release`), `egNN_timeM_onccN`, `egNN_levelM_onccN` | The controller moves a time (seconds), the sustain (percent) or a level of the envelope. An envelope reads its values once when a note starts, so the controller counts at the first frame of the note; `_curveccN` and `_stepccN` apply, `_smoothccN` does not. |
| `set_ccN`, `set_hdccN` | The value of the controller where the clip writes none (0 to 127, or 0 to 1 for `hd`). |
| `<curve>` with `curve_index` and `vNNN` | Points of a curve (value 0 to 1 at controller NNN, 0 to 127), joined by straight lines; outside the first and last point the nearest value holds. |

The order for one opcode: controller, step, curve, amount, depth controller, smoothing. A cutoff by controller needs a `cutoff` (and `fil_type`) on the region, as for an LFO. A block that follows controllers does not list them in the "plays only volume, expression and pan" warning.

## Per-set gain and tuning

An optional `set.json` in the sample folder, `{ "gain": -3, "tune": 1 }`, evens out packs: `gain` is in dB (-24 to 12, decimals allowed) applied to every region of the set, `tune` is whole semitones (-24 to 24) by which the recordings sound sharp (they are played that much lower, drums included). Block parameters (`gain`, strum, pattern) stay as they are on top. The file is hashed into the plan (`set.json` as a `sample` input), so editing it makes a new take; a file that is not such an object fails the block with AMP5350. No file means gain 0 and tune 0, unchanged bytes.

## Sustain loops and an integer envelope (S08, 2026-10-15)

`set.json` may also carry two optional, independent entries. Neither changes a set that does not use them: without them a region's `LoopMode` stays `none` and the note fades the same fixed way it always has.

- **`loops`**, per base name (the same name a `.wav`/`_v<L>_r<R>.wav` or an SFZ region resolves to): `{ "loops": { "arco": { "start": 1000, "end": 5000, "crossfade": 200 } } }`. `start`/`end`/`crossfade` are sample frames at the project's build rate. Playback runs the raw recording from its own start up to `end`; once a note needs more frames than the recording has, it wraps back to `start` and repeats forever, blending the last `crossfade` frames of each pass into the material just before `start` so the wrap point is not an audible click (`LoopPlayer`, already used standalone before this). A note shorter than the recording is unaffected — only a note that actually runs out of recorded audio ever loops.
- **`envelope`**: one integer ADSR for the whole set, in whole milliseconds and a 0-100 sustain percentage: `{ "envelope": { "attack": 5, "hold": 0, "decay": 50, "sustain": 80, "release": 200 } }`. Applied per note in place of the renderer's usual fixed fade (today: play the recording, then a fixed ~120 ms linear fade-out): attack ramps from silence, an optional `hold` plateaus at full level, decay eases to the sustain level, the note holds at sustain for as long as it is held, then release fades from wherever the envelope had reached. An explicit per-note `rel=` (note expression) always wins over the set's envelope for that one note — a performance override is more specific than the sample's own authored envelope.
- **Where this is wired in today:** the guitar/bass/piano sampled-set note paths (`PlayNote`/`PlayExpressiveNote`, including `.sfz`-sourced pitched sets). The drums `kit` path reads the **`envelope`** since 2026-10-20 (each hit runs through the set's attack/decay/sustain/release over its own length) but never **`loops`**: a one-shot drum hit has nothing to sustain.
- Every region's loop/envelope choice is deterministic and integer (no floating point, no real-time clock): the same song and seed render the same bytes on every machine, exactly like the rest of the sampler.

## Round robins

Several files for the same voice, note and layer (`kick_v1_r1.wav`, `kick_v1_r2.wav`, ...) are different recordings of the same hit. Each hit picks one of them from its own deterministic stream: a `StableRng` seeded with the block seed xor a constant xor a hash of the voice name (drums: one stream per voice; guitar, piano and bass: one stream for the notes). It is a different stream from the humanize one, so the humanize timing and volume of existing takes do not change. The streams start again at every render: the same song gives the same hits on two runs and on another path, another seed gives other choices. The renderers of drums, bass, piano and guitar are version 2.

## Guitar

```
guitar gitaar at 1 for 8 {
  set samples/emily-guitar
  strum D...D.u.D...D.u.
  voicing open
  stagger 22
  gain 0
  from chords.notes -> notes
}
```

- **The set folder** holds recorded notes named by note: `e2.wav`, `a2.wav`, `c3.wav`, `eb3.wav`, `gb3.wav`, `c#4.wav` (C4 is middle C). A note that is not recorded is made from the **nearest** recording, played faster or slower (like a tape), so a set with a recording every third semitone is enough.
- **The chords** come in as notes (the `notes` input, for example from a `midi-clip`). The root of each bar's chord decides the strings.
- **voicing:** `open` (five strings: the root low, the fifth, the octave, the third above that and a high fifth), `triad` (root, third, fifth around middle C) or `power` (root, fifth, octave).
- **strum:** four steps for every beat (16 in 4/4, 12 in 3/4), or the **steps** parameter of the block (`steps 8` makes every step twice as long, so the strum plays at half speed whatever the tempo of the song is); several bars separated by `|` cycle by bar number. `D` a loud down-strum, `d` a soft one, `U` a loud up-strum, `u` a soft one, `x` mutes the strings, `.` lets them ring. A strum plays the strings one after the other, **stagger** milliseconds apart (0 to 80, default 22); an up-strum plays them in the opposite order. Strings ring until the next strum.
- **gain** in dB (-24 to 12).
- A set without note-named files, a strum with other characters or an unknown voicing fails the block with AMP5350 or AMP5351.

## In the web UI

Select a drums or guitar block and the properties panel shows a step editor above the parameters (the same text parameters stay below it, and the source stays the truth):

- **Drums:** a **sample kit** chooser (the folders of the project that hold WAV files; the built-in sound is listed as such) and a grid with one row per voice, as wide as the **steps** of the block (16 without it). With the built-in sound the voices are kick, snare, hat, openhat, clap, rim, tom, lowtom, hightom and crash (no pan and tune there). A click cycles a step through rest, hit (x), accent (X), ghost note (o). Add a voice of the kit, remove one, start from a preset (beat-A, beat-B) or clear the grid; a voice without a file is struck through in red with the message the build would give. Typed number fields (with arrows, and optional sliders, see [Web UI](web-ui.md)) write **steps**, **swing** and **humanize**; the guitar has **stagger** and **gain**.
- **Guitar:** a **sample set** chooser (folders with note-named files), a strum row (rest, D, d, U, u, x per step), extra bars for a pattern that changes per bar, and the voicing.
- A pattern or strum that cannot be read as a grid is not hidden: the panel says why and offers a reset; the text field stays editable.
- The editors are disabled while the block is locked or the song has errors, like the other parameters.

## Determinism

Internally a folder becomes an `Instrument` (a list of immutable `Region` records: key and velocity range, root, tune, gain, loop fields, group, sequence position, sample) and `RegionResolver.Pick` / `PickVoice` choose the region for a note or voice, velocity and counter. Drums, guitar, piano and bass all play through it (the guitar shares the nearest-note code of piano and bass). One file is one region, so sound and bytes are unchanged.

All of it is integer arithmetic: the same files, the same song and the same seed give the same samples on every machine (the pitch ratios come from the decimal twelfth root of two, not from floating-point maths). The renderers say so in their toolprint (`ample-sampler`).

## Words from a file

A `lyrics` block names a file with `file lyrics/song.lyr`. When that file exists and is not empty, **its lines are the words** (without the `[bar N]` markers); otherwise the `text` parameter is used (lines separated by ` / `). The hash of the file is part of the plan, so editing the words in the lyrics editor makes the voice a new take, and the web UI marks the build as out of date through `GET /api/doc/inputs`.

## Not built

- No audition of single samples and no waveform view in the UI yet: sets are folders on disk, and the step editors only write the text parameters.
- Sample sets are looked up in the project only (not in linked folders or packs yet).
- The demo packs still hold one hit per note (the mf round robin 1 and the vl8 hits); layers and round robins are for packs that bring them.
- The `bass` and `piano` blocks still synthesise; a sampled piano is the same as the guitar block with another set.
- SFZ reading (see "SFZ sets" above) does not yet cover release-triggered samples, filter modulation/envelope, LFOs or `<curve>` blocks; `plan/sfz-import/README.md` tracks the remaining work.

## Building a set with the assistant (2026-10-20)

The assistant can make a sample set itself. Plan: `plan/sample-set-assistant/README.md`.

- **`ample_sample_set_add`** turns an audio file into one WAV of a set: `source` is a project audio file, or `workspace/<path>` for a fetched preview (mp3, flac, ogg, aiff, m4a; decoded to WAV with ffmpeg),
  `destination` a new `.wav` inside the set folder named by note (`samples/campfire/c4.wav`; a layer is `c4_v2_r1.wav`). It never overwrites and changes only the staged proposal.
- **`loop: true`** finds loop points for that sample and writes them into the folder's `set.json` under its base name (a layer loops under the same name). The search is deterministic: the
  loop starts after the attack (20 to 50 percent of the sample), ends in the tail (55 to 95 percent), and the pair whose ~10 ms of audio before the end best matches the audio before the start wins
  (normalised correlation times how alike the energy is); both points move to the nearest rising zero crossing and the crossfade is ~5 ms. The answer carries `start`, `end`, `crossfade` and a
  `quality` (near 1 is a clean loop). A sample under a quarter of a second, or with no matching stretch, gets `found: false` and plays as a one-shot (right for a pluck). The points are written as plain
  numbers: a build never depends on the finder.
- **`envelope`** writes one ADSR for the whole set (`attack`, `hold`, `decay` and `release` in ms, `sustain` 0-100) next to the loops; a later call keeps the loops already there.
- The block or channel then plays the folder with `set=samples/campfire` (a drums block with `kit=`). No `.sf2` is written (a set is a folder, hashed into the plan like any sample).
