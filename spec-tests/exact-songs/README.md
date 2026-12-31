# Exact songs (#2519)

Songs of the current language version whose blocks say `math exact`: one per block family of `spec-tests/old-songs` (`<family>-exact.amplet`). `math exact` promises one PCM on every platform (`docs/determinism.md`), so `manifest.tsv` has ONE row per song (the SHA-256 of the data chunk of its WAV) and no platform column.

- `node tools/exact-songs.mjs --check` (run by `tools/check-all.sh` and `check-all.ps1`) renders every song with the current CLI build (`tools/cli-build.mjs`) and fails on any difference, on any platform, on a desk as in CI. A song without a row, or a row without a song, fails too.
- `node tools/exact-songs.mjs --record` renders every song and writes the manifest. The hashes change only when the exact maths changes on purpose: record again and say why in the commit. A change that was not meant for exact songs is a bug, never a re-record.
- `EXACT_SONGS_REPORT=<file>` makes the check write one `song<TAB>sha256` line per song, so two machines can compare their lists.

Every song of a block family says `takes 16` in its composition line: from ample 3 the takes are float by default, and these songs keep the 16-bit PCM they were pinned with (the vector songs of `tools/gen-dsp-vectors.mjs` do the same). Their rows never change because of the float takes.

The `float-*` songs are the other kind: ample 3 without `takes 16`, so they build in float. `float-synth` (a synth alone), `float-effects` (synth, chorus, delay, reverb in a chain), `float-mixer` (two synths into a mixer and a compressor) and `float-master` (loudness normalize, reverb, the master with its tail). They hold no block family of the old songs. Their rows were recorded on linux-x64. The tool does not compare platforms. A test run on win-x64 (2026-12-16, done by hand, not by the tool) gave the same hashes for the float renders on Linux and Windows; other platforms have not been shown.

Each song of a block family is a frozen copy of an old song (the `-a2` one, else the `-a1` one): moved to ample 3 (the current version when the corpus was made) by `ample migrate`, which writes `math ample-legacy-v0.2.2` into every block that takes the math word, and then every math word set to `exact`. The first comment line names its source. Never edit a song: a new reading gets a new file. The corpus stays on ample 3 now that ample 4 is current: a released version never changes its sound, so the pinned rows still hold.

The five songs of the families that came with ample 4 (`bend`, `bend-tie`, `level-decimals`, `loop-count` and `sequencer-bend`, 2026-12-24) were
moved to ample 3 by hand, because `ample migrate` now goes to ample 4: `ample 3  takes 16` in the header and the math word in the same blocks.
`sequencer-bend` has only an `-a3` song as its source. With the legacy math word each gives the PCM of its old song (`sequencer-bend`: of the old song
with `takes 16`). Recorded on linux-x64; the Windows build under Wine gives the same five hashes. `import-audio-offset-exact`
(2026-12-25) is made the same way from the `-a3` song, recorded on win-x64; with `takes 16` it plays the file at 16 bits, where the offset was always right.

`helper-bars-exact` (2026-12-26) is made the same way from the `-a3` song, recorded on linux-x64.

The eleven of 2026-12-27 (`bow-loop`, `high-notes`, `key-input`, `last-notes`, `long-notes`, `long-time`, `note-steps`, `open-length`, `step-grid`,
`tone-level` and `width-control`) are the `-a3` songs, which say `takes 16` themselves, with `math exact` in the blocks that take the word. Recorded on linux-x64.

`free-phase-exact` (2026-12-27) is made the same way from `free-phase-a3`; its row is the PCM that `ample-v0.3.2` gave the old song on linux-x64.
`pulse-offset-exact` (2026-12-29) is made the same way from `pulse-offset-a3`, `voice-peaks-exact` (2026-12-30) from `voice-peaks-a3`, and
`tied-notes-exact` (2026-12-30) from `tied-notes-a3`.
`kit-names-exact` and `gm-ties-exact` (2026-12-31) are made the same way from their `-a3` songs; every drum block of `kit-names-a3` said `math exact`
already, so its row is the PCM of the old song. Recorded on linux-x64.
`gap-notes-exact` and `gap-notes-guitar-exact` (2026-12-31) come from their `-a3` songs, with `takes 16` added to the header.

The songs read the sound files of the old songs (`files/hits.wav`, `files/tone-48k.wav`): the tool copies `spec-tests/old-songs/files` next to every song, so this folder holds no copy. `gm-exact` reads `pack:musescore-general` and `drums-level-exact` the CC0 pack `pack:free/big-rusty-drums/kit`: the machine needs these packs installed (`ample packs install`).

## Which blocks are still bound to the platform under `math exact` (measured 2026-12-15)

Measured with a build whose every `Math.*` and `MathF.*` call (Sin, Cos, Tan, Exp, Log, Log2, Log10, Pow, Atan, Atan2, Tanh, Sinh, Cosh, Asin, Acos, Cbrt, SinCos) in Ample.Audio, Ample.Engine, Ample.Speech, Ample.Language, Ample.Core.Abstractions, Ample.Storage and Ample.Plugins returns its result times (1 + 1e-6): a song whose PCM moves has a platform call on its sample path. EngineMath and DeterministicMath were left alone (they use + - * / and `Math.Sqrt` only, all correctly rounded on every platform). The same build with the factor 1 gave the recorded PCM of every song, and the old songs `convolution-a2` and `denoise-a2` (legacy maths) moved, so the change reaches samples. Each call site of a song that moved was then moved alone.

- With #2707 and without #2702: 7 songs moved: granular, normalize, orbitkick, rewind, speech, talkbox and vocoder. #2702 (on main) moves granular, normalize, orbitkick, rewind, vocoder and the own calls of talkbox to the block's maths.
- With #2707 and #2702 (a trial merge of the two): 2 songs move, `speech-exact` and `talkbox-exact`, both only through `src/Ample.Speech/HumanicoKlattResonator.cs` (`Math.Exp` of the bandwidth, line 9, and `Math.Cos` of the frequency, line 11): the formant resonators of the Humanico voice, which speech and talkbox share, still take the platform's library. `tools/check-sample-math.mjs` does not scan Ample.Speech, so nothing holds them. Every other song kept its PCM, and the PCM of all 36 songs on linux-x64 was the same with and without #2702.
- With #2707, #2702 and the speech voices on the block's maths (#2519: the Klatt resonators and source, the retro voice, the frame planner, the sung pitches and the Flite markup take the `ISpeechMath` of the request, and `tools/check-sample-math.mjs` scans Ample.Speech): no exact song moves; every one gives its recorded PCM. The old songs `speech-a1`, `speech-a2`, `talkbox-a1` and `talkbox-a2` (legacy maths) still move, so the shift reaches the voices. The rows of `speech-exact` and `talkbox-exact` stayed: on linux-x64 the engine's maths and glibc give the same values here.
- Calls with the legacy maths that every song makes (the master's loudness readout `Loudness` K-filter and gate, `Audio` peak and RMS) moved no sample: they are readouts.

Not measured: code paths that no song here takes (other waves, filter models, modes and parameters of a block than the song uses), libraries outside `src` (NVorbis is not read by these songs), and platform differences that are not maths: none were looked for beyond the order of folder listings (sorted where samples are read).

Recorded on linux-x64 with #2707. Not yet compared on another platform: a run on win-x64 is the first proof that the rows hold there.
