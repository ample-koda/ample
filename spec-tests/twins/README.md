# Shared vectors of the C#/JavaScript twins

AMPLE Serendipity (C#, `src/Ample.Serendipity`) and the web Studio (JavaScript, `web/`) have the same small rules twice: what a typed note becomes, how a pattern is split, which blocks a clip feeds. Each file here holds one topic: inputs and the output that **both** sides give. The node tests and the C# tests read the same file, so a rule that is changed on one side only fails on the other.

## A file

```json
{
  "about": "The part of a sound and the view in the clipper",
  "twins": [{ "csharp": "src/Ample.Serendipity/ClipperWindow.cs", "js": "web/lib/clip-range.mjs" }],
  "tolerance": 1e-9,
  "cases": [
    { "fn": "seconds", "name": "with a unit", "in": { "text": "1.5 s" }, "out": 1.5 }
  ]
}
```

- `fn` is a function of the adapters, `in` its named arguments, `out` what it gives. `fn` and `name` together are unique.
- `rule` (every new case has one) says where the expected value comes from: the language, the engine or a formula. "The web gives this" is no rule.
- A field that is `null` is left out, and a case that writes one is refused: missing and `null` are the same to both sides here, while `""`, `0`, `false` and `[]` are values of their own. A `null` in a list, or as the whole answer, does count. `NaN` and the infinities are the words `"NaN"`, `"Infinity"` and `"-Infinity"`. Without `tolerance` numbers are equal exactly.
- A difference **on purpose** has `"csharp"`, `"js"` and `"why"` (the reason, in a sentence) in place of `"out"`. Two equal values there fail: write them as `out`.

## Who reads it

| Side | Test | Adapter of a topic |
| --- | --- | --- |
| JavaScript | `web/lib/test/twin-vectors.test.mjs` | `web/lib/test/twins/<topic>.mjs` |
| C# | `tests/Ample.Serendipity.Tests/Twins/TwinVectorTests.cs` | `tests/Ample.Serendipity.Tests/Twins/<Topic>Twin.cs`, a `TwinAdapter` (found by itself) |

An adapter only turns the named arguments into a call of the real code and the answer into plain values. A rule never lives in an adapter. A function without an adapter, an adapter without a case and a file without an adapter on one side fail.

## A new twin

1. Put the rule in a function without a window or a page: a file in `web/lib/` and a class or method in `src/Ample.Serendipity`. The page and the window call it. Name the other file in a comment on each side.
2. Write `<topic>.json` with the cases but without `out`, and both adapters. Take values on the edge: halfway between two steps, empty, missing, too large, text that is no number, another meter than 4/4.
3. `node tools/twin-vectors.mjs --fill <topic>` writes what the JavaScript side gives, with an empty `rule`. The case fails until you have worked the value out from the language, the engine or a formula and wrote that in `rule`. A value that is there already is never changed.
4. Run both sides: `node --test web/lib/test/twin-vectors.test.mjs` and `dotnet test tests/Ample.Serendipity.Tests --filter FullyQualifiedName~TwinVector` (Windows).
5. When the sides differ, find out which one is right (the engine, the documentation) and mend the other one. A difference that stays has a `why`.

## The build as the judge

Two editors that agree can both be wrong. `tests/Ample.Engine.Tests/TwinVectorsAgainstTheEngineTests.cs` reads the same files and compares them with the build itself: automation, fades, notes and chords, drum patterns and steps, written sequences, filter curves (against the published formulas), lyric times, and the cables of a song after an edit. It names the differences that are known (`plan/findings.md`); a new one fails.

A song in a vector has the names that a song writes (`audio1`). The page gets the internal names (`in1`), so `twin-graph.mjs` hands those to the functions of the web. `version` (0: no version line), `flags` and `freeze` of a block are written and compared as well.

## The guard

`tools/check-twin-vectors.mjs` (in check-all) lists every pair that a comment names, and fails when:

- a pair has no vectors and no row with a reason in `tools/twin-vectors.tsv`;
- a comment names a file that is not in the repository (a rename left the comment behind) or a name that several files have;
- an entry of `twins` is malformed, or claims a file that the adapter of that side does not run (the module is not imported, or nothing the C# file declares is named);
- a row points at a topic or a test that holds something else;
- a pair that `origin/main` has is gone. A pair that is a twin no more gets a row of the kind `removed`, with the reason.

A pair of a window and a page has no vectors: its rules are in the topics, and its row in the table names them.
