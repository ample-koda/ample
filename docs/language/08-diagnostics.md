# 08 Diagnostics and lint

The catalogue of codes is data: `../../spec/diagnostics.json` (code, severity, title, explanation, wrong and right example, since, stage) and `../../spec/lint-rules.json`. The generated help renders every code on its own anchor (`help.html#AMP2003`); `ample explain AMP2003` prints the same text. This page defines the rules around them. Background: language-support.

## The record
Every diagnostic has: `code`, `severity` (`error`, `warning`, `info`), a range (`line`, `col`, `endCol`, 1-based, one line), `message` (one plain sentence), optional `hint`, optional `related` (another place that matters), and optional `fixes` (a label and a text edit, marked safe or risky).

## Code ranges
| Range | Meaning |
| --- | --- |
| `AMP1xxx` | syntax: the text is not shaped right (`AMP10xx` project, features and lint lines; `AMP11xx` blocks) |
| `AMP2xxx` | meaning: the text is shaped right but says something impossible |
| `AMP5xxx` | environment and runtime: depends on what is installed or what happened (`AMP50xx` static warnings, `AMP51xx` regeneration notices) |
| `AMP7xxx` | tracker music: `AMP70xx` the text of a module and reading or writing a module file, `AMP71xx` the `tracker` block, its import and export, the `opl` block and voice options, with `AMP58xx` for what a build finds |
| `Lxxx` | lint rules: compile but probably not what you meant |
| plugin prefixes (`ACE1xxx`) | codes contributed by a plugin, declared in its manifest, same record shape |

**Stability:** a code is never reused. A retired code stays in the catalogue (`retired: true`). Each code's `stage` is `static` (found by reading the song) or `runtime` (found by running or regenerating). Messages may be reworded; codes, severity and ranges are the contract.

## Severity and blocking
`error` blocks Apply and leaving the source editor. `warning` and `info` never block. A lint rule raised to `error` blocks like any error.

## Ranges
A diagnostic points at the **smallest range that is wrong** (the parameter name, not the whole line). Where a code can point at two places the range is the one the message talks about; the other is `related`.

## Lint rules
The rules are listed in `lint-rules.json` with their names, defaults and descriptions: L001 unused-output, L002 missing-input, L003 lock-and-refresh, L004 overlapping-parts, L005 dynamic-not-fixed, L006 pinned-outdated, L007 no-path-to-master, L008 name-case-clash, L009 custom-seed, L010 older-port-name, L011 pre-release-header, L012 clip-controller-ignored, L013 clip-controller-value, L014 reduction-needs-sections, L015 clip-without-notes, L016 chord-not-built.
- **L015** says that a part of an instrument has no note: `synth bass at 1 for 4, 15 for 4` plays bars 15 to 18 of its notes, and when those end at bar 4 there is silence. It is a warning,
  because a silent part can be meant; it changes no sound. Write `placements restart` in the midi-clip and give it the same placements (the Playlist does that when you repeat a clip), or write the notes there.
- **L016** says that a name in the `chords` line of a midi-clip is not a chord symbol (`Cmaj7b13`, `Hm`): the clip plays the triad of its root there. The qualities a clip
  builds are listed with the `chords` parameter of the midi-clip.
- **Level per rule** in the song: `lint { L004 error  L005 info }` (only entries that differ from the default). Unknown rule `AMP1007`, bad level `AMP1008`.
- **Suppression:** a comment `# ample-ignore L004, L005` silences those rules for the **next block** only. Since 0.5 it silences **any warning or note** (not only lint rules) by code, in two places: on the line above a block header (which cannot end with a comment), and at the **end of a line inside a block**, for that line only: `program programFor(phase())  # ample-ignore AMP2073`. An **error is never silenced**. This also works for the composition line: `# ample-ignore AMP1133` above it keeps `ample 1` on purpose (`AMP1118` for a song without a version). Those two warnings stay warnings under `strict`. The source editor writes these comments for you (the tooltip button **Suppress here**); **Ignore this session** only hides the message in the browser until the page is reloaded and changes nothing in the song.
- **Static checks of helper bodies (0.5):** a helper is read in **every** branch, also in the ones that never run: `AMP2082` a name that is not a parameter, a variable, a constant or a word of the language (an error inside a calculation, where even a pitch class like `b` is never a number); `AMP2044` a literal `return` that cannot be what the helper says it returns; `AMP2083` a path that ends without a value (an `if` without an `else`); `AMP2084` a variable never read; `AMP2085` a statement that does nothing; `AMP2086` a helper no clip, property or helper calls; `AMP2087` a call of a helper whose declaration has a syntax error (instead of a second, confusing `unknown operator`). `AMP2084`, `AMP2085`, `AMP2086`, `AMP2087` are notes; all but errors can be silenced with `# ample-ignore CODE`.
- Lint runs only on blocks that parsed; it never changes the sound.

## Check directives and strict
A comment that starts with `#ample-check:` (or `# ample-check:`) switches warnings and notes off by code:

| Form | Covers |
| --- | --- |
| `notes old()   #ample-check: disable-line AMP2093` | this line |
| `#ample-check: disable-next-line AMP2021` | the next line of code (blank lines and comment lines are skipped) |
| `#ample-check: disable AMP2021, AMP2093` | from this line to an `enable` of the code, or to the end of the file |
| `#ample-check: enable AMP2021` | ends the range: back to what the song and the project say (as C# `#pragma warning restore`) |

- A code is required; several codes are separated by commas. A directive never switches off every warning at once (`AMP1011`).
- **An error is never switched off.** A directive that names an error code (or a lint rule set to error) or a code that does not exist is the warning `AMP1012`.
- A reason may follow after ` -- `: `#ample-check: disable AMP2021 -- cut on purpose`.
- An unknown verb (`disabel`) is the warning `AMP1010`. A code that has no warning or note in the lines the directive covers is the warning `AMP1013` (as an unmatched ignore).
- A switched-off warning is gone everywhere: `ample check`, `ample build`, the language server, the Studio and the web problem lists.
- A directive inside a string or a block comment is no directive. Directives are comments: they work in `ample 1` and `ample 2`, and a song without them reads as before.

**strict** is opt-in and never the default: `strict on` in the composition line, or `"strict": true` in the `settings` of `.ample/project.json`. The song's
`strict on` or `strict off` goes before the project. Under strict every warning that is left counts as an error (except the ample 1 warning `AMP1133`, the warnings `AMP2294` and `AMP2300` about an older module file, and `AMP2121`, which never fail a check) (`ample check` exits 1 and the build stops);
notes stay notes. Under strict a directive that switches a warning off needs a reason after `--` (the error `AMP1014`). Any other value of strict is `AMP1144`.

A component file (`.amplec`) or a module file (`.module`) has no composition line: it says `strict on` or `strict off` on a line of its own, as its `ample N`.
That line counts when the file is checked on its own (`ample check`, the editors); a song that uses the module or imports the component follows its own strict and
the project. In a song such a line is the error `AMP1100`. Other files (`.ampleseq`, `.ampledrum`, lyrics) have no strict of their own: their problems are
reported on the lines of the song that reads them, and the song's strict and directives apply. The web editor without the server applies the file's own strict
(not the project's, which it cannot read).

## Notices about regeneration
`AMP5101` (info): regeneration is only guaranteed to give the same result on this machine with the same plugin, model and GPU setup. `AMP5102` (warning): the toolprint differs from the one that made the take, or the plugin's determinism is unverified. Both are `runtime` stage; the exact wording is in `diagnostics.json` and is shown by the UI, the CLI and the help (regeneration safety).

## Output formats
Text (for people), JSON (the record above, one per diagnostic) and SARIF (later). The corpus compares JSON records as a set sorted by (line, col, code).
