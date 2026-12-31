# AMPLE (Assisted Music Programming Language Experience)

**Status (2026-12-18): this is AMPLE's design and knowledge base, not a statement that every described idea is implemented. Each feature page carries its own built/planned status.** The rationale below is historical. Mock examples and proposed CLI sessions are labelled on their pages.

**Origin:** two favourite songs, "Always" and "Serendipity", could not be reproduced because their seeds were never stored; AMPLE is built so that this cannot happen again (the "Always rule" in Decisions).

The original goal was a clean, standalone tool (C#) for writing songs as text: instrument tracks (textual MIDI) and AI voices/samples on one timeline, reproducible by default, with a web UI (plain HTML/JS/CSS on a local server, also on Windows). It does not depend on the prompt bridge or prompt-music; those (and the ACE-Step findings in Prompt bridge) are only background knowledge.

**Building it:** the **language specification** is in [`language/`](language/README.md) (normative, kept maintained); the generated `help.html` is built by `ample docs build`.

## Pages
| Page | What it covers |
| --- | --- |
| Decisions | What was decided so far, grouped by topic, and what the design is based on. Start here. |
| Mono and stereo | The `channels` parameter (auto, mono, stereo), the song default on the master block and the stereo meter. |
| [Piano roll](piano-roll.md) | Piano-roll tools, gestures, note properties, MIDI expression, accessibility and remaining engine gaps (PR01-PR22). |
| [Project layout (as built)](project-layout.md) | What a project folder contains and how it is protected: `.ample/`, format versions and upgrades, the one-writer lock, atomic writes, safe paths, and the `new`/`open`/`doctor` commands. |
| [Takebank and plans (as built)](takebank.md) | Immutable takes and the plans they were made from: the Always rule enforced in the API, the database and the files, canonical plan ids, content-addressed data, attempts, verification, orphans. |
| [Storage: overview, protection and clean-up](storage.md) | What the takebank uses, which takes are never removed, the clean-up with dry run, impact and progress, the soft limit and the per-project options. |
| [Finals](finals.md) | Several deliverables of one song (full, edit, teaser), each rendered on purpose with an estimate first and exported with its own cut and fades. |
| Game score | Layers and music states of a song as loopable stems plus a manifest, so a game can mix adaptive music live. |
| Game score: live audio server | Design note: what AMPLE would need to produce the game's music live instead of as stems, and what stays stable on the game side. |
| [Score import](score-import.md) | Turning a MIDI or MusicXML score into a sequence (parts, patterns, playlist, tempo) with ample_import_score. |
| [Access outside the project](ai-access.md) | How the assistant asks to write outside the project (what, why, how long), the pass-through commands, the emergency stop and the project log. |
| [The language server (as built)](lsp.md) | `ample lsp` and the `/lsp` WebSocket: capabilities, transports, measured budgets, decisions and what is not done; the VS Code extension and the generated grammar. |
| [The .ampletx package](ampletx.md) | Portable single-file snapshots of a song (Full, Derived), the manifest, only what the build needs, the read-only viewer and the import. |
| [The AI assistant (Codex)](ai-assistant.md) | Codex proposes, AMPLE validates, you decide: server policy, project identity and mode, the proposal workspace, MCP context and skill. |
| [System-user settings](system-user-settings.md) | Defaults for all your projects and choices per project that stay on your computer: the file, which value counts, and how to add one. |
| AI browser tool | Visible Playwright browsing with task/project approval, screenshots, pointer hover, page media mute, aggregate diagnostics and optional page JavaScript. |
| Saving mode | How a coding agent works when asked to conserve usage: concise narration, safe batching of reads and edits, guarded edit scripts, focused verification. |
| [Workflows](workflow.md) | How to choose AMPLE or Nectar, and what the choice changes. |
| [The web UI (as built)](web-ui.md) | What the web app does today (layout, palette, canvas, ports and links, groups, properties, undo, build), what is not yet there, honest differences from the sketch, how to run the browser tests. |
| Client-side preview analysis | Block-by-block feasibility and requirements for browser-local previews, including server dependencies and explicit exclusions. |
| [Extending the Studio UI](studio-ui-integration.md) | AMPLE-only guide for new plugins and views, Studio components/tokens, preview honesty, and a quick migration check for concurrent work. |
| MIDI support | Bounded SMF handling, note rendering, generated modules and nested module navigation. |
| AMPLE Lite | The small code-first playground at `/lite/`: files, editor, demos, build and play, browser-local storage, Reset Lite, the safety boundary and the licences of its sounds. |
| [Local server and API](api.md) | `ample serve`, the safety rules (loopback, host, origin, token), document concurrency, two-step dangerous acts, events. |
| [Themes of the Studio](studio-themes.md) | Desktop Studio: the three themes, how to choose one, and the colours of the groups in AMPLE Metal |
| [Copy and paste blocks](copy-paste.md) | Desktop Studio: what goes along with copied blocks in the same song, another song and another project, and the window Paste special. |
| [Edits of the song text](song-edits.md) | The one place that decides what an editor writes in a song: the edit functions, the routes the web Studio uses and the shared cases. |
| [Recording your voice](recording.md) | The microphone recorder: record locally, listen, trim, set the latency, then upload one take as an import-audio block. |
| [Instance registry](instance-registry.md) | Per-user server records, stale detection, protected launch URLs, ping and graceful shutdown. |
| [Opening projects](launcher.md) | `ample open`, recent projects, detached server logs and the Windows launcher. |
| [Plugins (as built)](plugins.md) | The plugin manifest, the JSON-RPC protocol version 1 and what the host guarantees: clean environment, job folder, timeouts, crash containment, one GPU job at a time. |
| Faer bridge (in progress) | Optional per-project routing for ACE song and voice generation, voice cloning and stem separation to the authenticated Trooper.ai service; GPU acceptance checks remain. |
| Faer deployment notes | Verified Trooper.ai setup findings, measured install steps, deployment choices and open validation checks. |
| FaerSpark | The local ACE-Step server on demand: leases, start and stop, the "Faer, else local" route, and the model checks AMP5381, AMP5382 and AMP2014. |
| Play lights | The Blocks view lights up while the song plays: which blocks are audible, where the signal flows, the motion per kind of block, when the lights are allowed. |
| Templates | The Templates tab: the built-in beats with a wizard (preview, kit, chords and bass), suggestions without a model, and your own templates saved per project. |
| Koda, the small helper | The eighth note of the logo as a helper: ask about a block, code or a field (Ctrl+K), answers from the template docs, drafts shown dashed on the board, hide / peek / mute, the two lanes beside the assistant. |
| ACE-Step model catalog for Codex | Live Trooper model inventory shape, ACE model roles, recommendations, quantization trade-offs and exact-file selection rules for Codex. |
| [ACE-Step plugin](acestep-plugin.md) | The plugin for an acestep.cpp server: the assumed server API (unverified), the rules it follows, the stand-in server and the manual test for the real server. |
| [Regeneration safety](regeneration.md) | The warning that AI regeneration is only guaranteed locally, and the safe regen flow: old take set aside, result verified, default "restore previous", crash-safe pending decision. |
| [Determinism](determinism.md) | The four determinism levels, lock/freeze/pin/refresh, retries and checks, how reproducibility is verified. |
| Render recipes and reproduction checks | The generation-input audit, saved recipes/provenance, CFG baselines and comparison of old takes with current software. |
| [Modules](modules.md) | Opt-in modules and plugins, the plugin contract, models, versions. |
| [Bake](bake.md) | Turning dynamic results into data blocks; recipe-exact versus data-exact. |
| Tech | C# core, local server and web UI, stable PRNG, toolprints, project folder, build order. |
| [Variants](variants.md) | Making many takes of a block, scoring them 0-100, picking and locking one, keeping a shortlist for later. |
| [AMPLE Redux journal](journal.md) | The append-only recovery journal, durable AR references, recovery model and retention; the user-facing name is AMPLE Redux. |
| [Controllability](controllability.md) | What the producer can pin, tweak and expect from an AI block: the freeze ladder (seeds, melody plan, take) and the "if I change X" table, with measured versus expected marked. |
| [Library manager](library-manager.md) | Everything a song uses (catalogs, packs, voices, plugins, templates, data), where it is used, replace with impact analysis, folders, global catalogs as linked folders. |
| [Language support](language-support.md) | Diagnostics (codes, ranges, hints, quick fixes), the linter and its rules, CLI and language server, a generated language reference that cannot drift. |
| [Source and views](source-and-views.md) | One song, three views: node editor, editable arrangement, source editor with validation; Apply versus Save; mock syntax and its checks. |
| [How a song is made](how-a-song-is-made.md) | How linked blocks become a song: typed values, the shared timeline, where sync is exact and where it is measured, what a build does. |
| [Project management](project-management.md) | In detail: project folder and `.ample/` layout, lifecycle (create, open, duplicate, archive, delete), templates, settings scopes, health checks, backup and restore, migration, the dangerous-act pattern. |
| [AMPLE Flux: history management](history-management.md) | The source control of AMPLE ("Try anything, keep everything."), in detail: data model, operations and their risk, the History screen, compare, search, scenarios, storage, integrity, CLI twins. |
| [History v1](history.md) | Branches and "promote" instead of merges, the archive, sealed releases, the git mirror. |
| [Serendipity on Ubuntu](serendipity-linux.md) | The package `ample-serendipity` (through Wine), WSL 2 with a list to try, troubleshooting. |
| [Release](release.md) | Release criteria, measured baselines, packaging, the open items before v1.0. |
| Open points 2026-10-10 | What is open after the long session of 2026-10-10: gaps, failures that were already there, voice clone and GPU, the AI assistant, and the design for moves proposed by Codex. |
| [Security review](security-review.md) | The checklist of defences with the tests that prove them, the dependency audit, what is not verified. |
| [The guide](../guide/README.md) | The learning help with pictures and a dictionary (open it with the Guide link in the app, or at /guide/); how it is made and kept up to date; [the doc style](../guide/STYLE.md) holds the house style rules. |
| Library bundles | Save blocks with their files, seeds and audio in the library and place them in another song under new names. |
| [Sequencer](sequencer.md) | The advanced sequencer block: channels, patterns, a playlist and lanes in a .seq file, and its workspace. |
| [Tracker](tracker.md) | The tracker block: MOD, S3M, XM, IT and MPTM modules and tracker text, the editor, lanes, effects, edit commands, plugins and saving as a module. |
| Assistant tools | The tools of the assistant that are not AI: the beats catalogue, audio analysis, arrangement lint, mix hints and pattern generators. |
| [Samples](samples.md) | Real instruments: sample drum kit and guitar blocks, sample sets, pattern and strum grammar, words from a file. |
| [Drum voice](drum-voice.md) | drums made from oscillators and noise (808, 909, chip), voices as sections, a pattern as in drums, and the .ampledrum file with extract and embed. |
| [Compressor 2.0](compressor-2.md) | the compressor block with knee types, peak or rms detection, stereo link, look-ahead, hold, auto release, key filters and a parallel mix. |
| [Chorus 2.0](chorus-2.md) | the chorus block with up to eight voices, speed in Hz or a note value, shapes, spread, feedback and cuts. |
| [Parametric EQ 2.0](peq-2.md) | the peq block with eight bands, slopes to 48 dB, band-pass, tilt, mid/side per band, dynamic bands and an output gain. |
| [Limiter 2.0](limiter-2.md) | the limiter block with gain in, attack, hold, release curves, knee, true-peak, soft clip, key input, parallel mix and a reduction output |
| [Gate 2.0](gate-2.md) | the gate block with an expander ratio and knee, range, hysteresis, look-ahead, peak or rms detection, key input and filters, a parallel mix and a reduction output. |
| [Equalizer 2.0](eq-2.md) | the eq block with a Q for each band, the centre of the mid band and an output gain. |
| [Distortion 2.0](distortion-2.md) | The distortion block with four saturations of Airwindows as models (Density3, PurestDrive, Mackity, Tube2), each with the plugin's own knobs. |
| [Bitcrusher 2.0](bitcrusher-2.md) | The bitcrusher block with Airwindows lo-fi effects as models (BitGlitter), each with the plugin's own knobs. |
| [Macro](macro.md) | The macro block (Plaits): the patch of each harmonics value in the six-op engines and the ratio in the fm engine. |
| [Synth 2.0](synth-2.md) | the synth block with oscillators and unison, filters, envelopes, LFOs, a modulation matrix, macros and accent, and the converter from the 1.x synth. |
| Instruments and effects 2.0 | FM operators and filter curves of the synth, sampler 2.0, delay 2.0, reverb 2.0 and width 2.0, option by option. |
| Sound sources | A researched list of sample and sound effect sources and their licences for a commercial streaming release (2026-10-08, not legal advice). |
| Development setup | Build AMPLE, run the focused tests and use the development tools. |
| Test parallelism | Current safe parallel groups and shared-state suites to keep serial or isolate first. |
| [Analysis](analysis.md) | Tempo, key, loudness, spectrum, pitch and melody analysers, the analysis plugin contract, tolerances and caching. |
| [Security](security.md) | The vault, signing and optional encryption: what is protected, what is not, key loss, the crypto used. |
| [Backup](backup.md) | What a backup zip contains, profiles, secrets (sealed inside or a sibling file), restore without retyping. |
| [Jargon](jargon.md) | The studio/music vocabulary AMPLE would use as keywords. |
| Future ideas | Ideas tracked on purpose but left out of v1 (smarter merges, adopt block, A/B merge, ...). |
| Open questions | The questions still to be decided. |
| Clickable sketch | One HTML file (plain JS, open it in a browser) that is also a knowledge base: ComfyUI-like canvas with groups and minimap, history and structure browser, variants, build with cache and preview playback, linked folders. Machine-readable notes inside (see its README). Mock only. |
| Mockup parity matrix | Every sketch feature mapped to delivery chunks, a plain-language scenario and eventual executable proof. |
| Command line: files, project and spec | --root, --project, --spec, --docs, --file, --set, --save-project, --cache. |
| CLI session (mock) | What the commands could look like (invented output). |

## Example files (`examples/`)

`17-splitter-branches` duplicates mono drums into independent EQ and delay/reverb branches, with volume/channel controls and a stereo mix.
`25-piano-roll-tour` is a sample-free editable clip for exploring piano-roll tools and per-note properties.
`01-hello` instruments only (it builds as it is) · `02-hybrid` instruments + AI voices (a lead and a choir) with their words in lyrics files (the overlap and booth directions of the first draft are not in the language yet) · `04-remix` importing audio, a MIDI file and a stem, and a voice that follows the timbre of the original (the old recipes, data files and other formats of the first draft are not in the language yet) · `05-lyrics` a lyrics file with its bars, sung by a voice (the per-word hints, checks, queries and retry policy of the first draft are not in the language yet) · `16-audio-vs-render` compares full effect chains on materialized audio and render recipes · `21-fades` a crossfade between two drum patterns, a fade out as a formula and a fade block in seconds · `22-sections` named drum patterns put in order · `23-sequencer` a sequencer block with channels, patterns, a playlist and lanes · `24-tutorial-song` a full band song (sequencer, sample kit, guitar, a General MIDI choir and effect chains), built step by step in the guide · [`26-funky-speech`](examples/26-funky-speech/) a 90 second funk song: a General MIDI band and sung lyrics from the speech block · `packs/` soundset manifests · `plugins/acestep/plugin.json` · `ample.lock`.
| [Third-party credits](third-party-credits.md) | What AMPLE learned from or uses that is not its own (MonkSynth for Delay Llama under MIT, the Delay Lama as inspiration, a CC0 demo voice), with licence and how it is used. |
| [Where things came from](upstream-sources.md) | The specifications we implement, the projects we learned from, the sounds we fetch and the libraries we use, with the version of the time and what to watch when checking for upstream updates. |
