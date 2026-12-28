// placements restart, the same cases as ClipPlacementTests (C#). Run: node --test web/lib/test/
import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import { curveAgain } from '../clip-curves.mjs';
import { clipPlaces, flowsOver, inTurn, placedBar, placementOf, placeNotes, playedBar, restarts } from '../clip-places.mjs';
import { drumHits } from '../drum-core.mjs';
import { movePart, partsProblem, resizePart } from '../part-editing.mjs';
import { clipNoteEvents } from '../preview-note-sources.mjs';
import { sequencePreviewPlan } from '../clientside-sequencer.mjs';

const { cases } = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/clip-placements/cases.json', import.meta.url), 'utf8'));
const partsOf = (header) => [...header.matchAll(/(\d+) for (\d+)/g)].map((m) => ({ at: Number(m[1]), length: Number(m[2]) }));
const paramsOf = (body) => Object.fromEntries(body.map((line) => [line.slice(0, line.indexOf(' ')), line.slice(line.indexOf(' ') + 1)]));

const turns = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/clip-placements/in-turn.json', import.meta.url), 'utf8')).cases;
for (const { name, clips, follow } of turns) {
  test(`clips in turn: ${name}`, () => {
    const parts = clips.map(([at, length]) => ({ at, length }));
    assert.equal(inTurn(parts), follow);
    assert.equal(partsProblem(parts, true) === null, follow);
  });
}

test('the parts of a sound file that begins again may overlap, those of every other block may not', () => {
  assert.deepEqual([['import-audio', 'restart'], ['import-audio', 'continue'], ['tracker', 'restart']].map(([type, placements]) => flowsOver(type, { placements })), [true, false, false]);
  const parts = [{ at: 1, length: 4 }, { at: 7, length: 2 }];
  assert.deepEqual(movePart(parts, 1, 4, true).parts?.map((p) => p.at), [1, 4]);
  assert.match(movePart(parts, 1, 4).problem, /may not overlap/);
  assert.match(resizePart(parts, 0, 9, true).problem, /not one inside another/);
});

for (const c of cases) {
  const params = paramsOf(c.body);
  // the browser reads written notes without a loop itself; a loop, a melody and chords come from the server, which has them once for every placement already
  if (!params.notes || params.loop) continue;
  test(c.name, () => {
    const parts = partsOf(c.header), notes = placeNotes(clipNoteEvents(params.notes), clipPlaces(parts, params));
    const last = Math.max(...parts.map((p) => p.at + p.length)) - Math.min(...parts.map((p) => p.at));
    assert.deepEqual(notes.filter((n) => n.bar <= last).map((n) => `${n.bar}:${n.beat}:${n.beats}:${n.pitch}`), c.notes);
    if (c.struck) assert.equal(notes.filter((n) => !n.tie).length, c.struck);
  });
}

test('a block says it with one word, quoted or not', () => {
  assert.equal(restarts({ placements: 'restart' }), true);
  assert.equal(restarts({ placements: '"restart"' }), true);
  assert.equal(restarts({ placements: 'continue' }), false);
  assert.equal(restarts({}), false);
  assert.equal(clipPlaces([{ at: 3, length: 2 }], { placements: 'restart' }), null);
});

test('the bar of a timeline that begins again, and nothing in the gap', () => {
  const places = clipPlaces([{ at: 9, length: 2 }, { at: 13, length: 3 }], { placements: 'restart' });
  assert.deepEqual([1, 2, 3, 4, 5, 6, 7, 8].map((bar) => placedBar(places, bar)), [1, 2, 0, 0, 1, 2, 3, 0]);
  assert.equal(placedBar(null, 7), 7);
});

const curves = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/clip-placements/curves.json', import.meta.url), 'utf8'));
for (const c of curves.cases) {
  test(`curve: ${c.name}`, () => {
    const made = curveAgain(c.points.map(([sample, value]) => ({ sample, value })), c.places.map(([offset, bars]) => ({ offset, bars })), curves.samplesPerBar);
    assert.deepEqual(made.map((p) => [p.sample, p.value]), c.again);
  });
}

test('a curve without placements is the same list', () => {
  const points = [{ sample: 0, value: 1 }];
  assert.equal(curveAgain(points, null, 100), points);
  assert.equal(curveAgain(null, [{ offset: 0, bars: 1 }], 100), null);
});

test('a player that counts the bars of the song asks for the bar of the block', () => {
  const parts = [{ at: 9, length: 2 }, { at: 13, length: 2 }], word = { placements: 'restart' };
  assert.deepEqual([9, 10, 13, 14].map((bar) => playedBar(placementOf(parts, {}), bar)), [1, 2, 5, 6]);
  assert.deepEqual([9, 10, 13, 14].map((bar) => playedBar(placementOf(parts, word), bar)), [1, 2, 1, 2]);
  assert.equal(playedBar(placementOf([], word), 7), 7);
});

test('a song of patterns begins again at every placement', () => {
  const args = { sampleRate: 100, firstBar: 1, bars: 6, activeBars: [1, 2, 4, 5] }, parts = [{ at: 1, length: 2 }, { at: 4, length: 2 }];
  const kicks = (params) => drumHits({ ...args, params: { tempo: 120, song: 'beat-A beat-B beat-A', ...params }, placement: placementOf(parts, params) }).hits
    .filter((hit) => hit.kind === 'kick' && hit.step === 6).map((hit) => hit.bar);
  assert.deepEqual(kicks({}), [2, 5]);                             // bars 1, 2, 4 and 5 of the song: A B A B
  assert.deepEqual(kicks({ placements: 'restart' }), [2, 5]);
  assert.deepEqual(kicks({ song: 'beat-B beat-A beat-A' }), [1, 4]);
  assert.deepEqual(kicks({ song: 'beat-A beat-A beat-A beat-B' }), [4]);
  assert.deepEqual(kicks({ song: 'beat-A beat-A beat-A beat-B', placements: 'restart' }), []);
});

test('a sequence plays its playlist again', () => {
  const text = 'sequencer 1\nchannel lead notes\npattern a bars=1\n  lead 1:0:1:60:96\npattern b bars=1\n  lead 1:0:1:67:96\nplaylist\n  clip a track=1 at=1 for=1\n  clip b track=1 at=2 for=1\n';
  const heard = (places) => sequencePreviewPlan(text, '', 1, 6, 4, places)?.channels[0].notes.map((n) => `${n.bar}:${n.pitch}`);
  assert.deepEqual(heard(null), ['1:60', '2:67']);
  assert.deepEqual(heard([{ offset: 0, bars: 2 }, { offset: 4, bars: 2 }]), ['1:60', '2:67', '5:60', '6:67']);
});
