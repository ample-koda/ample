# 07 References and modules

## Names and references
- Block names are unique in a song (`AMP2002`) and are the only identifiers references use. A `from` line names `<block>.<output>`; both parts may be quoted when they contain spaces.
- Reference resolution is by **exact name**. A near miss gets a hint ("Did you mean ...?") and a quick fix, never an automatic correction.
- Apply (the editor's action) matches text blocks to the existing graph **by name and type**: the same name and type keeps its identity, its inside and its cache state; a new name creates a block; a name that is gone removes the block (source-and-views).

## Files
Blocks that point at files (for example `lyrics` with `file lyrics/chorus.lyr`) use **project-relative paths with `/` separators**; a path never escapes the project or a registered link. Resolution order: project, linked folders, the user library, installed packs. A missing file is a diagnostic with a "relocate" fix. (Built as a service, not yet as a static diagnostic; see the library manager. Names are written without the file extension; the order is the project folder (`<name>` or `assets/<name>`), the project's linked folders, the user's linked folders, installed packs; codes AMP5290, AMP5291, AMP5294.)

## Plugins, packs, locks
- Plugins and packs are referenced by name and version in the project and pinned by hash in `ample.lock`, which the tool writes and people do not edit.
- A template that needs a plugin that is not installed is `AMP5001` (a warning).

## Modules
`features { ... }` switches opt-in modules on or off: `quality`, `credits`, `signing`, `secrets`, `lyrics`, `git-mirror`; `assist` sets how much help the editor gives (`off diff button auto`). Reusable block modules are defined below (added in chunk 94).

## Not yet specified
Imports of MIDI or lyrics files as text, and the statement style of the older examples. They are tracked in open-questions.

## Another song as a sound (import-amplet)
The `import-amplet` block builds another song of the project and plays one of its outputs. It is not a text include: the other song builds as it builds alone, with its own `ample N`, tempo, meter and seeds, and only its audio comes in. The project's own rules (`capabilities`, `limits`, `experimental`, `strict`, `observation` in `.ample/project.json`) and the session's
logging and assertion options hold for it, also for a song it imports in turn; the `settings` of the importing song do not, because the other song has its own. A song
that breaks a rule is refused (AMP5401), also when its take is there already.

```
import-amplet intro at 1 for 8 {
  file songs/intro
  output pads.audio
}
```

- `file` is a song of the project, without `.amplet`. Without `output` the song's master plays; `output pads` is the audio of the block `pads`.
- The song is never built with a guessed version: one without `ample N`, with a newer one than this AMPLE reads, or with errors stops the build (`AMP5401`, naming the song's own code). Open it and fix it first.
- The song keeps its own tempo and meter. When they differ from this song, the block says so (`AMP5406`), since its bars then do not line up with this song's bars. `tempo song` builds it at this song's tempo instead, with the later tempos of this song too (its meter stays its own).
- An older song (`ample 1`, `ample 2`) builds as it builds alone: the steps to the current version write its old reading. The block shows `AMP5407` with the block types of that song a step reads differently.
- A baked block (`bake`) plays its take without building the song. `recipe "sha256:..."` is the hash of the song as it was baked: its text with modules and components, the songs it imports, and the output. When that song changes, the block says so (`AMP5405`); `override` after the recipe keeps the baked take on purpose. A baked block whose song is gone still plays (`AMP5400`). The recipe cannot see a sample file inside the song.
- The take keeps where it came from: the song, the hash of the text that was built, its `ample N`, the steps, its master seed and tempo, the output and the inner take. Any change of that text gives a new take, also one that keeps the sound.
- The take of the chosen output is part of the plan: a change in that song (its text, a module it uses, a file it reads) gives a new take; nothing changed, nothing is rendered again. A baked block (`bake`) does not see a change of a sample or audio file that the song reads: its recipe holds the song texts, so build it again to bake that change.
- A song that imports itself or a loop of songs (`AMP5403`), more than 4 levels, or more than 32 imports in one build (`AMP5404`) is refused before anything is built. The path stays inside the project and never reaches the private folder (`AMP5201`, `AMP5202`).
- The song plays from the block's first bar for its bars; a shorter song ends in silence, a longer one is cut.
- `left split.left` with `right split.right` plays two outputs of the song as a stereo pair: the first on the left, the second on the right. Both or neither, and not with `output` (`AMP5402`).
- `bars 9..17` plays only bars 9 to 16 of the song, `section "Drop"` the bars of that section in its view. The part is cut from the whole song (effects keep what came before) and stops at its last bar. Not both at once; a range that is not whole bars or a section the song lacks is `AMP5402`.
- Not yet: writing the recipe when baking (and its fixes), a picker, live playing and Remix (plan/amplet-render-block, phases P3-P7).

## Reusable modules (use and module files)
A **module** is a file `modules/<name>.module` in the project (or in a linked folder or pack, found the same way as other assets). It states its ample version on a line of its own (required, as in a song), then says what it is, then declares its knobs and doors, then holds ordinary blocks:

```
ample 3
module groove version 1.2
param kit ample-circuit   # a parameter with its default
input chords              # a door the song connects
output audio mix.audio      # what the song can read: <block>.<port> inside the module

bass bass {
  from in.chords -> notes # "in.<input>" reads the module's input
}
drums drums {
  kit $kit                # $name stands for the parameter
}
mixer mix {
  from drums.audio -> audio1
  from bass.audio -> audio2
}
```

The song uses it with `use groove@1.0 as intro { kit kit/808  from chords.notes -> chords }` and reads `from intro.audio -> audio`.

- **Expansion.** Before a song is built each `use` becomes plain blocks named `<instance>/<block>` (nested instances: `outer/inner/block`). The tool expands in memory; the song file keeps the short `use`. `ample modules expand song.amplet` prints the result.
- **Seeds.** A block's seed is derived from its name, so the seeds of an instance depend on the instance path: the same module used twice gives two different sets of seeds, each stable, and renaming an instance changes its seeds (like renaming a block).
- **Parameters.** The use may set any declared parameter; the others keep their default. `$name` is replaced in parameter values only.
- **Formulas.** From `ample 4` in the module file a formula names what a cable there names: a block of the module (`notes riff.notes |> transpose(12)`, `release max(pad.release, 100ms)`,
  `cutoff 600 Hz + 3000 * sweep.level`, `kit synth:snap`), an input (`notes in.chords |> transpose(12)`) or an output of an instance inside it. A value that the song gives to a parameter
  names blocks of the song; the default of the parameter names blocks of the module. A song reads an output of an instance in a formula too: `notes intro.tune |> transpose(12)`.
  In a module file of `ample 1` to `ample 3` a formula looks for the block in the song, as it always did, and `AMP2300` says which one it reads. Write `ample 4` in the module file to
  give it its own blocks; that changes other things in how the file is read too, so check the rest of the module then. Only the parameters of a block are filled in, in a song and in a
  module: an option inside a section (`filter 1 { cutoff ... }`) follows no control (`AMP2295`), so a name there stays as written.
- **Helpers and constants.** A module file may declare its own `helper`, `let`, `type` and `error`. From `ample 4` in the module file its formulas use those, also when the song has one with
  the same name: each instance gets a copy of the ones it uses, named after the instance (`intro_lift`). A module does not use a helper, a constant or a block that only the song has:
  that is `AMP2302`, which says what to write. An older module file uses those of the song, and `AMP2300` says so. A `type` or an `error` with the same text is one and the same for the song and
  all its modules. When the text differs, the one of the module gets another name (`TooHigh_2`) and the warning `AMP2301`: code that compares `e.type` with a text sees that name.
- **Versions.** `@1.0` asks for the same major version and a minor version that is not older; no `@` takes any. The versions and hashes that were used are pinned in `ample.lock` (a `modules` section); a changed module is AMP5328 until `ample lock update`.
- **Not in a module:** placement (`at ... for ...`) works as written but cannot be moved by the use, and a module cannot read a block of the song except through its inputs.
- **Diagnostics** (runtime): AMP5320 to AMP5328 are reported at the `use` line. The editor (parser) does not load modules; it accepts the shape of `use` and references to an instance.
