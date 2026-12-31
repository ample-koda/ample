# Edits of the song text

**Status:** built (point 8, 2026-12-22). One place decides what an editor writes in a song when a person does something in it: `src/Ample.Language/SongEdits/`. The native
Studio calls it in process, the web Studio asks the server for it. Neither has rules of its own for the text; both keep only what is drawn and what is chosen.

## The shape

An edit is a function: a text in, a text and a selection out. The same input always gives the same result: no clock, no random numbers, nothing read from the disk.

- `SongEditResult.Text`: the new text, or null when the edit was refused. An edit that changes nothing gives back the same text, so it is no step of Undo and no new version.
- `SongEditResult.Selection`: what the person goes on with (`Kind`, `Names`, and `Index` for a thing without a name, such as a clip). Null: the edit leaves the selection alone.
- Line ends stay: every line keeps its own, and a new line takes the end of the place it comes in at (`Edits.Apply`). A file with Windows line ends stays one.
  The families that rewrite a view section or a sequence or put a template in (`view.*`, `kept.*` but `kept.new-rack`, `seq.*`, `lanes.*`, `template.*`) go through `SongLineEnds`: in a song that mixes both, their new lines get CRLF.
- `SongEditResult.Error`: why the edit was refused, in a sentence for the person. A refused edit changes nothing.

Each family is one static class with typed functions (`ViewEdits.Ungroup(text, group)`) and a list `Rules` that gives each edit a type (`view.ungroup`) and says which fields it
reads. `SongEdits.Run` makes one edit that came as data, `SongEdits.RunAll` a list: all of them or none, each on the text the one before left.

## Over HTTP

| Route | What it edits | Answer |
| --- | --- | --- |
| `POST /api/doc/song-edits` | `path`, `baseVersion`, `ops`: the working copy of a song | `doc`, `selection`, `summary` |
| `POST /api/module/doc/song-edits` | the same for the body of a module | `doc`, `selection`, `summary` |
| `POST /api/text/song-edits` | `text`, `ops`: a text the page holds itself (a sequence before it is applied); nothing of the project changes | `text`, `selection`, `summary` |

An item of `ops` is an object with a `type` and the fields of that edit, for example `{"type":"view.expand","group":"group-1","on":true}`. A list has at most 1000 edits and is one
version step. The work of a list is limited too (`SongEdits.MaxWork`, counted in characters read, so the same list is refused on every machine), and a request that goes away stops
its list. The answer always holds the text, the version and the selection of this edit, also when another tab wrote a moment later.
A stale `baseVersion` gets 409 (AMP5280), a refused edit AMP5286. The token, the path rules and the size of a request are those of `/api/doc/edit`.
In the page, `songEdits(ops)` of `web/app/store.js` sends the list on the edit chain and makes it one step of Undo. An edit that names a thing by its place in a list (`index`,
`part`) counts only for the text it was asked on: when the song changed before its turn, it is not made and the person is told. In the native
Studio an edit is one transaction of AMPLE Redux.

## The edits

### The view block (`ViewEdits`)

| Type | Fields | What it does |
| --- | --- | --- |
| `view.pin` | `blocks`, `on` | Pins blocks in place, or lets them move again. |
| `view.size` | `key`, `scale` (null takes it away) | The size of a block, or of a llama (`llama:block`), in steps of 0.05. A size of 1 is not written. |
| `view.line-name` | `block`, `name` (null or empty: the computed name) | The name of the line of a block in the Playlist, at most 60 characters. |
| `view.line-order` | `blocks` (empty takes it away) | The order of the lines in the Playlist. |
| `view.voice-color` | `block`, `voice`, `color` (null: that of the block) | The colour of a voice of a drums block: `color beat kick lightcoral`. |
| `view.track-name` | `track`, `name` (null or empty takes it away) | The name of a free track of the Playlist: `track 2 "Ideas"`. |
| `view.clip-track` | `track` (null takes it away), `block`, `at?` | Lays the clip of a block that starts at a bar on a free track: `on 2 bass 5`. Without `at` the clips of the block that have no line of their own. |
| `view.section-add` | `name`, `at`, `length` | A section of the song. Refused when it overlaps another or leaves the bars 1 to 256. |
| `view.section-change` | `index`, and any of `name`, `at`, `length` | Renames or moves a section, on its own line. |
| `view.section-remove` | `index` | Takes a section away. |
| `view.marker-add` | `name`, `at` | Names a bar on the ruler of the Playlist. Refused when a marker stands there already. |
| `view.marker-change` | `index`, and any of `name`, `at` | Renames or moves a marker, on its own line. |
| `view.marker-remove` | `index` | Takes a marker away. |
| `view.group` | `blocks` (`name`, `x`, `y`), `title?` | Groups blocks that are in no group yet; the group shows its contents and its card sits at their middle. It gets the lowest free number. |
| `view.ungroup` | `group` | Removes a group; its blocks stay. |
| `view.rename-group` | `group`, `title` | The title of a group: at most 60 characters, and no two groups with one title. |
| `view.expand` | `group`, `on` | Shows or hides the contents of a group on its card. |
| `view.collapse-ports` | `group`, `on` | Folds the ports of a card into one, or shows each. |
| `view.place` | `blocks` (`name`, `x`, `y`), `cards` (`group`, `side?`, `x`, `y`) | Moves blocks and cards of groups together; `side` is `in` or `out` for the cards inside a group. Places are whole numbers. |
| `view.regroup` | `blocks`, and `group` or `title` | Moves blocks into a group, into a new one, or (neither given) out of every group. |
| `view.expose-input` | `group`, `block`, `input`, `portType?`, `on` | Makes an input of a block a line of its group, or takes the line away. |
| `view.expose-output` | `group`, `block`, `out`, `name?`, `portType?`, `on` | The same for an output. |
| `view.port-name` | `group`, `key`, `name` (empty: the usual name) | The name of a line of a group. |
| `view.play-output` | `group`, `key` | What the play button of a group plays. |
| `view.adopt` | `groups`, `sizes?`, `pins?` | Takes over what an older editor kept outside the song; the groups, sizes and pins a song has itself stay. |

A block leaves its group only when a person deletes it: every edit that deletes a block (`removeBlock` of `/api/doc/edit`, `Edits.RemoveBlock`) also takes its member line away, in the
same step of Undo; a group that would hold fewer than two blocks goes. A rename takes the member line along. Typing in the text never touches a group: while a name is half typed the
page only does not draw that block in its group.

### A sequence (`SequenceEdits`)

These edit the text of a sequence (a `.ampleseq` file, or what a sequencer block keeps in its `sequence { }` part), not a song. Send them to `/api/text/song-edits`. An edit writes only
the lines it changes: every other line keeps its place, its spaces, its comment and the blank lines around it. Only `seq.tidy` writes the whole sequence in its own form
(`SequenceFile.Format`, where the blank lines go). A sequence that cannot be read is refused with the line of its mistake,
and so is an edit whose result could not be read back. These limits hold for a value that a person types; one that is outside them is refused with the reason:

| Value | Limit |
| --- | --- |
| the name of a channel or a pattern | letters, digits, `-` and `_`, 60 characters at most, also with the number a taken name gets |
| the first bar and the length of a clip, a section, a marker or the loop | 1 to 99999 |
| the track of a clip | 1 to 999 |
| the bars of a pattern | 1 to 999 |
| `vol`, `pan`, `stagger` of a channel | -60 to 12, -32 to 32, 0 to 80; decimals are kept |
| `bars`, `shift`, `program`, `bank` of a channel | a whole number, 1 to 64, -48 to 48, 0 to 127, 0 to 127 |

| Type | Fields | What it does |
| --- | --- | --- |
| `seq.tidy` | | Writes the sequence in its own form. |
| `seq.put-back` | `before` | Puts back the channels, patterns and filled rows of the text `before` that this text no longer has. |
| `seq.step` | `pattern`, `channel`, `bar`, `step` (both from 0), `sixteenths?` (16), `value?` | One click on a step of a drum row: rest, hit, accent, ghost; with `value` (`.`, `x`, `X` or `o`) the step becomes that. Only the clicked bar is written out; bars that end up equal are written as one. |
| `seq.row` | `pattern`, `channel`, `row` (null or empty takes it away; `-` silences it in a variation) | The row of a channel in a pattern. |
| `seq.row-paint` | `pattern`, `channel`, `steps` (`bar`, `step`), `value`, `sixteenths?` | One drag over the steps of a drum row. `x` leaves the strength of a step that sounds already. |
| `seq.row-fill` | `pattern`, `channel`, `every` (1 to 64), `sixteenths?` | A hit every so many steps from the start of the pattern, in place of the row. |
| `seq.channel-copy` | `channel` | A copy of a channel with its settings and its rows in every pattern. |
| `seq.sound-clip` | `file`, `at`, `track?` (1), `bars?` (1) | A sound file on the playlist: a channel for it (a drum of one bar, a loop of 2 to 64), a pattern that starts it, and a clip. A channel and a pattern for that file are used again. |
| `seq.channel-add` | `name?`, `kind`, `settings?`, `fromFile?` | A channel at the end, with a free name. With `fromFile` the name comes from a file, and only then it is cut to 60 characters. |
| `seq.channel-remove` | `channel` | Takes a channel, its rows and its `name.events` rows away. |
| `seq.channel-rename` | `channel`, `to` | Renames a channel; its rows and its `name.events` rows follow. |
| `seq.channel-set` | `channel`, `settings?` (null or empty takes a setting away), `kind?` | Changes settings or the kind. |
| `seq.pattern-add` | `name?`, `bars?` | An empty pattern. |
| `seq.pattern-copy` | `pattern` | A copy, without the comments. |
| `seq.pattern-variation` | `pattern` | A pattern that starts from this one (`from=`). |
| `seq.pattern-flatten` | `pattern` | Makes the variations of a pattern patterns of their own, with the rows they play now. |
| `seq.pattern-rename` | `pattern`, `to` | Renames a pattern; its clips and variations follow. |
| `seq.pattern-remove` | `pattern` | Takes a pattern away with its variations and all their clips. |
| `seq.pattern-set` | `pattern`, `bars?`, `color?` | Its length and its colour. |
| `seq.pattern-move` | `pattern`, `to` (the place from 0) | Its place among the patterns. A variation stays after its base. |
| `seq.pattern-alone` | `pattern` | One clip of this pattern at bar 1 and nothing else: what a pattern sounds like alone. |
| `seq.clip-add` | `pattern`, `at`, `track?`, `bars?` (the length of the pattern) | A clip in the playlist. |
| `seq.clip-set` | `index`, and any of `at`, `track`, `bars`, `pattern` | Moves or changes a clip. |
| `seq.clip-remove` | `index` | Takes a clip away. |
| `seq.section-add` | `name`, `at`, `bars`, `color?` | A section on the ruler. |
| `seq.section-set` | `index`, and any of `name`, `at`, `bars`, `color` | Changes a section. |
| `seq.section-remove` | `index` | Takes a section away. |
| `seq.marker-add` | `name`, `at` | A marker on the ruler. |
| `seq.marker-set` | `index`, and any of `name`, `at` | Changes a marker. |
| `seq.marker-remove` | `index` | Takes a marker away. |
| `seq.loop` | `on`, and `at`, `bars` when it is on | The loop range, or none. The comment above a loop that changes stays. |

### The lanes of a sequencer block (`SequenceLanes`)

The text is the value of the `lanes` parameter (`lane1=kick lane2=hat+lead`). A lane that this edit is not about keeps what it says, also `all`.

| Type | Fields | What it does |
| --- | --- | --- |
| `lanes.toggle` | `channels` (every channel of the sequence), `lane` (1 to 8), `channel` | Puts a channel in a lane, or takes it out. |
| `lanes.remove` | `channel` | Takes a channel out of every lane. |
| `lanes.rename` | `channel`, `to` | Renames a channel in every lane. |

### A sequence that is kept in the song (`EmbeddedSequence`)

| Type | Fields | What it does |
| --- | --- | --- |
| `kept.write` | `block`, `sequence` | Writes the sequence of a sequencer block in the song, in place of the one it has. |
| `kept.embed` | `block`, `sequence` | The same, and the block no longer names a file. The file stays where it is. |
| `kept.extract` | `block`, `path` | The block names a file again; the caller writes the file. |
| `kept.new-rack` | `name?`, `bars?` (4), `connect?` (true), `x?`, `y?`, `samples?` (`name`, `file`) | A new block with kick, clap, hat and snare, no steps yet, connected as `route.auto` does. It is a `drums` block with the built-in kit, because a sequence plays files and a new project has none; with `samples` it is a sequencer that is kept in the song. |
| `kept.clip-set` | `block`, `index`, and any of `at`, `track`, `bars`, `pattern` | Changes one clip line of that sequence and nothing else of the song. |
| `kept.clip-remove` | `block`, `index` | Takes one clip line away. |
| `kept.clip-add` | `block`, `pattern`, `track`, `at`, `bars` | A clip line after the last one, with the limits of a sequence. The pattern has to be one of the sequence. |

### A chain of effects (`ChainEdits`)

`mixer` and `lane` name the input whose chain it is (0 is `audio1`), `effect` the block type of a new effect or the block of an effect that is there.

| Type | Fields | What it does |
| --- | --- | --- |
| `chain.add` | `mixer`, `lane`, `effect` | Puts a new effect at the end of the chain, in front of the sends. It starts neutral. The new block is chosen. |
| `chain.remove` | `mixer`, `lane`, `effect` | Takes an effect out of the chain and out of the song. |
| `chain.move` | `mixer`, `lane`, `effect`, `by` | Moves an effect one place earlier (-1) or later (1). |
| `chain.enable` | `block`, `on` | Bypasses an effect (`enabled off`), or lets it work again: the whole `enabled` line goes, so off and on give the first text back. |
| `chain.append` | `block`, `effect`, `x`, `y` | Hangs a new block behind the effects of a block on the board; when these are not one line it reads the block itself and lies at `x`, `y`. |

An effect on a lane belongs to that lane (owner, 2026-12-22). Another block that hears the same sound keeps hearing what it heard: after `chain.add` it still reads the block it read,
and `chain.remove` and `chain.move` are refused when any effect of the chain, also the last, feeds another block as well. `chain.append` is the
exception on purpose: a block added on the board sits behind the block, so everything that heard the block hears the new one.

### Sends and keys (`SendEdits`, `KeyEdits`)

| Type | Fields | What it does |
| --- | --- | --- |
| `send.level` | `mixer`, `lane`, `kind`, `level` | Sets how much of an input goes to the shared `reverb` or `delay`, in dB (-60 is off). The first send makes the send block, the bus and its return; a mixer or bus without a free input gets one (16 at most), and only then are its `gains` and `pan` lists filled in. |
| `take.connect` | `clip`, `drums`, `block`, `font` (`name`, `file`, `bank`, `program`, `drum`, `gain`), `at`, `bars`, `placed`, `curves`, `kitGain`, `hits` (`bar`, `part`, `voice`, `velocity`) | Gives the clip of a kept take the sound that was heard: `block` when it has a free input for notes, that block with its own clip and this one merged, a copy of it, the kit of a `drums` block, or a `gm` block with `font`; and its audio to the mixer or the master. `summary` says what it did and what differs. `kitGain` is how much louder (dB) the pads played a made kit than a `drum-voice` block plays its notes. `hits` are for a kit of samples or one with `choke`, which plays a pattern: `part` is the place in the bar, 0 to 1. A `font` without a `file` is the piano or the drums of the engine. |
| `key.set` | `block`, `from` | Lets the sound of the block `from` drive the key input of a block (sidechain), or none (null). |

### Own sounds of the pads (`PadSoundEdits`)

| Type | Fields | What it does |
| --- | --- | --- |
| `pad.sound` | `block`, `note`, `folder`, `sample` | Gives a note (82 to 127) a sound file of the project: the voice `note-<n>` in the `map` of a `drums` block. A note that has another sound is refused: a new sound is a new voice. Without `block` it makes a drums block for own sounds only: its kit is `folder` and its pattern is silent. |
| `pad.sound.remove` | `block`, `note` | Takes that voice out of the map. The file stays. Refused when a pattern of the block plays the voice. A block for own sounds only goes with its last one, unless another block reads it. |

### Where a sound plays (`RouteEdits`)

| Type | Fields | What it does |
| --- | --- | --- |
| `block.add` | `blockType`, `name?`, `version?`, `values?` (`name`, `value`), `at?`, `bars?`, `x?`, `y?` | Adds a block a person asked for, with its values, its bars and its place on the board. It is an edit here so that `route.auto` can stand behind it in one list. |
| `route.auto` | `block`, `mixer?`, `optional?` (false) | Connects a sound (audio out, no audio in) to the first free input of the mixer or bus nearest to the master, or of `mixer`. A full mixer gets one more input, 16 at most. A song without a mixer uses its master when that is free. A block that something hears already, also through a cable that is switched off, stays as it is. The `summary` says where it plays. With `optional` a refusal leaves the song as it is and the summary has the reason, so a list that adds the block is still made. |
| `route.track` | `block`, `to?` (from 0), `off?` (false) | Puts a sound on a strip of the mixer it plays into, through the effects behind it: strip `to`, or the first free one without it; `off` takes it out. A sound that is not connected yet is connected as `route.auto` does. |
| `route.input` | `mixer`, `lane`, `to` (from 0) | Gives a strip another input. What stood there changes places with it, each with its gain, pan, mute and solo, so the song sounds the same. |

Both Studios send `route.auto` in the same list as the block they add, so one step of Undo takes both away. A drop with Alt, and the setting **Connect new sounds to the mixer**,
leave it out. A song with more than one mixer (`RouteEdits.Targets`) makes the web Studio ask which.

### Lines and clips of the Playlist (`LineEdits`, `ClipEdits`)

Which blocks a line is made of is worked out by the Playlist, so an op names them: `chain` is the chain of the line from its source to its bus, `from` its last block, `cable` the
input it plays into (`{"bus":"mix","input":"in2"}`, left out for a line without one).

| Type | Fields | What it does |
| --- | --- | --- |
| `line.add-effect` | `after`, `effect` | Puts an effect behind a block; everything that heard the block hears the effect. The new block is chosen. |
| `line.remove-effect` | `block` | Takes an effect out of the song; what heard it hears what it heard. A key into it goes too. |
| `line.move-effect` | `chain`, `block`, `by` | Moves an effect one place towards the source (-1) or the bus (1): the two blocks change cables, their text stays. Refused when a step also feeds another block. |
| `line.add` | `source`, `bus`, `bars` | Makes a new line: a source on a bus of its own, which plays into `bus`. Without `bus` it plays into the mixer nearest to the master, or into the bus nearest to it in a song without such a mixer. When nothing leads to the master it goes on a mixer that nothing hears, or stays loose, and the `summary` says so. A source that plays notes gets a clip for them (`at 1 for 4`), another one plays `at 1` for the `bars` of the song. A `tracker` has its music in it: it starts with a small tune and gets no clip. The source is chosen. |
| `line.remove` | `blocks`, `cable` | Takes a line out of the song: its cables into buses, mixers, sends and joins, then its `blocks` (chain, sources, notes, lanes), each after the blocks that hear it. A block that something else still reads (a key, a control, notes of another line) stays with everything that feeds it; the summary names it. Refused when nothing can go. |
| `line.route` | `from`, `cable`, `to` | Lets a line play into another bus. A line without a cable gets one. |
| `line.send` | `from`, `cable`, `to` | Lets a line also play into another bus or send, from the output that `cable` (the input it plays into) reads, else from its first audio output. Refused when it feeds that one already. |
| `clip.add` | `block`, `at`, `length`, `bars` | Adds a clip to a block; it may not lie on another one. A block without a placement plays its own `bars`, or all `bars` of the song, already: a clip on those is refused. |
| `clip.place` | `block`, `at`, `length` | Gives a block that plays the whole song its first placement. |
| `clip.to-line` | `block`, `part`, `source`, `bus`, `to`, `alone`, `bars` | Moves a clip (0 is the first) to another line; see below. |
| `clip.paste` | `block`, `at`, `copied` (the song at the Copy or Cut), `part`, `restart?` (false), `cut?` (false) | Pastes that clip. Still there: a new clip of its length, or with `restart` it is played again (`clip.repeat`). Gone, or with `cut`: it sounds as it did, with its name. On its own bar the placement goes back; on other bars its notes are written there, as `clip.repeat` does. Refused when the notes, or what they are made of, changed since, on bars of another meter, and for a block that makes its own sound and does not begin again in every clip. |
| `clip.copy-block` | `block`, `bus` | Copies a block onto the bus of its line. The `summary` says what the copy is called. |
| `clip.repeat` | `block`, `at`, `bars?` (as long as the part), `part?` (0), `shared?` (false), `into?`, `restart?` (false) | A copy of a clip that sounds; see below. With `into`, a part that is there and silent gets the notes, and `at` and `bars` are left out. |
| `clip.arrange` | `block`, `clips` (`[{ clip, at, bars, moved }]`), `seen` (`[{ at, bars }]`) | The clips a block should have, all of them, on whole bars: one that is left out goes. `moved: true`: the clip was moved and takes its notes along; without it another bar only hides or shows bars. `seen`: the clips that the numbers belong to, when another edit of the same list can have changed them already. The clips that stay keep their sound, also when the first one goes or moves; see below. |
| `clip.layout` | `block`, `clips` (`[{ clip, bar, beat?, beats, skip? }]`) | The clips a block should have, all of them, with places inside a bar. `clip` is the clip that is there and that this one plays, `bar` and `beat` where it begins (quarter notes into the bar, from 0), `beats` how long it is and `skip` what it leaves out at its start. Clips that all lie on whole bars become the placement of the block; else see below |
| `clip.unique` | `block`, `part?` (0) | Gives one clip of a line whose notes begin again in every clip notes of its own: the clip leaves the line, and a copy of the notes, the instrument and its effects plays it on a free input of the same mixer, as loud. |

**A copy that sounds.** A second part of a block goes on in its notes: `synth bass at 1 for 4, 15 for 4` plays the bars 15 to 18 of the notes. That is what the text means and `clip.add`
keeps it. `clip.repeat` writes what is needed for the bars of the copy to play what the part plays:

- With `restart`, the word of the language comes first: the midi-clip says `placements restart` and gets a placement on the bars of the copy, so its notes begin again in every clip and
  a change is heard in all of them. A sequencer, a tracker and a sound file get the word themselves. It is not written when it would change something else: the block has a clip that goes on in the
  notes, another reader of the midi-clip sounds on those bars, or it is not the first clip that is repeated. Then the copy is made as below, and the summary says why.
- The midi-clip is read by this line only and written as notes, a plain melody or chords: the notes are written once more on the bars of the copy. An own copy: a change in the first
  clip does not change it. Tie numbers are made new, and notes that went on in those bars without a clip make place.
- Another block or clip reads the midi-clip too, or it is a pipeline, or `shared` is asked: the midi-clip stays as it is and the line gets a clip that reads it twice
  (`notes riff.notes |> remove(bars(5..=8)) |> merge(riff.notes |> bars(1..=4) |> shift(4bars))`). A shared pattern: a change in the midi-clip changes both.
- A block that makes its own sound (a sound file, a sequencer) gets a copy of the block with its effects, on an input of the same mixer and as loud. A drum grid that begins again on
  that bar anyway only gets the part.

The `summary` says which it became. A copy in front of the first clip moves the notes of the clips that are there along, and is refused when a curve of the line counts from its first
bar. A clip without a note in it gets the warning L015.

**The first clip goes or moves** (`clip.arrange`). A block counts its notes from its first clip. When another bar becomes the first one, the notes are written on the bars where the
clips need them, and a clip that nobody touched sounds as it did. A clip that is moved (`moved`) takes its notes
along; an edge that is dragged only hides or shows bars, also that of the first clip: its notes get `offset -2bars`, stay in the text, and are heard
again when the edge is drawn back. Where that cannot be done, what is cut off is gone and it is told: "Bars 1 to 2 of a are gone." So it is when a clip
that hides bars goes behind another: "The bars that a hid at its start are gone." A clip that is put over another one plays on the bars that
are free, and what it loses there is told: "Bars 9 to 10 of b lie under c and are gone." When all clips move
alike, only the placement changes. A clip of notes that goes past the end of every instrument that plays it is told:
"riff at bar 13 is not heard: lead ends at bar 12." A new clip in front of the first one (`clip.add`, `clip.to-line`) plays the notes from their first bar, and the clips behind it stay as they were.

- The midi-clip is read by this line only: a list, a plain melody and chords are written there; a pipeline gets `|> bars(..)`. Nothing is said, because nothing else changed.
- Another block reads it too: the line gets a clip `<notes>-clips` that reads the bars it needs, or with ticks (`ppq`) a copy `<notes>-own`. The summary names it.
- The clips of the midi-clip or of a note effect change: everything behind it, up to the instruments, begins with it, and the summary names what had other bars.
- Gaps that the notes have of their own, and the bars that a note effect lets through, stay on their bars.
- Notes that begin again in every clip (`placements restart`) stay as they are, and their clips go along with those of the line.

Where it cannot be kept, the edit is made and the summary says what plays something else: an `auto(...)` curve of the line, a block that makes its own sound (a sound file, a sequencer), other notes the block hears (the `choke` of a sampler), bars
of another meter, an instrument without a clip that plays the midi-clip. An `lfo(...)` or a noise that runs on from the start of the block is not looked at. `clip.to-line` uses the same rule
for the line that a clip leaves, and `clip.paste` puts a first clip that was cut back into the notes it came from.

The FL Studio manual calls a clip a window over data that is kept elsewhere. That deleting the first of two then leaves the second one as it was is our conclusion, not a line of that manual;
this rule does the same.

**Places inside a bar** (`clip.layout`). The language places a block on whole bars. When one of the clips does not fit that, a midi-clip `<notes>-clips` comes between the notes and the instrument and reads the pattern
once for every clip, each with `shift(..., of=clip)`; the instrument gets the bars in which something sounds. When all clips are on whole bars again, it goes. A block that makes its own sound gets a `shift` block with
`of clip`; more clips of it are copies of the block. A clip ends at its end: a note that hangs over is cut. Refused, with the reason: a song that changes its meter, notes with a curve (it counts in whole bars), notes in
ticks, and a cut inside a bar of anything but notes and a sound file.

**A clip that goes to another line** keeps its own sound when that line has a bus of its own (`bus`: the last bus or mixer of its chain). `source` is the instrument that plays the
clip: the block itself, or the one the notes of `block` go to. When the instrument is `alone` on its line with this one clip, its cable goes to the bus. Otherwise the bus gets a copy
of the instrument (`-moved`), with a copy of the notes and note steps between, that plays only this clip, and the clip leaves its first block. When the line has no bus of its own the
part itself moves to `to`, the block that holds the clips there, and sounds as that line does.

**A free input** of a mixer or bus is the first one without a cable. When all are taken, `inputs` grows by one, to 16 at most, and `gains` and `pan` are filled in for it. A `send`
block has the four inputs of its type.

### Later tempos and meters (`TimelineEdits`)

An entry is written as the song writes it: `tempo 140 at 17`, `tempo 140 at 21 over 2`, `meter 3/4 at 9`. It goes where the song keeps them: on the composition line, or in its
`timeline { }` block, which a song gets when it has more than eight.

| Type | Fields | What it does |
| --- | --- | --- |
| `timeline.set` | `from` (empty: add), `to` (empty: take away) | Adds a later tempo or meter, changes it, or takes it away. |
| `timeline.tempo` | `bar?` (1), `tempo` | Changes the tempo in force in a bar: the later one, or else that of the composition line. |
| `timeline.meter` | `bar?` (1), `top`, `bottom` | The same for the meter. |

### The tempo of the song (`SongTempoEdits`)

| Type | Fields | What it does |
| --- | --- | --- |
| `song.tempo` | `tempo` | Writes the number after `tempo` in the composition line and nothing else of that line. In a song with later tempos it is the tempo at bar 1; the later ones stay. |

### A curve on a parameter (`CurveEdits`)

| Type | Fields | What it does |
| --- | --- | --- |
| `auto.set` | `block`, `param`, `points?` (`bar`, `value`, `shape?`) | Writes `auto(...)` on a parameter. The value that held until now is held up to the first point. Without points it is a flat line at that value (written, or the default of the template) from bar 1 to the last bar, and a parameter that follows a curve already stays as it is. |

`param` can be an option inside a section, by its path (`filter1.cutoff`), where the engine reads a curve there (`spec-tests/nectar/section-curves.json`).

Which parameters can follow a curve comes from the templates (`follows` or `automatable`, with their range); what a template cannot say (a unit, an axis) is named in `CurveTargets`.
Bars count from the start of the block when it, or what feeds it, is placed (`CurveBars`). A curve holds two decimals: a flat curve on a value with more is refused, because rounding it would change the sound. The web Studio has the same rule in
`web/lib/automation-model.mjs`; `spec-tests/nectar/curve-targets.json` holds what both must say.

### A synth with sections from a plain synth (`SynthSectionEdits`)

| Type | Fields | What it does |
| --- | --- | --- |
| `synth.sections` | `block` | Takes the flat values of a synth without sections away and writes `osc`, `filter`, `amp` and `voice` with the values nearest to the sound it had. `gain` and the technical values stay. |

The sound can change a little, so an editor asks first and names what cannot be the same (`SynthSectionEdits.Differs`; the web says it with `web/lib/synth-sections.mjs`). The cutoff is
computed again, because the low pass of a plain synth lands lower than its number says. `tests/Ample.Engine.Tests/SynthToSectionsTests.cs` renders both and prints the difference.

### Project templates (`TemplateEdits`)

A template is a source (blocks and the links between them) with settings, `{{name}}` in the source. The file of a template, its card and the questions to the person belong to the
editors. For `template.settings` and `template.fill` the text is the source of a template, not a song: the page sends them to `POST /api/text/song-edits`.

| Type | Fields | What it does |
| --- | --- | --- |
| `template.insert` | `source`, `settings`, `values`, `at`, `master` | Puts a template behind the blocks of the song: settings filled in, its first block at bar `at`, names that no block or instance has; links and values that read a block (`env.level`, `synth:snap`) follow. The new blocks are chosen. |
| `template.append` | `source` | Adds blocks at the end of the song as they are (a beat of the catalogue). |
| `template.extract` | `blocks` | Gives the source of some blocks of a song, without the links to other blocks and without spaces at the end of a line. |
| `template.settings` | `values`, `switches` | Makes values of a source settings (`block`, `param`, `name`), and lets blocks be switched on or off (`block`, `name`). |
| `template.fill` | `settings`, `values`, `song` | Fills the settings in: the chosen value, else the default (`name`, `default`). With `song` the line that starts that song comes in front, to listen to the template in its tempo. |

A setting with `kind` `switch` turns a block on or off: its value is `on` or `off`, its `default` is `disabled` or nothing, and `off` is the text its place gets when the block is off
(` disabled` when the template gives none).

`master` says what happens when the song and the template both have one: `link` (what fed the master of the template goes into a free input of the mixer in front of the master of the
song, or into a new mixer there) or `add` (both stay). Without it such an edit is refused: both Studios ask the person, and `link` is the answer they propose.

**The bars** in the headers and in `auto(...)` move with the template; points in seconds stay. A curve that would come before bar 1 starts at bar 1, with the value it has there.

What the editors show of a source (its blocks, the values that can become settings, the blocks that can be switched, its first bar) is read by `TemplateEdits` and by
`web/lib/template-model.mjs`; both read the shared cases of `spec-tests/template-sources`.

## One rule for both editors

The native Studio and the web Studio each had their own copy of these rules, and some of them wrote another text. The owner chose one rule for each difference (2026-12-22), so an
edit gives the same text whichever Studio asks for it. What holds for every edit:

- It changes only its own lines. The order and the comments of the person stay.
- It keeps the line ends of the song: CRLF stays CRLF.
- A name or a value that was typed and cannot be used is refused with the reason; it is never cut or moved to the nearest one that can. A name in the song that is
  longer than 60 characters stays as it is until someone edits it.

## The shared cases

`spec-tests/song-edits/<family>.json` holds the cases of a family: a `name`, an `op`, a `text` (a string or a list of lines) and a `result`, which is `{text}`, `{same: true}` or
`{error}`, with a `selection` when the edit gives one. They run in `SongEditVectorTests` (the rules), in `SongEditRoutesTests` (every case over HTTP) and in
`web/lib/test/song-edits.test.mjs` (the format, and that every edit the pages send has a case). Every type has at least one case that changes the text.

## A new edit

1. Write the cases first, with a refusal and an edit that changes nothing.
2. Add the function and its line in `Rules` of the family; a new family adds one line to `SongEdits.cs`.
3. Call the function from the native Studio and send the type from the web page. Never write the text of a song in either.
4. Add its row to the table of the family.
