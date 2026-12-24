import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createTap, draggedTempo, readTempo, tempoOfText, tempoText } from '../tempo-line.mjs';
import { patternBars, patternBlock, patternSong } from '../pattern-choice.mjs';
import { afterStop, clicksBetween, playWay, startIn, timeText } from '../transport-place.mjs';

const shared = (name) => JSON.parse(readFileSync(new URL(`../../../spec-tests/nectar/${name}.json`, import.meta.url), 'utf8'));
const tempo = shared('tempo'), place = shared('start-place');

test('typed tempos', () => {
  for (const { text, tempo: want } of tempo.typed) {
    const got = readTempo(text);
    if (want === null) assert.ok(got.error, `"${text}" is refused`); else assert.equal(got.tempo, want, text);
  }
});
test('a drag of the tempo', () => { for (const c of tempo.dragged) assert.equal(draggedTempo(c.from, c.up, c.fine), c.tempo, JSON.stringify(c)); });
test('taps', () => { for (const c of tempo.taps) { const tap = createTap(); let got = null; for (const at of c.at) got = tap.hear(at); assert.equal(got, c.tempo, JSON.stringify(c)); } });
test('the first tempo of the header, never a later one', () => {
  assert.equal(tempoOfText('composition "t" { ample 1  tempo 97.5  master-seed 5 }'), 97.5);
  assert.equal(tempoOfText('composition "t" { ample 4  tempo 120  tempo 140 at 17 }'), 120);
  assert.equal(tempoOfText('composition "tempo 90" { ample 1 }'), null);
  assert.equal(tempoText(120.5), '120.5');
});
test('the start place and Stop', () => {
  for (const c of place.in) assert.equal(startIn(c.bar, c.songBars), c.start, JSON.stringify(c));
  for (const c of place.stop) assert.equal(afterStop(c.playing, c.start), c.after, JSON.stringify(c));
});
test('the clicks follow the meter, also a later one', () => {
  const places = { meterAt: (bar) => (bar < 2 ? [4, 4] : [3, 4]) };
  assert.deepEqual(clicksBetween(places, 1, 3).map((c) => c.strong), [true, false, false, false, true, false, false]);
  assert.equal(clicksBetween(places, 1.25, 1.5).length, 1);
});
test('a time', () => { assert.equal(timeText(65.34), '1:05.3'); assert.equal(timeText(-1), '0:00.0'); });

test('PAT plays the block of the shared cases, and a pattern has the bars it writes', () => {
  const cases = shared('pattern-choice');
  for (const c of cases.choice) assert.equal(patternBlock(c.blocks.map(([id, tpl]) => ({ id, tpl, params: {} })), c.chosen, c.last), c.plays, c.name);
  for (const c of cases.song) assert.equal(patternSong({ tpl: c.type, params: { song: c.song } }, c.shown, c.bars), c.line, c.name);
  assert.equal(patternSong({ tpl: 'drums', params: {} }, 'main', 1), null);   // the rack calls the plain pattern main
  for (const c of cases.bars) assert.equal(patternBars({ tpl: c.type, params: { [c.type === 'guitar' ? 'strum' : 'pattern']: `"${c.text}"` } }), c.bars, c.text);
  assert.equal(patternBlock([{ id: 'b', tpl: 'drums', params: { enabled: 'off' } }], 'b'), null);
});

test('how Play makes a song that is not built: as always without a choice, and a choice of now wins', () => {
  assert.equal(playWay({ start: 'last' }), 'exact');
  assert.equal(playWay({ start: 'last', last: 'live' }), 'live');
  assert.equal(playWay({ start: 'last', last: 'nonsense' }), 'exact');
  assert.equal(playWay({ start: 'build', last: 'live' }), 'exact');
  assert.equal(playWay({ start: 'pulse', last: 'exact' }), 'live');
  assert.equal(playWay({ start: 'fuse' }), 'live');
  assert.equal(playWay({ start: 'pulse', chosen: 'exact' }), 'exact');
});
