# Changelog

What reached this repository, release by release, newest first. Version
numbers match the release tags (`ample-v<version>`). For how to migrate a song
from an older `ample N` version, see `ample migrate` and the guide.

## Unreleased

### Added

- **Live everything, part 1.** `import-amplet`, `miauw` and the
  `sequencer` (every channel kind, lanes, 16-bit and float) play live in Fuse
  and Pulse. A `join` plays its inputs one after the other live. `speech` in
  words mode is rendered on a background thread when the song opens and plays
  as soon as it is ready; until then it is silent.
- **Plugins live: turn a knob, hear it.** Plugin effects and instruments run
  live in Fuse and Pulse, so a knob change is heard at once. `out2` to `out5`
  of a plugin effect and of a plugin instrument play live from the one running
  plugin; a link to an output the plugin does not give live plays its take and
  names that output in its reason. The project setting Safe plugin mode
  (`settings.safePluginMode` in `.ample/project.json`) uses a fixed look-ahead
  instead of the adaptive one.
- **Float twins (`ample 3`).** fade, crossfade, cut, shift, splitter, send,
  delay-llama, macro, import-audio and drum-voice play live in float;
  `normalize` and `denoise` play live from a measurement of their whole input.
- **Pulse.** `pulse.come-in` (`bar`, `direct` or `fade`) says how a part that
  was not ready comes in. On a slow computer a take setting, a window of rings
  and voices spread over threads keep the live tree going; a branch that cannot
  keep real time stutters instead of going silent, and the time display turns
  red while it is behind.
- **Studio.** An export window per part, a piano roll from the code with Play,
  editable computed notes and a channel rack. Every setting has a tooltip, and
  plugin settings can be edited in the Studio editor.
- **Source control in Serendipity, when you want it.** It is off in every
  project until you turn it on; a short wizard shows what will be kept first.
  Then a panel lists the changed files, makes a checkpoint with a message and
  shows the latest revisions, and the status bar shows the branch. Undo and
  AMPLE Redux work the same with or without it. On or off goes
  along when you move or copy the project folder.
- **Undo in Serendipity takes the first keys too.** Text you type right after
  opening a song or right after an Undo is a step of its own, and a Redo no
  longer throws it away.
- **Project history in Serendipity.** The menu Source Control opens the branches as a
  tree (Ctrl+Alt+B), every revision as a graph or a list (Ctrl+Alt+H) and a
  comparison of any two states (Ctrl+Alt+D). Checkpoint, go, new branch, tag,
  promote, drop and clean up work without a server, and *Look only* shows an
  older state read-only while your open files wait exactly as they are.
- **Editors.** Every keyword of the code language (helpers, types, control
  flow, components) is coloured in the Windows Studio and on the web, from one
  list in `spec/tokens.json`.
- **Tools.** `tools/test-skips.mjs` (the skipped-test report of CI),
  `tools/check-pack-mirror.mjs` and `tools/build-sample-pack-zips.mjs`.

### Changed

- **`ample 4` is the current version.** New songs write it; an `ample 3` song
  plays as before. "Migrate to ample 4" (`ample migrate <file> --write`) keeps
  every sound by default and writes the old word into each block that would
  sound different. Per block the author may take the new sound instead
  (`ample migrate <file> --new-sound` for every block, `--new-sound a,b` for
  some).
- From ample 4 the old drum kit spellings `kit builtin` and `kit kit/tape`
  give the warning AMP1156 (an error under `strict on`); the fix writes
  `kit ample-circuit`. Ample 1 to 3 songs are not warned.
- From ample 4 a `fail` is never caught: a `try` in the process of an audio
  component no longer handles it, and the build stops with AMP6002. Ample 3
  and older songs still catch it, with the new warning AMP6023 (an error
  under `strict on`). Migrating to ample 4 writes `require false, ...` for
  such a `fail`.
- The `variants` block is deprecated: in `ample 3` and older it gets the
  warning AMP2117 (it builds nothing; use the variants window or
  `ample variants`). In `ample 4` it is the error AMP2118, and migrating to
  ample 4 deletes it and links what read its pick to what fed it.
- Build: eq, bitcrusher, filter, deesser, width and duck keep the take
  precision of 0.3.0 in `ample 3` songs (float only after a float input; a
  16-bit input gives a 16-bit take). In ample 4 they are float by type, and
  the live twins now follow Build. The block word `takes ample-legacy-v0.3.0`
  keeps the rule of ample 3 in an ample 4 song.
- The pack set `vsco-2-ce/violin-pizzicato` sounds one octave above its file
  names (g2 to d5 hold G3 to D6). `ample 3` songs keep playing the names as
  written; in ample 4 a `bass`, `piano` or `guitar` block plays the written
  note. The new word `tuning ample-legacy-v0.3.0` keeps the reading of ample 3.
- SoundFont voices keep their envelope gain and sum one block at a time.
- Documentation: every page reads its spec version from `spec/version.json`;
  the examples of the docs, the demo songs of the docs and the Lite demos, the
  welcome song and the components of the demos are written in `ample 3` (the
  Remix demo songs and the demo projects stay `ample 2`); the grammar now covers
  helpers, types, control flow and components; the release and security pages
  describe the current state, and every status line has a date.
- **Serendipity:** the check of a song goes on when the screen has no quiet moment, and the lights on the board no longer keep the window drawing after a song that played is closed.
- **VLC:** a jump in a song always starts at the place you chose. Now and then the first tenth of a second after the jump was missing.
- **Studio, keys on a plugin:** the line that says the keys play a plugin with the settings it had no longer disappears now and then while it still holds.
- **Sequencer, a channel without a sound yet:** a new drum channel without a sample, or a loop without a file, is silent and says so on its card and in the channel rack. It stopped the
  build of the whole sequence before.
- The Studio stays quick with large songs: a knob write parses the song once
  instead of many times, and board text and note marks no longer make the UI
  lag.

### Fixed

- Pulse: a cold start parses the song once and says honestly what it waits
  for; notes are made on open; a jump starts at once and is kept while a tree
  is made; Stop stops; a take whose data is gone is not used; a shared branch
  that lies far behind or ahead plays again.
- A plugin effect places the blocks of each loop of a take correctly, also
  after the second loop.
- The Studio checks the migration fix when you choose it.
- The Explorer no longer floods the UI Automation tree.

## 0.3.0 (16 December 2026)

The first release with `ample 3`. Pull requests #704 and #705 carry it here.

### Added

- **Float takes (`ample 3`).** Songs of `ample 3` keep 32-bit float between
  every block and path: in the build, in the browser preview and live in
  Pulse and Fuse. Exports in 24-bit and 32-bit float come from the float mix.
  `takes 16` keeps 16-bit takes; `takes float ample-legacy-v0.2.2` keeps the
  four blocks of `ample 2`. Songs of `ample 1` and `ample 2` keep their bytes.
  A Studio window shows which blocks become float and why. See the guide page
  "Float takes".
- **Plugins of other makers.** The blocks `plugin-instrument` and
  `plugin-effect` run a CLAP, VST3 or VST2 plugin found in the scan folders
  of the computer through a separate host program (32- and 64-bit plugins in
  their own process). The song names the plugin and the version it needs.
  A plugin file runs only after you approve that exact file (by its hash);
  a crash or a hang blocks the file. Plugins work in the native Studio; the
  web version, a server and the command line play a stored take. Plugins are
  on by default from `ample 3`. See the guide page "Plugins".
- **Plugin state.** A plugin block keeps its state (knobs and patch) in the
  song, so a song opened on another computer sounds as it was saved.
- **Plugin glue in the Windows installer.** The installer carries the plugin
  glue programs (x64 and x86), so plugins work after a normal install.
- Plugins play live in Fuse and Pulse through a live twin; a missing or
  outdated plugin plays its stored take and says so. The Studio has a
  Plugins window, the plugin's own editor window and a control dialog.
- **`import-amplet`**: another song of the project as a sound (its master or
  one output, a bar range or a section, a stereo pair, the song's own tempo
  or this one). Older songs are built as their own `ample N`.
- **`pulse.cache`**: a project setting (MiB, 256 to 1048576, default 4096)
  that limits the disk space each of the two Pulse segment caches (16-bit and
  float) may take.
- New blocks: the MIDI effect `marbles` (random notes and rhythms that stay
  musical, after Marbles of Mutable Instruments) and the effect `mda-subsynth`
  (a sub-octave generator, after the mda SubSynth). Both play live and have
  Remix demos.
- New free sample pack `tr-808`: a kit and a tuned bass. `ample packs`, the
  health check and AMPLE Tune-up show a short licence label for every pack;
  check the terms of a pack yourself before you use it.
- Block option `tail <length>` (`tail 1bar`, `tail 500ms`): a block that runs
  on past its last note says so on purpose. It never changes the sound.
- Quick fixes: a problem with several autofixes lists them together in the
  native Studio, the web Studio and Remix. AMP2049 offers "Add tail".
- Live: a synth 2.0 plays live in a song with `takes float`; drums with voice
  sections or drum voices, and a sampler 2.0 with a choke input, have live
  twins.
- Studio: song groups from the view block, Auto format of a group, Fit to
  screen, waveforms with a scrub handle, syntax colours for note pipelines.
  A dropped `.amplet` file goes to an `import-amplet` block.
- Tests and tools: a parameter sweep over every effect parameter in the engine
  and the browser twins, DSP vectors split into one shard per block, and a
  manual workflow that builds and tests the engine on x64 and arm64.
- VS Code extension 0.3.0.

### Changed

- A song, module or component must state its `ample` version (AMP1118 is an
  error). The first quick fix is "Migrate to ample 3 (sound stays)", also for
  component files (`ample migrate <file.amplec>` does the same).
- Component seals: the `ample` line is part of the seal hash (`format 2`).
  A seal without it (format 1) still verifies and is reported with an info.
- `ample 3` renders some things more exactly, and `ample migrate` keeps the
  old sound of older songs: an effect with `at`/`for` after a mixer plays only
  its own bars; `midi`, `gm` and a sample-set `bass` count in the song's meter;
  the samples of 36 block types use AMPLE's own maths (`math exact`, the same
  bits on every machine); `denoise`, `autotune` and `convolution` follow the
  block's `math` word; `humanize` of the built-in beats moves them; some
  sample sets hold the pitch of their files (`tuning exact`); the sampler
  shapes long bent notes only as far as they are heard.
- Distortion with 4x oversampling; physical strings and winds play at their
  note; `chords()` accepts slash chords; the checker follows the block graph in
  steps that grow with the graph.
- Windows installer: the Start menu entries are renamed (AMPLE Web, AMPLE
  Serendipity, AMPLE Tune-up), an update shows a page where you can add parts,
  and Tune-up has a "Start the tray when I sign in" switch.
- The Debian package carries each sample pack's own licence in its copyright
  file.
- AI project access is kept outside the project folder; backups and archives
  leave it out.
- The native Studio is part of `Ample.sln`; board links are drawn at once and
  checks after an edit are faster.

### Fixed

- Float precision in the browser preview and in Pulse: each block has its own
  precision, send buses add in float, take edges are padded in float, and a
  malformed WAV in a float take is reported instead of played.
- `import-amplet`: the float master of an imported song is imported as it was
  built, and each side of a stereo pair keeps its own length.
- Plugin state with large frames, extra buses, and a plugin that marks its
  state as changed no longer break the audio.
- A deep but valid song no longer fails on a small stack (Windows); a song that
  is too deep gives a stack-depth error instead of ending the process.
- The live twin of a synth 2.0 with unison plays the same phases as its take.
- Pulse: a vocoder whose carrier or voice take is not built yet plays its dry
  part and takes the measured scales on the next bar line.
- Fuse plays a drums block with a `synth:` kit, and a sampler 2.0 cut by the
  notes of a clip, as the build makes them.
- The browser preview plays an `eq` or `filter` with `rounding legacy` as the
  build does.
- Security: files saved through a temporary file now use a random, exclusively
  created name, so a planted link is never written through.

## 0.2.2 (12 December 2026)

A small fix on top of 0.2.1.

- Serendipity: export to MP3 and WAV works again. The export progress is now
  reported on the UI thread.

## 0.2.1 (11 December 2026)

A small release on top of 0.2.0.

### Added

- `ample packs install <pack>` updates a pack that was installed by an older
  version: it checks the new zip and only then swaps the old folder out.
  `ample packs available` says "update available" for such a pack.
- The sampler's `sfz` section takes a `pack:` path.
- Remix demo `concerto-for-violin`, an original concerto for the VSCO 2 CE
  solo violin.
- `node tools/build-codemirror.mjs --check`: the web editor bundle can be
  rebuilt byte for byte.
- `node tools/check-pack-mirror.mjs`: checks that the pack mirror has every
  pack with the listed size.

### Changed

- Browser preview: the twins of the blocks without a `math` word use AMPLE's
  own maths, as the build does, and notes with a pitch bend are bent as the
  build bends them (before, a bent bass, piano or synth was 3 to 5 dB away).
- Writing a working text from an older version than the server holds is
  refused with a conflict (AMP5280) instead of silently winning; the request
  needs `baseVersion`.
- `math exact` aims at one PCM on every platform; 37 reference songs are held
  on linux-x64 and win-x64 (arm64 and macOS are not measured yet).
- `master` and `delay-llama` have no `math` word any more; an old song that
  has the line gets the warning AMP2106 and builds the same samples.

### Fixed

- Live audio in the browser makes no garbage: the live paths allocate nothing
  per sample or per block. The sound is the same bit for bit.
- The STK mandolin and guitar no longer make garbage at every note on.
- Fuse and Pulse: a `vocoder` of an `ample 1` or `ample 2` song plays live
  again; a kept segment on disk made by an older engine is not played after an
  update.
- Remix: the page is marked ready only after the demo song is in the editor,
  so late demos no longer overwrite what you typed.
- Studio (Windows): "Clear takes" reads the song text on the UI thread.
- Debian packages: the same input gives the same bytes.

## 0.2.0 (11 December 2026)

### The language: `ample 2`

- New songs are written for `ample 2`. A song without `ample N` is read as
  `ample 1` and builds as in 0.1.32. `ample migrate <file> --write`, or the
  quick fix "Migrate to ample 2", converts a song and keeps its sound.
- A song written for `ample 1` always gets the warning AMP1133; a song without
  an `ample N` line gets AMP1118 (a warning in this release). Warnings never
  fail `ample check`. Silence one with `# ample-ignore AMP1133`.
- `ample 2` reads some text more strictly: a digit right after a drum step is
  its strength, a choice word a block does not take is an error (AMP2104),
  text after a number (AMP2114) and a unit a parameter does not take
  (AMP2113) are errors.
- Sections inside a block (synth 2.0, sampler 2.0, drum-voice, the 2.0
  effects, the reverb rooms) ship: they no longer need an experimental switch.
- Notes and drum patterns can be written one to a line; the editors expand and
  collapse them. A comment may follow code on the same line.

### New blocks

- Effects: `tape`, `mda-loudness`, `mda-leslie`, `mda-subsynth`, `basskit`,
  `orbitkick`, `galactic`, `talkbox`, `ringmod`; the MIDI effect `strum`.
- Instruments: `mda-epiano`, `mda-dx10`, `mda-piano`, `physical` (physical
  models of the Synthesis ToolKit), `macro` (Plaits of Mutable Instruments),
  `modal` (Elements of Mutable Instruments) and `drum-voice`.
- New models of existing blocks: reverb rooms `freeverb`, `kcybercity`,
  `alien-spaceship`; `distortion` models `density3`, `purestdrive`, `mackity`,
  `tube2`, `desk4`, `peaksonly`; `bitcrusher` models `bitglitter`, `derez5`,
  `pockey2`; chorus `stereo-ensemble`; `pan` `mda-roundpan`; `pitch` method
  `repsycho`; `deesser` model `mda`.
- Each port follows the original sample for sample and is checked against the
  compiled original. Credits and licences are in
  `docs/third-party-credits.md` and `LICENSES/`.

### Plays live

- Pulse and the browser preview play the new blocks and models themselves,
  sample for sample as the build. The `gm` block plays in the browser, bit for
  bit with the build's SoundFont player. Remix has a short demo for every new
  block and model.

### The command line

- `--root <folder>` is now the folder with the song's files, read only.
  `--app <folder>` points at another AMPLE folder (the old `--root` use still
  works for one more release, with a warning).
- New options: `--file name=path`, `--folder name=path`, `--set`,
  `--save-project`, `--cache` and `--packs <folder>`.
- AMPLE no longer searches the folders above it for its language definition or
  for packs. See `docs/command-line-files.md`.

### Other changes

- The native Windows studio (before: Stairway) is called AMPLE Serendipity;
  the program file is `Ample.Serendipity.exe`, so re-pin the taskbar icon once.
  Settings and drafts move over the first time it starts.
- Drums: voice sections per lane, more kit sources (`pack:`, `.ampledrum`
  files, `synth:<drum-voice block>`), choke groups across blocks, full-note
  grid steps and programmed lanes (`kick = euclid(5, 16)`).
- Note pipelines: `swing`, `echo`, `scale`, `snap`, `ratchet`, `chance`,
  `unique`, and chord steps `inversion`, `drop` and `voicing`.
- Synth and sampler 2.0: a `shaper` section; the sampler gets choke groups and
  `ties join|restrike`. `volume`, `bus` and `mixer` get a `fader` with a
  `nectar` curve.
- Every set of the free audio packs has a tip: `ample packs info <id>`. New
  solo violin sounds in the VSCO 2 Community Edition pack.
- Serendipity has a Visualiser (Play > Visualiser, Ctrl+Shift+Y) with eleven
  scenes.
- `pan` with `model mda-roundpan` renders about 30 times faster.
- Takes made with 0.1.32 are rebuilt once: 38 renderers that changed their
  sound carry a new version. Most of these changes apply only to `ample 2`
  songs.

### Fixed

- Serendipity draws the waveform of a clip from the right part of its block's
  take.
- An effect placed later than the sound it reads processes the right bars.
- A layer file named without a round-robin suffix (`snare_v2.wav`) plays as
  round robin 1.
- A `drums` or `guitar` block without `steps` in 3/4 or 6/8 has four steps for
  every beat (in `ample 2`).
- `ample check` and the editors report more of what the build refuses.
- The synth editor shows why a typed value was refused and never writes a
  value the song does not take.
- Security: a block can no longer read the project's private `.ample` folder,
  and an SFZ cannot read a file through a link out of the project.

## 0.1.23 to 0.1.32 (18 November to 1 December 2026)

These tags have no separate notes; the changes of this period are listed
together and are not split per tag.

### Changed (sound)

- Numbers keep their decimals: decibel levels, compressor ratio and times in
  milliseconds, percentages, `cutoff`, `pan`, `swing`, `detune`, `humanize`
  and more were rounded to whole numbers before (`-3.5 dB` played as -3).
  A song that used whole values builds the same samples as before. Sample tuning
  is in cents (an SFZ `tune=-30` now plays as written).
- A number with or without its unit is the same take (`-3` and `-3 dB`).
- eq, filter and reverb (version 1.1) no longer leave a DC offset behind;
  compressor, gate and de-esser (version 1.1) let go completely after a loud
  part. The old behaviour: `rounding legacy` or `envelope legacy`, or
  `pinned@1.0`.
- A block without a length that is fed by longer music follows it instead of
  being cut off at 8 bars.
- The quality check and the loudness analysis measure every channel of a
  stereo take.
- Breaking: a song can no longer set the programs, folders or server of an AI
  plugin; set them in the plugin settings of the project.

### Added

- Native Studio: Pulse, a third play mode that starts at once with no full
  build; the live chain of Fuse plays instruments, sample sets, SoundFont
  instruments, convolution, vocoder, scratch, shift and denoise with the
  build's own samples; a Playlist view, a Performance workspace, a debugger
  for helper code, a Solution Explorer that renames and moves files, listen
  while editing, and Tools > Libraries and plugins.
- Speech: a third engine `flite` with the voices kal16, slt, rms and awb, tags
  for single words, a `lexicon`, and matched loudness between the engines.
  `voice-clone` defaults to `model chatterbox`.
- A built-in instrument `miauw` (a synthesizer that meows; `meow` is another
  name for it).
- `delay` has a `sync` parameter that locks the echo to the tempo.
- Live preview in the browser: distortion, delay, chorus and pan follow the
  same laws as the built sound; badges show which parameters move live.
- Koda and the assistant: attach pictures and files, sheet music from PDF
  (Audiveris installs itself with `ample packs install audiveris`), changes of
  `.ampleseq` channels, bare metal mode.
- `ample serve --create` makes the project first when it is not one yet.
  Remix allows more builds per minute.
- Backups and exports stay inside the project: a folder link that leads out is
  left out and named.

### Fixed

- Speech: switching the engine and the voice no longer gives errors.
- Mixer and bus levels with a decimal part (`gains 0 -4.5`) were read as 0 dB.
- The source editor no longer flags a correct score with `ppq=480` channels.
- Koda sees build errors, hands over other changed files as unsaved tabs, and
  reads songs made of components.
- Security: an id followed by a line break is no longer an id; links are
  resolved where they really lead.

## 0.1.22 (15 November 2026)

- The AMPLE setup is easier to read; a second start of the tray hub brings
  the icon of the running hub back with a short note.

## 0.1.21 (15 November 2026)

- Saving a performance as a song is safer: the song is saved first and its
  clips follow with their progress; a problem stays on screen with Try again.

## 0.1.20 (15 November 2026)

- Performance can be entered live and edited while it plays, its pads show a
  waveform and a playhead, and a set can be saved as a song that sounds like
  what you heard.
- Remix plays an mp3 and builds at most 90 seconds. Ctrl+F searches both code
  editors. A file that the project does not have is marked while you type,
  with a quick fix.

## 0.1.19 (13 November 2026)

- The live chain plays volume curves and sequencer lanes like the build; every
  browser output has a soft ceiling; the source editor follows the song tab
  after Blocks.

## 0.1.17 and 0.1.18 (12 November 2026)

No separate notes were kept for these two releases.

## 0.1.16 (12 November 2026)

- The Mixer tab shows a level meter on every input, mute and solo per input,
  and a list to show all mixers or one.
- Fixes for panel resize, the keyboard dock under a floating window and
  link-drag marks.

## 0.1.15 (12 November 2026)

- The GUI flow: a sequencer rack that fits the window, PAT/SONG play modes,
  floating Advanced windows side by side, a Mixer tab with one strip per mixer,
  bus and master block, knobs that show their value while you drag, a block
  library with favourites, recents and `/` or F8 to search, a sheet of keys
  (`?`), a command palette (Ctrl+Shift+P), and a build progress bar.

## 0.1.14 (10 November 2026)

- A clearer and tighter sequencer workspace: the pattern above its rows, note
  counts in the tabs, a picture of the notes of every row, rename, menu and
  drag on the tabs, and numbered tracks in the playlist.
- A choice instead of a dead end when a checkpoint stops on a recovery copy.
  The sites show screenshots.

## 0.1.13 (10 November 2026)

- The built-in components (Voice clean, Quick trim) are part of the program
  again (they were missing from 0.1.11 and 0.1.12). The engine of an ACE block
  is no longer quoted twice.

## 0.1.12 (9 November 2026)

- The sound packs screen in AMPLE Tune-up (licence in full, credit-required
  packs marked), drums from packs (`sample=pack:...`), cleaned-up sign-in
  cookies and Remix demo fixes.

## 0.1.11 (9 November 2026)

- The sample packs as a Debian package (`sudo apt install ample-sample-packs`).

## 0.1.10 (9 November 2026)

- Sample packs in AMPLE Tune-up (download and remove, SHA-256 checked), the
  built-in components Voice clean and Quick trim (also in Remix), m4a uploads,
  string properties without quotes, and many fixes to Koda, the tabs, the
  Source view, the Stop button and the Arrangement strip.

## 0.1.9 (8 November 2026)

- A File menu instead of Recent (Add new, Save all, recent files) and a file
  browser for new files.

## 0.1.8 (8 November 2026)

- A Windows installer that asks before it closes a running hub or server.
- Koda bare metal, the third state of the draft / live switch.
- Fix: Koda and the assistant were read-only after a server restart.

## 0.1.7 (8 November 2026)

- The melody and chords editor (Ctrl+click on a `melody` or `chords` line):
  piano roll, notation and list.
- Remix with an all-demos project, nicer demo cards, and limits of 200 files
  and 64 MB. The Windows installer closes a running hub or server on update.

## 0.1.1 to 0.1.6 (5 to 6 November 2026)

No separate notes were kept for these releases. 0.1.5 changed only the CI and
the browser tests; its program is the one of 0.1.4.

## 0.1.0 (5 November 2026)

The first complete build:

- The language, parser, formatter, linter, language server and generated help.
- The project store with takes, history (checkpoints, tags, cleanup), seeds
  and variants.
- The engine and build cache, the plugin contract, and the ACE-Step plugin.
- The local server and the web studio: node editor, source editor, lyrics,
  library, projects, history, arrangement and playback.
- Library and linked folders, backup, export and restore, signing and optional
  encryption, modules, quality checks and credits.
- Release tooling: packaging, an installer smoke test, performance budgets,
  security review and a VS Code extension smoke test.
