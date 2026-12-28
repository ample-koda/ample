# 11 Versioning and compatibility

## Spec version
`../../spec/version.json` holds `specVersion` (`major.minor`) and `status` (`provisional` or `settled`). A song states the language version it was written for on its `composition` line (`ample 4`, the current one); it is required (a song without it has the error `AMP1118`), and `ample migrate` moves an older song to the current version.

- **The first number is the current `ample N`**: `4.0` belongs to `ample 4`. A new `ample N` comes with a migration note in [CHANGELOG.md](CHANGELOG.md), and `tools/validate-spec.mjs` checks that the two agree.
- **The second number** goes up for additions that keep every song as it is (a new template, a new optional parameter, a new diagnostic code). It starts at 0 again with a new `ample N`.
- **Wording** fixes do not change the version.
- Before `4.0` the two were counted apart: spec `1.1` was used up to and including `ample 3`.

## What the `ample N` line is for
Every song (in its composition line), every component file and every module file (on a line of its own) states it; without it the file has the error `AMP1118`.
`ample N` pins how a song sounds. It goes up only when something that already exists starts to sound different: a changed default, a changed formula, a changed unit.
A song keeps its `ample N` and keeps its sound; `ample migrate` and a warning on upgrade say which sounds may change.

- **New blocks and new options** (a new template, a new optional parameter) do not change existing songs, so they do not need a new `ample N`: they work in a song of any `ample N`, without a warning.
- **A new block under an older `ample N`** follows that version's defaults.
  Where it cannot sound as intended under that version (it depends on a default that changed later), it works and gives a warning that names the version it is meant for; under strict mode this is an error.
- **`tracker` and `opl` always read as `ample 4`**, also in an older song: they came with it, so there is no older reading. The same holds for a `synth` or `sampler` that writes `new-note`, `duplicate`, `duplicate-action`,
  `fade-out`, `tuning`, `tuning-root` or a `sustain-loop` section. The other blocks of the song keep the version of the song, and so does the size of its takes (16 bit in `ample 1` and `2`).
- **The text of a module has its own version**, `tracker 1`. A song of any `ample N` reads it the same. See [Tracker text](21-tracker-text.md).
- **Never silence:** a block that AMPLE knows is never muted because of the `ample N` line.

Every version step declares its sound changes: one entry per rule in `SoundChanges.All` (src/Ample.Audio/Engine/SoundChanges.cs), with what sounds different and why.
A rule that changes nothing gets an entry that says so. From ample 4 on, the Studio shows these entries when a song is migrated: the blocks that will or may sound different, each with its reason, and an A/B of the first 8 bars (at most 32; old, then new).
Each block keeps its old sound (the migration writes the old word) unless New sound is chosen for it; `ample migrate --new-sound` takes the new sound for every block.
Full analysis renders the whole song old and new, lights up the bars that differ and lists the peak and RMS of the difference for the whole song and for each block's own take.
It compares the chosen blocks, or every listed block when none is chosen.
A difference is "rounding only" up to -84 dBFS peak (about two 16-bit steps), "quiet" up to -60 dBFS and "may be audible" above.
Migrate with a block on the new sound that the full analysis did not cover asks first.
`SoundChangesTests` fails when a version constant (`...From = N`), a legacy word (`ample-legacy-v...`) or a version step has no entry.

## Opening a song in an older AMPLE
An older AMPLE program does not know blocks or options that were added later, whatever the `ample N` line says.
It cannot tell such a name from a typing error, so the error says both and names the running version:

`Unknown block 'mda-piano': not in AMPLE 0.1.38. It may need a newer AMPLE.`

- The same wording is used for an unknown option of a known block.
- A close match adds `Did you mean 'piano'?`.
- AMPLE records the program version that saved a song (outside the song text, not part of `ample N`). When it is known and newer than the running program, the error names it: `This song was saved with AMPLE 0.1.42.`

## Stability of the data
- Diagnostic and lint codes are never reused or renumbered; retired codes stay listed.
- Template ids are never reused; a template is `provisional`, `stable`, `deprecated` or `retired`, with `since` and optionally `deprecated` (the version and the replacement).
- The canonical plan form and the stable random generator are frozen once released and carry their own version (`rngVersion`); see [06](06-seeds-and-determinism.md).

## Compatibility promise (at 1.0)
A song that is valid at 1.x stays valid at every later 1.y and builds to the same take references; deprecated features keep working with a warning for at least one minor version.

## File format versions
`.amplet`, `.amplelrc`, `.ample` exports and `plugin.json` each carry a format version; opening an older format runs a migration with a backup copy first (project-management).

## Experimental features (a switch for developers)
Today no feature is experimental: the owner decided on 2026-12-10, until further notice, to ship every implemented feature, so **sections inside a block** (the last one) are read by every build without a switch. The gate stays for a later feature that is implemented but not shipped; a shipped build refuses such a feature with AMP6020, and a developer can switch it on:

- the environment variable `AMPLE_EXPERIMENTAL`, a comma list of feature names or `all`; it counts for every parse of that process (the CLI, the server, the Studio);
- the project setting `"experimental": [<names>]` in the `settings` of `project.json`; it counts for the songs of that project, and is added to the environment variable.

Only features that are implemented and not shipped can be switched on. The name of a shipped feature (such as `sections`, which older projects still list) is accepted and changes nothing; any other name gives the warning AMP6022. A song that uses an experimental feature always shows the info AMP6021, so it is never silently different on a machine that has not switched it on. With neither setting a build behaves exactly as before.

The project setting reaches every editor of the same project: the command line, the Studio, the web editor and the language server read it from `project.json`. A server that others can reach (`--login`, `--lite-only`, `--allow-lan` or `--allow-all`, which includes the hosted ample, Lite, Remix and dev servers) **ignores the setting** unless it was started with `--allow-experimental`; a server only this computer reaches always honours it. The environment variable is the operator's own choice for the whole process, so it is not limited this way.
