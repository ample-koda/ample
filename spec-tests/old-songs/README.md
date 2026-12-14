# Old songs (#2518)

Songs of the language versions a released AMPLE reads, rendered by that release. `manifest.tsv` keeps the SHA-256 of each song's PCM (the data chunk of the WAV) and where it came from: release tag, asset, the asset's SHA-256 from the release manifest, platform and command.

`node tools/old-songs.mjs --check` (run by `tools/check-all.sh`) renders every song with the current CLI and fails when one sounds different than its release did. When that happens:

- the change is not meant for old songs: gate it behind a new `ample N`;
- the change is meant: download the release asset, check it against the release manifest, and run `node tools/old-songs.mjs --refresh <ample.exe> --release <tag> --asset <name> --asset-sha256 <sha>`. The check output and the diff of `manifest.tsv` name the songs that changed.

The songs are frozen copies of the client-preview demos (`docs/clientside-preview/demo/`), with the language version and meter in their name (`drums-a1-m78` is ample 1 in 7/8). Never edit one: a reading that needs another song gets a new file.

Made from `ample-v0.2.2` (win-x64). That release reads `ample 1` and `ample 2`, so there are no `ample 3` songs yet; add them from the first release that reads `ample 3`. Not checked: the Linux asset (the project claims the same PCM per platform class, `docs/determinism.md`); the manifest signature (only the asset hash was compared).
