// The edits of the opl panel on the text of a song: a value of an operator, the connection, a preset, or the bytes of a whole sound. Each answers { lines } or { error }. The twin of
// src/Ample.Serendipity/Tracker/OplEditing.cs; both are compared with spec-tests/opl/editing.json. @ample:opl
import { asLines, onLines } from '../one-line-block.mjs';
import { blockSections } from '../synth-editing.mjs';
import { setOption } from '../sections.mjs';
import { oplPatchesGet, oplPatchesWith } from '../tracker/foundations/opl-patch.mjs';
import { OPL_FLAGS, OPL_NUMBERS, oplConnectionOf, oplFromHex, oplPart, oplPreset, oplToHex } from './opl-sound.mjs';

const indentOf = (line) => line.length - line.trimStart().length;
const plain = (value) => String(value ?? '').trim().replace(/^"(.*)"$/s, '$1').trim();
const SHARED = 'shares its line with other text: change it in the source.';
const NO_LINES = 'The block has no closing line of its own: change it in the source.';
const withoutText = (line) => line.replace(/"[^"]*"/g, (text) => '"'.repeat(text.length));

// the comment at the end of a line, with the space before it
function commentOf(line) {
  const at = withoutText(line).search(/\s+#/);
  return at < 0 ? '' : line.slice(at);
}

// the line of the closing brace of the block, or -1 (also for a block on one line)
function closeOf(lines, header) {
  if (withoutText(lines[header]).includes('}')) return -1;
  const base = indentOf(lines[header]);
  for (let i = header + 1; i < lines.length; i++) if (lines[i].trimStart().startsWith('}') && indentOf(lines[i]) <= base) return i;
  return -1;
}

// the lines of the options `file` and `preset` of the block itself: { name: index }
function optionLines(lines, header, close, sections) {
  const found = {};
  for (let i = header + 1; i < close; i++) {
    if (sections.some((s) => s.line <= i && i <= s.closeLine)) continue;
    const m = /^\s*(file|preset)\s+(?=\S)/.exec(lines[i]);
    if (m) found[m[1]] = i;
  }
  return found;
}

/** Writes options of a section, which is made at the end of the block when it is not there: { lines } or { error }. */
export function setOplOptions(lines, header, kind, label, values) {
  if (asLines(lines, header).spread) return onLines(lines, header, (l) => setOplOptions(l, header, kind, label, values));
  let now = lines;
  for (const [name, value] of values) {
    const section = blockSections(now, header).find((s) => s.kind === kind && (label === null || s.label === label));
    if (section) { now = setOption(now, section, name, value, undefined, header); continue; }
    const close = closeOf(now, header);
    if (close < 0) return { error: NO_LINES };
    const line = `${' '.repeat(indentOf(now[header]) + 2)}${kind}${label === null ? '' : ` ${label}`} { ${name} ${value} }`;
    now = [...now.slice(0, close), line, ...now.slice(close)];
  }
  return { lines: now };
}

/** Whether the sound of the block comes from its `file`: op sections are then not allowed. */
export function oplHasFile(lines, header) {
  lines = asLines(lines, header).lines;
  return optionLines(lines, header, closeOf(lines, header), blockSections(lines, header)).file !== undefined;
}

/** Sets one value of the chip. patch is the sound the block has now; field a name of OplPatches.Fields. */
export function setOplField(lines, header, patch, field, value) {
  if (asLines(lines, header).spread) return onLines(lines, header, (l) => setOplField(l, header, patch, field, value));
  if (field === 'feedback') return setOplOptions(lines, header, 'voice', null, [['feedback', String(value)]]);
  if (field === 'additive' || field === 'additive2') return setOplConnection(lines, header, oplConnectionOf(oplPatchesWith(patch, field, value)));
  if (oplHasFile(lines, header)) return writeSound(lines, header, `file "${oplToHex(oplPatchesWith(patch, field, value))}"`, null);
  const n = [1, 2, 3, 4].find((i) => field.startsWith(oplPart(i)) && field.length > oplPart(i).length), word = n && field.slice(oplPart(n).length);
  const option = OPL_NUMBERS.find(([, name]) => name === word)?.[0], flag = OPL_FLAGS.includes(word);
  if (!option && !flag) return { error: `${field} is not a value of the opl block.` };
  return setOplOptions(lines, header, 'op', String(n), [[option ?? word, flag ? (value ? 'on' : 'off') : String(value)]]);
}

/** Sets how the operators are joined. The sections of operators 3 and 4 go when two operators are left, and so does a number of voices that four do not have. */
export function setOplConnection(lines, header, word) {
  if (asLines(lines, header).spread) return onLines(lines, header, (l) => setOplConnection(l, header, word));
  const four = word.startsWith('4op');
  let now = lines;
  if (!four) {
    const taken = withoutSections(now, header, (s) => s.kind === 'op' && ['3', '4'].includes(s.label));
    if (taken.error) return taken;
    now = taken.lines;
  }
  const voice = blockSections(now, header).find((s) => s.kind === 'voice'), voices = Number(plain(voice?.params.find((p) => p.name === 'voices')?.value));
  return setOplOptions(now, header, 'voice', null, [['connection', word], ...(four && voices > 9 ? [['voices', '9']] : [])]);
}

/** Gives the block a preset: its file and its op sections go. */
export function setOplPreset(lines, header, name) {
  if (asLines(lines, header).spread) return onLines(lines, header, (l) => setOplPreset(l, header, name));
  const patch = oplPreset(name);
  return patch ? writeSound(lines, header, `preset ${name}`, patch) : { error: `There is no preset ${name}.` };
}

/** Gives the block the bytes of a sound: its preset and its op sections go. */
export function setOplBytes(lines, header, patch) {
  if (asLines(lines, header).spread) return onLines(lines, header, (l) => setOplBytes(l, header, patch));
  return oplFromHex(oplToHex(patch)) ? writeSound(lines, header, `file "${oplToHex(patch)}"`, patch) : { error: 'This is not an FM sound.' };
}

function withoutSections(lines, header, goes) {
  let now = lines;
  for (;;) {
    const s = blockSections(now, header).find(goes);
    if (!s) return { lines: now };
    if (now[s.line].slice(0, s.column).trim() || now[s.closeLine].slice(s.closeColumn + 1).trim()) return { error: `${s.path} ${SHARED}` };
    now = [...now.slice(0, s.line), ...now.slice(s.closeLine + 1)];
  }
}

// `written` is the one line that says where the sound comes from. With a patch, the op sections go and what the voice section says of the sound follows it.
function writeSound(lines, header, written, patch) {
  let now = lines;
  if (patch) {
    const taken = withoutSections(now, header, (s) => s.kind === 'op');
    if (taken.error) return taken;
    now = taken.lines;
    const voice = blockSections(now, header).find((s) => s.kind === 'voice'), has = (name) => voice?.params.some((p) => p.name === name);
    const four = patch.bytes.length >= 24, most = four ? 9 : 18, voices = Number(plain(voice?.params.find((p) => p.name === 'voices')?.value));
    const follow = [
      ...(has('connection') ? [['connection', oplConnectionOf(patch)]] : []), ...(has('feedback') ? [['feedback', String(oplPatchesGet(patch, 'feedback'))]] : []),
      ...(voices > most ? [['voices', String(most)]] : []),
    ];
    const followed = setOplOptions(now, header, 'voice', null, follow);
    if (followed.error) return followed;
    now = followed.lines;
  }
  const close = closeOf(now, header);
  if (close < 0) return { error: NO_LINES };
  const found = optionLines(now, header, close, blockSections(now, header)), at = found.file ?? found.preset;
  if (Object.values(found).some((i) => withoutText(now[i]).slice(0, now[i].length - commentOf(now[i]).length).includes(';'))) return { error: `The sound ${SHARED}` };
  const out = [...now];
  if (at === undefined) out.splice(header + 1, 0, ' '.repeat(indentOf(now[header]) + 2) + written);
  else out[at] = now[at].slice(0, indentOf(now[at])) + written + commentOf(now[at]);
  return { lines: at === undefined ? out : out.filter((_, i) => i === at || !Object.values(found).includes(i)) };
}
