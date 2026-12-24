// The models of the tracker editor in the browser: grid, keys, commands, panels, clipboard, search, wave, and the text around a module.
// The corpus spec-tests/tracker-ui is shared with TrackerEditorCorpusTests.cs.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readFileSync } from 'node:fs';
import { promptOf, subjectName } from '../koda-context.mjs';
import { trackerEdit, trackerText } from '../tracker/index.mjs';
import { TrackerLimitsK } from '../tracker/model/limits.mjs';
import { TrackerNote } from '../tracker/model/cell.mjs';
import { TrackerFormat } from '../tracker/model/enums.mjs';
import { doAction } from '../tracker-host/actions.mjs';
import { followNumbers, followPatches } from '../tracker-host/block-follow.mjs';
import { cellAt, letterHelp } from '../tracker-host/cells.mjs';
import { copyCells, copyForOpenMpt, pasteCells, pasteOverflow, readClipboard } from '../tracker-host/clipboard.mjs';
import { COMMANDS, PANELS } from '../tracker-host/command-table.mjs';
import { makeCommand, resizeQuestion, setPanelValue, unusedOf } from '../tracker-host/commands.mjs';
import { findEmbedded } from '../tracker-host/embedded-text.mjs';
import { expandFill } from '../tracker-host/fill.mjs';
import { findMatches, readFind, readReplace } from '../tracker-host/find-text.mjs';
import { frameOfRow, nextFrameOf, rowIndexAt, ticksLate } from '../tracker-host/follow.mjs';
import { gridLayout } from '../tracker-host/grid-layout.mjs';
import * as grid from '../tracker-host/grid-model.mjs';
import { FORBIDDEN, KEY_ROWS, SCHEMES, keyClashes, keyMeaning, keysOf } from '../tracker-host/keys.mjs';
import { KODA_PHRASES, kodaCells, kodaPlace, kodaTrackerSubject } from '../tracker-host/koda.mjs';
import { panelValues } from '../tracker-host/panel-values.mjs';
import { documentOfBlock, patched } from '../tracker-host/tracker-document.mjs';
import { dragLoop, dragPoint, snapToZero, waveFrameAt, waveFrom, waveWhole, waveZoom } from '../tracker-host/wave-model.mjs';
import { fixtureSample, moduleOfText } from './tracker-songs.mjs';

const corpus = (file) => JSON.parse(readFileSync(new URL(`../../../spec-tests/tracker-ui/${file}`, import.meta.url), 'utf8'));
const { texts, cases, status, layout } = corpus('grid.json');
const commands = corpus('commands.json');
const loaded = new Map();
function moduleFor(name, format) {
  const key = `${name} ${format}`;
  if (!loaded.has(key)) loaded.set(key, moduleOfText(`${texts[name].join('\n').replace('format it', `format ${format}`)}\n`).module);
  return loaded.get(key);
}
const SIGNS = { off: TrackerNote.Off, cut: TrackerNote.Cut, fade: TrackerNote.Fade };
const only = (next) => ({ next, command: null, status: '', notes: [] });

const DO = {
  move: (s, m, dx, dy, unit) => only(grid.move(s, m, dx, dy, unit)),
  extend: (s, m, dx, dy, unit) => only(grid.extend(s, m, dx, dy, unit)),
  click: (s, m, row, channel, column, more) => only(grid.click(s, m, { row, channel, column }, more)),
  more: (s, m) => only(grid.selectMore(s, m)),
  follow: (s, m, playing) => only(grid.following(s, m, playing)),
  key: grid.playKey,
  chord: grid.playChord,
  along: grid.playAlong,
  chordAlong: grid.playChordAlong,
  end: grid.endAlong,
  sign: (s, m, sign) => grid.writeSign(s, m, SIGNS[sign]),
  type: grid.typeKey,
  paste: pasteCells,
  overflow: pasteOverflow,
  action: (s, m, id) => doAction(id, s, m),
};

for (const c of cases) {
  test(c.name, () => {
    const module = moduleFor(c.text, c.format);
    let step = only(grid.gridState(c.start));
    for (const [what, ...args] of c.do) {
      step = DO[what](step.next, module, ...args);
      assert.ok(step, `${what} does nothing`);
    }
    for (const [name, value] of Object.entries(c.expect)) assert.deepEqual(step.next[name], value, name);
    assert.deepEqual(step.command, c.command);
    assert.equal(step.status, c.status);
    if (c.notes) assert.deepEqual(step.notes, c.notes);
    if (c.range) assert.deepEqual(grid.rangeOf(step.next), c.range);
  });
}

test('U-14 the status line and the words of a screen reader', () => {
  const module = moduleFor('grid', 'it');
  for (const c of status) {
    const state = grid.gridState(c.start);
    assert.ok(grid.spoken(state, module).startsWith(c.spoken), `${c.name}: ${grid.spoken(state, module)}`);
    assert.ok(grid.statusLine(state, module).startsWith(c.begins), `${c.name}: ${grid.statusLine(state, module)}`);
  }
});

test('U-14 every letter of every format has help or says that it is none', () => {
  for (const format of Object.values(TrackerFormat)) {
    for (const letter of '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ#\\') assert.ok(letterHelp(format, letter).length > 10, `${format} ${letter}`);
  }
  assert.match(letterHelp(TrackerFormat.Mod, 'Z'), /^MOD has no effect Z\.$/);
});

for (const c of layout) {
  test(c.name, () => {
    const l = gridLayout(c);
    assert.deepEqual([l.rowHeight, l.width, l.height], [c.rowHeight, c.width, c.rows * c.rowHeight]);
    for (const [row, channel, column, x, y, width, height] of c.boxes) {
      assert.deepEqual(l.boxOf({ row, channel, column }), { x, y, width, height });
      assert.deepEqual(l.placeAt(x, y), { row, channel, column });
    }
    for (const [x, y, row, channel, column] of c.points) assert.deepEqual(l.placeAt(x, y), { row, channel, column });
  });
}

test('U-15 every key of the corpus means what it says', () => {
  for (const [scheme, code, key, mods, column, means] of corpus('keys.json').keys) {
    const chord = { code, key, ctrl: mods.includes('c'), shift: mods.includes('s'), alt: mods.includes('a') };
    const m = keyMeaning(chord, scheme, grid.COLUMN_WORDS.indexOf(column));
    const text = m.command || (m.piano >= 0 ? `piano ${m.piano}` : m.character ? `type ${m.character}` : 'nothing');
    assert.equal(text, means, `${scheme}: ${mods} ${key} in ${column}`);
  }
});

test('U-15 no key starts two commands and none belongs to the browser', () => {
  for (const scheme of SCHEMES) {
    assert.deepEqual(keyClashes(scheme), []);
    for (const row of KEY_ROWS) for (const key of keysOf(row, scheme).split(' ')) assert.ok(!FORBIDDEN.includes(key), `${scheme} ${row.id}: ${key}`);
  }
  assert.deepEqual(keyClashes('ample', { record: 'Delete' }), ['Delete: record and clear']);
});

test('U-21 the table of commands is the corpus', () => {
  const { commands: wanted, panels } = corpus('menu.json');
  const line = (f) => {
    const range = f.min === null ? '' : `${f.min}..${f.max}`;
    return [f.name, f.title, f.kind, range, f.initial, f.words.join(',')].join('|');
  };
  assert.deepEqual(COMMANDS.map((c) => ({ op: c.op, menu: c.menu, title: c.title, help: c.help, fields: c.fields.map(line) })), wanted);
  assert.deepEqual(PANELS.map((p) => ({ place: p.place, op: p.op, key: p.key, byWord: p.byWord, fields: p.fields.map(line) })), panels);
});

const song = () => moduleOfText(`${commands.text.join('\n')}\n`).module;
const context = { grid: grid.gridState() };

test('U-21 what a dialog makes', () => {
  for (const c of commands.make) assert.deepEqual(makeCommand(c.op, { ...context, ...c.context }, c.values, c.before), { command: c.command, problem: c.problem }, c.name);
});

test('U-21 what a panel makes', () => {
  const module = song();
  for (const c of commands.panels) {
    assert.deepEqual(setPanelValue(module, c.place, c.number, c.field, c.text), { command: c.command, problem: c.problem }, c.name);
  }
});

test('U-21 every value of a panel is one that its field takes', () => {
  const module = song();
  for (const [place, number] of [['song', 0], ['channel', 1], ['pattern', 0], ['sequence', 0], ['sample', 1]]) {
    const values = panelValues(module, place, number);
    for (const field of PANELS.find((p) => p.place === place).fields) {
      assert.equal(typeof values[field.name], 'string', `${place} ${field.name}`);
      assert.equal(setPanelValue(module, place, number, field.name, values[field.name]).problem, null, `${place} ${field.name}: ${values[field.name]}`);
    }
  }
});

test('U-16 the question before rows go away', () => {
  for (const c of commands.resize) assert.equal(resizeQuestion(song(), c.pattern, c.rows, c.where), c.question, c.name);
});

test('U-19 what nothing uses', () => {
  const { name, ...wanted } = commands.unused;
  assert.deepEqual(unusedOf(song()), wanted, name);
});

test('U-13 what to find', () => {
  const module = song();
  for (const c of commands.find) {
    assert.deepEqual(readFind(...c.boxes), { find: c.find, problem: c.problem }, c.name);
    if (c.find) assert.deepEqual(findMatches(module, c.find).map((f) => [f.pattern, f.row, f.channel]), c.cells, c.name);
  }
});

test('U-13 what a found cell gets', () => {
  for (const c of commands.replace) assert.deepEqual(readReplace(...c.boxes, TrackerFormat.It), { replace: c.replace, problem: c.problem }, c.name);
});

test('U-20 loops, zero crossings, the view and envelope points', () => {
  const { loop, snap, view, point } = commands.wave;
  for (const c of loop) assert.deepEqual(Object.values(dragLoop(c.frames, c.start, c.end, c.handle, c.frame)), c.to, c.name);
  for (const c of snap) assert.equal(snapToZero(Int16Array.from(c.data), c.channels, c.frame, c.within), c.to, c.name);
  for (const c of view) {
    let v = waveWhole(c.frames, c.width);
    for (const [what, ...args] of c.do) v = what === 'zoom' ? waveZoom(v, ...args) : waveFrom(v, ...args);
    assert.deepEqual([v.first, v.perPixel], [c.first, c.perPixel], c.name);
    for (const [x, frame] of c.at) assert.equal(waveFrameAt(v, x), frame, c.name);
  }
  for (const c of point) {
    const points = c.points.map(([tick, value]) => ({ tick, value }));
    assert.deepEqual(Object.values(dragPoint(points, c.index, c.tick, c.value, c.low, c.high)), c.to, c.name);
  }
});

test('U-07 the row that is heard', () => {
  const { rate, at, frameOf, next } = commands.follow;
  const rows = commands.follow.rows.map(([frame, order, pattern, row, speed, tempoTenThousandths]) => ({ frame, order, pattern, row, speed, tempoTenThousandths }));
  for (const c of at) {
    assert.equal(rowIndexAt(rows, c.frame), c.index, `frame ${c.frame}`);
    if (c.index >= 0) assert.equal(ticksLate(rows, c.index, c.frame, rate), c.late, `frame ${c.frame}`);
  }
  for (const [order, row, frame] of frameOf) assert.equal(frameOfRow(rows, order, row), frame);
  for (const [frame, pattern, row, found] of next) assert.equal(nextFrameOf(rows, frame, pattern, row), found);
});

test('U-18 the lines of the block follow', () => {
  for (const c of commands.blockFollow) {
    const song = c.song ?? commands.song, text = song.join('\n'), named = (list) => (list ?? []).map((name) => ({ name }));
    const channels = c.names?.channels ? named(c.names.channels) : Array(c.channels).fill({}), own = named(c.names?.instruments ?? (c.instruments ? [''] : []));
    const n = followNumbers(c.command, { channels, instruments: own, samples: own, sequences: named(c.names?.sequences), profile: { instrumentMode: c.instruments === true } });
    const lines = (n ? patched(text, followPatches(text, 1, n)) : text).split('\n');
    const wanted = song.map((l, i) => c.lines[i] ?? l).filter((_, i) => !c.gone.includes(i));
    assert.deepEqual(lines, wanted, c.name);
  }
});

test('U-18 a source in a song is a text of its own, with either line end', () => {
  const e = commands.embedded;
  for (const end of ['\n', '\r\n']) {
    const text = e.song.join(end), part = findEmbedded(text, e.header, 'source');
    assert.equal(part.text, e.text);
    assert.equal(part.firstLine, e.firstLine);
    for (const p of e.patches) {
      const lines = patched(text, part.toSong([p])).split(end);
      assert.equal(lines[p.line], p.gives, p.name);
      assert.ok(lines.every((l) => !l.includes('\r') && !l.includes('\n')), p.name);
    }
  }
  assert.equal(findEmbedded(e.song.join('\n'), e.header, 'sequence'), null);
});

const read = (text) => {
  const fill = expandFill(text), parse = trackerText.parse(fill.text, fixtureSample, TrackerLimitsK.Default, null);
  return { module: parse.module, fill, issues: parse.issues };
};

for (const c of commands.document.cases) {
  test(c.name, () => {
    const host = commands.document.song.join('\n'), doc = documentOfBlock(host, commands.document.header, read);
    const edit = doc.apply(c.command, trackerEdit, fixtureSample);
    assert.equal(edit.problem, c.problem);
    if (c.problem) return assert.deepEqual(edit.patches, []);
    const text = doc.patched(edit.patches), after = documentOfBlock(text, commands.document.header, read);
    // sample-compare-ok: channel names
    assert.deepEqual(after.module.channels.map((x) => x.name), c.names);
    for (const [pattern, row, channel, words] of c.cells) {
      const cell = cellAt(after.module, pattern, row, channel), wanted = readClipboard(`tracker-cells it 1 1 nivep\n0  1 ${words}\n`, TrackerFormat.It).block;
      assert.deepEqual(cell, wanted.cells[0], `${row} ${channel}`);
    }
    for (const line of c.lines) assert.ok(text.split('\n').includes(line), line);
    for (const part of c.holds) assert.ok(text.includes(part), part);
  });
}

for (const c of corpus('koda.json').cases) {
  test(`W-UI-51 a question for Koda: ${c.name}`, () => {
    const module = moduleFor('grid', 'it'), state = grid.gridState(c.start), cells = kodaCells(c.id, module, state);
    assert.equal(kodaPlace(c.id, module, state), c.place);
    if (c.begins) assert.ok(cells.startsWith(c.begins), cells); else assert.equal(cells, c.cells);
  });
}

test('W-UI-51 a big pattern is cut at a whole row, and what Koda is told names the place', () => {
  const rows = Array.from({ length: 200 }, (_, r) => `  ${r}  1 C-5 01 v64 G04 | 2 E-5 02 v32`).join('\n');
  const { module } = moduleOfText(`tracker 1\nformat it\nspeed 6  tempo 125\nchannel 1 "a"\nchannel 2 "b"\npattern 0 rows 200 {\n${rows}\n}\nsequence 1 "Main" { 0 }\n`);
  const subject = kodaTrackerSubject('pattern', 'song.amplet', 't', module, grid.gridState({})), lines = subject.text.split('\n'), last = lines.pop();
  assert.ok(lines.join('\n').length <= 3500);
  assert.equal(last, `(and ${201 - lines.length} more rows with something in them: read them with ample_tracker)`);
  assert.match(lines.at(-1), /v32$/);
  const said = promptOf(subject, KODA_PHRASES[1].label, 'explain');
  assert.ok(said.startsWith('The user is looking at pattern 0, rows 0 to 199, channels 1 to 2 of the tracker block t in song.amplet.'), said.slice(0, 200));
  assert.ok(said.includes('Question: What does this pattern do?'));
  assert.equal(subjectName(subject), 'pattern 0, rows 0 to 199, channels 1 to 2 (t)');
});

test('U-11 a copy comes back as it was, in both forms', () => {
  const module = moduleFor('grid', 'it'), state = grid.gridState({ selection: { pattern: 0, row1: 0, channel1: 1, column1: 0, row2: 8, channel2: 3, column2: 4 } });
  for (const text of [copyCells(state, module), copyForOpenMpt(state, module)]) {
    const { block } = readClipboard(text, TrackerFormat.It);
    assert.deepEqual([block.rows, block.channels], [9, 3]);
    block.cells.forEach((cell, i) => assert.deepEqual(cell, cellAt(module, 0, Math.floor(i / 3), i % 3 + 1), `${i}`));
  }
});

test('U-11 hostile clipboards are refused or cut', () => {
  assert.equal(readClipboard('x'.repeat(10_000_000), TrackerFormat.It).problem, 'The text on the clipboard is too long for cells.');
  const { block } = readClipboard(`ModPlug Tracker  IT\r\n${'|C-501......'.repeat(2000)}\r\n`, TrackerFormat.It);
  assert.ok(block === null || block.channels <= 128);
});
