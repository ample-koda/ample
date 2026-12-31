# Changelog

What reached this repository, release by release, newest first. Version
numbers match the release tags (`ample-v<version>`). For how to migrate a song
from an older `ample N` version, see `ample migrate` and the guide.

## 0.4.0 (31 December 2026)

The first release with `ample 4`. The Windows Studio has new menus, settings
and a start window, songs can be played live from a keyboard, and trackers,
packages and plugins do much more. Many repairs make it safer to open songs
and projects of other people: update when you do that, or when you run
`ample serve`, Lite or Remix where others can reach it.

A song of `ample 1`, `2` or `3` keeps its sound; it changes only when you
migrate it and take the new sound. A song you made as `ample 4` with an
earlier state of this repository can sound different, because `ample 4` is
fixed only from this release on.

### Added

- **`ample 4`, the version of new songs.** Float takes by default in every
  block with a float path, later tempos and meters in one song (`tempo 140 at
  17`, `meter 7/8 at 9`), bars that count in the meter of the song everywhere,
  echoes that ring out, whole chord symbols and bends over a bar line.
  "Migrate to ample 4" (`ample migrate <file> --write`) keeps every sound and
  writes the old word into each block that would change. You can take the new
  sound per block (`--new-sound a,b`) or for all of them (`--new-sound`).
- **Play and record from the keys.** Every instrument block, a SoundFont, a
  drum kit, the FM chip, a tracker instrument and a plugin play live, with the
  effects of the song after them. Recording has a count-in, punch in and out,
  loop layers, quantize and knob moves as curves. Sounds of another song can
  be played and brought along with *Keep*.
- **MIDI devices.** MIDI Learn on every control, mappings, Pad Mapping, MIDI
  clock, and the Novation Launchkey MK4 with its pads, encoders and display,
  in the Studio and in the browser.
- **Audio Setup** (Windows Studio) shows the way from key to sound step by
  step with its milliseconds, and says so where a step has a problem.
- **The Nectar workflow**, a second way of working beside AMPLE: the channel
  rack, the Playlist, the mixer and the sounds in one view, patterns, swing, a
  Beat to start from and keys of its own. In the Studio and on the web; the
  choice is asked once and can be changed.
- **Tracker.** The block `tracker` plays MOD, S3M, XM, IT and MPTM modules and
  tracker text, live and in a build, with eight lanes, notes in and out and an
  editor of its own. The block `opl` is the FM chip of old sound cards.
- **A song in a song.** `import-amplet` builds another song of the project as
  that song builds alone, or a part of it, and plays live.
- **Live everywhere.** The `sequencer`, `miauw`, `join`, `import-amplet`,
  plugin effects and plugin instruments play live in Fuse and Pulse. A knob is
  heard at once. Quick begins at once, also with plugins, and a jump back to a
  place that was played is heard at once. A `filter` with a `model` plays live in
  both Studios too, and its knobs are heard while they turn. In songs of `ample 1` and `2`,
  Dynamic waits for a plugin as Quick does, so its sound has no gaps.
- **Windows Studio, new look and menus.** A start window with a project
  chooser, a new menu bar and right-click menus in one order, a command
  palette that knows the chosen file, settings with a search and pages for the
  keys, and the theme AMPLE Metal with turned knobs, displays and meters.
- **Playlist.** Free tracks, time markers, patterns with a colour and a name,
  crossfades between clips of a sound file, clips that begin again
  (`placements restart`), M and S that are heard at once, and closed groups for
  songs with many lines.
- **Mixer.** Up to 512 inputs (it was 16), effects and a menu on every strip,
  and curves on the level and the pan of one input.
- **Piano roll.** A strip of tools, notes over a bar line, triplets, notes of
  other clips in grey, and the same keys in both Studios.
- **Patterns panel** (Windows Studio). The strum of the chosen guitar as big
  steps beside the mixer, with its patterns and the sections of the song.
- **Packages.** `ample tx export`, `info`, `check` and `import` work without a
  server, and Remix opens an `.ampletx`. A package brings its `.sfz` maps, its
  samples and the settings of its plugins. An import goes in whole or not at
  all.
- **Copy and paste of blocks** in a song and between songs and projects, with
  *Paste special*, and colours of your own for a block.
- **Sound packs in the Studio.** *Get sound packs* shows the size and the
  licence before a download.
- **More of a song plays live in the Windows Studio,** where it played from its
  take before: curves and moving values on effects and instruments, `speech`,
  choke groups, `granular`, `autotune`, plugins with pitch bend, a `peq` with
  linear phase, effects on other bars than their sound, and an instrument that
  stands in a song more than once. A few blocks play live as a near match of the
  build, and the Studio says which. What still plays from its take is shown with
  the reason.
- **The web Studio looks and works like the Windows Studio.** It has the same
  menu bar, view tabs, panels and right-click menus, and the themes AMPLE Metal,
  Neon and Dark. A phone and a tablet have a layout of their own, upright and on
  their side. Blocks can be copied to another song or project, with their sounds.
- **A Live button on the web** in the window of an effect, next to Play: it plays
  the block in its place in the song while you turn the knobs.
- **Source control in Serendipity, when you want it.** It is off in every
  project until you turn it on. Then it has checkpoints, branches as a tree,
  the checkpoints as a graph with a search box, and a comparison of two texts
  that marks what changed in a line. You can restore a checkpoint, choose the
  files that go into one, and make any branch the main branch. *Look only*
  opens an older song and plays it, with *Then* and *Now* at the same bar.
- **Merge a branch into the open one, block by block,** in the Windows Studio or
  with `ample merge`. What only one branch changed goes along. When both changed
  a block you choose, and you can hear each side and the result first. Nothing in
  the project changes before *Merge*.
- **AMPLE Flux** is the name of the source control that comes with AMPLE, with
  a mark of its own. `ample flux` holds the commands you know, such as
  `ample flux checkpoint`. **AMPLE Redux** is the record of every edit, for
  undo and recovery.
- **A checkpoint knows its samples.** AMPLE keeps the name and checksum of each
  sample, and says which ones are missing or changed when you go to a branch
  or restore a checkpoint. The samples themselves are not copied.
- **The assistant** can use Claude or Codex. A change is taken over only as it
  was shown, and what you take back in Settings holds at once.
- **VLC plugin (alpha)** that plays songs and packages in VLC.
- **A clip hides bars at its beginning:** `offset -2bars` on a `midi-clip`, or
  drag its left edge in the Playlist. The notes stay in the song. An older AMPLE
  does not know the word.
- **A note of a `midi-clip` may run over the bar line in `ample 4`:**
  `1:3:2:60:100` is one note of two beats from beat 3.
- **Paths show `~` for your user folder,** so the name of your account is not on
  the screen. *Settings > Appearance & layout > User folder in paths* takes a
  text of your own or the full path.
- **Transport, tempo and metronome.** One transport bar in the web Studio, a
  tempo box in both Studios (drag, wheel, type or tap) and a metronome with a
  song and with a take; its clicks are not exported. A click on the ruler while
  the song stands still sets where Play starts.
- **More from every knob.** A right-click on a knob or fader opens the same
  menu everywhere, and every value that can follow a curve can get one from its
  knob. A plain synth has sounds to start from, sounds you save yourself and a
  button that turns it into a synth with sections; a plain sampler has a window
  of its own.
- **Bring a song from another program:** one MIDI file and a WAV per track
  become a connected song.
- **Analyse and Doctor on the web.** *Analyse* gives the key, the tempo, the
  loudness and a spectrum of the last build or of one block. *Doctor* says what
  is wrong with the open song and its project, with a button to each line.
- **`tail-bars` of `import-audio`:** how many bars a file sounds on after its
  placement, without making the song longer.
- **Serendipity on Ubuntu (beta):** the Windows Studio through Wine, as the
  Debian package `ample-serendipity`.
- **Live, not ready in time:** a new project setting says what Live does when a
  filter is late: go on without it (the default), go on and not exact, or wait.
  A build and an export are always exact.

### Changed

- **A stereo sound file stays stereo in `ample 4`.** `import-audio` and
  `ambience` keep both channels at every sample rate and in every format. Before, a stereo file at
  48 kHz was mixed to mono. Older songs keep their sound, and migrating writes
  `file-read ample-legacy-v0.3.2` where you keep it.
- **A narrow pulse has no low thump in `ample 4`.** A `pulse` of a synth that
  is not 50 % wide lies around zero, so its notes begin and end clean. Its
  peaks are up to 6 dB higher at the same loudness. Older songs keep their sound, and migrating writes
  `pulse-offset ample-legacy-v0.3.2` where you keep it.
- **Merged clips keep their ties apart in `ample 4`.** Two clips that number
  their ties alike and are merged gave a `choke` input one cut too few and a
  plugin one `pressure` too few. Older songs keep their sound, and migrating
  writes `tied-notes ample-legacy-v0.3.2` where that can be heard. A `gm` channel
  of a sequencer struck the second of two such notes again at the bar line; the
  same goes for it.
- **`true-peak on` in the `master`** keeps the peaks between the samples under
  its ceiling too. It is off unless you write it.
- `ample build` says the **true peak** of the master and warns when it is over
  the ceiling.
- **A `limiter` with `true-peak on` holds bright sound better in `ample 4`.**
  Older songs keep their sound, and migrating writes
  `true-peak-filter ample-legacy-v0.3.2` where you keep it.
- **An instrument that begins later than bar 1 plays in its own bars in the
  browser**, in the preview and live. It played too early there, and a guitar
  was silent; the built song was right.
- **A sound that begins later stays there behind a `send` in `ample 4`.** An
  instrument at bar 5 was heard from bar 1 behind a send, and so was its echo.
  Now both are heard at bar 5. Older songs keep their sound, and migrating
  writes `input-place ample-legacy-v0.3.2` where you would hear a difference.
- **A `crossfade` begins with the earlier of its two sounds in `ample 4`.** A
  pad in bars 1 to 4 and a lead in bars 5 to 8 were laid on top of each other
  at bar 1. Now each is heard at its own bars, and `start` counts from the bar
  where the crossfade begins. Older songs keep their sound, and migrating
  writes the same word as for a send.
- **A `vocoder` speaks in the bars of its carrier in `ample 4`.** A carrier at
  bar 5 was heard from bar 1, with the words of bar 1. Now it is heard at bar 5,
  with the voice of those bars. Older songs keep their sound, and migrating
  writes `input-place ample-legacy-v0.3.2` where you would hear a difference.
- **Studio, Live: a key of another length than its block is heard where the
  build has it.** A compressor at bar 2 with a kick of one bar ducked in other
  bars than the built song did. The built song was right.
- **A key works in the bars where it lies in `ample 4`.** A kick that begins
  at bar 5 and is the `key` of a compressor ducked from bar 1. Now it ducks from
  bar 5, also when the compressor is behind a mixer or the key comes through a
  bus. It holds for `compressor`, `gate`, `limiter`, `talkbox`, `plugin-effect`
  and the sound inputs of `synth`, `modal` and `macro`. An `ample 4` song with
  such a key sounds different now; songs of `ample 1` to `3` keep their sound.
- **A bar without a clip is silent in `ample 4`.** Delete a clip of a synth
  from the middle and its notes in that bar are gone too, and so are those
  of a `midi-clip` for every instrument that reads it. Older songs keep
  their sound, and migrating writes `gap-notes ample-legacy-v0.3.2` where you
  keep it.
- **A louder drum voice is louder in `ample 4`.** A `drum-voice` over full scale
  is no longer cut before the mix. Older songs keep their sound, and migrating
  writes `voice-peaks ample-legacy-v0.3.2`. New: `gain` in a `voice` section,
  on top of its level.
- **`kit 909` is in balance in `ample 4`.** It plays the new `909 balanced`: the
  snare and the clap 6 dB and the hats 10 dB under the kick. Songs of `ample 1`
  to `3` keep their sound; migrating writes the name, `kit 909 modern`. A song
  you already made in `ample 4` with a plain `kit 909` sounds different: write
  `kit 909 modern` for the sound it had.
- **`delay sync` takes dotted notes** (`1/2d`, `1/4d`, `1/8d`, `1/16d`).
- `ample check` and the editors say more of what stops a build, with the line:
  options in sections, drum grids, sequences, curve points and chord names.
- `.sfz` files: `default_path`, `note_offset` and `octave_offset` are read. The
  offsets move the keys from `ample 4` on. `sfz-keys linuxsampler` reads a new
  `<control>` as LinuxSampler does.
- A VST3 plugin is hosted right from `ample 4` on, also when a knob gets several
  values in one block; an older song keeps its sound. A build tells CLAP and
  VST3 plugins that it renders.
- From ample 4 a `fail` is never caught: a `try` in the process of an audio
  component no longer handles it, and the build stops with AMP6002.
- The `variants` block is gone in ample 4 (AMP2118); it built nothing.
  Migrating takes it out.
- *Welcome to AMPLE* in Remix is a song of `ample 4` and sounds the same. The help
  of AMP1118 and AMP1150 names `ample 4` too.
- The version of the language definition is `4.0`: its first number is now the
  `ample N` of the songs.
- Builds of songs with silence are faster, two Studios no longer write over
  each other's settings, and a damaged settings file costs one value and not
  all of them.
- A build plans its memory by what is free, and gives it back while you work.
- The build of a long song takes much less memory, with the same samples: a song
  of 10 minutes peaks at about 0.5 GB in `ample 1` (it was 2.4) and at 1.6 GB in
  `ample 4` (it was 2.9).
- **A block may stand on one line,** in every version of the language:
  `midi-clip a at 1 for 4 { notes "1:0:1:60:100" }`. Between two settings stands
  a `;` or two spaces. An edit in the Studio writes that block over several
  lines first. An older AMPLE refuses a song with such a block.
  A version in the type of a block (`alex.notes.up@1.2 lead`) is an error that
  says where it belongs: `lead pinned@1.2`.
- **A bent note over a bar line is one glide in `ample 4`,** and a bend lies on
  its note in every meter: in 3/4 it came too early and was too short. Older
  songs keep their sound, and migrating writes `bends ample-legacy-v0.3.1`
  where you keep it.
- **A free LFO or oscillator of a synth or sampler counts from bar 1 of the
  song in `ample 4`.** Older songs keep their sound, and migrating writes
  `free-phase ample-legacy-v0.3.2`.
- **`offset` of `import-audio` waits before a WAV of 24 bits or more in
  `ample 4`,** as it does for a 16-bit file. Older songs keep their sound, and
  migrating writes `file-start ample-legacy-v0.3.2`.
- **Keys of the Windows Studio:** the second key profile is now called Nectar.
  In it Ctrl+B duplicates instead of building; Build is Ctrl+Shift+B, and
  Build and play is Ctrl+Shift+Enter.
- Quantize of a recording begins at *Off* (it began at 1/16). A grid that is in
  your settings stays.
- Pulse in `quick` uses all physical cores unless the song or the project says
  otherwise with `pulse.parallel`. It can take up to about 1 GB more memory.
- From `ample 4` the old spellings `kit builtin` and `kit kit/tape` give the
  warning AMP1156.

### Security

- **Songs.** Text that nests too deep, very long lists and very large numbers
  stop with an error and no longer fill the memory or end the program. Tracker
  files, SoundFonts, compressed audio and `.sfz` files have limits too.
- **Remix and Lite.** One visitor or one network can no longer take all the
  room, and a song cannot leave the process that has the limits.
- **Projects of others.** A project cannot give itself consent, delete or write
  a folder outside itself, start a program at a build, or use saved assistant
  conversations against you. A project whose database holds foreign code is
  refused.
- **Packages and packs.** Files that steer git, an assistant or an editor are
  refused, a pack writes only in its own folder, and a master is known by its
  hash.
- **Plugins.** An approved plugin file is read again each time it starts, and
  taking back an approval ends a plugin that is running.
- **Sign-in.** `ample auth set-password` counts at once in a running server and
  ends the open sessions. An opened page can no longer reach more addresses
  than it needs.
- The copy of a project in which a proposal of the assistant is built no longer
  takes along what a link in the project points to outside it.
- **Server.** The token or the sign-in is asked on every route, however the
  address is spelled. Update a server that others can reach.

### Fixed

- **The clips behind a clip that you delete, cut, move or shorten sound as they
  did.** They played other notes when it was the first clip of the line. A clip
  that is moved takes its notes along.
- Playlist: Cut for a clip in the Windows Studio, and a cut clip can be pasted on
  any free bar, more than once.
- A block on one line stays whole when it is edited. An edit of its notes could
  write over the rest of the line, and the song no longer loaded.
- Text in quotes is read the same everywhere: after a backslash the next
  character belongs to the text. A formula can name a block in quotes
  (`"my riff".notes`).
- Source control: going to a branch, a merge, a restore and a clean-up wait for
  each other, so none works on files that another one is changing. After a merge
  is taken back, the branch can be merged again with all its work.
- A take that you choose while a clean-up runs stays, with its sound.
- Koda on the web leaves what another tab or window did since its proposal.
- Source editor on the web: what you type while your text is being written into the
  song is no longer put back to the older text.
- The Windows Studio no longer closes by itself during a slow start.
- `ample build --cache` takes a folder inside the folder of the song.
- A word of a choice, as in `scale(E, major, snap=down)`, gives no warning
  inside a helper.
- Fuse and Pulse play the volume, the expression, the pan and the bends of a
  clip as the build does, for every instrument.
- A sound file that starts later in a song plays on time while you listen, and
  the limiter of the master is right after a jump.
- Plugins that print text at their start, such as Dexed and OB-Xf, are found and
  play.
- Quick is silent for a shorter time after a jump in a song with a plugin. A note
  that was held at the jump no longer plays on, and a VST3 plugin that ends gives
  its memory back.
- Turning a knob in Live while the song plays gives no click any more.
- An error while a song plays no longer stops the sound for good: the part it is
  in is silent, and AMPLE says so.
- Every key and every pad plays a voice of a `drum-voice` block, and the name of
  the voice stands on the key. A voice with a name of its own, such as `tick`,
  had no key and was silent. Keys that had a voice keep it. A take that you keep
  writes its keys into the `map` of the block. From `ample 4` on the build names
  the notes that no voice plays. The pads and the display of a Launchkey show the
  names too, and a voice with a name of its own has its own colour.
- A song that is built again while it plays comes in at the same level. It was
  louder for a moment at the bar line, whatever you changed.
- In Live, the plain synth (without sections) is ready sooner after a jump late
  in a song.
- In Live, a plugin instrument is heard soon after a jump, also late in a long
  song. It was silent for seconds there.
- A VST3 plugin keeps the sound of its values after a jump. The azimuth of CHOW
  Tape Model was lost there.
  After a preset that waited for an open menu, automated values start at their own place.
  A jump while a menu of the plugin is open no longer costs it such a value at the next jump.
- A preset that is chosen in the window of a plugin stays after a jump, and when
  the plugin stops and starts again.
- The window of a plugin that stopped can be opened again. A plugin window that
  is a window of its own keeps the last settings when it closes.
- A knob in the window of a plugin is heard sooner while Quick plays. A song
  starts up to 4 of its plugins twice, so the first turn does not wait for the
  plugin to start; that takes more memory, and the setting Plugins started twice
  changes the number (0 is off). When a plugin gives no window the Studio says
  so, and Odin 2 as CLAP has its window. Opening a window without touching it
  leaves the song as it is. The knobs of plugins that draw all the time, such as
  CHOW Tape Model, reach the song.
- A CLAP or VST3 effect no longer starts again at every turn of a knob while
  Quick plays, unless its delay changes with the value.
- The playhead stays in place while an edit takes over in Quick.
- Another tempo or meter is heard at once while a song plays live.
- The first recording of a song begins in the bar where the song begins. In a
  song that is not at 120 BPM it could land on another bar.
- Notes that only the pedal held end in a recording where you heard them end, also
  when the device is unplugged or you use All notes off.
- The tracker editor on the web does not close over a change that could not be
  saved, and it goes on saving after a conflict. It tries again by itself, also
  when the connection comes back, and the browser asks before you close the page.
  If the page closes all the same, the browser has kept your changes: open the
  file again and AMPLE asks whether to put them back.
- The Source, lyrics and sequence editors on the web no longer write over a text
  file that another window, another program or the assistant changed while it was
  open: AMPLE asks what to keep.
- An import of a package puts its files on the disk step by step, so that a power
  cut should leave it whole, gone, or ready to finish. A package with a broken
  character in a name is called damaged instead of stopping AMPLE.
- A file that you removed while a proposal of the assistant was accepted does not
  come back when that fails, and an import stops when a file of the project that
  it uses again changes meanwhile.
- A knob that is turned slowly is no longer let go by itself. The menu of an
  option and of a segment in the automation editor opens with the right mouse
  button, and no longer when the left one is held.
- The values of an effect follow each other while a knob is turned: the knob, the
  list and the curve, also for the bands of an `eq` or a `peq`. A long value
  under a small knob is readable in full, and in
  the channel rack a sound without notes says where its notes come from.
- The channel rack, the sequencer and the piano roll no longer lose steps,
  bends, pan or ties when a note is drawn or a page is loaded again.
- Undo and Redo show at once, and Escape and the F keys do what the menu says
  in every window.
- The web Studio fits a phone again, with one row of buttons at the top.
- The Windows Studio under Wine sounds when you play the keys, also with small
  buffers or exclusive mode chosen, which Wine does not have.
- The meters of the Studio, and what it does by itself after a moment, could stop
  while a tooltip was open, seen under Wine.
- A control lane that is chosen in the arrangement stays chosen when the song
  changes.
- A block on one line that cannot be read gets a message that says why, and a
  quick fix that writes it over several lines.
- The web Studio: a song with hundreds of clips opens many times faster, Fit
  keeps the blocks clear of the map, Properties stays where it was scrolled to
  after an edit, and a clip with a waveform has its dark ground again.
- On Windows another program can save or delete a file of a project while the
  Studio reads it for source control.
- The history says branch and checkpoint everywhere, and shows times in the time
  of your computer.
- A note with a sharp (`G#5`) no longer hides the rest of its line from the
  editor, from two warnings and from `ample seeds --pick`.
- The names under a narrow panel in the look *AMPLE Metal* are not cut off: what
  does not fit goes to a second row.
- The language server of the VS Code extension starts again, so problems,
  completion and the colours work.
- Fuse, Pulse and the browser play a bend of notes on every instrument that the
  build bends.
- An encoder or decoder that hangs is ended at its time limit, and a build to
  `.mp3` can be stopped while it encodes.
- A knob is heard under the keys while it moves, in the note that is held, also
  when the value has a curve. A key that is held goes on while a value of its
  instrument changes, and the keys no longer wait for a normalize, denoise or
  vocoder after the instrument.
- A block without a live sound says why, and names the sound pack or file that
  is missing.
- An instrument that comes in after Play takes its knobs live too.
- "Reset to default" and a double click no longer write over a curve, and a
  click on a knob without moving it writes nothing.
- An audio device that goes away stops the song and says so; Play starts on the
  device Windows has then.
- A jump no longer freezes the window in a song with a denoise, and a track of a
  mixer or a send stays in time after a jump.
- The encoders of a Launchkey turn what a synth with sections plays.
- Play of the piano roll counts the bars of the song in its note steps.
- A normalize after an instrument without a mixer says when its gain is old.

## 0.3.2 (24 December 2026)

A security update of 0.3.1. Update when you use the AI assistant, or build songs and open sound banks of other people.

### Fixed

- The file tools of the AI assistant follow no link out of the working folder of a task, also when a folder is replaced by a link while a
  file is read or written.
- A project can no longer give Codex settings of its own. The server and Serendipity start it in the same way.
- The browser of the AI assistant reaches public addresses only, also after a redirect.
- Helper programs are started from the folders of the PATH, never from the folder AMPLE was started in.
- Big numbers and nested lists in the note language count by their size, so a small song can no longer take all the memory.
- The compressed samples of an SF3 sound bank are checked before they are decoded, and all samples of a bank share one limit.
- A folder outside the project that a project names for its takes is used only after you accept it on this computer. Both Studios ask when the
  project opens; `ample storage folders` does the same. A project of your own with its takes on another drive asks once after this update.
- An accepted folder outside the project, and a folder given in its place, is asked about again when a link is put there later, also while AMPLE runs.
- A proposal of the AI assistant removes a file only when the file is certainly gone. A file that is held by another program stops the proposal with a
  message; a file that became too large, no text, or a link keeps what the project has.
- Saving the assistant's policy on Windows no longer fails when the server reads it at that moment.
- The files of an assistant task have limits per file and together, counted before and while they are read or copied.
- Serendipity: a delay whose time is changed while a 16-bit song plays fades to the new sound in 10 ms. Before, it changed at once.
- Storage options that another program holds for a moment (a virus scanner, a backup) no longer fall back to the defaults, where takes in another folder
  looked lost. A change of an option while the file is held or damaged says so and changes nothing.
- The decisions about folders outside a project are no longer lost for all other projects when their file is held just while a new one is saved.
- Speech: on a computer that stands still for a moment, a sentence of a Flite voice no longer comes out with a wrong number in it, which changed the sound.
- Stop ends a build while the notes of a block are added up, also in a long note. A gm block with many notes rendered on until it was done.
- After a Stop the blocks that waited for a stopped one are cancelled and not failed, and the last line of the Build Log counts them apart.

## 0.3.1 (22 December 2026)

A security update of 0.3.0. Update when you run `ample serve` where others can reach it.

### Fixed

- `ample serve` asks for the token on `/api` and `/lsp` whatever the letter case of the path. Before, a path such as `/API/...` was served without it.
- ffmpeg is taken from the folders of the PATH or from `AMPLE_FFMPEG`, never from the current folder.
- A package inside a zip is unpacked under a fixed file name; the name inside the zip is no longer used as a path.
- A package with a head line over 64 MB is refused while it is read.
- The editor, the language server and `ample check` of a component file never read a project's private `.ample` folder.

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
