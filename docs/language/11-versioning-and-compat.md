# 11 Versioning and compatibility

## Spec version
`../../spec/version.json` holds `specVersion` (`major.minor`) and `status` (`provisional` or `settled`). A song may state the language version it was written for on its `composition` line (`ample 1`); it is optional, and `ample migrate` moves an older song to the current version.

- **Patch-level** wording fixes do not change the version.
- **Minor** versions add things in a backward-compatible way (a new template, a new optional parameter, a new diagnostic code).
- **Major** versions break compatibility and come with a migration note in [CHANGELOG.md](CHANGELOG.md).
- **Before 1.0** a minor version may break; every break has a migration note and the tool offers `ample migrate` once real songs exist.

## Stability of the data
- Diagnostic and lint codes are never reused or renumbered; retired codes stay listed.
- Template ids are never reused; a template is `provisional`, `stable`, `deprecated` or `retired`, with `since` and optionally `deprecated` (the version and the replacement).
- The canonical plan form and the stable random generator are frozen once released and carry their own version (`rngVersion`); see [06](06-seeds-and-determinism.md).

## Compatibility promise (at 1.0)
A song that is valid at 1.x stays valid at every later 1.y and builds to the same take references; deprecated features keep working with a warning for at least one minor version.

## File format versions
`.amplet`, `.amplelrc`, `.ample` exports and `plugin.json` each carry a format version; opening an older format runs a migration with a backup copy first (project-management).

## Experimental features (a switch for developers)
A few features are implemented but not shipped: today only **sections inside a block**, which a shipped build refuses with AMP6020 until the whole track is done. A developer can switch them on:

- the environment variable `AMPLE_EXPERIMENTAL`, a comma list (`sections`) or `all`; it counts for every parse of that process (the CLI, the server, the Studio);
- the project setting `"experimental": ["sections"]` in the `settings` of `project.json`; it counts for the songs of that project, and is added to the environment variable.

Only features that are implemented and not shipped can be switched on; a name that is not one gives the warning AMP6022 (with the names that exist). A song that uses an experimental feature always shows the info AMP6021, so it is never silently different on a machine that has not switched it on. With neither setting a build behaves exactly as before.

The project setting reaches every editor of the same project: the command line, the Studio, the web editor and the language server read it from `project.json`. A server that others can reach (`--login`, `--lite-only`, `--allow-lan` or `--allow-all`, which includes the hosted ample, Lite, Remix and dev servers) **ignores the setting** unless it was started with `--allow-experimental`; a server only this computer reaches always honours it. The environment variable is the operator's own choice for the whole process, so it is not limited this way.
