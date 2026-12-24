// Reads the token table of the highlighters (spec/highlighting.json) with every word group filled in from the other files of spec/, and its colours worked out.
// tools/gen-highlighting.mjs writes the editors' files from it.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const root = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const read = (...parts) => fs.readFileSync(path.join(root, ...parts), 'utf8').replaceAll('\r\n', '\n');
const readJson = (...parts) => JSON.parse(read(...parts));

/** The templates of the tree; one that is not shipped ('!' lines of release-paths.txt) is left out, as in the help. */
export function templates() {
  const lines = fs.existsSync(path.join(root, 'release-paths.txt')) ? read('release-paths.txt').split('\n').map((l) => l.trim()) : [];
  const notShipped = lines.filter((l) => l.startsWith('!')).map((l) => l.slice(1));
  const shipped = (file) => !notShipped.some((p) => (p.endsWith('/') ? file.startsWith(p) : file === p));
  return fs.readdirSync(path.join(root, 'spec', 'templates')).filter((f) => f.endsWith('.json') && shipped(`spec/templates/${f}`))
    .map((f) => readJson('spec', 'templates', f)).sort((a, b) => (a.id < b.id ? -1 : 1));
}

/** The names of the sections of a block and of their options, at every depth. */
function optionNames(sections = []) {
  return sections.flatMap((s) => [s.kind, ...(s.options ?? []).map((o) => o.name), ...optionNames(s.sections)]);
}
const optionUnits = (sections = []) => sections.flatMap((s) => [...(s.options ?? []).map((o) => o.unit), ...optionUnits(s.sections)]);

/** What a "from" entry of a group stands for. */
function source(name, tokens, ops, blocks) {
  switch (name) {
    case 'templates': return blocks.flatMap((t) => [t.id, ...(t.aliases ?? [])]);
    case 'template-options': return blocks.flatMap((t) => optionNames(t.sections));
    case 'template-units': {
      const units = blocks.flatMap((t) => [...(t.parameters ?? []).flatMap((p) => [p.unit, ...(p.units ?? [])]), ...optionUnits(t.sections)]);
      return units.filter((u) => u && !u.includes(' ') && u !== 'bank');
    }
    case 'note-ops.operators': return ops.operators.map((o) => o.id);
    case 'note-ops.drumOps': return ops.drumOps.map((o) => o.id);
    case 'note-ops.functions': return ops.builtins.filter((b) => b.kind === 'function' || b.kind === 'method').map((b) => b.id);
    case 'note-ops.units': return [...ops.units.length, ...ops.builtins.filter((b) => b.kind === 'unit').map((b) => b.id)];
    case 'note-ops.types': return Object.keys(ops.types);
    case 'note-ops.scales': return ops.types.ScaleMode.values;
    case 'tokens.keywords': return tokens.keywords;
    case 'tokens.modules': return tokens.modules;
    default: {
      const group = /^tokens\.codeKeywords\.(\w+)$/.exec(name)?.[1];
      if (!group || !tokens.codeKeywords[group]) throw new Error(`spec/highlighting.json: unknown source "${name}"`);
      return tokens.codeKeywords[group];
    }
  }
}

const channels = (hex) => [1, 3, 5].map((at) => Number.parseInt(hex.slice(at, at + 2), 16));

/** The colour variables of a theme of the web editor (web/styles/tokens.css): AMPLE Studio and Visual Studio have the same colours. */
function variablesOf(selector) {
  const css = read('web', 'styles', 'tokens.css'), start = css.indexOf(`${selector} {`);
  if (start < 0) fail(`web/styles/tokens.css has no ${selector}`);
  return Object.fromEntries([...css.slice(start, css.indexOf('}', start)).matchAll(/--([\w-]+):(#[0-9a-f]{6})\b/gi)].map((m) => [m[1], m[2].toLowerCase()]));
}

/** A colour of the table ("data", "midi 60% acc") as the CSS of the web editor and as the hex value of a theme. */
export function colour(text, variables) {
  const [first, share, second] = text.split(' ');
  const css = (name) => (name.startsWith('#') ? name : `var(--${name})`);
  const hex = (name) => (name.startsWith('#') ? name : variables[name] ?? fail(`unknown colour "${name}"`));
  if (!second) return { css: css(first), hex: hex(first) };
  const part = Number.parseInt(share, 10) / 100, a = channels(hex(first)), b = channels(hex(second));
  const mixed = a.map((v, i) => Math.round(v * part + b[i] * (1 - part)).toString(16).padStart(2, '0')).join('');
  return { css: `color-mix(in srgb,${css(first)} ${share},${css(second)})`, hex: `#${mixed}` };
}
function fail(message) { throw new Error(`spec/highlighting.json: ${message}`); }

/** The whole table: kinds with their colours, groups with their words (sorted, each once). */
export function highlightTable() {
  const spec = readJson('spec', 'highlighting.json'), tokens = readJson('spec', 'tokens.json'), ops = readJson('spec', 'note-ops.json'), blocks = templates();
  const dark = variablesOf(':root'), light = variablesOf(':root[data-theme="light"]');
  const kinds = spec.kinds.map((k) => ({ ...k, ...colour(k.colour, dark), light: colour(k.colour, light).hex }));
  if (new Set(kinds.map((k) => k.id)).size !== kinds.length) fail('a kind is listed twice');
  const groups = Object.fromEntries(Object.entries(spec.groups).map(([name, g]) =>
    [name, { doc: g.doc, words: [...new Set([...(g.from ?? []).flatMap((f) => source(f, tokens, ops, blocks)), ...(g.words ?? [])])].sort() }]));
  return { kinds, groups };
}
