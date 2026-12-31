// "# ample-ignore CODE" says the person knows: the warnings and notes with that code on the line (a comment at its end) or on the next line (a comment line above, for a block header) are not shown.
// An error is never silenced. The twin of Parser.Silenced of the server, for the checks that the browser does by itself. @ample:ignore-comments
import { escapes } from './quotes.mjs';

const IGNORE = /^#\s*ample-ignore\s+(.+)$/;
const codesOf = (text) => text.split(/[\s,]+/).filter(Boolean).map((c) => c.toUpperCase());

/** The comment of a line (from its #, outside strings, not inside a word), or ''. */
function commentOf(line) {
  let inString = false;
  for (let k = 0; k < line.length; k++) {
    if (escapes(line, k, inString)) k++;
    else if (line[k] === '"') inString = !inString;
    else if (!inString && line[k] === '#' && !(k > 0 && /[A-Za-z0-9]/.test(line[k - 1]))) return line.slice(k);
  }
  return '';
}

/** The codes of a trailing comment of a line (outside strings), or []. */
function trailing(line) {
  const m = IGNORE.exec(commentOf(line));
  return m ? codesOf(m[1]) : [];
}

// "#ample-check: disable-line CODE" (this line), "disable-next-line CODE" (the next line), "disable CODE" ... "enable CODE" (a range, or to the end).
// Only the scopes: the problems of a directive itself (unknown verb, unused, no reason under strict) come from the server (CheckDirectives.Apply).
const CHECK = /^#\s*ample-check:\s*(\S*)(.*?)(?:\s--.*)?$/;
const VERBS = new Set(['disable', 'enable', 'disable-line', 'disable-next-line']);

/** The first line after i that holds code (blank lines and comment lines are skipped), 0-based. */
function nextCodeLine(lines, i) {
  for (let k = i + 1; k < lines.length; k++) { const t = lines[k].trim(); if (t && !t.startsWith('#')) return k; }
  return lines.length;
}

const COMPOSITION = /^\s*(?:composition|project)\s*"(?:[^"\\]|\\.)*"\s*\{(.*)\}\s*$/;

/** What the file says about strict: the composition line of a song, or a strict line of its own (module and component files); null when it says nothing. */
export function fileStrict(lines) {
  for (const line of lines) {
    const song = COMPOSITION.exec(line);
    if (song) { const m = /(?:^|[\s;])strict\s+(on|off)(?=[\s;]|$)/.exec(song[1]); return m ? m[1] === 'on' : null; }
    const own = /^\s*strict[ \t]+(on|off)\s*$/.exec(line);
    if (own) return own[1] === 'on';
  }
  return null;
}

/** The scopes of the check directives: { code, from, to } with 0-based lines, `to` included. */
export function checkScopes(lines) {
  const scopes = [];
  const open = new Map();
  lines.forEach((line, i) => {
    const m = CHECK.exec(commentOf(line));
    if (!m || !VERBS.has(m[1])) return;
    const codes = codesOf(m[2]).filter((c) => /^[A-Z]{1,6}\d{3,4}$/.test(c));
    for (const code of codes) {
      if (m[1] === 'enable') { for (const s of open.get(code) ?? []) s.to = i - 1; open.delete(code); continue; }
      const next = nextCodeLine(lines, i);
      const s = m[1] === 'disable-line' ? { code, from: i, to: i } : m[1] === 'disable-next-line' ? { code, from: next, to: next } : { code, from: i, to: Infinity };
      scopes.push(s);
      if (m[1] === 'disable') open.set(code, [...(open.get(code) ?? []), s]);
    }
  });
  return scopes;
}

/** The diagnostics (LSP shape, 0-based lines) without the ones the song silenced. */
export function withoutSilenced(diagnostics, text) {
  const lines = String(text).replace(/\r\n/g, '\n').split('\n');
  const above = new Map();
  const scopes = text.includes('ample-check') ? checkScopes(lines) : [];
  let pending = null;
  lines.forEach((line, i) => {
    const trimmed = line.trim();
    if (trimmed.startsWith('#')) { const m = IGNORE.exec(trimmed); if (m) pending = codesOf(m[1]); return; }
    if (trimmed === '') return;
    if (pending) { above.set(i, pending); pending = null; }
  });
  // the file's own strict (the browser does not read the project file): every warning that is left counts as an error
  const strict = text.includes('strict') && fileStrict(lines) === true;
  const left = diagnostics.filter((d) => {
    if (d.severity === 1) return true;
    const line = d.range?.start?.line ?? -1;
    if (line < 0 || line >= lines.length) return true;
    const code = String(d.code || '').toUpperCase();
    if (scopes.some((s) => s.code === code && line >= s.from && line <= s.to)) return false;
    return !(above.get(line)?.includes(code) || trailing(lines[line]).includes(code));
  });
  return strict ? left.map((d) => (d.severity === 2 ? { ...d, severity: 1 } : d)) : left;
}
