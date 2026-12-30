import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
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
const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/one-line-block/cases.json', import.meta.url), 'utf8'));

test('the shared table: what is a block on one line, and the same block over several lines', () => {
  for (const c of cases) {
    const form = readOneLine(c.line);
    if (c.lines) { assert.equal(form?.problem, null, c.line); assert.deepEqual(blockLines(c.line, form), c.lines, c.line); } else if ('problem' in c) assert.equal(form?.problem, c.problem, c.line);
    else assert.equal(form, null, c.line);
  }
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
