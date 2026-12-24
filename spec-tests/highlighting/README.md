# Highlighting corpus

How every editor colours a set of songs, recorded as text so that a change of a colour shows in a diff. `songs.json` lists the songs (ample 1 to 4, demos and
the purpose-made files in `songs/`: every kind of token, and lines that are half typed); `expected/<song>.<editor>.txt` is what one editor gives:

| Editor | Source | Checked by |
| --- | --- | --- |
| `web` | `web/codemirror/ample-language.js` (AMPLE Web, Remix, Lite) | `tools/highlight-corpus.test.mjs` |
| `vscode` | `editors/vscode/syntaxes/amplet.tmLanguage.json` | `tools/highlight-corpus.test.mjs` |
| `serendipity` | `src/Ample.Language/Highlighting/AmpleHighlighter.cs` (AMPLE Studio) | `HighlightCorpusTests` in `tests/Ample.Lsp.Tests` |
| `visualstudio` | `editors/visualstudio/src/Ample.ProjectSystem/AmpleLexer.cs` | `HighlightCorpusTests` |
| `lsp` | `src/Ample.Lsp/SemanticTokens.cs` | `HighlightCorpusTests` |

A file has one row per different line: the number of the first line that has this colouring, `xN` when N lines have it, and then `kind:text` for each coloured
piece. After `shownTokens` pieces the rest of a row is a count and a hash, and a text longer than 32 characters is cut with its length behind it.

Those files are for reading: equal lines are one row and there are no columns. Two other sets are for the machine:

- **`spans/<song>.txt`**: every piece of the public songs as the lexer gives it, one row per line of the song: `line: start+length kind, ...` (`+` stands
  between the start and the length, both in UTF-16 units). The web lexer (`tools/highlighting.test.mjs`) and the C# lexer (`HighlightCorpusTests`) must both
  give it exactly, with every piece in its order.
- **`cases.json`**: lines with the pieces a person wrote for them, never recorded. The web lexer, the C# lexer (`HighlightTwinTests`) and the VS Code grammar
  must give them. A case where VS Code differs on purpose has a `vscode` part with its pieces and the reason; it fails as soon as VS Code no longer differs.

`HighlightTwinTests` also gives both lexers every song and 1,500 songs with random edits. `HighlightParserTests` (`tests/Ample.Language.Tests`) asks the parser
what a line means (which block, output, input, parameter or call it reads) and checks that the colours say the same, so a rule both lexers have wrong is found
too. The rules are in [docs/language/20-highlighting.md](../../docs/language/20-highlighting.md).

After a deliberate change, write the files again and read the diff:

```
node tools/highlight-corpus.mjs --write
AMPLE_UPDATE_HIGHLIGHTS=1 dotnet test tests/Ample.Lsp.Tests --filter FullyQualifiedName~HighlightCorpusTests
```
