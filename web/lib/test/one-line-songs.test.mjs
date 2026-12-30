// Every song of the repository with its blocks on one line, read by the web code (#3570): the spread text is the song as it was, and every place in it leads back. Which blocks
// can stand on one line is decided here from the text alone, not by the reader: a block that the reader does not know is a failure with its name, never a silent skip.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { asLines, readOneLine, spreadSong } from '../one-line-block.mjs';

const ROOT = path.join(path.dirname(fileURLToPath(import.meta.url)), '../../..');
const FOLDERS = ['content', 'demos', 'docs', 'spec', 'spec-tests', 'tests'];
// what starts a line with a brace and is no block: these keep their lines and are not counted
const NO_BLOCK = new RegExp('^(ample|blob|component|composition|dynamic|embedded|error|features|group|helper|import|layout|let|lint|module|private|'
  + 'process|project|property|settings|strict|timeline|type|ui|view)\\b');
const OWN_TEXT = /^(sequence|source|pattern|notes|scratch)\b[^{]*\{/;

function* songs(folder) {
  let entries = [];
  try { entries = readdirSync(folder, { withFileTypes: true }); } catch { return; }   // a folder that a copy of the repository does not have
  for (const e of entries) {
    if (e.name === 'bin' || e.name === 'obj' || e.name === 'node_modules' || e.name === 'invalid') continue;
    const at = path.join(folder, e.name);
    if (e.isDirectory()) yield* songs(at);
    else if (e.name.endsWith('.amplet')) yield at;
  }
}

// a text without what stands in quotes
const bare = (line) => line.replace(/"(?:[^"\\]|\\.)*"?/g, '""');

/** Why these lines of a body cannot stand on one line, or null: the rules of docs/language/03-syntax.md, read from the text. */
function keepsItsLines(body) {
  for (const line of body) {
    const text = bare(line.trim());
    if (/(^|[^A-Za-z0-9])#(?![0-9A-Fa-f]{6}\b)/.test(text) || text.includes('/*')) return 'a comment between the braces';
    if (OWN_TEXT.test(text)) return 'a body with a text of its own';
    const opens = (text.match(/[{([]/g) ?? []).length, closes = (text.match(/[})\]]/g) ?? []).length;
    if (opens !== closes) return 'a section or a bracket over several lines';
    if (/^\|>/.test(text)) return 'a value over several lines';
    if ((line.match(/(?<!\\)"/g) ?? []).length % 2) return 'a text over several lines';
    if (/ {2,}[A-Za-z]/.test(text) && !/\{.* {2,}[A-Za-z].*\}/.test(text)) return 'a line with several settings';
    if (/;(\s|$)/.test(text)) return 'a line with several settings';
    if (/^[Xx.\d|@\s-]+$/.test(text) || !/^[A-Za-z]/.test(text)) return 'a line that is no setting';
  }
  return null;
}

// no song of the repository has a block with an indent or a type with a version (#3610 read both wrong, and its song test was green): every song is played in those forms too
const FORMS = {
  'as written': { indent: '', header: (h) => h },
  indented: { indent: '  ', header: (h) => h },
  'with a version': { indent: '', header: (h) => h.replace(/^([\w./-]+)(?=\s)/, (type) => (type === 'use' ? type : `${type}@^1.2`)) },
  // every block stands after a text with an odd number of quotes (#3619 lost all the blocks after such a line)
  'after a text with an escaped quote': { indent: '', header: (h) => h, before: ['speech said { text "He said \\"hello"; gain 2 }', 'speech said {\n  text "He said \\"hello"\n  gain 2\n}'] },
};

/** The song with every block that can on one line: { text, several, blocks: [{ header, line }], kept: Map(reason -> headers) }. */
function fold(source, form) {
  const lines = source.split('\n'), one = [], several = [], blocks = [], kept = new Map();
  let inside = null;   // the indent of a line with a brace that is no block: what is in it is not looked at
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i], indent = /^\s*/.exec(line)[0], text = line.trim();
    if (inside === null && text.endsWith('{') && /^[A-Za-z][\w./@^-]*\s+("|[^\s{])/.test(text) && !text.includes('#')) {
      const close = lines.findIndex((l, k) => k > i && l === `${indent}}`);
      if (NO_BLOCK.test(text)) inside = indent;
      else if (close < 0) kept.set('no brace of its own', [...(kept.get('no brace of its own') ?? []), text]);
      else if (close > 0) {
        const body = lines.slice(i + 1, close).filter((l) => l.trim()), why = keepsItsLines(body);
        if (why === null) {
          if (form.before) { one.push(form.before[0]); several.push(form.before[1]); }
          blocks.push({ header: text, line: one.length });
          const header = form.indent + indent + form.header(text);
          one.push(`${header} ${body.map((l) => l.trim()).join('; ')} }`.replace('{  }', '{ }'));
          several.push(header, ...body.map((l) => `${form.indent}${indent}  ${l.trim()}`), `${form.indent}${indent}}`);
        } else {
          kept.set(why, [...(kept.get(why) ?? []), text]);
          one.push(...lines.slice(i, close + 1));
          several.push(...lines.slice(i, close + 1));
        }
        i = close;
        continue;
      }
    } else if (inside !== null && line === `${inside}}`) inside = null;
    one.push(line);
    several.push(line);
  }
  return { text: one.join('\n'), several: several.join('\n'), blocks, kept };
}

for (const [form, change] of Object.entries(FORMS)) {
  test(`every song reads the same in the web code with its blocks on one line, ${form}; a block that is not read is named`, (t) => {
    const wrong = [], kept = new Map();
    let songsRead = 0, read = 0;
    for (const file of FOLDERS.flatMap((folder) => [...songs(path.join(ROOT, folder))])) {
      const source = readFileSync(file, 'utf8').replaceAll('\r\n', '\n');
      if (source.length > 60_000) continue;   // the long ones only repeat what the others have
      const name = path.relative(ROOT, file), song = fold(source, change);
      for (const [why, headers] of song.kept) kept.set(why, [...(kept.get(why) ?? []), ...headers.map((h) => `${name}: ${h}`)]);
      if (!song.blocks.length) continue;
      songsRead++;
      const faults = faultsOf(song);
      read += song.blocks.length;
      wrong.push(...faults.map((f) => `${name}${f}`));
    }
    t.diagnostic(`${read} blocks in ${songsRead} songs`);
    if (form === 'as written') for (const [why, headers] of kept) t.diagnostic(`${headers.length} keep their lines, ${why}:\n  ${headers.join('\n  ')}`);
    assert.equal(wrong.length, 0, `${wrong.length} faults\n${wrong.slice(0, 25).join('\n')}`);
    assert.ok(read > 900, `${read} blocks in ${songsRead} songs`);   // the public tree has fewer songs (1072 blocks)
  });
}

// what the web code reads wrong in a folded song, each with its line
function faultsOf(song) {
  const lines = song.text.split('\n'), missed = song.blocks.filter((b) => readOneLine(lines[b.line])?.problem !== null);
  if (missed.length) return missed.map((b) => `:${b.line + 1} is not read: ${lines[b.line].slice(0, 120)}`);
  const spread = spreadSong(song.text), want = song.several.split('\n');
  if (spread?.text !== song.several) {
    const have = (spread?.text ?? song.text).split('\n'), at = want.findIndex((l, k) => l !== have[k]);
    return [` is not spread at line ${at + 1}: want ${JSON.stringify(want[at])}, have ${JSON.stringify(have[at])}`];
  }
  // the way back: the first letter of every line of the spread text is the same letter in the song as written
  const faults = [];
  let offset = 0;
  for (const [k, line] of want.entries()) {
    const at = offset + line.length - line.trimStart().length;
    if (line.trim() && song.text[spread.offset(at)] !== song.several[at]) faults.push(`: line ${k + 1} of the spread text leads to another place`);
    offset += line.length + 1;
  }
  return faults;
}

test('a place in a block on one line leads to the same letter in the block over several lines, and back', () => {
  for (const line of ['synth x { release 200 ms; attack 5 ms }', 'synth x { osc 1 { wave saw }  release 200 ms }  # the pad',
    '  synth x { release 200 ms  attack 5 ms }   # soft', 'synth x { }  # empty']) {
    const song = ['# before', line, '# after'], at = asLines(song, 1), form = readOneLine(line);
    assert.ok(at.spread, line);
    const starts = [...form.items.map((s) => s.column), form.close, ...(form.comment ? [line.lastIndexOf(form.comment)] : [])];
    for (const column of starts) {
      const there = at.there(1, column), here = at.here(there.line, there.column);
      assert.equal(at.lines[there.line][there.column], line[column], `${line} at ${column}`);
      assert.deepEqual(here, { line: 1, column }, `${line} at ${column}, back`);
    }
  }
});
