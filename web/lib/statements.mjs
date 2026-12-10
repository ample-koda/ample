// Statements of a line: the JavaScript twin of Ample.Language.Statements (src/Ample.Language/Statements.cs).
// A ; ends a statement when it is outside quotes, outside a ( ), [ ] or { } group that opens on the same line, not in a comment,
// and followed by a space, a tab, } or the end of the line (60:100;tie=1 and 36=kick;38=snare keep their ;).
// From ample 2 on a } that closes a group or a block also ends the statement. In an older song a free-text parameter takes the rest of its line.
// Shared corpus: spec-tests/statements/cases.json.

export const BRACE_ENDS_FROM = 2;

const firstWord = (line, start) => {
  let k = start;
  while (k < line.length && /[A-Za-z0-9_-]/.test(line[k])) k++;
  return line.slice(start, k);
};

// a # after a space starts a comment when a space, another # or the end of the line follows (#ff0000 is a colour)
const comment = (line, k) => k + 1 >= line.length || line[k + 1] === ' ' || line[k + 1] === '\t' || line[k + 1] === '#';

// one statement from start: [end of its text, start of the next]
function scan(line, start, braceEnds) {
  let quoted = false, depth = 0;
  for (let k = start; k < line.length; k++) {
    const c = line[k];
    if (quoted) {
      if (c === '\\') k++;
      else if (c === '"') quoted = false;
      continue;
    }
    if (c === '"') quoted = true;
    else if (c === '#' && k > start && (line[k - 1] === ' ' || line[k - 1] === '\t') && comment(line, k)) return [line.length, line.length];
    else if (c === '(' || c === '[' || c === '{') depth++;
    else if (c === ')' || c === ']') depth = Math.max(0, depth - 1);
    else if (c === '}') {
      if (depth === 0) {
        if (braceEnds) return [k, k];
        continue;
      }
      depth--;
      if (depth === 0 && braceEnds) return [k + 1, k + 1];
    } else if (c === ';' && depth === 0 && (k + 1 >= line.length || line[k + 1] === ' ' || line[k + 1] === '\t' || line[k + 1] === '}' || line[k + 1] === ';')) return [k, k + 1];
  }
  return [line.length, line.length];
}

/** The statements of a line: [{ text, column }] (a comment is not a statement). `prose(name)` says whether a parameter holds free text. */
export function splitStatements(line, version, prose = null) {
  const braceEnds = version >= BRACE_ENDS_FROM, result = [];
  let i = 0;
  while (i < line.length) {
    while (i < line.length && (line[i] === ' ' || line[i] === '\t')) i++;
    if (i >= line.length || line[i] === '#') break;
    const start = i;
    if (line[i] === ';') { i++; continue; }
    if (!braceEnds && prose && prose(firstWord(line, start))) {
      result.push({ text: line.slice(start).trimEnd(), column: start });
      break;
    }
    if (braceEnds && line[i] === '}') { result.push({ text: '}', column: start }); i++; continue; }
    const [end, next] = scan(line, start, braceEnds);
    const text = line.slice(start, end).trimEnd();
    if (text.length) result.push({ text, column: start });
    i = next;
  }
  return result;
}

/** The column of text after a } that ends at `after` (spaces, ; and a comment ignored), or -1. */
export function textAfter(line, after) {
  let k = Math.min(Math.max(after, 0), line.length);
  while (k < line.length && (line[k] === ' ' || line[k] === '\t' || line[k] === ';')) k++;
  return k < line.length && line[k] !== '#' ? k : -1;
}

/** The AMPLE version a song states in its composition line (1 when it states none). */
export function songVersionOf(lines) {
  for (const line of lines) {
    const m = /^\s*(?:composition|project)\s*"(?:[^"\\]|\\.)*"\s*\{(.*)\}\s*$/.exec(line);
    if (m) return Number(/(?:^|[\s;])ample\s+(\d+)/.exec(m[1])?.[1]) || 1;
  }
  return 1;
}

/** A whole quoted value without its quotes and with its escapes read (\" \\ \n \t; another escaped character is itself), as ample 2 reads it; any other value as it is. */
export function unquoteValue(value) {
  const m = /^"((?:[^"\\]|\\.)*)"$/s.exec(value);
  return m ? m[1].replace(/\\(.)/gs, (_, c) => (c === 'n' ? '\n' : c === 't' ? '\t' : c)) : value;
}

/** The options of a section and the sections inside it as ample 2 reads them: an option written as the keyword default is left out (its default), a quoted value loses its quotes. */
export function readAsAmple2(section) {
  section.params = section.params.filter((p) => p.value !== 'default').map((p) => ({ ...p, value: unquoteValue(p.value) }));
  for (const inner of section.sections) readAsAmple2(inner);
  return section;
}
