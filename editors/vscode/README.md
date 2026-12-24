# AMPLE for VS Code

Language support for `.amplet` songs and `.ampletracker` modules (the text of a tracker, also inside `source { }` of a song), with colours for `.amplec` components. It starts the AMPLE language server
(`ample lsp`, installed with the command line tool) and adds the TextMate grammars and the snippets.

- **Generated:** `syntaxes/amplet.tmLanguage.json` and `syntaxes/ampletracker.tmLanguage.json` come from the token table `spec/highlighting.json` and the
  word table of the tracker (`node tools/gen-highlighting.mjs`), and `snippets/amplet.code-snippets` from the templates (`node tools/gen-editor-assets.mjs`);
  `--check` of both (part of `check-all`) fails when they are out of date. Do not edit them by hand. The words are the ones of every AMPLE editor; the colours
  are those of your VS Code theme.
- **Components:** `.amplec` files have the same colours; the language server reads songs (`.amplet`) and modules (`.ampletracker`) only.
- **Server:** `ample.server.command` and `ample.server.args` (default `ample lsp`). Both have *machine* scope: they can only be set in your user settings, never in a folder's `.vscode/settings.json`, because they name a program that is run. A setting of a folder is ignored.
- **Commands** (`Ample: Build`, `Open help`, `Show history`) start the tool as a process with an argument list, not as a line typed into a terminal, so a song called `$(something).amplet` is just a name. They are switched off in a folder you have not trusted (the extension declares untrusted folders as *limited*); the language server itself still runs on your own tool.
- **Unit tests:** `node --test editors/vscode/test/commands.test.mjs` (no VS Code needed).
- **Package:** `npm ci && npm run package` in this folder builds the `.vsix`.
- **VS Code smoke test:** with VS Code 1.85 or newer installed, set `AMPLE_VSCODE_EXECUTABLE` to its executable and run `npm test`. The test packages and installs a fresh VSIX into a temporary profile, activates it and verifies a language-client completion against a deterministic local LSP fixture. It does not download VS Code or contact a model server.

What the server offers: diagnostics (with a link to the help for each code), hover, completion with snippets, signature help, go to definition, find references, document and workspace symbols, folding, selection ranges, formatting, rename, quick fixes, fix all, bake and lock actions, semantic tokens, inlay hints (the type of each connection).
