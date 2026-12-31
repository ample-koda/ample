import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { BarTicks } from '../bar-ticks.mjs';
import { ClipBars } from '../clip-bars.mjs';
import { tiedOverBars } from '../over-bar-notes.mjs';
import { findClips } from '../../remix/lite-roll-source.mjs';

const { rows } = JSON.parse(readFileSync(new URL('../../../spec-tests/over-bar-notes/cases.json', import.meta.url), 'utf8'));
const barsOf = (meter) => ClipBars.of({ beatsPerBar: meter[0][1], timeline: meter.slice(1).map(([bar, beats]) => ({ kind: 'meter', bar, top: beats * 2, bottom: 8 })) }, 1);

for (const row of rows) {
  test(`a note over its bar: ${row.id}`, () => assert.equal(tiedOverBars(row.notes, row.ppq, new BarTicks(barsOf(row.meter), row.ppq)), row.tied));
}

const song = (version, lines) => `composition "x" { ample ${version}  tempo 120  master-seed 1 }\nmidi-clip c at 1 for 2 {\n${lines}\n}\n`;

test('the roll of Remix gets the tied pieces of a song of ample 4, and an older song as it is written', () => {
  assert.equal(findClips(song(4, '  notes 1:3:2:60:100'))[0].value, '1:3:1:60:100;tie=0 2:0:1:60:100;tie=0');
  assert.equal(findClips(song(3, '  notes 1:3:2:60:100'))[0].value, '1:3:2:60:100');
});

test('notes in ticks are not taken for beats', () => {
  assert.equal(findClips(song(4, '  notes 1:0:480:60:100\n  ppq 480'))[0].value, '1:0:480:60:100');
});
