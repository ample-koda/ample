// T-22, T-23, T-24: where the bars of a song with later meters lie on a ruler, and what the tempo lane and the tempo box show for it.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { BarAxis, labelledBars, peaksOnAxis } from '../bar-axis.mjs';
import { SongPlaces } from '../song-places.mjs';
import { inOrder, meterAt, readSongTimeline, tempoAt } from '../song-timeline.mjs';
import { inForce, laneItems, movedText, placeOf, readMeter, tempoBoxTip, tempoBoxValue, tempoEntryText } from '../tempo-lane.mjs';
import { barsFromStart, songBarAt, takeSecondsOf } from '../take-bars.mjs';
import { barsLoop } from '../listen-segments.mjs';
import { songBarAt as listenBarAt, timingSnapshot } from '../listen-timing.mjs';

const song = (timeline) => ({ tempo: 120, beatsPerBar: 4, meterNumerator: 4, meterDenominator: 4, timeline });
const plain = new SongPlaces(song([]));
const mapped = new SongPlaces(song([tempoAt(5, 60), meterAt(9, 7, 8)]));

test('a song with one meter keeps bars of one width, the plain formula (T-24)', () => {
  const axis = new BarAxis(plain, 32);
  assert.equal(axis.even, true);
  assert.deepEqual([1, 2, 17].map((bar) => axis.x(bar)), [0, 32, 512]);
  assert.equal(axis.width(3, 4), 128);
  assert.equal(axis.barIn(31.9), 1);
  assert.equal(axis.barIn(32), 2);
  assert.equal(axis.moved(3, 40), 1);
  assert.deepEqual(axis.lines(8), { image: '', size: '32px 100%' });
});

test('a later tempo changes no width, a bar of 7/8 is an eighth narrower (T-23, T-24)', () => {
  const axis = new BarAxis(mapped, 32);
  assert.equal(axis.even, false);
  assert.equal(axis.x(5), 128);
  assert.equal(axis.x(9), 256);
  assert.equal(axis.x(10), 284);   // 3.5 of 4 quarter notes
  assert.equal(axis.width(8, 2), 60);
  assert.equal(axis.barIn(283), 9);
  assert.equal(axis.barIn(284), 10);
  assert.equal(axis.barAt(axis.x(9.5)), 9.5);
  assert.equal(axis.moved(8, 60), 2);   // over the change: one bar of 32 and one of 28
  assert.equal(axis.moved(10, -28), -1);
  assert.match(axis.lines(10).image, /var\(--line\) 256px 257px,transparent 257px 284px/);
});

test('seconds on the axis follow the tempo and the meter (T-25)', () => {
  const axis = new BarAxis(mapped, 32);   // bars 1-4 last 2 s, bars 5-8 last 4 s, from bar 9 on 3.5 s
  assert.equal(Math.round(axis.xAtSeconds(8) * 1000) / 1000, 128);
  assert.equal(Math.round(axis.xAtSeconds(24) * 1000) / 1000, 256);
  assert.equal(Math.round(axis.xAtSeconds(27.5) * 1000) / 1000, 284);
  assert.equal(songBarAt(25, mapped), 9);
  assert.equal(songBarAt(5, mapped, 5), 6);
  assert.equal(takeSecondsOf(9, mapped, 5, 60), 16);
  assert.equal(takeSecondsOf(4, mapped, 5, 60), null);
  assert.equal(Math.round(barsFromStart(8, mapped) * 1000) / 1000, 4);
  assert.equal(songBarAt(5, 2, 5), 7);   // a song with one tempo: the length of a bar
});

test('every ruler names the bar where the meter changes', () => {
  assert.deepEqual(labelledBars(new BarAxis(mapped, 32), 12, 4), [1, 5, 9]);
  const other = new BarAxis(new SongPlaces(song([meterAt(7, 3, 4)])), 32);
  assert.deepEqual(labelledBars(other, 12, 4), [1, 5, 7, 9]);
});

test('a waveform is drawn where its time lies on the bars', () => {
  // a take of 24 s from bar 1: silent for 8 s, then loud: the loud part starts at bar 5, x 128, though it is a third of the take
  const pairs = Array.from({ length: 48 }, (_, i) => (i >= 16 ? [-1, 1] : [0, 0])).flat(), axis = new BarAxis(mapped, 32);
  const drawn = peaksOnAxis(pairs, 24, axis, 0, 256, 0);
  assert.equal(drawn.length, 512);
  assert.equal(drawn[127 * 2 + 1], 0);
  assert.equal(drawn[129 * 2 + 1], 1);
});

test('the lane shows the start of the song and every later entry, a glide as wide as its bars (T-21)', () => {
  const places = new SongPlaces(song([meterAt(9, 7, 8), tempoAt(9, 140, { over: 2 }), tempoAt(13, 90, { beat: { numerator: 2, denominator: 1 } })]));
  const items = laneItems(places);
  assert.deepEqual(items.map((i) => [i.kind, i.label, i.beside]), [['tempo', '120', false], ['meter', '4/4', true], ['meter', '7/8', false], ['tempo', '140', true], ['tempo', '90', false]]);
  assert.deepEqual([items[3].place, items[3].until], [9, 11]);
  assert.ok(Math.abs(placeOf(places, items[4].entry) - (13 + 1 / 3.5)) < 1e-6);
  assert.equal(movedText(items[3].entry, 12), 'tempo 140 at 12 over 2');
  assert.equal(movedText(items[4].entry, 14), 'tempo 90 at 14:2');
  assert.equal(movedText(items[4].entry, 13), null);
  assert.equal(movedText(items[2].entry, -3), 'meter 7/8 at 1');
  assert.equal(tempoEntryText({ tempo: 133.7, bar: 5, over: 4 }), 'tempo 133.7 at 5 over 4');
  assert.deepEqual(readMeter(' 7 / 8 '), [7, 8]);
  assert.equal(readMeter('17/8'), null);
  assert.equal(readMeter('7/5'), null);
});

test('the tempo box is about the entry in force at the cursor and says which (T-22)', () => {
  const places = new SongPlaces(song([tempoAt(17, 140, { over: 4 })]));
  assert.equal(inForce(places, 16, 'tempo'), null);
  assert.equal(tempoBoxValue(places, 16), '120');
  assert.match(tempoBoxTip(places, 16), /the tempo the song starts with/);
  assert.equal(tempoBoxValue(places, 20), '140');
  assert.match(tempoBoxTip(places, 20), /"tempo 140 at 17 over 4"/);
  assert.equal(inForce(places, 20, 'meter'), null);
});

test('Listen loops the bars where they lie and follows the bar that sounds (T-25)', () => {
  const secondsAt = (bar) => mapped.secondsAt(bar);
  assert.deepEqual(barsLoop({ firstBar: 5, bars: 5 }, 2, 1, secondsAt), { start: 8, end: 27.5 });
  assert.deepEqual(barsLoop({ firstBar: 5, bars: 1 }, 2, 5, secondsAt), { start: 0, end: 4 });
  const timing = timingSnapshot({ tempo: 120, quarters: 4, places: mapped, graph: { nodes: [], links: [] }, timingOf: () => ({ placed: true }) });
  assert.equal(listenBarAt({ timing, takeFirstBar: 5 }, 4), 6);
  const even = timingSnapshot({ tempo: 120, quarters: 4, places: plain, graph: { nodes: [], links: [] }, timingOf: () => ({ placed: true }) });
  assert.equal('places' in even, false);
  assert.equal(listenBarAt({ timing: even, takeFirstBar: 5 }, 4), 7);
});

// spec-tests/song-clock/lane.json is read by TempoVectorsTests.cs too
for (const one of JSON.parse(readFileSync(new URL('../../../spec-tests/song-clock/lane.json', import.meta.url), 'utf8')).songs) {
  test(`the shared cases of the rulers and the tempo lane: ${one.settings}`, () => {
    const read = readSongTimeline(`composition "x" { ample 4  ${one.settings}  master-seed 1 }`), project = { ...read.project, timeline: read.entries };
    assert.deepEqual(read.problems, []);
    const places = new SongPlaces(project), axis = new BarAxis(places, 1), near = (a, b, what) => assert.ok(Math.abs(a - b) < 1e-5, `${what}: ${a} is not ${b}`);
    assert.equal(axis.even, one.even);
    for (const [bar, measures] of one.bars) { near(axis.x(bar), measures, `x of ${bar}`); near(axis.barAt(measures), bar, `bar at ${measures}`); }
    for (const [bar, seconds] of one.seconds) { near(axis.secondsAtX(axis.x(bar)), seconds, `seconds at ${bar}`); near(axis.xAtSeconds(seconds), axis.x(bar), `x at ${seconds} s`); }
    for (const [bar, beats] of one.beats) near(axis.width(bar, 1) * places.beatsPerBar, beats, `beats in ${bar}`);
    for (const [bars, step, wanted] of one.labels) {
      assert.deepEqual(labelledBars(axis, bars, step), wanted.map(([bar]) => bar));
      for (const [bar, meter] of wanted) if (meter) assert.equal(places.meterAt(bar).join('/'), meter);
    }
    const round = (n) => Math.round(n * 1e6) / 1e6;
    assert.deepEqual(laneItems(places).map((i) => [i.kind, i.label, round(i.place), round(i.until), i.tip]), one.lane);
    for (const [bar, value, tip] of one.box) assert.deepEqual([tempoBoxValue(places, bar), tempoBoxTip(places, bar)], [value, tip]);
    const entries = inOrder(read.entries);
    for (const [index, bar, text] of one.moved) assert.equal(movedText(entries[index], bar), text);
  });
}
