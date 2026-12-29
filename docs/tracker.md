# The tracker block

> Status (2026-12-22): built with AMPLE 4. A `tracker` block plays the modules of ProTracker (`.mod`), ScreamTracker 3 (`.s3m`), FastTracker 2 (`.xm`), Impulse Tracker (`.it`) and OpenMPT (`.mptm`),
> and tracker music that you write as text.

A tracker shows music as rows that run from top to bottom, with a column for each channel. A cell holds a note, the number of an instrument, a volume and an effect. A module is one file with those patterns,
the order they play in and the samples. AMPLE plays such a file as it is, makes it a text that you can edit, and puts its channels in your mix.

```amplet
composition "A module reborn" { ample 4  tempo 125  master-seed 1234 }

tracker original {
  file trackers/original.it
  lanes lane1=1+2 lane2=3..6 lane3=ins:4 lane4=rest
  channel 3 { gain -3 dB  pan -20 }
}

reverb space {
  from original.lane2 -> audio
  mix 20
}

mixer mix {
  inputs 4
  from original.lane1 -> audio1
  from space.audio -> audio2
  from original.lane3 -> audio3
  from original.lane4 -> audio4
}

master out {
  from mix.audio -> audio
}
```

The text form has its own page: [the tracker text](language/21-tracker-text.md). The parameters with their ranges are in the block reference of the help.

## Bring a module in
Four ways, all with the same choices: drop the file on the Studio or on the song, **Import tracker module** in the File menu of the Studio, `ample tracker import song.it --into song.amplet`, or ask Koda.

| Choice | What you get |
| --- | --- |
| **Play the original** | A block that plays the file. A copy goes to `trackers/` in the project. The file itself is never changed. |
| **Make it editable** | The music as a text file `trackers/<name>.ampletracker` and its samples as WAV files next to it, or with the text in the song. |
| **Turn it into AMPLE tracks** | A `midi-clip` and a `sampler` (or an `opl` block) for every instrument. The effects that notes cannot carry are lost, and the import lists them. |
| **Inspect only** | Look at the patterns and listen. Nothing is written. |

- **Outputs:** none (the mix), one per channel, or one per instrument. A block has eight lanes; more channels share them side by side.
- **Tempo:** *take the tempo* gives the song the tempo and the meter of the module, with every later change (`tempo 150 at 1:3`), so each pattern begins on a bar line. Without it the module keeps
  its own clock and does not follow the bars of the song. A module that changes its tempo hundreds of times is followed at bar lines, and the import says how far a row can then lie from its place.
- **Subsongs:** a module can hold several songs. Pick one, or *all* for a block per subsong.
- Nothing is written over. When a name is taken, the import takes the next free one or says so.

Text and module files are told apart by what is in them, not by their name.

## Edit
Open the block (double click, or **Open the tracker** in the block menu). The editor is the same in the Studio, in the browser and in Remix.

- **The first edit of a module** asks once and then writes the text and the samples as new files. The original stays where it is, and you can export it again byte for byte.
- **Every edit changes the text**, a row at a time. So Ctrl+Z, the history and the source view work as for the rest of the song.
- **Changes that are not saved yet are kept in the browser** (the Studio in the browser, a tracker file). When the page closed before they were saved, for example without a
  connection, AMPLE asks the next time you open the file whether to put them back or throw them away. It also says when the file was changed since. With *Not now* they
  stay for the next time. The copy is only in that browser; clearing its site data removes it.
- **Notes** come from two rows of the keyboard (`Z S X D C...` and `Q 2 W 3 E...`), by the place of the key, or from a MIDI keyboard. *Record* must be on for a key to write.
  When you play along, a setting of the editor also writes the end of a note as you let go of the key.
- **A value that a column does not take is refused** and the cell keeps what it had. The status line says why.
- **Instruments, samples, envelopes, tunings, plugin slots and song settings** have panels next to the grid. The wave of a sample can be cut, drawn, looped and sliced; that makes a new file, the old one stays.
  *New FM sound* makes a sound of two waves without a file.
- **Copy and paste** use the row text of AMPLE, and read and write the clipboard form of OpenMPT too.

### Formulas in a pattern
A `fill` line writes notes from an AMPLE note expression into a channel. The notes play, the line stays, and a cell you write by hand wins over it.

```ampletracker
tracker 1
title "Fill"
format it
speed 6  tempo 125
channel 1 "Lead"
sample 1 "bell" opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00
fill pattern 0 channel 1 rows 0..15 instrument 1 = "c4:1/4 e4:1/4 g4:1/4 c5:1/4"
pattern 0 "A" rows 16 { }
sequence 1 "Main" { 0 }
```

*Bake* turns the line into plain cells. A note between two rows gets a note delay; a note that has to move more than half a tick is reported (AMP7125).

## Keys
Pick a scheme in the settings of the tracker: AMPLE, OpenMPT, FastTracker 2 or Impulse Tracker. Each key can be changed. *Octave 0 to 6* of FastTracker 2 are F1 to F7, and *step 0 to 9* of Impulse Tracker are Alt+0 to Alt+9.

| Command | AMPLE | OpenMPT | FastTracker 2 | Impulse Tracker |
| --- | --- | --- | --- | --- |
| Octave down | Ctrl+- numpad / | numpad / | - | numpad / |
| Octave up | Ctrl+= numpad * | numpad * | - | numpad * |
| Edit step less | Alt+- | Alt+- | Shift+(key under Esc) | - |
| Edit step more | Alt+= | Alt+= | (key under Esc) | - |
| Record on or off | Ctrl+Space | Ctrl+Space | Space | Ctrl+Space |
| Column to the left | Left | Left | Left | Left |
| Column to the right | Right | Right | Right | Right |
| Row up | Up | Up | Up | Up |
| Row down | Down | Down | Down | Down |
| 16 rows up | PageUp | PageUp | PageUp | PageUp |
| 16 rows down | PageDown | PageDown | PageDown | PageDown |
| First row | Home | Home | Home | Home |
| Last row | End | End | End | End |
| Next channel | Tab | Tab | Tab | Tab |
| Previous channel | Shift+Tab | Shift+Tab | Shift+Tab | Shift+Tab |
| First channel | Ctrl+Home | Ctrl+Home | Ctrl+Home | Ctrl+Home |
| Last channel | Ctrl+End | Ctrl+End | Ctrl+End | Ctrl+End |
| Next pattern in the order | Ctrl+Right | Ctrl+Right | Ctrl+Up | + |
| Previous pattern in the order | Ctrl+Left | Ctrl+Left | Ctrl+Down | - |
| Note off | 1 | = | CapsLock | (key under Esc) |
| Note cut | ^ | ^ | - | 1 |
| Note fade | ~ | ~ | - | - |
| Clear | Delete | Delete | Delete | . |
| Clear and close up | Backspace | Backspace | Backspace | Delete |
| Insert a row in the channel | Insert | Insert | Insert | Insert |
| Delete the whole row | Shift+Backspace | Shift+Backspace | Shift+Backspace | Alt+Delete |
| Insert a whole row | Shift+Insert | Shift+Insert | Shift+Insert | Alt+Insert |
| Select to the left | Shift+Left | Shift+Left | Alt+Left | Shift+Left |
| Select to the right | Shift+Right | Shift+Right | Alt+Right | Shift+Right |
| Select up | Shift+Up | Shift+Up | Alt+Up | Shift+Up |
| Select down | Shift+Down | Shift+Down | Alt+Down | Shift+Down |
| Select 16 rows up | Shift+PageUp | Shift+PageUp | Alt+PageUp | Shift+PageUp |
| Select 16 rows down | Shift+PageDown | Shift+PageDown | Alt+PageDown | Shift+PageDown |
| Select to the first row | Shift+Home | Shift+Home | Alt+Home | Shift+Home |
| Select to the last row | Shift+End | Shift+End | Alt+End | Shift+End |
| Select the channel, then the pattern | Ctrl+A | Ctrl+L | Ctrl+A | Alt+L |
| Begin of the block | - | - | - | Alt+B |
| End of the block | - | - | - | Alt+E |
| Copy | Ctrl+C | Ctrl+C | Ctrl+C | Alt+C |
| Cut | Ctrl+X | Ctrl+X | Alt+F3 Ctrl+X | Alt+Z |
| Paste | Ctrl+V | Ctrl+V | Alt+F5 Ctrl+V | Alt+O |
| Paste in the empty columns | Ctrl+Shift+V | Ctrl+Shift+V | Ctrl+Shift+V | Alt+M |
| Paste on into the next patterns | Ctrl+Alt+V | Ctrl+Alt+V | Ctrl+Alt+V | - |
| Paste and push the rows down | - | - | - | Alt+P |
| Semitone up | Ctrl+Up | Ctrl+Q | Ctrl+F2 | Alt+Q |
| Semitone down | Ctrl+Down | Ctrl+A | Ctrl+F1 | Alt+A |
| Octave up in the selection | Ctrl+Shift+Up | Ctrl+Shift+Q | Ctrl+Shift+F2 | Alt+Shift+Q |
| Octave down in the selection | Ctrl+Shift+Down | Ctrl+Shift+A | Ctrl+Shift+F1 | Alt+Shift+A |
| Interpolate volumes | Ctrl+J | Ctrl+J | - | Alt+K |
| Interpolate effects | Ctrl+K | Ctrl+K | - | Alt+X |
| Interpolate notes | Ctrl+G | - | - | - |
| Amplify | Ctrl+M | Ctrl+M | - | Alt+J |
| Set the instrument | Ctrl+I | Ctrl+I | - | Alt+S |
| Take the instrument under the cursor | Enter | Enter | Enter | Enter |
| Play the row (note column) | - | - | - | 8 |
| Play the row | Ctrl+Enter | Ctrl+Enter | - | - |
| Play from here | F7 | F7 | right Ctrl | F7 |
| Play the pattern | Shift+F6 | Shift+F6 | right Alt | F6 |
| Stop | F8 | F8 | F8 | F8 |
| Mute the channel | Alt+M | F10 | - | Alt+F9 |
| Solo the channel | Alt+S | Ctrl+F10 | - | Alt+F10 |
| Follow the playing row | ScrollLock Ctrl+Shift+F | ScrollLock | ScrollLock | ScrollLock |
| Go to a row, pattern or order | Ctrl+L | Alt+G | - | Alt+G |
| Find and replace | Ctrl+F | Ctrl+F | Ctrl+F | Ctrl+F |
| Help on the effect | Ctrl+F1 | F1 | - | F1 |
| To the next area | Ctrl+F6 | Ctrl+F6 | Ctrl+F6 | Ctrl+F6 |
| To the previous area | Ctrl+Shift+F6 | Ctrl+Shift+F6 | Ctrl+Shift+F6 | Ctrl+Shift+F6 |

## Mix and connect
- **Lanes.** `lanes lane1=1+2 lane2=3..6 lane3=ins:4 lane4=rest` puts channels (by number or by name in quotes) or instruments on outputs of their own. `rest` is every channel that no other lane names, `all` is
  everything. All lanes come from one player, so they fit together to the frame. Do not send `audio` and a lane to the same mixer: that part is heard twice (AMP7109).
- **A channel** can have a `channel 3 { gain, pan, pitch, cutoff, mute }` section. The first four take a curve, such as `gain auto(1: 0, 9: -12)`.
- **Mute and solo:** `mute 3+5..8+ins:2`, `solo 1`.
- **The lists go along** when you move, delete or rename a channel, an instrument or a subsong in the tracker of a block whose music stands in the song. A file can be played by many songs, so there the editor
  tells you to check their lists. A rename in VS Code changes the file and the open songs together.
- **Time:** `tempo original` keeps the clock of the module, `tempo song` starts it at the tempo of the song, a number sets it. Tempo changes inside the module scale along. `speed 50 %` plays at half speed with
  the same pitch; `varispeed on` lets the pitch go along. `pitch` transposes without a change of time and can be automated.
- **As long as in OpenMPT:** `ticks openmpt`. A tick is often no whole number of frames. AMPLE gives what is left over to the next tick (`ticks exact`, the default), so the module stays in time. OpenMPT cuts it off
  in its classic and alternative tempo modes. With `ticks openmpt` the module is as long as there, to the frame, but beside other blocks it slowly runs ahead. How much depends on the tempo and the sample rate: at
  137 bpm and 44100 Hz 0.09 %, which is 0.1 s after 112 s; at 125 bpm and 44100 Hz nothing. A module with the modern tempo mode has the same length either way. It works with `tempo`, `speed` and
  `varispeed`: every tick is cut after they have changed it. With `tempo song` AMP7117 says how far the module runs ahead; when the tempo of the song changes later, a tick is cut at the first tempo
  and then follows the song, so that share stays the same. `placements restart` begins in time again at every placement.
- **Start and end:** `subsong` (from 0), `start 4:0` and `stop 12:0` (order and row), `repeats`, `end loop` with a length, `tail` for notes that ring on.
- **Notes out:** `notes` gives every note the module plays, `note-lanes notes1=ins:4` a part of them. Connect it to any instrument. With `outside ins:4` the tracker itself does not sound that instrument.
- **Notes in:** connect a clip to `notes` and the instruments of the module play it (`instrument 4`, or by MIDI channel with `note-channels`).
  Fine tuning, pitch curves, pan and velocity of the notes are followed; a curve of another kind is not, and AMP7124 says so.
- **Values out:** `controls control1=volume:3 control2=row` gives a value of the module that another block can follow.
- **From a tracker to blocks:** *Make a sampler of this instrument* writes the samples, the envelope, the loops, the tuning and what a new note does to the one before it as an AMPLE `sampler`. An FM sound
  becomes an [`opl` block](#the-opl-block).

## Plugins
An OpenMPT module can name VST instruments and effects. AMPLE plays a slot when that plugin is installed on this computer, is in the plugin list, and you have approved it. A song can never name a program to run.
Pick another plugin for a slot with `plugin 1 { id ... }`. `plugins off` plays without them, and `missing silent` replaces a missing one by silence, with a warning. Without either, a missing plugin stops the build and the
message names it.

In the native Studio such a plugin also plays **live** in Fuse, Jam and the Pulse modes dynamic and quick. That is approximate, and the block says so (APPROX):
- After a jump the module starts at the row there. The parameters, programs and controllers that earlier rows gave the plugin are set again. Long notes, echoes and reverb from before that place are missing for a moment.
- An edit of a cell keeps the plugin running. Another plugin, state or mix starts it again.
- Pulse exact and a build always use the built take, so a finished file never depends on live play.
- A plugin that is missing, not approved or stops while it plays makes the block play its take, with the reason. A block whose sound is measured as a whole first (follow, normalize, denoise, vocoder, reverse) keeps the
  take of the tracker under it in dynamic and quick.
- Performance pads and playback outside the Studio (VLC) use the take.

## Save as a module
**Export** (or `ample tracker export`) writes `.mod`, `.s3m`, `.xm`, `.it`, `.mptm`, the original file, or the AMPLE text with its samples. The formats do not hold the same things, so you first see a list of what would be
lost. Nothing is written until you accept it. An export never replaces an existing file unless you ask for it.

## Command line
```
ample tracker info <file|song>                 what is in it
ample tracker check <file>                     every problem with its line and column
ample tracker import <module> --into song.amplet --mode original|edit|tracks
ample tracker notes <file> --midi out.mid      its notes, as a table, as MIDI or as clip text (--clip)
ample tracker timeline <file>                  every row with its frame, speed and tempo
ample tracker export <file> --to it --out x.it --plan
ample tracker render <file> --out x.wav        the same sound as in a song, also .mp3 and .flac (--exact, --ticks, --stems, --rate, --bits)
ample tracker set <file> --cell 0:12:2 "C-5 07 v40 G04"
ample tracker extract|embed <song> <block>     move the text between the song and a file
ample tracker diff <a> <b>                     compares the music of two files
ample tracker fmt <file.ampletracker>
```
Exit code 0 is done, 1 is refused or errors found, 2 is losses that you did not accept. `ample tracker set --cell` counts the pattern and the row from 0 and the channel from 1.

`--exact` is about the render: it is as long as the module, to the frame, and a `.wav` keeps that. An `.mp3` is a new sound of about that length: the encoder can add a little silence before and after it.
A `.flac` has the length and the samples of the render at `--bits 16`; it holds at most 24 bits, so a float render is rounded to that.

`.mp3` and `.flac` need ffmpeg. An mp3 can have 8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100 or 48000 frames per second; another `--rate` is refused, never changed for you. `--stems` writes
`.wav` files. An old file is replaced only when the new one is complete.

## How faithful is it
`profile` says whose rules hold: each old program has its own habits and faults, and music leans on them. `auto` reads the program from the file. When the file does not say it for certain, AMP7116 tells you, and
you can pick a profile. One habit can be switched on or off in the text (`profile impulse-tracker-2.14 -it-arpeggio` for example); the names are in the song panel.
`interpolation` and `ramping` follow the module unless you set them. `ticks openmpt` gives it the length it has in OpenMPT. The same song gives the same samples on every computer and in the browser.

### What it cannot do
- **A plugin that is not installed** cannot sound: the module holds only its name and settings. Install and approve it, choose `plugins off`, or give the instrument to an AMPLE block. A package can carry the sound as it was
  rendered on a computer that has the plugin.
- **A browser and a phone** have no plugins. They play the sound in the package or the built take, or play without the plugin.
- **A plugin that does not give its state** cannot be started exactly in the middle. Exact playback uses the built take; live playback starts it at the row there, approximate, and says so.
- **Module files opened in VLC** are played by VLC itself, not by AMPLE. Songs and packages with a tracker do play through AMPLE there.
- **A VST3 plugin** gets notes, parameters and pitch from the module, but no program changes and no system messages: AMPLE has no way to hand those to VST3. VST2 and CLAP plugins get them.
- **A song with later tempos** (`tempo 140 at 17`) plays its trackers live in the native Studio, and `tempo song` follows every change. In a browser it plays built takes.
  Performance pads and decks take the tempo of the first bar of such a song.
- **A slice of a sample** has no pitch of its own, so a Scala tuning does not move it.
- **A module has no audio input.** Mix other sound with a mixer after the block.

## Effects
The letters depend on the `format` of the music. `x` and `y` are hexadecimal digits. A dash means that the format does not have it. In S3M, IT and MPTM, `00` often means "the last value again".

| Effect | mod | s3m | xm | it, mptm | Value |
| --- | --- | --- | --- | --- | --- |
| Arpeggio | 0xy | Jxy | 0xy | Jxy | two steps in semitones |
| Slide up, slide down | 1xx 2xx | Fxx Exx | 1xx 2xx | Fxx Exx | speed; s3m and it: Fx is fine, Ex is extra fine |
| Slide to the note | 3xx | Gxx | 3xx | Gxx | speed |
| Vibrato | 4xy | Hxy | 4xy | Hxy | speed, depth |
| Slide to the note, or vibrato, with a volume slide | 5xy 6xy | Lxy Kxy | 5xy 6xy | Lxy Kxy | up, down |
| Tremolo | 7xy | Rxy | 7xy | Rxy | speed, depth |
| Pan | 8xx | Xxx | 8xx | Xxx | 00 left to FF right (s3m: to 80, A4 is surround) |
| Start in the sample | 9xx | Oxx | 9xx | Oxx | times 256 frames |
| Volume slide | Axy | Dxy | Axy | Dxy | up, down; s3m and it: fine with F |
| Jump to an order, break to a row | Bxx Dxx | Bxx Cxx | Bxx Dxx | Bxx Cxx | the row is decimal in mod, s3m and xm, hexadecimal in it |
| Volume | Cxx | - | Cxx | - | 00 to 40 |
| Retrigger | E9x | Qxy | Rxy | Qxy | volume change, ticks |
| Speed, tempo | Fxx | Axx Txx | Fxx | Axx Txx | F: speed below 20, tempo from 20; it: T0x and T1x slide |
| Tremor | - | Ixy | Txy | Ixy | ticks on, ticks off |
| Channel volume, and its slide | - | Mxx Nxy | - | Mxx Nxy | |
| Global volume, and its slide | - | Vxx Wxy | Gxx Hxy | Vxx Wxy | to 40; it to 80 |
| Key off | - | - | Kxx | - | tick |
| Fine vibrato | - | Uxy | - | Uxy | speed, depth in quarters |
| Panbrello | - | Yxy | Yxy | Yxy | speed, depth; s3m and xm: OpenMPT |
| Extra fine slide | - | - | X1x X2x | - | up, down |
| Pan slide | - | Pxy | Pxy | Pxy | |
| Place in the envelope | - | - | Lxx | - | tick |
| MIDI macro (also the filter) | - | Zxx | Zxx | Zxx | see the macros of the song |
| More of the family | Exy | Sxy | Exy | Sxy | the table below |

| mod, xm | s3m, it | What it does |
| --- | --- | --- |
| E0x | S0x | the filter of the Amiga: 0 on, 1 off |
| E1x E2x | FFx EFx | fine slide up, down |
| E3x | S1x | slides go in semitones |
| E4x, E7x | S3x, S4x | the wave of vibrato, of tremolo: 0 sine, 1 ramp, 2 square, 3 random; 4 more: no restart |
| E5x | S2x | fine tune |
| E6x | SBx | pattern loop: 0 marks the start, x repeats |
| - | S5x | the wave of panbrello |
| - | S6x | x more ticks in this row |
| - | S70 S71 S72 | the notes that still ring: cut, off, fade |
| - | S73 to S76 | what a new note does to this one: cut, continue, off, fade |
| - | S77 to S7C | volume, pan and pitch envelope off, on |
| E8x | S8x | pan in 16 steps |
| - | S90 S91 | surround off, on |
| - | S9E S9F | play forward, backward |
| - | SAx | start in the sample, times 65536 frames |
| E9x | - | retrigger every x ticks |
| EAx EBx | DxF DFx | fine volume up, down |
| ECx | SCx | cut at tick x |
| EDx | SDx | wait x ticks with the note |
| EEx | SEx | play the row x times more |
| EFx | SFx | mod: turn the loop around bit by bit; the others: pick the macro |

The **volume column** takes a decimal value: `v` volume, `p` pan, and by format `a b c d` fine and normal volume slides, `e f g` slides of the pitch, `h` and `u` vibrato, `l r` pan slides, `o` a cue point.
Help on the effect under the cursor is in the editor (Ctrl+F1) and in the hover of the source.

## Edit commands
The editors, `ample tracker set --command`, the server and the assistant change a tracker with the same commands. A command is a JSON object with `op` and its fields. Several commands in a list are done all, or none.

```json
[
  { "op": "set-many", "cells": [{ "pattern": 0, "row": 0, "channel": 1, "text": "C-5 01 v40" }] },
  { "op": "transpose", "steps": 12, "sel": { "pattern": 0, "row1": 0, "channel1": 1, "column1": "note", "row2": 15, "channel2": 2, "column2": "param" } }
]
```

- Patterns, rows and orders count from 0; channels, instruments and samples from 1.
- `sel` is a rectangle: `pattern`, `row1`, `channel1`, `column1`, `row2`, `channel2`, `column2`. The columns are `note`, `instrument`, `volume`, `effect` and `param`.
- `channels` is a list of numbers; an empty list is every channel. `sequence` is the order list, 0 is the first.
- `find` has any of `noteFrom`, `noteTo`, `instrumentFrom`, `instrumentTo`, `volumeLetter`, `volumeFrom`, `volumeTo`, `effectLetter`, `paramFrom`, `paramTo`. `replace` has any of `note`, `noteDelta`, `instrument`,
  `instrumentDelta`, `volume`, `volumeDelta`, `effect`, `paramDelta`.

### Cells
| Command | What it does | Fields |
| --- | --- | --- |
| `set` | Writes the note, instrument, volume or effect that you type. | `pattern`, `row`, `channel`, `note` (may be left out), `instrument` (may be left out), `volume` (may be left out), `effect` (may be left out) |
| `set-many` | Writes several cells in one step, as a chord does. | `cells` (a list of `{pattern, row, channel, text}`) |
| `type-note` | Writes a note and moves on by the edit step. | `pattern`, `row`, `channel`, `note`, `instrument`, `jump` (0 to 64) |

### Selection
| Command | What it does | Fields |
| --- | --- | --- |
| `clear` | Empties the selected columns. | `sel` |
| `paste` | Writes the copied cells at the cursor. | `pattern`, `row`, `channel`, `block`, `mode` (overwrite mix mix-it flood insert), `fields` |
| `transpose` | Moves the notes by semitones, or by the steps of their tuning. | `sel`, `steps` (-120 to 120) |
| `change-instrument` | Sets the instrument of the cells that have one, or adds to it. | `sel`, `to` (1 to 255, may be left out), `delta` (-255 to 255) |
| `interpolate` | Fills a column in even steps between the first and the last selected row. | `sel`, `column` (note volume effect) |
| `amplify` | Scales volumes, evenly or from the first row to the last. | `sel`, `percent` (0 to 1000), `fadeIn` (0 to 1000, may be left out), `fadeOut` (0 to 1000, may be left out), `shape` (linear exponential), `keep` |
| `randomize` | Adds a random number to a column, the same for the same seed. | `sel`, `column` (note instrument volume effect), `amount` (1 to 255), `seed` (0 to 2147483647) |
| `reverse-rows` | Turns the selected rows around. | `sel` |
| `swap-channels` | Swaps two channels in the selected rows. | `sel`, `a` (1 to 127), `b` (1 to 127) |
| `grow` | Puts an empty row behind every row; the last half is lost. | `sel` |
| `shrink` | Keeps every second row. | `sel` |
| `spread` | Puts empty rows behind every row. | `sel`, `factor` (2 to 16) |
| `find-replace` | Changes every cell that matches, in the selection, the pattern or the song. | `find`, `replace` (below), `sel` or `pattern` (neither: the song) |

### Rows
| Command | What it does | Fields |
| --- | --- | --- |
| `insert-row` | Pushes the rows from the cursor on down. | `pattern`, `row`, `channels`, `mode` (shift resize), `count` (1 to 1024) |
| `delete-row` | Pulls the rows under the cursor up. | `pattern`, `row`, `channels`, `mode` (shift resize), `count` (1 to 1024) |
| `rotate` | Turns the selected rows down; what leaves the end comes in at the start. | `sel`, `rows` (-1023 to 1023) |

### Orders and subsongs
| Command | What it does | Fields |
| --- | --- | --- |
| `order-set` | Lets an order play another pattern; -1 is skip, -2 is end. | `order`, `sequence`, `pattern` (-2 to 3999) |
| `order-insert` | Puts an order in; -1 is skip, -2 is end. | `order`, `sequence`, `pattern` (-2 to 3999) |
| `order-delete` | Takes orders out of the list; their patterns stay. | `order`, `sequence`, `count` (1 to 4000) |
| `order-move` | Moves orders to another place in the list. | `order`, `sequence`, `to` (0 to 3999), `count` (1 to 4000) |
| `order-duplicate` | Repeats orders behind themselves. | `order`, `sequence`, `count` (1 to 4000) |
| `make-unique` | Gives this order its own copy of the pattern. | `order`, `sequence` |
| `sequence-add` | Adds an order list: a subsong. | `name`, `copyOf` (-1 to 255) |
| `sequence-delete` | Deletes this order list; its patterns stay. | `sequence` |
| `sequence-set` | Sets the name, first tempo and speed, and where it starts again. | `sequence`, `name` (may be left out), `restart` (-1 to 3999, may be left out), `tempo` (1 to 1000, may be left out), `speed` (1 to 255, may be left out) |

### Patterns
| Command | What it does | Fields |
| --- | --- | --- |
| `pattern-add` | Adds an empty pattern. | `rows` (1 to 1024), `name`, `at` (0 to 3999, may be left out) |
| `pattern-delete` | Deletes this pattern; its number stays free. | `pattern` |
| `pattern-duplicate` | Adds a copy behind the last pattern. | `pattern` |
| `pattern-split` | Cuts the pattern in two at the cursor; every order of it is followed by the new one. | `pattern`, `row` |
| `pattern-join` | Puts another pattern under this one. | `pattern`, `with` (0 to 3999) |
| `pattern-resize` | Sets the number of rows. It asks first when notes would be lost. | `pattern`, `rows` (1 to 1024), `where` (end start) |
| `pattern-set` | Sets the name, colour, rows per beat and measure, and swing. | `pattern`, `name` (may be left out), `color` (may be left out), `rowsPerBeat` (0 to 1024, may be left out), `rowsPerMeasure` (0 to 1024, may be left out), `swing` (1 to 100000000, may be left out) |
| `patterns-renumber` | Numbers the patterns in the order in which the song first plays them. | - |
| `patterns-remove-unused` | Deletes the patterns that no order names, and numbers the rest again. | - |

### Channels
| Command | What it does | Fields |
| --- | --- | --- |
| `channel-add` | Adds a channel. | `at` (1 to 127, may be left out), `name` |
| `channel-delete` | Deletes the channel and its cells. | `channel` |
| `channel-move` | Moves the channel; the lists of the block follow. | `channel`, `to` (1 to 127) |
| `channel-duplicate` | Adds a copy right behind it. | `channel` |
| `channel-set` | Sets the name, volume, pan, plugin and colour of the channel. | `channel`, `name` (may be left out), `pan` (0 to 256, may be left out), `volume` (0 to 64, may be left out), `surround` (may be left out), `muted` (may be left out), `plugin` (0 to 250, may be left out), `color` (may be left out) |

### Instruments
| Command | What it does | Fields |
| --- | --- | --- |
| `instrument-add` | Adds an instrument that plays one sample on every key. | `name`, `sample` (0 to 3999), `at` (1 to 255, may be left out) |
| `instrument-delete` | Empties the instrument. | `instrument`, `withSamples` |
| `instrument-duplicate` | Adds a copy behind the last instrument. | `instrument` |
| `instrument-move` | Swaps two instrument numbers, in the cells too. | `instrument`, `to` (1 to 255) |
| `instrument-set` | Sets one value of the instrument; the panel shows them all. | `instrument`, `field`, `value` |
| `map-set` | Sets what a range of keys plays. | `instrument`, `from`, `to`, `sample` (0 to 3999, may be left out), `note` (may be left out) |
| `map-transpose` | Moves the notes that the keys play. | `instrument`, `steps` (-119 to 119), `from`, `to` |
| `modulate-to-instruments` | Turns a module that plays samples into one with an instrument per sample. | - |

### Envelopes
| Command | What it does | Fields |
| --- | --- | --- |
| `envelope-set` | Sets a whole envelope as text. | `instrument`, `envelope` (volume pan pitch filter), `value` |
| `envelope-point` | Adds, moves or deletes a point; loop and sustain points follow. | `instrument`, `envelope` (volume pan pitch filter), `action` (add move delete), `point` (0 to 239), `tick` (0 to 65535), `value` (-32 to 64) |
| `envelope-shape` | Makes an envelope of a rise, a fall to a level, and a release. | `instrument`, `envelope` (volume pan pitch filter), `attack` (0 to 5000), `decay` (0 to 5000), `sustain` (-32 to 64), `release` (0 to 5000) |

### Tunings
| Command | What it does | Fields |
| --- | --- | --- |
| `instrument-tuning` | Gives an instrument a tuning; 0 takes it away. | `instrument`, `tuning` (0 to 255) |
| `tuning-add` | Adds a scale: equal steps, ratios, or the text of a Scala file. | `name`, `type` (equal scala ratios), `value`, `notes` (1 to 1024), `ratio` (1.0001 to 1024) |
| `tuning-set` | Sets the name, first note, fine steps or ratios. | `tuning`, `name` (may be left out), `firstNote` (-32768 to 32767, may be left out), `fineSteps` (0 to 1000, may be left out), `ratios` (may be left out) |
| `tuning-delete` | Deletes a tuning; instruments with a higher one follow. | `tuning` |

### Samples
| Command | What it does | Fields |
| --- | --- | --- |
| `sample-add` | Adds a sample file of the project. | `path`, `name`, `at` (1 to 3999, may be left out) |
| `sample-replace` | Puts another file behind this sample and keeps its settings. | `sample`, `path` |
| `sample-delete` | Empties this sample number. | `sample` |
| `sample-duplicate` | Adds a copy behind the last sample; the file is shared. | `sample` |
| `sample-move` | Swaps two sample numbers, in maps and cells too. | `sample`, `to` (1 to 3999) |
| `sample-set` | Sets one value of the sample; the panel shows them all. | `sample`, `field`, `value` |
| `loop-set` | Sets the loop or the sustain loop; an end of 0 takes it away. | `sample`, `start` (0 to 2147483647), `end` (0 to 2147483647), `pingPong`, `sustain`, `firstWhole` |
| `loop-find` | Moves both ends of the loop to a place where they fit. | `sample`, `within` (1 to 2048), `method` (match zero), `sustain` |
| `cues-set` | Sets up to nine places where a note can start. | `sample`, `cues` (0 to 2147483647) |
| `slice` | Cuts the sample in parts. | `sample`, `at` (1 to 2147483647), `parts` (2 to 256), `to` (samples instruments cues) |
| `opl-set` | Sets a value of an FM sound; the panel shows its operators. | `sample`, `field`, `value` |

### The sound of a sample
| Command | What it does | Fields |
| --- | --- | --- |
| `crop` | Keeps only the selected part. | `sample`, `from` (0 to 2147483647), `to` (1 to 2147483647) |
| `cut-range` | Takes the selected part out. | `sample`, `from` (0 to 2147483647), `to` (1 to 2147483647) |
| `silence` | Makes the selected part silent. | `sample`, `from` (0 to 2147483647), `to` (1 to 2147483647) |
| `fade` | Scales the selected part from one percentage to another. | `sample`, `from` (0 to 2147483647), `to` (1 to 2147483647), `start` (0 to 1000), `end` (0 to 1000) |
| `amplify-sample` | Scales a part, or the whole sample. | `sample`, `percent` (0 to 1000), `from` (0 to 2147483647), `to` (-1 to 2147483647) |
| `normalize-sample` | Makes the loudest value full scale. | `sample`, `from` (0 to 2147483647), `to` (-1 to 2147483647) |
| `reverse-sample` | Turns a part, or the whole sample, around. | `sample`, `from` (0 to 2147483647), `to` (-1 to 2147483647) |
| `invert` | Turns the sign of the values around. | `sample`, `from` (0 to 2147483647), `to` (-1 to 2147483647) |
| `remove-dc` | Takes the mean of each side out. | `sample`, `from` (0 to 2147483647), `to` (-1 to 2147483647) |
| `mix-paste` | Adds the sound of a file. | `sample`, `at` (0 to 2147483647), `path`, `percent` (0 to 1000) |
| `insert` | Puts the sound of a file in. | `sample`, `at` (0 to 2147483647), `path` |
| `to-mono` | Makes one channel. | `sample`, `use` (mix left right) |
| `to-stereo` | Makes two equal channels. | `sample` |
| `to-8-bit` | Makes 8 bits of 16. | `sample`, `dither`, `seed` (0 to 2147483647) |
| `to-16-bit` | Makes 16 bits of 8. | `sample` |
| `resample` | Gives the sample another rate and the same pitch. | `sample`, `rate` (1 to 768000) |
| `crossfade-loop` | Blends the end of the loop into what stands before its start. | `sample`, `frames` (1 to 2147483647), `equalPower`, `sustain` |
| `unroll-ping-pong` | Writes the way back out and makes the loop a forward one. | `sample`, `sustain` |
| `draw` | Writes the values that you draw in the wave. | `sample`, `at` (0 to 2147483647), `values` (-32768 to 32767), `side` (0 to 2) |

### Plugin slots
| Command | What it does | Fields |
| --- | --- | --- |
| `plugin-set` | Sets what a slot holds and where its sound goes. | `slot`, `id` (may be left out), `name` (may be left out), `library` (may be left out), `mix` (0 to 255, may be left out), `gain` (0 to 255, may be left out), `dry` (0 to 1, may be left out), `to` (0 to 250, may be left out), `routing` (may be left out), `program` (0 to 2147483647, may be left out) |
| `plugin-parameter` | Sets a parameter of the plugin. | `slot`, `index` (0 to 255), `value` (0 to 1) |
| `plugin-state` | Sets the plugin's own data, as base64. | `slot`, `base64` |
| `plugin-delete` | Empties the slot; what names it lets go. | `slot` |
| `plugin-move` | Swaps two slots, and what names them. | `slot`, `to` (1 to 250) |

### The song
| Command | What it does | Fields |
| --- | --- | --- |
| `song-set` | Sets one value of the song; the panel shows them all. | `key`, `value` |
| `profile-set` | Gives the module the rules of another program. | `profile` |
| `quirk-set` | Switches one behaviour on or off. | `quirk`, `on` |
| `message-set` | Sets the song message. | `text` (at most 65535 characters) |
| `macro-set` | Sets a macro of the Z effects; an empty value puts the usual one back. | `macro`, `value` |
| `convert-format` | Makes the module one of another format, and says first what is lost. | `to` (mod s3m xm it mptm) |
| `clean-up` | Takes out what the song does not use, and shows it first. | `samples`, `instruments`, `patterns`, `orders` |
| `fix` | Repairs the problem that a message names. | `code`, `line` (-1 to 2147483647) |

## The opl block
`opl` is an instrument of its own: the FM sound of the OPL3 chip that the sound cards of the nineties had, the same one that S3M and IT modules use. It plays notes from a clip or from a tracker.

```amplet
composition "Chip" { ample 4  tempo 120  master-seed 1 }

midi-clip line at 1 for 1 {
  melody "c4:1 e4:1 g4:1 c5:1"
  bars 1
}

opl bell at 1 for 1 {
  preset glass-bells
  from line.notes -> notes
}

master out {
  from bell.audio -> audio
}
```

Take a `preset`, a `file` (`.sbi`, or an FM sample of an S3M file, `.s3i`), or write the operators yourself with `op 1 { ratio 2  level 20  attack 15 ... }` to `op 4` and `voice { connection ... }`. The block
reference has every option.

## Limits
A module file can be 256 MiB at most, and 64 MiB when it comes in through the browser. A build stops when the sound would pass the render limit, and a module that never ends needs `for` or `bars`. A module comes from outside, so AMPLE reads it with limits
on every size in it: a damaged file gives a message, not a crash.
