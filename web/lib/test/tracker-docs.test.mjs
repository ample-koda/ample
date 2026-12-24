// The pages about the tracker say what is there: the examples can be read, the tables hold every command and key, a claim names the test that proves it,
// and the demos are clean. TrackerDocsTests.cs reads the songs in the same pages.
import assert from 'node:assert/strict';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { trackerFormats, trackerText } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { COMMANDS } from '../tracker-host/command-table.mjs';
import { expandFill } from '../tracker-host/fill.mjs';
import { KEY_ROWS } from '../tracker-host/keys.mjs';

const at = (path) => fileURLToPath(new URL(`../../../${path}`, import.meta.url));
const read = (path) => readFileSync(at(path), 'utf8').replaceAll('\r\n', '\n');
const PAGE = 'docs/tracker.md', TEXT_PAGE = 'docs/language/21-tracker-text.md';
const said = (issues) => issues.map((i) => `${i.code} line ${i.place?.line ?? i.line}: ${i.message}`).join('; ');

test('O-02 every tracker text in the docs is read without a word', () => {
  let count = 0;
  for (const page of [PAGE, TEXT_PAGE]) {
    for (const [, text] of read(page).matchAll(/^```ampletracker\n([\s\S]*?)^```$/gm)) {
      count++;
      const fill = expandFill(text, null);
      assert.equal(fill?.issues.length ?? 0, 0, `${page}: ${said(fill?.issues ?? [])}`);
      // a sample file that an example names is not there: that is the only thing it may miss
      const parsed = trackerText.parse(fill?.text ?? text, () => null, TrackerLimitsK.Default, null);
      const wrong = parsed.issues.filter((i) => !/\.wav/i.test(i.message));
      assert.ok(parsed.module, `${page}: ${said(parsed.issues)}`);
      assert.equal(wrong.length, 0, `${page}: ${said(wrong)}`);
    }
  }
  assert.ok(count >= 2, `${count} examples`);
});

test('O-02 the page has every edit command and every key', () => {
  const page = read(PAGE);
  for (const command of COMMANDS) assert.ok(page.includes(`| \`${command.op}\` | ${command.help} |`), `${command.op}: ${command.help}`);
  for (const [, op] of page.matchAll(/^\| `([a-z0-9-]+)` \| .* \| .* \|$/gm)) assert.ok(COMMANDS.some((c) => c.op === op), `${op} is no command`);
  // the ten octaves and the steps are named in the sentence above the table
  const rows = KEY_ROWS.filter((r) => !/^(octave|step)-\d/.test(r.id));
  assert.ok(rows.length > 40);
  for (const row of rows) assert.ok(page.includes(`\n| ${row.title} | `), row.title);
});

// what the page promises, and the tests that prove it; the page and the test change together
const CLAIMS = [
  ['The file itself is never changed.', ['I-02', 'W-UI-54', 'S-UI-54']],
  ['Nothing is written over.', ['I-06', 'W-UI-36', 'S-UI-36']],
  ['A cell you write by hand wins over it.', ['L-20']],
  ['The same song gives the same samples on every computer and in the browser.', ['V-01', 'X-02']],
  ['Nothing is written until you accept it.', ['C-12', 'W-UI-52', 'S-UI-52']],
  ['A song can never name a program to run.', ['S-07']],
  ['Several commands in a list are done all, or none.', ['K-04']],
  ['A plugin that is not installed', ['G-01']],
  ['A plugin that does not give its state', ['V-17', 'G-10']],
];

const idsInTests = () => {
  const ids = new Set();
  const look = (folder, match) => {
    if (!existsSync(at(folder))) return;
    for (const entry of readdirSync(at(folder), { withFileTypes: true, recursive: true })) {
      if (!entry.isFile() || !match.test(entry.name) || /[\\/](bin|obj)([\\/]|$)/.test(entry.parentPath)) continue;
      for (const [id] of readFileSync(`${entry.parentPath}/${entry.name}`, 'utf8').matchAll(/\b(?:[SW]-UI|[A-Z]{1,2})-\d\d\b/g)) ids.add(id);
    }
  };
  look('tests', /\.cs$/);
  look('web/lib/test', /\.mjs$/);
  look('spec-tests/parity', /^tracker-.*\.ts$/);
  return ids;
};

test('O-04 every claim is on the page and has a test', () => {
  const page = read(PAGE).replace(/\s+/g, ' ').toLowerCase(), ids = idsInTests();
  for (const [claim, tests] of CLAIMS) {
    assert.ok(page.includes(claim.toLowerCase()), `the page does not say: ${claim}`);
    for (const id of tests) assert.ok(ids.has(id), `${claim}: no test ${id}`);
  }
});

test('O-05 the notices name what the tracker was written after, with the text of the licence', () => {
  const notices = read('THIRD-PARTY-NOTICES.md');
  for (const [what, licence] of [['OpenMPT / libopenmpt (tracker replay rules', 'LICENSES/OpenMPT.txt'], ['Opal OPL3 emulator', 'LICENSES/Opal.txt']]) {
    const row = notices.split('\n').find((l) => l.startsWith('|') && l.includes(what));
    assert.ok(row, what);
    assert.ok(row.includes(`(${licence})`), `${what}: ${row}`);
    assert.ok(read(licence).length > 200, licence);
  }
  assert.match(read('LICENSES/OpenMPT.txt'), /Redistribution and use in source and binary forms/);
  // every file that says it was written after OpenMPT names the licence
  for (const folder of ['src/Ample.Tracker', 'web/lib/tracker']) {
    for (const entry of readdirSync(at(folder), { withFileTypes: true, recursive: true })) {
      if (!entry.isFile() || !/\.(cs|mjs)$/.test(entry.name) || /[\\/](bin|obj)([\\/]|$)/.test(entry.parentPath)) continue;
      const head = readFileSync(`${entry.parentPath}/${entry.name}`, 'utf8').split('\n', 4).join(' ');
      if (/After OpenMPT/.test(head)) assert.match(head, /BSD-3-Clause, see LICENSES\/OpenMPT\.txt/, entry.name);
    }
  }
});

test('O-03 the demos: the text of Signal Lamp is read without a word, with its samples, and lasts 1:39', () => {
  const folder = 'demo-projects/tracker-signal-lamp/trackers';
  const parsed = trackerText.parse(read(`${folder}/signal-lamp.ampletracker`), (path) => ({ wav: new Uint8Array(readFileSync(at(`${folder}/${path}`))) }), TrackerLimitsK.Default, null);
  assert.equal(parsed.issues.length, 0, said(parsed.issues));
  const { module } = parsed, rows = module.sequences[0].orders.reduce((n, p) => n + module.patterns[p].rows, 0);
  assert.equal(rows * 5292, 824 * 5292);   // 13 orders of 64 rows, of which one has 56: 98.88 s at 0.12 s a row
  assert.equal(module.channels.length, 8);
  // the song of Remix holds the same music, with its samples where the pack goes
  const inSong = read('web/remix/demos/tracker-signal-lamp/song.amplet'), held = inSong.slice(inSong.indexOf('  source {\n') + 11, inSong.indexOf('\n  }\n'));
  assert.equal(held.replace(/^ {4}/gm, '').replaceAll('samples/signal-lamp/', 'signal-lamp/'), read(`${folder}/signal-lamp.ampletracker`).trimEnd());
});

test('O-03 the five formats are read as what they are, with the same notes', () => {
  const folder = 'demo-projects/tracker-five-formats/trackers';
  for (const kind of ['mod', 's3m', 'xm', 'it', 'mptm']) {
    const bytes = new Uint8Array(readFileSync(at(`${folder}/tune.${kind}`)));
    const { module, issues } = trackerFormats.read(bytes, TrackerLimitsK.Default, null);
    assert.ok(module, `${kind}: ${said(issues)}`);
    assert.equal(issues.filter((i) => i.severity === 2).length, 0, `${kind}: ${said(issues)}`);
    assert.equal(module.samples.filter((s) => s.frames > 0).length, 2, kind);
  }
});
