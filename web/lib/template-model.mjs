// The templates of a project (plan templates-library T06): a piece of song source (blocks and the links between them) with a few settings, kept as a JSON
// file in the project's templates folder. Here is what the pages read from a source and from a template file; every edit (taking blocks out of a song, making
// and filling in settings, adding to a song) is a rule in src/Ample.Language/SongEdits/TemplateEdits.cs. @ample:templates

import { HEADER_TAIL } from './block-header.mjs';
import { songOverLines } from './one-line-block.mjs';

const HEADER = new RegExp(String.raw`^([A-Za-z][\w-]*)\s+([A-Za-z][\w-]*)` + HEADER_TAIL);
const PLACED = new RegExp(String.raw`^[A-Za-z][\w-]*\s+[A-Za-z][\w-]*` + HEADER_TAIL + String.raw`[^{]*?\bat\s+(\d{1,6})`);
const count = (line, ch) => line.split(ch).length - 1;

const linesOf = (text) => String(text ?? '').replaceAll('\r\n', '\n').split('\n');

/** Where the blocks of a song are: [{ type, name, start, end }] with the 0-based first and last line of each (a block ends at the line where its braces are closed). */
export function blockRanges(text) {
  const lines = linesOf(text);
  const out = [];
  for (let i = 0; i < lines.length; i++) {
    const header = !/^\s/.test(lines[i]) ? HEADER.exec(lines[i]) : null;
    if (!header) continue;
    let depth = count(lines[i], '{') - count(lines[i], '}');
    let end = i;
    while (depth > 0 && end + 1 < lines.length) { end++; depth += count(lines[end], '{') - count(lines[end], '}'); }
    out.push({ type: header[1], name: header[2], start: i, end });
    i = end;
  }
  return out;
}

/** The bar where the first placed block starts, 1 when nothing is placed: the bar a template goes to is where this one comes. */
export function firstBar(source) {
  const bars = linesOf(source).map((line) => PLACED.exec(line)).filter(Boolean).map((m) => Number(m[1]));
  return bars.length ? Math.min(...bars) : 1;
}

/** Which values of the blocks could become settings: [{ block, param, value }] from the lines "  param value" inside each block, each parameter of a block once (TemplateEdits.Values is the twin). */
export function adjustableValues(source) {
  source = songOverLines(source);   // the settings of a block on one line too (TemplateEdits.Values)
  const lines = linesOf(source);
  const out = [];
  for (const range of blockRanges(source)) {
    for (let i = range.start + 1; i < range.end; i++) {
      const m = /^\s+([a-z_][\w-]*)\s+(\S.*)$/i.exec(lines[i]);
      if (!m || /^(from|notes|note|melody)\b/.test(m[1]) || m[2].includes('{')) continue;
      if (!out.some((v) => v.block === range.name && v.param === m[1])) out.push({ block: range.name, param: m[1], value: m[2].trim() });
    }
  }
  return out;
}

/** The blocks of some source and whether each is on now (a block is off when its header has the flag disabled): [{ block, on }]. Only blocks whose header ends with an opening brace can be switched. */
export function switchableBlocks(source) {
  source = songOverLines(source);
  const lines = linesOf(source);
  return blockRanges(source).filter((r) => /\{\s*$/.test(lines[r.start])).map((r) => ({ block: r.name, on: !/\sdisabled\b/.test(lines[r.start].replace(/\{\s*$/, '')) }));
}

const wordOf = (value) => (typeof value === 'string' ? value : '');
// a file that was written by hand may give a number as the default
const textOf = (value) => (value === null || value === undefined || typeof value === 'object' ? '' : String(value));

/**
 * The settings of a template as they are asked: `off` is the text that stands for off when the setting is a switch (" disabled" when the file does not say), else
 * null, and `on` tells whether a switch starts on.
 */
export const readSettings = (template) => (Array.isArray(template?.settings) ? template.settings : []).map((s) => {
  const value = textOf(s.default), off = s.kind === 'switch' ? wordOf(s.off) || ' disabled' : null;
  return { name: wordOf(s.name), label: wordOf(s.label) || wordOf(s.name), default: value, off, on: off === null ? null : !['off', 'disabled', off.trim() || 'off'].includes(value.trim()) };
});

/** The blocks of a template that one can listen to: the master when it has one, else every block of it (three sample blocks: three to pick from). */
export function templateEndpoints(source) {
  const blocks = blockRanges(source), master = blocks.filter((b) => b.type === 'master');
  return (master.length ? master : blocks).map((b) => b.name);
}

export const templateId = (name) => String(name ?? '').toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '') || 'template';

/** A template as it is kept in the file. */
export const makeTemplate = ({ name, say = '', tags = [], source, settings = [] }) => ({ format: 1, id: templateId(name), name: String(name).trim(), say, tags, source: linesOf(source).join('\n'), settings });

/** What is wrong with a template read from a file ([] when it is fine). */
export function templateProblems(t) {
  const out = [];
  if (!t || typeof t !== 'object') return ['not an object'];
  if (t.format !== 1) out.push('format must be 1');
  if (!/^[a-z0-9-]+$/.test(String(t.id ?? ''))) out.push('id must be letters, digits and -');
  if (!String(t.name ?? '').trim()) out.push('name is empty');
  if (!String(t.source ?? '').trim()) out.push('source is empty');
  if (!Array.isArray(t.settings ?? [])) out.push('settings must be a list');
  const settings = Array.isArray(t.settings) ? t.settings : [];
  for (const s of settings) if (!s || !/^[\w-]+$/.test(String(s.name ?? ''))) out.push('a setting has no name');
  const used = new Set([...String(t.source ?? '').matchAll(/\{\{([\w-]+)\}\}/g)].map((m) => m[1]));
  for (const key of used) if (!settings.some((s) => s?.name === key)) out.push(`{{${key}}} has no setting`);
  return out;
}
