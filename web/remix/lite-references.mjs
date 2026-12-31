// Changes the files that a text of a package names, and nothing else: the twin of src/Ample.Language/FileReferences.cs. Both read the examples of spec-tests/package-names/cases.json.
// A word is a file only where the language reads a file: the value of a setting that names one, an import, a module after `use`, or a value that is exactly the path.
// A comment, a title, a text in quotes and a connection (-> audio) stay as they are.

import { blankBlocks } from '../lib/doc-comments.mjs';
import { escapesFrom4 } from '../lib/quotes.mjs';

/** The settings and section options that name a file or a folder of sounds. */
export const SETTINGS = new Set(['file', 'files', 'set', 'kit', 'fallback', 'source', 'sample', 'samples', 'table', 'tuning', 'map', 'voice_sample', 'wavetable-bank', 'terrain', 'six-op-bank',
  'source-file', 'variant-file']);
/** The words before a title or a text of the person, which is never a file, also not when it reads like one. */
export const TITLES = new Set(['composition', 'project', 'title', 'section', 'label', 'text']);
/** The files whose text names files. */
export const namesFiles = (path) => /\.(amplet|amplec|ampleseq|ampletracker)$/i.test(path);

const W = '\\p{L}\\p{M}\\p{Nd}\\p{Pc}';
const FIRST = new RegExp(`^\\s*([A-Za-z][${W}.-]*)(?=\\s|$)\\s*`, 'u'), PLAIN = new RegExp(`^[${W}-]+(?:/[${W}-]+)*$`, 'u');
const USE = new RegExp(`^(\\s*use\\s+)("[^"]+"|[${W}-]+(?:/[${W}-]+)*)(?:@\\S+)?\\s+as\\s`, 'u'), IMPORT = /^(\s*import\s+)("[^"]+"|\S+)/u;
const TOKENS = /"[^"]+"|[^\s",=]+/gu, PAIRS = new RegExp(`(?<=\\s|^)([${W}-]+)=("[^"]*"|\\S+)`, 'gu'), LETTER = /[\p{L}\p{Nd}]/u;

const bareOf = (value) => (value.length > 1 && value.startsWith('"') && value.endsWith('"') ? value.slice(1, -1) : value);
const hasExtension = (path) => /\.[^./]+$/.test(path);

/** The text of a line without the comment at its end (Comments.WithoutTrailing). */
function code(line) {
  let quoted = false;
  for (let k = 0; k < line.length; k++) {
    if (escapesFrom4(line, k, quoted)) { k++; continue; }
    if (line[k] === '"') quoted = !quoted;
    else if (!quoted && line[k] === '#' && !(k > 0 && LETTER.test(line[k - 1]))) return line.slice(0, k).trimEnd();
  }
  return line;
}

/** What lies between braces and semicolons outside quotes, with the sign that ends each. */
function* statements(line) {
  let start = 0, quoted = false;
  for (let i = 0; i < line.length; i++) {
    if (escapesFrom4(line, i, quoted)) { i++; continue; }
    if (line[i] === '"') quoted = !quoted;
    if (quoted || !'{};'.includes(line[i])) continue;
    yield [start, i, line[i]];
    start = i + 1;
  }
  yield [start, line.length, '\n'];
}

/**
 * The text with the new names of its files.
 * @param {string} text
 * @param {Map<string, string>} names What the text says, and what it must say; a folder stands for a set of sounds.
 * @param {number} maxGrowth The most characters that may be added in all.
 */
export function renamed(text, names, maxGrowth = Infinity) {
  if (names.size === 0) return text;
  const lengths = new Set([...names.keys()].map((old) => old.length)), lines = text.split('\n'), blanked = blankBlocks(text).text.split('\n');
  const maps = [];   // for every open brace, whether it is the value of a setting that names files (map { ... })
  let grown = 0;

  // what a word becomes: the whole word, or the file of a word that says more after it (a.wav:3)
  function changed(word, folders) {
    for (let length = word.length; length > 0; length--) {
      if (!lengths.has(length) || (length < word.length && /[A-Za-z0-9_-]/.test(word[length]))) continue;
      const part = word.slice(0, length), rest = word.slice(length);
      // samples/kit.kick is a sound of the folder samples/kit, and so is samples/kit/kick; samples/kit/kick.wav is a file with a place of its own
      if (/^[./]/.test(rest) && (!folders || hasExtension(part) || /\.(wav|flac|sf2|sf3|sfz)$/.test(rest))) continue;
      if (!names.has(part)) continue;
      return !folders && !hasExtension(part) ? null : { length, now: names.get(part) };
    }
    return null;
  }

  // a module or component file is named without its folder and extension; the new place is written whole
  function moved(name, extension) {
    const file = name.toLowerCase().endsWith(extension) ? name : name + extension;
    const place = [file, `components/${file}`, `modules/${file}`, `templates/${file}`].find((p) => names.has(p));
    if (place === undefined) return null;
    const now = names.get(place);
    return now.toLowerCase().endsWith(extension) ? now.slice(0, -extension.length) : now;
  }

  function statement(said, start, inMap, edits) {
    const use = USE.exec(said), brought = use ? null : IMPORT.exec(said);
    if (use) {
      const now = moved(use[2].replaceAll('"', ''), '.module');
      if (now !== null) edits.push([start + use[1].length, use[2].length, PLAIN.test(now) ? now : `"${now}"`]);
    } else if (brought) {
      const now = moved(brought[2].replaceAll('"', ''), '.amplec');
      if (now !== null) edits.push([start + brought[1].length, brought[2].length, `"${now}"`]);
      return;
    }
    const first = FIRST.exec(said);
    if (!first || (!inMap && TITLES.has(first[1]))) return;
    const from = inMap ? 0 : first[0].length, files = inMap || SETTINGS.has(first[1]), value = said.slice(from), bare = bareOf(value.trim());
    // a value that is the path itself, also of a setting with another name (a module or a component gives its parameters any name)
    const whole = bare.length > 0 ? changed(bare, files || bare.includes('/')) : null;
    if (whole?.length === bare.length && bare.length > 0) { edits.push([start + from + value.indexOf(bare), whole.length, whole.now]); return; }
    if (files) {
      for (const token of value.matchAll(TOKENS)) {
        const word = bareOf(token[0]), to = changed(word, true);
        if (to) edits.push([start + from + token.index + (word.length === token[0].length ? 0 : 1), to.length, to.now]);
      }
      return;
    }
    // the settings of a line with name=value (a channel of a sequence)
    for (const pair of value.matchAll(PAIRS)) {
      const to = changed(pair[2].replace(/^"+|"+$/g, ''), SETTINGS.has(pair[1]));
      if (to) edits.push([start + from + pair.index + pair[1].length + 1 + (pair[2].startsWith('"') ? 1 : 0), to.length, to.now]);
    }
  }

  for (let i = 0; i < lines.length; i++) {
    const line = code(blanked[i]), edits = [];
    if (line.length === 0) continue;
    for (const [start, end, stop] of statements(line)) {
      const said = line.slice(start, end);
      if (said.length > 0) statement(said, start, maps.at(-1) === true, edits);
      if (stop === '{') maps.push(FIRST.exec(said)?.[1] === 'map');
      if (stop === '}') maps.pop();
    }
    if (edits.length === 0) continue;
    let now = '', done = 0;
    for (const [at, length, put] of edits.sort((a, b) => a[0] - b[0])) {
      grown += put.length - length;
      if (grown > maxGrowth) throw new Error('the new names of the files make a text of it far longer than it was.');
      now += lines[i].slice(done, at) + put;
      done = at + length;
    }
    lines[i] = now + lines[i].slice(done);
  }
  return lines.join('\n');
}
