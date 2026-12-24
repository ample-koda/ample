# Analysis

Status: built; it includes a project-scoped review of audio transcriptions. Analysis lives outside the core, in `Ample.Plugins`, and never changes a take.

## What is there

| Analyser | Result | Method | Tolerance measured on synthetic fixtures |
| --- | --- | --- | --- |
| `tempo` | BPM, confidence, beat grid | onset strength (positive energy change) and autocorrelation, shortest strong lag, parabolic refinement | within 1 BPM for clean click tracks from 70 to 180 BPM |
| `key` | key (tonic and mode), confidence, chroma, three candidates | chroma from an FFT and the Krumhansl-Kessler profiles | right key for the C major, E major and A minor chord sequences of the tests; the relative key is the usual confusion |
| `loudness` | integrated, momentary max, short-term max, loudness range, true peak | EBU R128 (ITU-R BS.1770-4 K-weighting, gates at -70 LUFS and -10 LU; range after EBU Tech 3342) | 0.3 LU for a steady sine; a range of two levels 15 LU apart is found within 2 LU |
| `spectrum` | centroid, 85 % roll-off, flatness, shares of four bands, a curve of 64 bands (dB below the strongest) | averaged Hann-windowed FFT frames | a sine puts its centroid near its pitch; white noise has flatness above 0.5 |
| `pitch` | pitch contour every 10 ms with a confidence | **YIN** (difference function, cumulative mean normalisation, absolute threshold 0.15, parabolic interpolation) | within 10 cents for tones from 110 to 880 Hz, also with 20 cents of vibrato |
| `melody` | melody plan: notes (pitch, start and length in beats on a quarter-beat grid, bar) | segmentation of the pitch contour; the tempo comes from the option `{"tempo":BPM}`, else from the tempo analyser, else 120 | a synthesised five-note melody with a rest comes back as the same pitches on the same beats |

These tolerances are measured on **synthetic signals** only. Nothing is claimed for real recordings until they are measured on real songs. **pYIN** (a probabilistic layer over YIN that copes better with real voices) needs a library or a Python plugin; the choice for now is plain YIN, recorded here so that it can be replaced behind the same schema.

## Results, schemas and caching

- Every result must fit `spec/schema/analysis-<kind>.schema.json` (the same small schema subset as the other spec schemas); a result that does not is refused (AMP5343).
- `ample analyze <take> --with <analyser> [--options json]` stores the result in `.ample/analysis/<key>.json` and links it to the take in `.ample/analysis/index.json`. The key is a hash of the audio content, the analyser id, its version and the sorted options, so the same audio is analysed once, a new analyser version recomputes, and two takes with the same audio share a result. `ample analyze --list` lists the analysers.
- The results are **not** stored as take data: the take bank counts data that no take owns as orphans and would quarantine them. A take, its plan and its data are never touched.
- What is read back is not trusted, because `.ample` travels with a project: a name in the index must be a cache key, a stored result must fit its schema (else it is
  worked out again), and a folder that is a link out of the project is refused (AMP5203).
- Analysers are pure: the same samples and options always give the same text (tested).

## In the web studio

**Analyse** (in the Arrangement, the help menu and the More menu of a phone) analyses the master of the last whole build, or the take of one built block, and shows a table
(key, tempo, loudness) and the spectrum. When the song changed since that build, the result says so. The song is never changed.

| Route | What it does |
| --- | --- |
| `GET /api/analysis/analysers` | the analysers, the installed analysis plugins (what each asks for, whether it is approved here) and the limits |
| `POST /api/analysis/master` | starts a job: `{ "path", "take"?, "analysers"?, "tempo"?, "plugin"? }` |
| `GET /api/analysis/master?job=` | state, progress and results; without `job` the newest one |
| `POST /api/analysis/cancel` | stops a job: `{ "job" }`; what was finished stays |
| `POST /api/analysis/approvals` | approves a plugin for this project: `{ "plugin", "hash" }`, the hash as it was shown |

- **Limits:** one job per project at a time (AMP5345), at most 10 minutes and 256 MB of audio (AMP5346), at most 5 minutes of work (AMP5347).
  They also hold for a result that is already kept, for example one the command line made. The command line itself has no limits.
- **Stopping:** a job that is stopped keeps nothing of the analyser it was busy with; what was finished before stays.
- **Input:** `path` is a song of the project (no `..`, no link out, nothing in `.ample`), and audio is only a take of the project, named by its whole id.
  A chosen `take` may be of any song of the project: takes are shared between songs, so the project is the boundary, not the song. `stale` is only said of the master of `path`.
- **Plugins:** only plugins installed on the computer that runs AMPLE, never one from a project. A plugin runs after a person allowed it for this project. The approval holds
  for exactly the files and the needs that were shown, so a changed file asks again (AMP5348). A plugin that needs the network is refused (AMP5340).
- **Errors** never name a folder of the server.

## The melody plan and re-sing

The melody analyser writes `{"schema":"ample-melody/1","tempo":T,"notes":[{"pitch":60,"start":0,"length":1,"bar":1,...}]}`. Stored as data with the role `melody` of a take and pinned with `freeze plan`, it reaches the plugin as the input `melody` (see [Controllability](controllability.md)); the engine records its data id in the plan. A test builds a plan from a synthesised melody and feeds it through `freeze plan` into the echo test plugin. What a real model does with it (a re-sing that keeps the notes) depends on the plugin and is not claimed.

## Analysis plugins (the contract)

A plugin of kind `analysis` lists the analyses it offers in `analyses` (its `blocks` may be empty) and answers the request `analyze` with `{ "jobDir", "analysis", "input": "in/audio.wav", "options" }` by `{ "result": { ... } }`. The host copies the take's audio into the job folder, checks the result against the schema and returns it (AMP5343, AMP5344). For file-producing analyses such as source separation, the response may also include `outputs: [{ "role": "vocals", "path": "out/vocals.wav" }]`; paths are relative to the private job folder and are rejected when missing, duplicated, outside the folder or oversized (AMP5272, AMP5274). `plugins/analysis-fake` exercises this contract with generated bytes. A real separation/transcription plugin is not bundled.

**Permission:** a plugin whose manifest needs the GPU or the network is never started unless the user says yes to the question the host asks (`--allow-gpu`, `--allow-network` on the command line; AMP5340 otherwise). The built-in analysers use neither.

## Not built

- The optional `analysis-local-transcription` plugin uses preinstalled Audio Separator and Basic Pitch packages, plus a user-selected, preinstalled separator model. Model weights and Python packages are not bundled or downloaded; network access is blocked. The compute-device choice defaults to GPU, with a CPU option, and GPU jobs require explicit permission. Configure its Python executable, complete local model folder and model filename in the transcription wizard's JSON options. See [plugins](plugins.md#local-audio-transcription). Real-model accuracy and runtime have not been measured here.
- The UI uploads at most 10 minutes/128 MiB, shows progress, synchronized stem playback, a 16-bit WAV waveform and up to 8 MiB of returned vocal pitch/model-activity metadata, and keeps results under `.ample/transcriptions/`.
- The review UI groups vocal pitch frames above a model-activity threshold into editable note estimates and can download them or import them as a MIDI source block. The local Basic Pitch adapter's displayed 0–1 value is the clamped note amplitude, not calibrated confidence or a probability. When the selected separator returns multiple accompaniment stems, the adapter estimates one MIDI artifact per stem and suggests an editable GM program from the stem label; it also emits a combined multitrack MIDI artifact for one-step import. A model that returns only a complete instrumental stem produces one backing estimate. Stem labels come from model filenames and are not instrument recognition. Drum stems are skipped by default because Basic Pitch does not map drum hits; the explicit `drumMode: "pitched"` option requests a rough pitched estimate, not a percussion map. Non-vocal MIDI artifacts can be downloaded or imported as MIDI source blocks. Raw vocal MIDI artifacts are download-only; vocal notes must be reviewed and accepted in the pitch lane before AMPLE imports them. Creating final instrument-block tracks from these estimates remains a user-reviewed conversion step.
- The quality rule Q007 (tempo and key fit between blocks) still reports "not run": wiring the analysers into the quality rules is the next step.
- No model weights are bundled, and pYIN is not implemented. The local model adapter reports estimates, not recovered ground truth.
