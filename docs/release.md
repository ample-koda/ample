# Release

Status (2026-12-28): this page is the release process as it is now. The 0.1.0 measurements it once held were taken on 2026-10-03 and are gone; the performance budgets live in `docs/perf-budgets.json`. The program is at version 0.4.0, which is not released yet (`Directory.Build.props`); the releases so far are tagged `ample-v<version>` in the public repository.

## Release criteria

| Version | Needs | State |
| --- | --- | --- |
| **0.x** | the milestones M1 to M3 done | done; releases 0.1.32 up to 0.3.2 are out and AMPLE is beta (see below) |
| **v1.0** | M4 and M5 done, parity complete, no open critical risk, security checklist signed off, Linux suite seen green, release artefacts verified | **not yet**: see "Open items" |

The spec version is in `spec/version.json` (status `provisional`); it is settled only with v1.0.

## What the checks and the build cover

| Item | Where it is checked |
| --- | --- |
| Build, format, node and spec checks | `tools/check-all.ps1` and `tools/check-all.sh` (`--full` adds the slow suites; `--skip-tests` leaves the test projects to CI) |
| Parity with the clickable sketch | `node tools/parity-report.mjs --check`, part of `check-all` where `docs/sketch/` is present (the sketch is not in the public repository). From `<Version>` 1.0 on, previews included, it fails while a sketch feature is not done; before that the list of open features may only shrink. `--require-complete` asks for the strict check at any version. On 2026-12-23: 30 of 40 done with a browser test, so 1.0 would be refused |
| Unit and server tests on Linux | the CI workflow "Build and test" runs on Ubuntu for every pull request and push to main; the release workflow runs a Linux test of the installed packages |
| Performance gate | `Category=Performance` against `docs/perf-budgets.json`; the budgets are about ten times a measured baseline, so a slow runner passes and a real regression fails. Raise a budget only with a line saying why |
| Chaos | `Category=Chaos`: a crash injected at every mutating step of five kinds of command leaves the old or the new file, a verifying black box and nothing unresolvable; clocks that jump; thousands of files through backup, verify and restore. Both run in the nightly workflow |
| Packaging | `tools/package.ps1`: self-contained zips for win-x64 and linux-x64 (with `web/`, `spec/`, `docs/`, `plugins/` and `content/` next to the program), the dotnet tool, the VS Code `.vsix`, `SHA256SUMS.txt`, optional signatures (`-Sign`, see [Security](security.md)) |
| Package smoke test | `tools/smoke-package.ps1` unpacks the zip of this operating system into a clean folder and checks `--version`, `new`, `check`, `build`, `plugins list` and that `serve` answers with the web UI and the help |
| Bill of materials | `node tools/gen-sbom.mjs --check`: `sbom.cdx.json` (CycloneDX) equals the lock files, the package versions and the notices; a part that THIRD-PARTY-NOTICES.md does not name fails. `tools/package.ps1` puts it in every zip, with the packages behind the packages |

The performance tests run alone (an xUnit collection that is not run in parallel): when other test classes use the same disk, the numbers are many times worse. Not measured: the LSP under load, the web UI with a very large graph, a 10 GB take bank.

## Open items (why this is not v1.0)

1. **The security checklist is not signed off** ([Security review](security-review.md)); parts of it were last checked on 2026-10-03.
2. **Golden audio hashes on Linux:** the Windows hashes are tested and the integer DSP is designed to be platform independent; the Linux jobs run the same tests. Look at the Linux result of the release commit before 1.0.
3. **The VS Code extension** is smoke-tested, but the `.vsix` is not published by a marketplace publisher.
4. **No clean-VM installer test by hand:** the release workflow installs the MSI and the Debian packages on a runner and removes them again; a test on a fresh machine with a person at it is not done.
5. Not measured: the LSP under load, a huge graph in the browser, a 10 GB take bank, a long soak run (the nightly workflow runs the chaos and performance tests).
6. Parity complete and no open critical risk are criteria too; this page does not claim them.

## How to make a release

The release workflow is `.github/workflows/release.yml` of the public repository. It is started by hand (`workflow_dispatch`); nothing publishes itself.

1. `pwsh tools/check-all.ps1 -Full` (or `bash tools/check-all.sh --full`) is green on both systems. Full mode fails rather than silently omitting the VS Code grammar or browser-parity suites.
2. Raise `<Version>` in `Directory.Build.props` and the version in `editors/vscode/package.json`; run `node tools/gen-sbom.mjs` (the bill of materials names the version); write the notes in [CHANGELOG](../CHANGELOG.md) (the `Unreleased` lines get the version and the date).
3. Re-run the audits of [Security review](security-review.md).
4. Start the release workflow on the commit to release. It checks the sources, reads the result of "Build and test" for that commit (a red or missing result needs a written re-test note), builds the zips, the dotnet tool and the `.vsix` on Windows, runs `tools/smoke-package.ps1`, builds and tests the MSI, builds the Debian packages and tests them on Linux, writes the manifest, and makes a **draft** release tagged `ample-v<version>`. The files in the draft are unsigned.
5. Sign them on the machine that has the signing key (`tools/sign-release.ps1`, or `pwsh tools/package.ps1 -Sign`; `ample keys generate` once; the passphrase comes from a file or `AMPLE_VAULT_PASSPHRASE`, never an argument), upload the signatures and check with `ample verify --file <artefact> --release`.
6. The owner reads the draft, then publishes it.

### The sample pack zips (only when a pack is added or changed)

AMPLE Tune-up and `ample packs install` download the sample packs as zips that are **not** part of a release of the program. Steps: `node tools/fetch-audio-packs.mjs` (with `AMPLE_PACK_OUT` set to an empty working folder), then `node tools/build-sample-pack-zips.mjs <that folder> <zip folder>`, which writes one zip per pack and `packs-index.json` (SHA-256 and size of each zip) into `audio-packs/packs-index.json`, which the program embeds. Upload the zips to the release `audio-packs-1` of the public repository (`gh release create audio-packs-1 <zips> --repo ample-koda/ample`; a new set of zips gets a new tag and `SamplePacks.BaseUrl` follows) and copy them to a folder of the same name on the mirror (get.ample-koda.dev/mirror/audio-packs-2/ for `audio-packs-2`; `SamplePacks.MirrorUrl` follows too). Never replace the zips of an older set: the programs released with it pin their hashes. Since 0.2.0 the set is `audio-packs-2` (the VSCO 2 CE solo violin), and the release workflow builds `ample-sample-packs` from it with `--version 2.1` (2.0 was rebuilt with other bytes for every release; since 2.1 the same zips give the same package, #2472). Raise that version, and the one of `ample-soundfont` in `tools/build-deb.sh`, whenever their content changes: `tools/apt-server-update.sh` refuses a pool file whose name is there with other bytes. The catalog in the program must be committed first: a zip whose hash is not in it never installs.

Before a release run `node tools/check-pack-mirror.mjs` (needs the network): every pack of the index except the licensed tier must be on `get.ample-koda.dev/mirror/audio-packs-2/` with the size of the index, or `ample packs install --mirror` answers 404 (#2778, #2791).

The same zips also make the Debian package `ample-sample-packs` (`sh tools/build-sample-packs-deb.sh --zips <zips and packs-index.json> --out <folder>`, about 266 MB; it installs the packs in `/usr/share/ample/packs/<tier>/<id>`). Sign it with `tools/sign-release.ps1`, attach it (with its `.sig`) to every program release so that the apt update (`gh release download ... --pattern "*.deb"`) takes it along, and build the apt index with all the `.deb` files.

## Versions, channels and beta status (installer plan, INS00)

This section holds the rules a release follows.

### Version numbers

- **Program:** SemVer. `0.x` until the owner calls a release stable; that release is `1.0.0`. A pre-release suffix (`1.3.0-rc.1`) marks the `unstable` channel.
- **Language:** the `ample N` of a song and the spec version are separate numbers (see `docs/language/11-versioning-and-compat.md`). The release notes say which languages a program reads.
- **Renderer:** changing the SoundFont, a codec or the random generator is a minor or major change on purpose, and is named in the release notes.
- **Packs and data:** pinned by SHA-256; a release lists them in its manifest. No unpinned downloads.
- **Tags:** `ample-v<version>` in the public repository. A stable release is the unstable one that stayed good, re-tagged and rebuilt, never renamed.

### Channels

`stable` (everyone, by default) and `unstable` (opt-in). While everything is beta, `stable` means "published by the owner", not "finished".

### Beta status (the whole program, until the owner ends it)

AMPLE is beta: it works, and anything may still change, including the file formats, the sign-in (today one user and one password) and the server set-up. The install scripts print this sentence, and the notes of every release say it in the same words. The owner ends beta by announcing a release as no longer beta; the text is then removed everywhere in one change. Compatibility promise: we try to stay backwards compatible and say clearly when something will break; no guarantees and no fixed support window. Installers never switch on anything that opens AMPLE to a network or keeps it running without a plain "yes".

### Releases and keys

The product owner manages the releases and the relevant keys. A release is only ever published by the product owner.

The release files are signed with a release key. Its public part is built into AMPLE and published in `keys/`, so a downloaded release can be checked with
`ample verify --file <file> --release`, which accepts only those built-in keys and ignores any key written in the signature file.
