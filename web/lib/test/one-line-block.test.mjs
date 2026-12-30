import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';
import { asLines, blockLines, readOneLine, spreadSong } from '../one-line-block.mjs';
import { addSection, blockSections, removeSection } from '../synth-editing.mjs';
import { setOption, findSection } from '../sections.mjs';
import { kindOf } from '../file-kinds.mjs';
import { applyDrop, dropTargets, scanBlocks } from '../drop-targets.mjs';
import { drumHitText } from '../drum-hit-text.mjs';
import { followPatches } from '../tracker-host/block-follow.mjs';
import { placedBlocks } from '../listen-remix.mjs';
import { locateLines } from '../inline-midi-notes.mjs';
import { findClips } from '../../remix/lite-roll-source.mjs';

// The table that Ample.Language.OneLineBlock is held to as well (tests/Ample.Language.Tests/OneLineBlockTests.cs).
const { cases, songs: whole, prefixes } = JSON.parse(readFileSync(new URL('../../../spec-tests/one-line-block/cases.json', import.meta.url), 'utf8'));

test('the shared table: what is a block on one line, and the same block over several lines', () => {
  for (const c of cases) {
    const form = readOneLine(c.line);
    if (c.lines) { assert.equal(form?.problem, null, c.line); assert.deepEqual(blockLines(c.line, form), c.lines, c.line); } else if ('problem' in c) assert.equal(form?.problem, c.problem, c.line);
    else assert.equal(form, null, c.line);
    for (const [column, line, there] of c.cursor ?? []) {
      assert.deepEqual(asLines([c.line], 0).there(0, column), { line, column: there }, `${c.line} ${column}`);
      assert.deepEqual(asLines([c.line], 0).here(line, there), { line: 0, column }, `${c.line} ${line}:${there}`);
    }
  }
});

// the reader runs on every key press: every start of every line of the table is read, nothing throws, and both languages give the same (the digest is in the table)
test('every start of every shared line is read the same in both languages', async () => {
  const { createHash } = await import('node:crypto');
  const formOf = (f) => f === null ? '-' : f.problem !== null ? '!' + f.problem : `${f.open}|${f.items.map((i) => i.column + ':' + i.text).join('\u0001')}|${f.close}|${f.comment}`;
  const out = [];
  for (const line of [...cases.map((c) => c.line), ...whole.flatMap((s) => [...s.lines, ...(s.spread ?? [])])]) {
    for (let n = 0; n <= line.length; n++) out.push(formOf(readOneLine(line.slice(0, n))));
  }
  assert.ok(out.length > 2000, String(out.length));
  const digest = createHash('sha256').update(out.join('\n'), 'utf8').digest('hex');
  if (digest !== prefixes) {
    const { writeFileSync } = await import('node:fs'), { tmpdir } = await import('node:os');
    writeFileSync(join(tmpdir(), 'one-line-starts-js.txt'), out.join('\n'));
  }
  assert.equal(digest, prefixes, 'the forms are in one-line-starts-js.txt in the temp folder: compare with one-line-starts-cs.txt');
});

// one line with \" hid every block after it: the braces of a line were counted with the quotes the other way round (#3619)
test('the shared songs: the blocks after a text with an escaped quote, the places there and back, and an edit', () => {
  for (const c of whole) {
    const song = c.lines.join('\n'), spread = spreadSong(song), at = (lines, line, column) => lines.slice(0, line).join('\n').length + (line ? 1 : 0) + column;
    assert.equal(spread?.text, c.spread.join('\n'), c.about);
    for (const [line, column, there, to] of c.places) {
      assert.equal(spread.line(there), line, `${c.about} ${line}:${column}`);
      assert.equal(spread.offset(at(c.spread, there, to)), at(c.lines, line, column), `${c.about} ${line}:${column}`);
      const own = asLines(c.lines, line);
      if (!own.spread) continue;
      const near = own.there(line, column);
      assert.equal(own.lines[near.line].slice(near.column), c.spread[there].slice(to), `${c.about} ${line}:${column}`);
      assert.deepEqual(own.here(near.line, near.column), { line, column }, `${c.about} ${line}:${column}`);
    }
    assert.equal(spread.back(spread.text), song, c.about);
    assert.equal(spread.back(spread.text.replace(c.edit[0], c.edit[1])), c.after.join('\n'), c.about);
  }
});

// the twin of Every_song_reads_the_same_with_its_blocks_on_one_line (OneLineBlockTests.cs): every block of every song that fits on one line, half of them behind spaces
test('every song of the repository comes back when its blocks are written on one line', () => {
  const root = fileURLToPath(new URL('../../../', import.meta.url));
  let songs = 0, folded = 0;
  for (const folder of ['spec-tests', 'docs', 'tests', 'samples']) {
    let files = [];
    try { files = readdirSync(join(root, folder), { recursive: true }); } catch { continue; }   // samples is not in every checkout
    for (const file of files.map(String).filter((f) => f.endsWith('.amplet') && !/(^|[\\/])(bin|obj|node_modules)[\\/]/.test(f))) {
      const text = readFileSync(join(root, folder, file), 'utf8').replaceAll('\r\n', '\n');
      if (text.length > 60_000) continue;
      const lines = text.split('\n'), indent = songs % 2 ? '  ' : '', one = [], several = [], before = folded;
      for (let i = 0; i < lines.length; i++) {
        const close = /^[A-Za-z].*\{$/.test(lines[i]) ? lines.indexOf('}', i) : -1, body = lines.slice(i + 1, close).map((l) => l.trim());
        const line = `${indent}${lines[i]} ${body.map((l) => `${l}  `).join('')}`.trimEnd() + ' }', form = close > 0 ? readOneLine(line) : null;
        const block = [indent + lines[i], ...body.map((l) => `${indent}  ${l}`), `${indent}}`];
        if (form && form.problem === null && blockLines(line, form).join('\n') === block.join('\n')) {
          one.push(line);
          several.push(...block);
          folded++;
          i = close;
        } else {
          one.push(lines[i]);
          several.push(lines[i]);
        }
      }
      if (folded === before) continue;
      songs++;
      const spread = spreadSong(one.join('\n')), wanted = several.join('\n');
      assert.equal(spread?.text, spreadSong(wanted)?.text ?? wanted, file);
      assert.equal(spread.back(spread.text), one.join('\n'), file);
    }
  }
  assert.ok(folded > 1000, `${folded} blocks in ${songs} songs`);   // the public tree has fewer songs (1251 blocks)
});

const SONG = 'composition "x" { ample 4  tempo 100  master-seed 1 }\n\nsynth lead { osc 1 { wave saw }  release 200 ms }\nmidi-clip a at 2 for 4 { notes 1:0:1:60:100; bars 4 }\n'
  + 'drums d at 1 for 4 { kit x; pattern "bd: x..." }\n';

test('the places of the spread text are the places of the text as it is written', () => {
  const spread = spreadSong(SONG);
  for (const word of ['osc 1', 'wave saw', 'release', 'notes 1', 'bars 4', 'pattern', 'drums']) {
    assert.equal(spread.offset(spread.text.indexOf(word)), SONG.indexOf(word), word);
  }
  assert.equal(spread.line(spread.text.split('\n').findIndex((l) => l.startsWith('drums'))), 4);
  assert.equal(spreadSong('synth x {\n  release 200 ms\n}\n'), null);
  assert.equal(spreadSong(SONG.replaceAll('\n', '\r\n')).text, spread.text.replaceAll('\n', '\r\n'));
});

test('a component with a version is the same block on one line and over several, by its full name, by an alias and with a pin', () => {
  // the web takes it for a block in both forms; that a version behind the type is no type is said by the parser, in both forms too (OneLineBlockTests.cs)
  for (const head of ['alex.notes.up@1.2 lead', 'own.up@^1.2 lead', 'alex.notes.up lead pinned@1.2', 'own.up lead pinned@~1.2']) {
    const several = `a b {\n}\n${head} {\n  copies 3\n  from a.notes -> source\n}\n`;
    assert.equal(spreadSong(`a b {\n}\n${head} { copies 3; from a.notes -> source }\n`)?.text, several, head);
  }
});

test('a comment after the block, and a block behind spaces: every place goes there and back', () => {
  for (const line of ['synth x { release 200 ms }  # the pad', '  synth x { release 200 ms;   osc 1 { wave saw }  attack 5 ms }  # a # b', 'synth x {}']) {
    const at = asLines(['a', line, 'b'], 1);
    for (let column = 0; column < line.length; column++) {
      const there = at.there(1, column), text = at.lines[there.line];
      if (there.column === text.length) continue;   // between two settings: the end of the one before it
      assert.equal(text[there.column], line[column], `${line} ${column}`);
      assert.deepEqual(at.here(there.line, there.column), { line: 1, column });
    }
    assert.deepEqual(at.there(2), { line: at.lines.length - 1, column: 0 });
    const spread = spreadSong(line);
    for (const word of ['release', 'wave', '#', '}']) if (line.includes(word)) assert.equal(spread.offset(spread.text.lastIndexOf(word)), line.lastIndexOf(word), `${line} ${word}`);
  }
});

test('a block behind spaces is spread, a section of a block is not, and the text of a tracker has braces of its own', () => {
  const song = '  synth lead { release 200 ms }\nsynth deep {  # one with sections\n  osc 1 {\n    wave saw\n  }\n  filter 1 { cutoff 900 }\n  }\n'
    + 'tracker t {\n  source {\n    a {\n    }\n    }\n  }\n}\n'
    + '\tsynth last { release 90 ms }\n', spread = spreadSong(song);
  assert.equal(spread.text, song.replace('lead { release 200 ms }', 'lead {\n    release 200 ms\n  }').replace('last { release 90 ms }', 'last {\n\t  release 90 ms\n\t}'));
  assert.equal(spread.back(spread.text), song);
});

test('the sections of a block on one line, at their own columns; an edit writes the block over several lines', () => {
  const lines = SONG.split('\n'), [osc] = blockSections(lines, 2);
  assert.deepEqual([osc.path, osc.line, lines[2].slice(osc.column, osc.closeColumn + 1)], ['osc1', 2, 'osc 1 { wave saw }']);
  assert.deepEqual(setOption(lines, osc, 'wave', 'pulse').slice(2, 6), ['synth lead {', '  osc 1 { wave pulse }', '  release 200 ms', '}']);
  assert.deepEqual(setOption(lines, osc, 'wave', 'saw'), lines);   // nothing changed: the block stays on its line
  const deep = ['drum-voice k { gain 0 dB; voice snare { tone 80 %  mode 1 { ratio 1.5 } } }'], mode = findSection(blockSections(deep, 0), 'voice.snare.mode1');
  assert.deepEqual(setOption(deep, mode, 'ratio', '1.6'), ['drum-voice k {', '  gain 0 dB', '  voice snare { tone 80 %  mode 1 { ratio 1.6 } }', '}']);
  const kept = ['drum-voice k {', '  voice snare { tone 80 %  mode 1 { ratio 1.5 } }', '}'];   // the line of a section is no block on one line
  assert.deepEqual(setOption(kept, findSection(blockSections(kept, 0), 'voice.snare.mode1'), 'ratio', '1.6')[1], '  voice snare { tone 80 %  mode 1 { ratio 1.6 } }');
  assert.deepEqual(removeSection(lines, 2, 'osc1').lines.slice(2, 5), ['synth lead {', '  release 200 ms', '}']);
  const more = addSection(lines, 2, 'filter').lines;
  assert.equal(more[2], 'synth lead {');
  assert.match(more[4], /^ {2}filter 1 \{/);
});

test('the readers of the pages find what is in a block on one line', () => {
  const lines = SONG.split('\n');
  assert.deepEqual(placedBlocks(SONG).map((b) => [b.name, b.at, b.bars]), [['a', 2, 4], ['d', 1, 4]]);
  const clip = findClips(SONG)[0];
  assert.equal(SONG.slice(clip.from, clip.to), '1:0:1:60:100');
  assert.deepEqual([clip.line, clip.rollable, clip.bars], [3, true, 4]);
  assert.equal(locateLines(lines, 'a').value, '1:0:1:60:100');
  assert.match(drumHitText(SONG, 'd', 'bd'), /\ndrums d at 1 for 2 \{\n {2}kit x\n {2}pattern "bd:X\.+"\n\}\n/);
  const drums = scanBlocks(SONG).blocks.find((b) => b.name === 'd'), kit = drums.params.find((p) => p.name === 'kit');
  assert.equal(kit.value, 'x');
  assert.deepEqual(asLines(lines, 0).lines, lines);
});

test('a drop changes the block it lands in and leaves the others on their line', () => {
  const templates = [{ id: 'sampler', parameters: [{ name: 'file', kind: 'file', accept: ['.wav'] }] }], kind = kindOf('audio/b.wav', false);
  const song = SONG.replace('synth lead', 'sampler pad { file "audio/a.wav" }\nsynth lead'), targets = dropTargets(song, templates, kind);
  const insert = targets.inserts.find((t) => t.after === 'a');
  assert.equal(insert.line, 5);
  for (const field of targets.fields) {
    assert.equal(song.split('\n')[field.line].slice(field.valueStart, field.valueEnd), '"audio/a.wav"');
    const made = applyDrop(song, { type: 'field', ...field }, 'audio/b.wav', templates, { replace: true });
    assert.match(made.text, /sampler pad \{\n {2}file "?audio\/b\.wav"?\n\}\nsynth lead \{ osc 1/);
    assert.match(made.text.split('\n')[made.line], /b\.wav/);
  }
});

test('the numbers of a tracker block on one line follow a command in their place', () => {
  const song = 'tracker t at 1 for 4 { file "a.mod"; mute 2  solo 3 }\nsynth z { release 200 ms }\n', same = (n) => n, name = (n) => n;
  const numbers = { channel: (n) => n + 1, instrument: same, plugin: same, sequence: same, moves: true, name: { channel: name, instrument: name, sequence: name } };
  const applied = (text) => followPatches(text, 0, numbers).sort((a, b) => b.start - a.start).reduce((t, p) => t.slice(0, p.start) + p.replacement + t.slice(p.start + p.length), text);
  const made = applied(song);
  assert.match(made, /^tracker t at 1 for 4 \{ file "a\.mod"; mute 3 {2}solo 4 \}\n/);
  assert.equal(spreadSong(made).text, applied(spreadSong(song).text));
});
