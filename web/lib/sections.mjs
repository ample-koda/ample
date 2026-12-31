// Sections inside a block (plan instrument-depth D1): the JavaScript twin of Ample.Language.Sections (src/Ample.Language/Sections.cs). The server's model
// carries the sections of a parsed song; the web uses this reader and the one edit function, so a writer in the browser keeps the author's style.
// Shared corpus: spec-tests/sections/cases.json. @ample:sections

import { asLines, onLines } from './one-line-block.mjs';
import { escapes, oldQuotes } from './quotes.mjs';

export const MAX_DEPTH = 8;
const HEADER = /^([A-Za-z][\w-]*)(?:[ \t]+([A-Za-z0-9][\w.-]*))?[ \t]*\{/;
const HEADER_AT = new RegExp(HEADER.source.slice(1), 'y');   // the same at a place in a line, without a copy of the rest of it
const headerAt = (t, column) => { HEADER_AT.lastIndex = column; return HEADER_AT.exec(t); };
const isSpace = (c) => c === ' ' || c === '\t';
// a ; followed by a space, a tab, } or the end of the line ends an option (as it ends a statement of a block); 60:100;tie=1 keeps its ;
const endsItem = (t, i) => t[i] === ';' && (i + 1 >= t.length || isSpace(t[i + 1]) || t[i + 1] === '}' || t[i + 1] === ';');

/** The path segment of a kind and label: a number joins the kind (osc1), a name follows a dot (voice.kick). */
export const segment = (kind, label) => (label == null ? kind : /^[0-9]+$/.test(label) ? kind + label : `${kind}.${label}`);

/** The kind when a block line (without its indent) starts a section, else null. */
export const sectionStart = (trimmed) => HEADER.exec(String(trimmed ?? ''))?.[1] ?? null;

/** Reads the section that starts at a line and column: { section, endLine, problems: [{ line, column, id, message }] }. */
export function readSection(lines, line, column, parent = '') {
  const at = { line, column }, problems = [], rule = !oldQuotes(lines);   // a song of ample 1 to 3 keeps the reading it had
  const text = () => (at.line < lines.length ? lines[at.line] : '');
  const end = () => at.line >= lines.length;
  const peek = () => (end() || at.column >= text().length ? '\n' : text()[at.column]);
  const nextLine = () => { at.line++; at.column = 0; };

  const notClosed = (node) => {
    problems.push({ line: node.line, column: node.column, id: 'not-closed', message: `the section ${node.path} is not closed with }` });
    node.closeLine = at.line - 1;
    node.closeColumn = 0;
    return node;
  };

  // from just after the { of a section to just after its }, by counting braces; text in quotes (to the end of its line) and comments do not count
  const skipToClose = (node) => {
    for (let open = 1; !end(); nextLine()) {
      const t = text();
      let quoted = false;
      for (let i = at.column; i < t.length; i++) {
        if (rule && escapes(t, i, quoted)) { i++; continue; }
        const c = t[i];
        if (c === '"') quoted = !quoted;
        else if (quoted) continue;
        else if (c === '#' && (i === 0 || isSpace(t[i - 1]))) break;
        else if (c === '{') open++;
        else if (c === '}' && --open === 0) { node.closeLine = at.line; node.closeColumn = i; at.column = i + 1; return node; }
      }
    }
    return notClosed(node);
  };

  const item = (node, options) => {
    const t = text(), start = at.column;
    let i = start;
    while (i < t.length && /[A-Za-z0-9_-]/.test(t[i])) i++;
    if (i === start) {
      problems.push({ line: at.line, column: start, id: 'bad-item', message: `"${t[start]}" does not start an option (a name and a value, like decay 900ms)` });
      at.column = start + 1;
      return;
    }
    const name = t.slice(start, i);
    if (i < t.length && isSpace(t[i]) && !(i + 1 < t.length && isSpace(t[i + 1]))) i++;   // one space before the value; two end the option
    const valueStart = i;
    let valueEnd = i, quoted = false;
    while (i < t.length) {
      if (rule && escapes(t, i, quoted)) { i += 2; valueEnd = i; continue; }
      const c = t[i];
      if (c === '"') quoted = !quoted;
      else if (!quoted && (c === '{' || c === '}' || (isSpace(c) && i + 1 < t.length && isSpace(t[i + 1])) || (c === '#' && isSpace(t[i - 1])) || endsItem(t, i))) break;
      i++;
      if (!isSpace(c)) valueEnd = i;
    }
    at.column = i < t.length && t[i] === '{' ? i + 1 : i;
    const value = t.slice(valueStart, valueEnd);
    if (i < t.length && t[i] === '{') {
      problems.push({ line: at.line, column: i, id: 'bad-header', message: `"${name} ${value}" is not a section header: write kind, an optional name or number and {` });
      return;
    }
    if (!value.length) { problems.push({ line: at.line, column: start, id: 'missing-value', message: `the option ${name} of ${node.path} has no value` }); return; }
    if (options.has(name)) { problems.push({ line: at.line, column: start, id: 'duplicate', message: `the option ${name} of ${node.path} is written twice` }); return; }
    options.add(name);
    node.params.push({ name, value, line: at.line, valueColumn: valueStart });
  };

  const section = (parentPath, depth) => {
    const header = headerAt(text(), at.column);
    const node = { kind: '', label: null, path: '', params: [], sections: [], line: at.line, column: at.column, closeLine: at.line, closeColumn: at.column };
    if (!header) {
      problems.push({ line: at.line, column: at.column, id: 'bad-header', message: 'a section starts with its kind, an optional name or number and {, like voice kick {' });
      nextLine();
      return node;
    }
    node.kind = header[1];
    node.label = header[2] ?? null;
    node.path = parentPath ? `${parentPath}.${segment(node.kind, node.label)}` : segment(node.kind, node.label);
    at.column += header[0].length;
    if (depth > MAX_DEPTH) {
      // what is in it is not read: text from outside must never decide how deep this calls itself
      problems.push({ line: node.line, column: node.column, id: 'too-deep', message: `sections may be at most ${MAX_DEPTH} deep` });
      return skipToClose(node);
    }
    const paths = new Set(), options = new Set();
    for (;;) {
      while (!end() && (isSpace(peek()) || peek() === ';' || peek() === '\n' || (peek() === '#' && (at.column === 0 || isSpace(text()[at.column - 1]))))) {
        if (peek() === '\n' || peek() === '#') nextLine(); else at.column++;
      }
      if (end()) return notClosed(node);
      if (peek() === '}') { node.closeLine = at.line; node.closeColumn = at.column; at.column++; return node; }
      if (headerAt(text(), at.column)) {
        const child = section(node.path, depth + 1);
        if (paths.has(child.path)) problems.push({ line: child.line, column: child.column, id: 'duplicate', message: `the section ${child.path} is written twice` });
        paths.add(child.path);
        node.sections.push(child);
        continue;
      }
      item(node, options);
    }
  };

  const node = section(parent, 1);
  return { section: node, endLine: Math.min(at.line, lines.length - 1), problems };
}

/** Every section of a tree, depth first. */
export const allSections = (s) => [s, ...s.sections.flatMap(allSections)];
/** A section by its path among the sections of a block. */
export const findSection = (sections, path) => sections.flatMap(allSections).find((s) => s.path === path) ?? null;
const indentOf = (lines, s) => ' '.repeat(lines[s.line].length - lines[s.line].trimStart().length);

// whether a block is open above this line, so that the line is one of its lines and not a block of its own
function insideBlock(lines, at) {
  let depth = 0;
  for (let i = 0; i < at; i++) depth = Math.max(0, depth + braceBalance(lines[i]));
  return depth > 0;
}

/**
 * The one edit function of a section option (twin of Sections.SetOption): the lines after setting, adding or (with an empty value) removing one option.
 * A one-line section stays on one line unless the line gets longer than maxLine; then that section is written over several lines.
 * header: the line of the header of the block the section is in. A caller that read the sections of a block knows it and says it: then "the block stands on one line"
 * is a fact (the section is on the header line), as it is in C#, where the parser says it. Without it the lines above are read, which a text with a lone brace misleads.
 */
export function setOption(lines, section, name, value, maxLine = 140, header = undefined) {
  value = String(value ?? '').trim();
  // a section of a block on one line: the block goes over several lines, in the same edit. A line of a block (  voice kick { mode 1 { ratio 2 } }) is a section itself.
  // Whether the line is a block is read from the lines above it (is a block still open there?), never from its indent: an indented block on one line is a block too
  const head = lines[section.line];
  const ofBlock = header !== undefined ? section.line === header : section.column > head.length - head.trimStart().length && !insideBlock(lines, section.line);
  if (ofBlock && asLines(lines, section.line).spread) {
    const at = asLines(lines, section.line), place = at.there(section.line, section.column);
    // over several lines the header is still on this line, and the section is below it
    return onLines(lines, section.line, (l) => ({ lines: setOption(l, readSection(l, place.line, place.column).section, name, value, maxLine, section.line) })).lines;
  }
  const out = [...lines], existing = section.params.find((p) => p.name === name), oneLine = section.line === section.closeLine;
  if (existing && value.length) {
    const raw = lines[existing.line], changed = raw.slice(0, existing.valueColumn) + value + raw.slice(existing.valueColumn + existing.value.length);
    if (!oneLine || changed.length <= maxLine || existing.line !== section.line) { out[existing.line] = changed; return out; }
    return broken(lines, section, name, value);
  }
  if (existing) {
    const raw = lines[existing.line], nameColumn = raw.lastIndexOf(name, existing.valueColumn), to = existing.valueColumn + existing.value.length;
    if (!oneLine && raw.slice(0, nameColumn).trim() === '' && raw.slice(to).trim() === '') { out.splice(existing.line, 1); return out; }
    let from = nameColumn;
    while (from > 0 && isSpace(raw[from - 1])) from--;
    out[existing.line] = raw.slice(0, from).trimEnd().endsWith('{') ? `${raw.slice(0, from)} ${raw.slice(to).replace(/^[ \t]+/, '')}` : raw.slice(0, from) + raw.slice(to);
    return out;
  }
  if (!value.length) return out;
  if (oneLine) {
    const close = lines[section.closeLine], before = close.slice(0, section.closeColumn).trimEnd();
    const added = `${before}${before.endsWith('{') ? ' ' : '  '}${name} ${value} ${close.slice(section.closeColumn)}`;
    if (added.length <= maxLine) { out[section.closeLine] = added; return out; }
    return broken(lines, section, name, value);
  }
  const indent = `${indentOf(lines, section)}  `, close = lines[section.closeLine];
  if (close.slice(0, section.closeColumn).trim() === '') { out.splice(section.closeLine, 0, `${indent}${name} ${value}`); return out; }
  out[section.closeLine] = `${close.slice(0, section.closeColumn).trimEnd()}  ${name} ${value} ${close.slice(section.closeColumn)}`;
  return out;
}

function broken(lines, section, name, value) {
  const raw = lines[section.line], indent = indentOf(lines, section), open = raw.indexOf('{', section.column);
  let written = false;
  const items = section.params.map((p) => {
    const column = raw.lastIndexOf(p.name, p.valueColumn);
    if (p.name === name) written = true;
    return { column, text: `${p.name} ${p.name === name ? value : p.value}` };
  });
  items.push(...section.sections.map((c) => ({ column: c.column, text: raw.slice(c.column, c.closeColumn + 1) })));
  if (!written) items.push({ column: Number.MAX_SAFE_INTEGER, text: `${name} ${value}` });
  const block = [raw.slice(0, open + 1).trimEnd(), ...items.sort((a, b) => a.column - b.column).map((x) => `${indent}  ${x.text}`), `${indent}}${raw.slice(section.closeColumn + 1)}`];
  return [...lines.slice(0, section.line), ...block, ...lines.slice(section.line + 1)];
}

/**
 * The braces a line opens (positive) or closes (negative); text in quotes and a comment do not count, and \" does not end a text. The twin of Inside.Balance in
 * src/Ample.Language/SpreadText.cs; both are held to the songs in spec-tests/one-line-block/cases.json.
 */
export function braceBalance(line) {
  let n = 0, quoted = false;
  for (let i = 0; i < line.length; i++) {
    const c = line[i];
    if (escapes(line, i, quoted)) i++;
    else if (c === '"') quoted = !quoted;
    else if (!quoted && c === '#' && (i === 0 || isSpace(line[i - 1]))) break;
    else if (!quoted && c === '{') n++;
    else if (!quoted && c === '}') n--;
  }
  return n;
}

/**
 * The block a line is in, for the readers in the browser that walk the lines of a song: the outermost header that is still open at that line, so a section
 * inside a block (voice kick {) is never taken for a block. isHeader(line) says whether a line is a block header. Gives the line index of the header or -1.
 */
export function enclosingHeader(lines, at, isHeader) {
  let depth = 0, open = -1;
  for (let i = 0; i <= at && i < lines.length; i++) {
    if (depth === 0 && isHeader(lines[i])) open = i;
    if (i === at) break;
    depth = Math.max(0, depth + braceBalance(lines[i]));
    if (depth === 0) open = -1;
  }
  return open;
}

/** A section tree as the shared corpus writes it. */
export const shapeOf = (s) => ({
  kind: s.kind, label: s.label, path: s.path, line: s.line, closeLine: s.closeLine,
  params: s.params.map((p) => [p.name, p.value, p.line, p.valueColumn]), sections: s.sections.map(shapeOf),
});
