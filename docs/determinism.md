> Status (2026-12-18): partly built. Built: `lock`, `freeze`, `pin` and `refresh` on blocks, take provenance and plans, the deterministic maths of the samples (see below) and golden hashes for the built-in blocks. Not built as written: the four declared determinism levels per plugin, `ample verify` running a plugin self-test twice, the platform fingerprint on machine-exact results, and the retry policy (`retry up to N takes`) of the design note. The rest of the page is the design.

# Determinism in AMPLE

## Default: strict
`require reproducible` is on. A build **fails** if a node is not reproducible and has not been recorded.

## Four levels (declared by every plugin)
| Level | Meaning | Examples |
|---|---|---|
| exact | same input = same bytes on the declared platform | rendering notes, mixing, alignment math |
| machine-exact | same on the same machine/build/driver; different elsewhere | AI synth on a given GPU |
| seeded-drift | a seed controls it, but it differs per machine | the language-model part of the AI |
| nondeterministic | differs every time | unseeded or cloud models |

## Three verbs for anything that is not exact
| Word | Meaning | Reproducible? |
|---|---|---|
| `lock` / `freeze` | record the result and reuse it | yes, from the recording |
| `pin vN` | choose an earlier recording | yes |
| `refresh "reason"` / `allow nondeterministic "reason"` | every time again, the difference is accepted | no: explicit consent, shown in the report |

## Retries and checks (a design note: the first draft of examples/05-lyrics had them, the language does not have them yet)
- A check has a severity: `warn` only reports, `error` fails the node.
- A retry policy must be explicit and bounded: `retry up to N takes until checks pass`. Each attempt gets a fixed, derivable seed
  (`name + attempt number`), so the sequence of attempts is reproducible; the chosen take is frozen.
- On failure the policy says what happens (`keep best`, `fail build`), never an endless loop.

## How it stays true
- `ample verify` runs a plugin's self-test twice and compares hashes; a plugin that lies about its level is downgraded.
- A platform fingerprint (os, gpu, driver, plugin build) is stored with machine-exact results; on another machine AMPLE uses the frozen audio and warns before any re-render that would differ.
- Seeds per node are derived from the node's name, not its position: adding a section shifts nothing.
- Internally always lossless (WAV/FLAC, 24-bit); mp3 only on export.
- The maths of the samples does not call the platform's C library: `DeterministicMath` (correctly rounded) and `EngineMath` (a few units in the last place, the same bits everywhere) live in `src/Ample.Math`, a project with no references; the browser twins are `web/lib/deterministic-math.mjs` and `web/lib/engine-math.mjs`. A block chooses with its `math` word (`math exact` from ample 3, `math ample-legacy-v0.2.2` keeps the platform's library of ample 1 and 2). A block whose own renderer uses fixed maths on every machine (the physical, mda and modal models, macro, miauw, drum-voice, ringmod, ace-music, ai-voice) has the word for one thing only: the pitch-bend step that runs after every instrument whose notes carry a bend (`PitchBend.Apply`) reads it.
- Honest limit: bit-exact floating-point results across different CPUs cannot be guaranteed in general; "exact" means "same hash on the declared platform class".
- **What is guaranteed (three layers):** (1) a stored take plus the deterministic mix is bit-identical, verified by hash; (2) everything AMPLE renders itself (built-in blocks, mixer, PRNG) is identical on every supported platform, proven by golden hashes; (3) regenerating an AI block is **only guaranteed on the same machine and toolprint**. For (3) the app shows a permanent warning and runs the safe regeneration flow (old take set aside, result verified, default answer "restore previous"): see [Regeneration safety](regeneration.md).
# Generation recipe audit (2026-10-17)

Seeds alone are insufficient. The CFG investigation exposed missing effective defaults and discarded plugin provenance; see the incident and mandatory end-to-end checklist. Preserve the full recipe and immutable reference audio. A comparison with changed models/software may proceed with warnings; byte identity must be measured rather than inferred from a seed.

## Browser implementations

The browser re-implementations of the effects are checked against renders of the real engine: see [clientside-preview/conformance.md](clientside-preview/conformance.md).
