# 20 Highlighting

Every AMPLE editor colours a song by the same rules. The words and the colours are in one file, `spec/highlighting.json`, and each editor gets its own table
from it. A block type, parameter, keyword, unit or function that joins the language is coloured everywhere after one run of the generator.

## 1. The token table

`spec/highlighting.json` has two parts:

- **`kinds`**: what a piece of text can be (`blockType`, `parameter`, `number`, `unit`, `function`, `helper`, ...). A kind has its colour, its weight and slant,
  its tag in CodeMirror (`web`), its scope in a TextMate grammar (`textmate`) and its semantic token type of the language server (`lsp`).
- **`groups`**: the word lists the lexer reads. `from` names the spec file the words come from, `words` lists the ones no other file has:

| `from` | The words |
| --- | --- |
| `templates` | the block types and their other names |
| `template-options` | the sections of the blocks and the options in them, at every depth |
| `template-units`, `note-ops.units` | the units of parameters, options and note code |
| `tokens.keywords`, `tokens.modules`, `tokens.codeKeywords.<class>` | the keywords of the song, of the features line and of the code language |
| `note-ops.operators`, `.drumOps`, `.functions`, `.types`, `.scales` | the note steps, the built-in functions, the types and the scales |

The spec holds the words of all AMPLE versions, so an `ample 1` song and an `ample 4` song are coloured by the same table.

A **colour** is the name of a colour of the web theme (`web/styles/tokens.css`), a hex value, or a mix (`midi 60% acc`). AMPLE Web, Remix, Lite, AMPLE Studio
(in AMPLE Neon, AMPLE Dark and AMPLE Metal) and Visual Studio show these colours; the light ones are for a light theme. VS Code shows the colours of its own theme.

## 2. The lexer

The rules that say which word is what live in one lexer, in two languages:

- `web/codemirror/ample-lexer.mjs` for the web editor;
- `src/Ample.Language/Highlighting/AmpleHighlighter.cs` for AMPLE Studio, Visual Studio and the language server.

It reads one line at a time with a small state (an open block comment, open brackets, open blocks), never fails, and does not check the song: a wrong word is
coloured by its place. A change is made in both files, function by function. A line of plugin state (a `blob`) is one piece and is not read further. The language server adds what only the parser knows: `declaration`, `dynamic`,
`baked` and `seeded`.

In a block on one line ([syntax](03-syntax.md)) a `;` or two spaces before a letter start the next setting, as the parser reads it: `gains` in
`mixer m { inputs 4  gains "0 0" }` has the colour of a parameter. In a section on one line only the options of a section have it.

AMPLE Studio and Visual Studio keep what each line starts in (`HighlightStates.cs`): a key reads its own line again, and the lines below it only when they start in
another state than before (an opened comment).

VS Code reads a TextMate grammar, which is a list of patterns and not a program, so `tools/highlighting-grammar.mjs` writes the same rules as patterns.
VS Code shows those first and the semantic tokens of the language server when it answers. The `textmate` scope of a kind therefore starts with the scope VS Code
looks up for its `lsp` type (`keyword` is `keyword.control`), so a word keeps its colour, in any theme.

## 3. Changing something

1. Change `spec/highlighting.json`, or only the spec file a group reads from (a new template needs nothing here).
2. `node tools/gen-highlighting.mjs` writes `web/codemirror/highlight-table.mjs`, `src/Ample.Language/Highlighting/HighlightTable.cs` and
   `editors/vscode/syntaxes/amplet.tmLanguage.json`. Never edit those by hand.
3. `node tools/build-codemirror.mjs` builds the web editor's bundle.
4. Record the colouring again and read the diff: [spec-tests/highlighting](../../spec-tests/highlighting/README.md).

## 4. What guards it

| Check | What fails it |
| --- | --- |
| `node tools/gen-highlighting.mjs --check` (in check-all) | a generated file that is not what the table gives |
| `tools/highlighting.test.mjs` | a word of the spec without its colour in the web editor; a line of `cases.json` that is not coloured as written; pieces that differ from the recorded ones; a VS Code grammar that gives any character of any song of the repository another kind than the lexer; a kind whose scope and semantic type have another colour in VS Code |
| `AmpleHighlighterTests` | a word of the spec without its colour in the C# editors |
| `HighlightTwinTests` | a C# lexer that gives other pieces than the web lexer, in the written cases, in every song and in 1,500 songs with random edits |
| `HighlightParserTests` | a connection, header, parameter or call that is coloured in another way than the parser reads it |
| `HighlightCostTests` | a line of plugin state that is copied, a key that reads more than its line, kept states that are not those of a whole read |
| `HighlightCorpusTests`, `tools/highlight-corpus.test.mjs` | a song of the corpus that is coloured in another way than recorded; semantic tokens that differ from the table |

Two kinds of half-typed `from` line (a dot too many before the arrow, an arrow of three characters) keep another colour in VS Code, because a rule of its grammar
is one pattern that matches or does not: `cases.json` holds each with its pieces and the reason.

## 5. What an editor cannot show

Visual Studio knows normal and bold only. The kinds of weight 700 and more are bold there and the parameters and properties (600) are normal; the colours and the
slant are those of the table. VS Code takes the weight and the slant from its own theme.
