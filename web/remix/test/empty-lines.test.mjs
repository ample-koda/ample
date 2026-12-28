// A song of many empty lines, or of blocks that never close, is read in one walk (security finding 208): the page reads it again after every key.
import test from 'node:test';
import assert from 'node:assert/strict';
import { addBeat, rackOf, versionOf } from '../lite-rack.mjs';
import { findClips, tempoOf } from '../lite-roll-source.mjs';
import { songFacts } from '../studio.mjs';
import { setBarBeatsFromText } from '../../lib/meter.mjs';
import { meterBeats } from '../../lib/listen-remix.mjs';

const READERS = { rackOf, addBeat, versionOf, findClips, tempoOf, songFacts, setBarBeatsFromText, meterBeats };
const lines = (line, count) => `${line}\n`.repeat(count);
const TEXTS = {
  'empty lines': `${lines('', 200_000)}x`,
  'lines of spaces': `${lines('  ', 100_000)}x`,
  'open clips': lines('midi-clip a {', 20_000),
  'open composition lines': lines('composition "a" {', 20_000),
  'a named pattern with a long space': `drums a {\n  patterns "a=${' '.repeat(100_000)}"x" y\n}\n`,
};

for (const [name, text] of Object.entries(TEXTS)) {
  test(`${name}: every reader of the song is done at once`, () => {
    // the processor time of this process, so a busy machine does not count. Together they take about 0.3 s; the old patterns took 10 s to minutes for the empty lines
    const start = process.cpuUsage();
    for (const read of Object.values(READERS)) read(text);
    const used = process.cpuUsage(start);
    assert.ok((used.user + used.system) / 1e6 < 5, `${(used.user + used.system) / 1e6} s`);
  });
}

test('the facts of a song are found after empty lines, with space before the line and in a block of several lines', () => {
  const song = '\n\n   composition "a {b" {\n  ample 3\n  tempo 96.5 }\n';
  assert.equal(versionOf(song), 3);
  assert.equal(tempoOf(song), 96.5);
  assert.equal(versionOf('\r\n\r\n  ample 2\r\n'), 2);
  assert.equal(versionOf('drums a {\n}\n'), 1);
  assert.equal(tempoOf('composition "a" { ample 3 }\n'), 120);
  assert.deepEqual(songFacts('\n\n  composition "a" { tempo 90  meter 3/4 }'), { tempo: '90', meter: '3/4' });
});

test('a clip that is not closed yet does not take what the next clip says', () => {
  const [open, next] = findClips('midi-clip a {\n  bars 2\n\nmidi-clip b {\n  bars 4\n  notes 1:0:1:60:100\n}\n');
  assert.deepEqual([open.name, open.bars, open.hasNotes], ['a', 2, false]);
  assert.deepEqual([next.name, next.bars, next.rollable], ['b', 4, true]);
});
