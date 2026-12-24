// The colouring of the web editor and of the VS Code grammar as plain token lists, for the highlighting corpus (spec-tests/highlighting) and its tests.
// Both run the real thing: the tokenizer of web/codemirror/ample-language.js (bundled with a test export) and the TextMate grammar on VS Code's own engine.
// A token is [line, start, length, kind]; kind is the name the highlighter itself uses.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath, pathToFileURL } from 'node:url';

export const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const require = createRequire(path.join(root, 'package.json'));

/** The tokenizer of the web editor: text to tokens. */
export async function webTokenizer() {
  const { build } = await import('esbuild');
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'ample-highlight-'));
  const out = path.join(dir, 'bundle.mjs');
  const entry = {
    resolveDir: path.join(root, 'web/codemirror'),
    contents: "export * from './ample-language.js'; export { highlightTree, tagHighlighter, tags } from '@lezer/highlight';",
  };
  const exposeMode = {
    name: 'expose-mode',
    setup(b) {
      b.onLoad({ filter: /ample-language\.js$/ }, (file) => ({ contents: `${fs.readFileSync(file.path, 'utf8')}\nexport { ampleMode, ownTags };`, loader: 'js' }));
    },
  };
  await build({ absWorkingDir: root, stdin: entry, bundle: true, format: 'esm', platform: 'node', outfile: out, logLevel: 'silent', plugins: [exposeMode] });
  const { ampleMode, ownTags, highlightTree, tagHighlighter, tags } = await import(pathToFileURL(out).href);
  fs.rmSync(dir, { recursive: true, force: true });
  const plain = ['comment', 'string', 'number', 'keyword', 'typeName', 'variableName', 'propertyName', 'labelName', 'meta', 'annotation', 'operator', 'punctuation', 'atom', 'bool',
    'definitionKeyword', 'controlKeyword', 'operatorKeyword', 'unit'];
  const highlighter = tagHighlighter([
    ...plain.map((name) => ({ tag: tags[name], class: name })),
    ...Object.entries(ownTags).map(([name, tag]) => ({ tag, class: name })),
    { tag: tags.function(tags.variableName), class: 'variableName.function' },
    { tag: tags.standard(tags.function(tags.variableName)), class: 'variableName.function.standard' },
    { tag: tags.definition(tags.function(tags.variableName)), class: 'variableName.definition.function' },
    { tag: tags.definition(tags.variableName), class: 'variableName.definition' },
  ]);
  return (text) => {
    const starts = [0];
    for (let at = text.indexOf('\n'); at >= 0; at = text.indexOf('\n', at + 1)) starts.push(at + 1);
    const tokens = [];
    let line = 0;
    highlightTree(ampleMode.parser.parse(text), highlighter, (from, to, kind) => {
      while (line + 1 < starts.length && starts[line + 1] <= from) line++;
      tokens.push([line, from - starts[line], to - from, kind]);
    });
    return tokens;
  };
}

/** The tokenizer of the TextMate grammar (VS Code, and Visual Studio with the AMPLE palette off); null when the npm packages are not installed. */
export async function vscodeTokenizer(grammarPath = path.join(root, 'editors/vscode/syntaxes/amplet.tmLanguage.json')) {
  let textmate, oniguruma;
  try { textmate = require('vscode-textmate'); oniguruma = require('vscode-oniguruma'); } catch { return null; }
  await oniguruma.loadWASM(fs.readFileSync(require.resolve('vscode-oniguruma/release/onig.wasm')).buffer);
  const registry = new textmate.Registry({
    onigLib: Promise.resolve({ createOnigScanner: (s) => new oniguruma.OnigScanner(s), createOnigString: (s) => new oniguruma.OnigString(s) }),
    loadGrammar: async () => textmate.parseRawGrammar(fs.readFileSync(grammarPath, 'utf8'), grammarPath),
  });
  const grammar = await registry.loadGrammar('source.amplet');
  return (text) => {
    const tokens = [];
    let stack = textmate.INITIAL;
    text.split('\n').forEach((line, number) => {
      const result = grammar.tokenizeLine(line, stack);
      stack = result.ruleStack;
      for (const token of result.tokens) {
        const scope = token.scopes.at(-1);
        if (token.scopes.length < 2 || scope.startsWith('meta.')) continue;
        const piece = line.slice(token.startIndex, token.endIndex);
        const start = token.startIndex + piece.length - piece.trimStart().length;
        if (piece.trim()) tokens.push([number, start, piece.trim().length, scope.replace(/\.amplet$/, '')]);
      }
    });
    return tokens;
  };
}
