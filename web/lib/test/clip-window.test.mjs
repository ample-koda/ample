// offset -2bars on a midi-clip, the same cases as ClipWindowTests (C#). Run: node --test web/lib/test/clip-window.test.mjs
import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import { BarTicks } from '../bar-ticks.mjs';
import { ClipBars } from '../clip-bars.mjs';
import { curveAgain } from '../clip-curves.mjs';
import { pipelineLoop } from '../clip-loop.mjs';
import { clipPlaces, notePlaces, placementOf, placeNotes } from '../clip-places.mjs';
import { hiddenBars, readWindow, windowRows, windowText, windowWords } from '../clip-window.mjs';
import { isExpression } from '../note-pipeline.mjs';
import { absolute, parse } from '../notes-model.mjs';
import { bendCurve } from '../pitch-bend.mjs';
import { gapsOf } from '../played-notes.mjs';
import { clipNoteEvents } from '../preview-note-sources.mjs';

const { cases, curves } = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/clip-placements/window.json', import.meta.url), 'utf8'));
const partsOf = (header) => [...header.matchAll(/(\d+) for (\d+)/g)].map((m) => ({ at: Number(m[1]), length: Number(m[2]) }));
const paramsOf = (body) => Object.fromEntries(body.map((line) => [line.slice(0, line.indexOf(' ')), line.slice(line.indexOf(' ') + 1)]));
const beatsOf = (c) => (c.head ? 3 : 4);
// the server reads a melody, chords and a song that changes its meter; a pipeline is worked out by the evaluator, which has its own cases
// and so are notes with a channel
const channel = (c) => /\d(:\d+){7}/.test(paramsOf(c.body).notes);
const here = cases.filter((c) => !/ at /.test(c.head ?? '') && paramsOf(c.body).notes && !isExpression(paramsOf(c.body).notes) && !channel(c));

test('most of the cases are read by the browser too', () => assert.ok(here.length >= 12, String(here.length)));

for (const c of here) {
  test(`window: ${c.name}`, () => {
    const params = paramsOf(c.body), parts = partsOf(c.header), places = notePlaces(parts, params);
    const read = clipNoteEvents(params.notes, { ppq: Number(params.ppq ?? 1_000_000), beatsPerBar: beatsOf(c) });
    const last = Math.max(...parts.map((p) => p.at + p.length)) - Math.min(...parts.map((p) => p.at)), gap = new Set(gapsOf(parts));
    const notes = placeNotes(pipelineLoop(read, params, parts, places), places, beatsOf(c)).filter((n) => n.bar <= last && !gap.has(n.bar));
    assert.deepEqual(notes.map((n) => `${n.bar}:${n.beat}:${n.beats}:${n.pitch}`), c.notes);
    assert.ok(!notes[0].tie);
  });
}

// an excerpt (the audition of a gm block, the small roll of a clip) and the rows of a view read the text themselves, in every meter and with a channel
const lists = cases.filter((c) => paramsOf(c.body).notes && !isExpression(paramsOf(c.body).notes) && !paramsOf(c.body).loop && !paramsOf(c.body).placements && partsOf(c.header).length === 1
  && !/cut at its end/.test(c.name));   // an excerpt does not cut a note at the end of a shorter bar
const projectOf = (c) => {
  const meters = [...(c.head ?? 'meter 4/4').matchAll(/meter (\d+)\/(\d+)(?: at (\d+))?/g)].map((m) => m.slice(1).map(Number));
  const [first, ...later] = meters.map(([top, bottom, bar]) => ({ kind: 'meter', top, bottom, bar }));
  return { beatsPerBar: (4 * first.top) / first.bottom, timeline: later };
};
test('the excerpts read most of the cases', () => assert.ok(lists.length >= 16, String(lists.length)));
for (const c of lists) {
  test(`excerpt: ${c.name}`, () => {
    const params = paramsOf(c.body), [part] = partsOf(c.header), ppq = Number(params.ppq ?? 1_000_000), bars = new BarTicks(ClipBars.of(projectOf(c), part.at), ppq);
    const wanted = c.notes.map((n) => n.split(':')).map(([bar, beat, , pitch]) => `${bar}:${beat}:${pitch}`), unit = ppq === 1_000_000 ? 1 : ppq;
    const seen = (word) => { const [bar, beat, , pitch] = word.split(/[:;]/); return `${bar}:${beat / unit}:${pitch}`; };
    assert.deepEqual(windowWords(params.notes, params, bars).split(' ').filter((word) => parseInt(word, 10) <= part.length).map(seen), wanted);
    const model = parse(params.notes, ppq, bars), edge = bars.start(hiddenBars(params) + 1), places = new Set(windowRows(absolute(model), params, bars).map((n) => n.index));
    const rows = model.notes.filter((n, i) => places.has(i) && n.note.bar - hiddenBars(params) <= part.length).map((n) => n.note);
    assert.equal(rows.length, wanted.length);
    assert.ok(rows.every((n) => bars.start(n.bar) + n.start >= edge));
  });
}

for (const c of curves) {
  test(`window of a curve: ${c.name}`, () => {
    const made = curveAgain(c.points.map(([sample, value]) => ({ sample, value })), c.places.map(([offset, bars, from]) => ({ offset, bars, from })), 100);
    assert.deepEqual(made.map((p) => [p.sample, p.value]), c.again);
  });
}

test('only whole bars before the notes are read', () => {
  for (const [value, hidden] of [['-2bars', 2], ['-2 bars', 2], ['"-2 bars"', 2], ['-1 bar', 1], ['0', 0], ['0bars', 0], ['', 0], [undefined, 0],
    ['2bars', null], ['-2', null], ['-1.5bars', null], ['-2 beats', null], ['-2s', null], ['-999999bars', null], ['auto(1:0, 2:-1)', null]]) {
    assert.equal(readWindow(value), hidden, String(value));
    assert.equal(hiddenBars({ offset: value }), hidden ?? 0, String(value));
  }
  assert.equal(readWindow(windowText(17)), 17);
  assert.ok(Object.is(readWindow('-0bars'), 0));
});

test('a clip without the word has the places it had, and a sound file keeps its own offset', () => {
  const parts = [{ at: 1, length: 2 }, { at: 5, length: 2 }];
  assert.equal(notePlaces(parts, {}), null);
  assert.deepEqual(notePlaces(parts, { placements: 'restart' }), clipPlaces(parts, { placements: 'restart' }));
  assert.equal(placementOf(parts, { offset: '-2 bars' }).places, null);
  assert.deepEqual(notePlaces([], { offset: '-2bars', bars: '3' }), [{ offset: 0, bars: 3, from: 2 }]);
  assert.deepEqual(notePlaces([], { offset: '-2bars' }), [{ offset: 0, bars: Infinity, from: 2 }]);
  assert.equal(pipelineLoop([{ bar: 1 }, { bar: 2 }], { offset: '-1bars', loop: 'on' }, [], notePlaces([], { offset: '-1bars' })).length, 9);   // the 8 bars it plays and the hidden one
});

test('the rows of an avatar and the bend of a note lie as many bars earlier', () => {
  const text = '1:3:1:60:96;tie=1;bend=200 2:0:1:60:96;tie=1;bend=200 2:2:1:62:96;bend=100 3:0:1:64:96';
  assert.deepEqual(windowRows(absolute(parse(text, 1_000_000)), { offset: '-1bars' }, 4_000_000).map((n) => [n.at, n.pitch]), [[2_000_000, 62], [4_000_000, 64]]);
  const parts = [{ at: 1, length: 2 }];
  assert.deepEqual(bendCurve({ notes: text, offset: '-1bars', parts }, 16000, 32000, 1, 64000), bendCurve({ notes: '1:2:1:62:96;bend=100 2:0:1:64:96', parts }, 16000, 32000, 1, 64000));
  assert.deepEqual(bendCurve({ bend: 'auto(1:0, 5:100)', offset: '-2bars', parts }, 16000, 32000, 1, 64000), bendCurve({ bend: 'auto(1:50, 3:100)', parts }, 16000, 32000, 1, 64000));
});

test('the edge lies on the bar line of a clip whose bars differ, and an excerpt begins behind it', () => {
  const rows = [{ at: 0, length: 1 }, { at: 700, length: 1 }], bars = { start: (bar) => [0, 300, 700][bar - 1] };
  assert.deepEqual(windowRows(rows, { offset: '-2bars' }, bars).map((n) => n.at), [0]);
  assert.equal(windowWords('1:0:1:60:96 3:0:1:62:96  4:1:1:64:96', { offset: '-2bars' }), '1:0:1:62:96 2:1:1:64:96');
  // the rest of a note that began in a hidden bar is not played; the same tie in a later bar, struck again, is
  assert.equal(windowWords('1:2:2:60:96;tie=1 2:0:4:60:96;tie=1 3:0:1:60:96;tie=1 3:2:1:60:96;tie=1', { offset: '-1bars' }), '2:2:1:60:96;tie=1');
  assert.equal(windowWords('1:0:1:60:96  2:0:1:62:96', {}), '1:0:1:60:96  2:0:1:62:96');
});
