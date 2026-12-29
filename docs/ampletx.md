# The .ampletx package

Status (2026-10-09): built. Export (Full and Derived), the read-only viewer, the comparison with this environment, the import (anyway, convert, new project) and the optional zip are in; format version 1.

An `.ampletx` is a **portable, single-file snapshot** of a saved song and everything it needs. It is a **text file**: binary files are Base64 lines, so the head, the manifest and the song can be read in any editor. Opening one is **read-only**; to work on it you import it, which makes an editable project and leaves the package untouched.

## Layout

```
#AMPLETX 1                  the format tag (a number to bump when the format changes)
#kind full                  full or derived
#manifest {...}             one JSON line (see below)
#entry {"path":..., "role":..., "encoding":"text|base64", "sha256":..., "size":..., "bodyBytes":...}
|a text line                text files: every line starts with |
QUJDRA==...                 binary files: Base64 lines of 76 characters
#end
...
#endpackage
```

Every entry names its SHA-256 and size; reading it back checks both. The same project gives the same bytes (entries are sorted by role and path; there are no timestamps except `created` in the manifest). `bodyBytes` lets a reader skip a body, so opening a package of hundreds of MB only reads the head.

## The manifest

`format` (`ampletx`, `amplet`, `spec`), `application` (version and the SHA-256 of the program that made it; nothing reads it back yet), `created`, `mode`, `project` (id, song, the SHA-256 of the saved song and of the whole state), `settings` (the song line, features, lint, plugin settings, the master seed and default engine of the project, render settings: sample rate, bit depth, resampler), `settingsFingerprint`, `dependencies` (every block with its template version, the renderer and toolprint of its take, plugins with version and fingerprint, models with their hash, every asset with hash and size), `master` (when included) and `warnings`. Interface preferences are not part of it.

## Full and Derived

**Full**: the song as it was saved, and every file its blocks read. By default only what the build really uses goes in (see below).

**Derived**: parts of the graph are rendered to audio and become new `import-audio` blocks (`derived/*.wav`); what is upstream of such a boundary is not in the package. Per audio path:

- **Automatic boundary**: the output of the first block after a source that really transforms the sound (an effect). A path that reaches a mixer without any transformation is rendered straight from the source and the export warns that it is untransformed.
- **Explicit boundary**: right click a block > *Bake to here for Derived export* (`# export bake <block>` in the song). It beats the automatic one and bakes as much as it covers.
- **Always include as-is**: right click a source > *Always include as-is in Derived exports* (`# export as-is <block>` or `<block>.<port>`): the source stays live and its files stay in. An as-is source and a boundary on the same path is a conflict that must be resolved.
- A baked sound that rings past the last bar gets `tail-bars` in its `import-audio` block, so it sounds on into the tail of the master and the song keeps its length.
- The export builds the Derived song and compares it with the master; a difference is a warning before anything is written.
- Paths are analysed per output; paths that share the exact same rendered result share one file. Disabled blocks and blocks that do not contribute to the final output are not exported by a Derived export (Full keeps them).

The export dialog shows all of this first: the files with hashes, the paths and boundaries, what is baked, what stays editable, whether the original source is embedded, the warnings.

**Comments are never removed.** A Derived song keeps every comment line of the original, including the comments above and inside blocks that are left out. A `# export …` marker or a `# view …` line that names a block that is no longer there stays as a plain comment (`# (Derived) export …`), so it cannot act on a block that is gone.

**Module instances.** A Derived export of a song with `use … as …` first writes every instance out as ordinary blocks (named like `intro/bass`) and cuts that text, so the package needs no module files and the baked parts can include blocks of a module. The export says so in its warnings. (Verified on a small song with one module: import and cold rebuild give the same SHA-256. A cut through a module with sample files was not tried.) A Full package keeps the `use` lines and the module files.

### FLAC for the audio inputs (optional, Derived only)

*Store the audio inputs as FLAC* makes the package smaller. FLAC is lossless in principle, but **there is no guarantee that the decoded audio equals the original file** (ffmpeg's encoder and decoder, the header of the WAV, the sample format). So the export does not just do it:

1. AMPLE sends every audio input through FLAC and back (ffmpeg, 16 or 24 bit integer PCM; other formats stay WAV).
2. It builds the final result twice in a temporary project: **before** (the original WAV inputs) and **after** (the inputs that came back), and tells you per input whether it came back byte for byte, only with a different header, or different.
3. You listen to both and press *I listened: use FLAC and write the package*; only then the package is written. The approval belongs to exactly that sound in that project: a changed song, module or sample needs a new listening test. It ends after 2 hours, or when the project closes.
4. The package stores the `.flac` with the SHA-256 of the original WAV and of its samples. At import the audio is decoded again, compared with the original SHA-256, and the import result lists any input that differs. Import needs ffmpeg for a package with FLAC (it checks before it writes anything; `AMPLE_FFMPEG` points to it).

## Only what the build needs

The export runs one traced build and records what is used: which presets of a SoundFont and which samples of a sample set were really played. The package then carries a smaller, valid **SoundFont** with just those presets (zones, modulators, loops, sample headers and stereo links copied as they are, indexes renumbered; the package notes the original file, its SHA-256, the SHA-256 of the subset and the presets) and the samples that were played with all variants of their note or voice name. Imported projects render bit for bit the same. The option *Include the whole sets* puts everything in.

Modules, components and imported songs go in with the files they read, also when they come from the library.

## Eligibility

Only a **saved** song can be exported: the export never saves for you. Unsaved changes in **any other song or module** of the project also stop the export (the message names them), because the package is made from saved files only. Every block that contributes to the final output must build; disconnected, disabled or unused blocks never block an export. A file that changes while the package is made stops the export (AMP5436), and a package that is there already is never replaced (AMP5435). The master preview (default on) is the render of exactly that saved state and is read straight from the package, without building.

## Blocks that play a plugin

A package never holds a VST or CLAP plugin. The export names each block that needs one, and a Full package holds the settings of the plugin (its state) and the last sound the
plugin made for that block. On a computer without the plugin that sound plays, as long as nothing changes that the plugin would hear: the block, its notes, the tempo, the place in
the song. After such a change the build asks for the plugin.

Without that sound the export says so. That is the case for a take made by an earlier AMPLE, and for a block with a curve or a bend that is worked out after the plugin: build the song
again, or put the plugin on the other computer. An earlier AMPLE that imports such a package keeps the sounds as files and does not use them. The VLC plugin plays them, and starts no plugin for it; without the sound it names the block and the plugin.

## Import

1. Every file is matched by **SHA-256**: identical at the same place (nothing written), identical elsewhere in the project or in an installed pack (relinked), or extracted to a free place (the place can be changed first; nothing is overwritten, a taken place moves the file to `imported/<package>/...`). The sounds of one sample set stay together in one folder.
   When the package has samples, the web Studio and Serendipity ask **where they go**: the same folders as in the package, or a folder of the project (proposed: `samples/<package>`). A sample the project already has is used where it is, also then. Samples nothing in the song names keep the place of the package, and so do those a tracker finds by its own name. A tracker file or an `.sfz` map finds its samples by their place next to it, so they are always written there, also when the project has the same sound elsewhere.
   Before anything is written the plan shows **every line that changes** in the song, its modules and its imported songs, as it is and as it will be.
2. The comparison with this environment lists differences (format, language version, block versions, renderers, plugins, sample rate, models) with their impact; nothing is normalised silently.
3. **Import anyway** uses this environment as it is and records the differences; it is there only when no file gets another place, because it changes nothing in the song. **Try to convert** applies only the listed deterministic changes (relinks, moving a reference to an extracted file). Only what names a file is changed: a setting, a `use`, an `import`; not a comment or a text. **Create new project from package** makes a new project with a new identity; if differences remain a best-effort confirmation lists them. **Do not import** writes nothing.
4. Every import writes a record to `.ample/imports/` (source package, its SHA-256, the differences, what was written, relinked and changed).
5. The plugin settings of the project stay as they are; those of the package are then not used, and the result says so.
6. An import goes in whole or not at all: the files are made apart first and get their places together, the song last. A fault or a stop takes everything back. When AMPLE itself stops halfway, the next start of the project asks whether to **finish the import** or to **take it back**; a file you changed since stays. An import is complete when its record is in `.ample/imports`; from then on it is not offered any more. The files, the list of moves and the record are put on the disk in that order, so a power cut leaves an import that is whole, not there, or offered, as far as the file system and the drive keep what they say they wrote.
7. A Derived package starts at its audio inputs; the blocks before them are not made up.

## Without a server

```
ample tx export song.amplet --out song.ampletx
ample tx export song.amplet --mode derived --out song.ampletx.zip
ample tx export song.amplet --file samples/kick.wav=./other/kick.wav --folder kit=./my-kit --packs ./packs
```

`ample tx export` makes the package in the command itself; no server or Studio has to run. It reads what `ample build` reads: `--root`, `--no-project`, `--file`, `--folder`, `--packs`, `--set`, `--settings` and `--cache` mean the same (command line files). A file laid over the project with `--file` or `--folder` goes into the package at the name the song gives it, so the package plays anywhere.

- `--mode full` (default) or `derived`; `--no-master` leaves the master out; `--whole-sets` takes whole sample sets.
- `--out` ends in `.ampletx` or `.ampletx.zip`; without it the package is `<song>-<mode>.ampletx` in the current folder. An existing file is never replaced.
- `--json` writes one object: the path, the SHA-256, the size, the files and the warnings.
- The project and the folders it reads are not written. As in `ample build`, takes and seeds chosen in a Studio do not count. FLAC for a Derived package needs the listening test of the web Studio.

A package can also be compressed: `name.ampletx.zip` holds the same file; opening and importing handle it transparently.

**Remix** opens a package too (dropped on the page or picked with Upload): it reads the package in the browser and makes a project of the song and its files. Sounds of a pack become files of that project; the master and the plugin settings are not taken along. The limits of a Remix project hold.

## Look into, check and import without a server

A package is only read; each of these commands gives exit code 0 when it went well and 1 when not, and `--json` gives one JSON object.

- `ample tx info <package>`: what is in it (the song, the files with their size, the master, the warnings of the export).
- `ample tx check <package>`: reads every file and compares it with its SHA-256; every damaged file is named. With `--project <folder>` it also shows what an
  import into that project would do. Nothing is written into the project.
- `ample tx import <package> --project <folder>`: *Import anyway*. When the song would have to change it is refused with the list of changes; `--convert` allows
  them. `--new-project <folder>` makes a new project (`--name` for its name). `--song` gives the place of the song, `--samples` the folder
  for the sounds of the package (as the Studios ask it), `--prefer-embedded` uses the files of the
  package also when an installed pack has them. `--dry-run` only shows the plan and every line that changes, with exit code 1 when the import would be refused.
- `ample tx pending`, `ample tx finish <id>` and `ample tx take-back <id>`: the imports that stopped halfway (`--project <folder>`, default the current one).

A project that is open for writing somewhere else is refused (AMP5204): close it there first. Differences with this environment do not stop an import, as in the
Studio: they are shown and kept in the record.

## API

`GET /api/tx/export/preview`, `POST /api/tx/export`, `POST /api/tx/flac/preview`, `GET /api/tx/flac/audio`, `POST /api/tx/flac/approve`, `POST /api/tx/mark`, `GET /api/tx/inspect`, `GET /api/tx/master`, `POST /api/tx/import/plan`, `POST /api/tx/import/apply`, `GET /api/tx/import/pending`, `POST /api/tx/import/resolve` (see `/api/openapi`).
