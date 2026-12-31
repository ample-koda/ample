// "Ignore this here" of the source editor, what `ample check` prints for a text, and the key of a problem that is hidden for this session. Pure rules, no DOM.
// The twin of src/Ample.Serendipity/SourceDiagnostics.cs; both are held to spec-tests/twins/source-ignore.json. Lines count from 0 here, as in the language server's answers.
import { escapesFrom4 } from './quotes.mjs';

const HEADER = /^\S.*\{\s*$/, IGNORE = /^\s*#\s*ample-ignore\s+/;

// where a comment starts on a line ("#" outside a string and not inside a word), or -1
function commentStart(line) {
  let inString = false;
  for (let k = 0; k < line.length; k++) {
    if (escapesFrom4(line, k, inString)) { k++; continue; }
    if (line[k] === '"') inString = !inString;
    else if (!inString && line[k] === '#' && !(k > 0 && /[\p{L}\p{Nd}]/u.test(line[k - 1]))) return k;
  }
  return -1;
}

const at = (line, from, to = from) => ({ start: { line, character: from }, end: { line, character: to } });

/**
 * The edits (LSP shape) that write "# ample-ignore CODE" for a line: at its end, before a comment that is there, or on the line above for a block header
 * (a header cannot end with a comment). A comment that ignores something already gets the codes added.
 */
export function ignoreHereEdits(text, line, codes) {
  const lines = text.split('\n'), wanted = [...new Set((codes || []).map((c) => String(c ?? '')).filter((c) => c.trim()))].join(', ');
  if (!wanted || line < 0 || line >= lines.length) return [];
  const here = lines[line], tail = (n) => at(n, lines[n].trimEnd().length, lines[n].length);
  if (HEADER.test(here)) {
    if (line > 0 && IGNORE.test(lines[line - 1])) return [{ range: tail(line - 1), newText: `, ${wanted}` }];
    return [{ range: at(line, 0), newText: `# ample-ignore ${wanted}\n` }];
  }
  const hash = commentStart(here);
  if (hash < 0) return [{ range: tail(line), newText: `  # ample-ignore ${wanted}` }];
  if (IGNORE.test(here.slice(hash))) return [{ range: tail(line), newText: `, ${wanted}` }];
  return [{ range: at(line, hash), newText: `# ample-ignore ${wanted}  ` }];
}

const codeOf = (d) => String((typeof d.code === 'object' ? d.code?.value : d.code) ?? '');

/** What a problem is called when it is hidden for this session: its code and the text of its line, so it stays hidden when lines above it come or go. */
export const ignoreKey = (d, text) => `${codeOf(d)}\n${(String(text ?? '').split('\n')[d.range.start.line] ?? '').trim()}`;

/** The name of a severity (LSP numbers) in the output of the command line. */
export const severityName = (severity) => (severity === 1 ? 'error' : severity === 2 ? 'warning' : 'info');

/** What `ample check` prints for a file: one line per problem, from the top down. */
export function checkOutput(file, diagnostics) {
  const from = (d) => d.range.start;
  const sorted = [...diagnostics].sort((a, b) => from(a).line - from(b).line || from(a).character - from(b).character);
  const row = (d) => `${file}:${from(d).line + 1}:${from(d).character + 1}: ${severityName(d.severity)} ${codeOf(d)} ${d.message.split('\n')[0].replace(/\r$/, '')}`;
  return sorted.length ? sorted.map(row).join('\n') : `${file}: no problems`;
}
