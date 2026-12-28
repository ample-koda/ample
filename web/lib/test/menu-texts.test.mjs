// The names of the rows of the menus that have no plan of their own (step 13 of plan/web-menus) and of the project, file-tab, editor and message menus:
// every name has a help, no name has three dots in a row (the dots are one sign), no name says the name of another music program, and a row that takes
// something away stands last. The names are read from the code of the views: the string after `label:` in the call that opens a menu, or in a part of a file that builds one.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { hintOf, tidy } from '../thing-menu.mjs';

const app = (file) => readFileSync(new URL(`../../app/${file}`, import.meta.url), 'utf8');
const OPENERS = /\b(?:showMenu|openThingMenu|view\.menu|\.menu)\(/g;

// the files whose menus are read call by call (every `showMenu(` ... `)`)
const CALLS = ['history.js', 'branchmgr.js', 'tempo-lane.js', 'tempo-box.js', 'automation-editor.js', 'jam-lanes.js', 'keys-pads.js', 'sound-browser.js', 'panels.js',
  'libraryui.js', 'llama-avatar.js', 'miauw-avatar.js', 'filepicker.js', 'filepreview.js', 'pianoroll-lite.js', 'projectpanel.js', 'tracker/orders.js', 'tracker/heads.js'];
// parts of files that build a menu before the call: from the first text to the second
const PARTS = [
  ['transport-bar.js', 'const moreItems', '/** Switches between the pattern and the whole song'],
  ['tracker/view-commands.js', '  open(x, y) {', '/** The questions for Koda'],
  ['tabs.js', 'function tabItems', '/** A tab in a window of its own'],
  ['source.js', 'function messageItems', 'function renderProblems'],
  ['source.js', 'async function openEditorMenu', 'function silenceLintInSource'],
  ['playlist.js', 'function groupMenu', 'async function askName'],
  ['playlist.js', 'function laneClipMenu', 'function rangeBar'],
  ['studio/panels/rewind.js', 'canvas.oncontextmenu', 'showMenu(event'],
  ['studio/panels/autotune.js', 'canvas.oncontextmenu', 'showMenu(event'],
];
// calls of a file that is not all about menus: only the calls that hold this text
const ONLY = [['canvas.js', 'Delete link']];
const NAMES_OF_PROGRAMS = /\b(OpenMPT|FL Studio|Ableton|Cubase|Reaper|GarageBand|Bitwig|Renoise|FastTracker|ProTracker|MilkyTracker|Logic Pro|Pro Tools|Studio One)\b/i;

/** The text from an opening bracket to its closing one (strings and template texts kept whole). */
function balanced(text, from) {
  let depth = 0, quote = '';
  for (let i = from; i < text.length; i++) {
    const c = text[i];
    if (quote) { if (c === '\\') i++; else if (c === quote) quote = ''; else if (quote === '`' && c === '$' && text[i + 1] === '{') { i = balanced(text, i + 1).end; } continue; }
    if (c === '\'' || c === '"' || c === '`') quote = c;
    else if ('([{'.includes(c)) depth++;
    else if (')]}'.includes(c) && --depth === 0) return { text: text.slice(from, i + 1), end: i };
  }
  return { text: text.slice(from), end: text.length };
}

/** The string literals of an expression, a `${...}` as a star. */
function literals(expression) {
  const out = [];
  for (let i = 0; i < expression.length; i++) {
    const c = expression[i];
    if (c !== '\'' && c !== '"' && c !== '`') continue;
    let name = '', j = i + 1;
    for (; j < expression.length && expression[j] !== c; j++) {
      if (expression[j] === '\\') { name += expression[++j]; continue; }
      if (c === '`' && expression[j] === '$' && expression[j + 1] === '{') { name += '*'; j = balanced(expression, j + 1).end; continue; }
      name += expression[j];
    }
    out.push(name);
    i = j;
  }
  return out;
}

/** The labels after `label:` in a piece of code, in order: [{ names: [literal, ...] }]. */
function labelsIn(code) {
  const out = [];
  for (const found of code.matchAll(/\blabel:\s*/g)) {
    if (/\]\s*,\s*\{\s*$/.test(code.slice(0, found.index))) continue;   // the options of the call (the name of the menu for a screen reader), not a row
    let depth = 0, i = found.index + found[0].length;
    const start = i;
    for (let quote = ''; i < code.length; i++) {
      const c = code[i];
      if (quote) { if (c === '\\') i++; else if (c === quote) quote = ''; else if (quote === '`' && c === '$' && code[i + 1] === '{') i = balanced(code, i + 1).end; continue; }
      if (c === '\'' || c === '"' || c === '`') quote = c;
      else if ('([{'.includes(c)) depth++;
      else if (')]}'.includes(c)) { if (depth === 0) break; depth--; }
      else if (c === ',' && depth === 0) break;
    }
    out.push({ at: found.index, names: literals(code.slice(start, i)) });
  }
  return out;
}

const menus = [];   // { where, code }
for (const file of CALLS) {
  const text = app(file);
  for (const open of text.matchAll(OPENERS)) {
    const call = balanced(text, open.index + open[0].length - 1).text;
    if (/\blabel:/.test(call)) menus.push({ where: `${file}:${text.slice(0, open.index).split('\n').length}`, code: call, ordered: true });
  }
}
for (const [file, from, to] of PARTS) {
  const text = app(file);
  const a = text.indexOf(from), b = text.indexOf(to, a + 1);
  assert.ok(a >= 0 && b > a, `${file}: no part from "${from}" to "${to}"`);
  menus.push({ where: `${file}:${text.slice(0, a).split('\n').length}`, code: text.slice(a, b), ordered: false });
}
for (const [file, only] of ONLY) {
  const text = app(file);
  for (const open of text.matchAll(OPENERS)) {
    const call = balanced(text, open.index + open[0].length - 1).text;
    if (call.includes(only)) menus.push({ where: `${file}:${text.slice(0, open.index).split('\n').length}`, code: call, ordered: true });
  }
}

const names = menus.flatMap((m) => labelsIn(m.code).flatMap((l) => l.names.map((raw) => ({ where: m.where, raw, name: tidy(raw.replace(/^[✓●\s]+/, '')).name.trim() }))))
  .filter((n) => n.name.length > 0);

test('the menus of step 13 were found: a count that does not shrink by accident', () => {
  assert.ok(menus.length >= 30, `only ${menus.length} menus found`);
  assert.ok(names.length >= 150, `only ${names.length} names found`);
});

test('no name has three dots in a row: the dots are one sign', () => {
  assert.deepEqual(names.filter((n) => n.raw.includes('...')).map((n) => `${n.where} ${n.raw}`), []);
});

test('no name says the name of another music program', () => {
  assert.deepEqual(names.filter((n) => NAMES_OF_PROGRAMS.test(n.raw)).map((n) => `${n.where} ${n.raw}`), []);
});

test('every name has a help for the tooltip (MenuHints.txt or plain-hints.mjs)', () => {
  // a name that is only a star and a unit or a note name (a choice built from data) has nothing to say on its own
  const short = (name) => name.replaceAll('*', '').replace(/[\s()]/g, '').length < 4;
  const missing = names.filter((n) => !short(n.name) && !hintOf(n.name)).map((n) => `${n.where} ${n.name}`);
  assert.deepEqual([...new Set(missing)], []);
});

test('a row that takes something away stands last in its menu', () => {
  const away = /^(Delete|Drop|Remove|Unlink)\b/;
  const late = [];
  for (const m of menus.filter((x) => x.ordered)) {
    const labels = labelsIn(m.code).map((l) => l.names[0] ?? '');
    const first = labels.findIndex((l) => away.test(l));
    if (first >= 0 && labels.slice(first).some((l) => !away.test(l) && !/^(Fold|Unfold|Bring back)/.test(l))) late.push(`${m.where} ${labels.join(' | ')}`);
  }
  assert.deepEqual(late, []);
});
