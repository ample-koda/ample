import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { bendCurve, bendCurveOfNotes } from '../pitch-bend.mjs';
import { BENDS_LEGACY, bendParts, joinsBends } from '../tied-bends.mjs';
import { absolute, parse } from '../notes-model.mjs';
import { BarTicks } from '../bar-ticks.mjs';
import { stepParams } from '../ample-steps.mjs';
import { barBeats, setBarBeats } from '../meter.mjs';
import { playsNotesIn } from '../midi-meter.mjs';

const PPQ = 1_000_000, BEAT = 1000;   // samples in a beat
const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/tied-bends.json', import.meta.url), 'utf8'));

/** Runs with the bars of another song open. */
const inBars = (beats, run) => { const before = barBeats(); setBarBeats(beats); try { return run(); } finally { setBarBeats(before); } };

for (const c of cases) {
  test(`the parts of a bend: ${c.name}`, () => {
    const rows = absolute(parse(c.notes, PPQ, BarTicks.ofBeats(c.bars, PPQ))), parts = bendParts(rows, PPQ);
    assert.deepEqual(rows.map((row) => { const part = parts.get(row); return part ? [part.from, part.to] : null; }), c.parts);
  });
  for (const [bends, places] of [['joined', c.joined], [BENDS_LEGACY, c.legacy]]) {
    test(`the bend that is heard, ${bends}: ${c.name}`, () => {
      const curve = inBars(c.bars, () => bendCurve({ notes: c.notes, bends }, 48000, c.bars * BEAT, 1, 16 * BEAT));
      for (const [beat, cents] of places) assert.ok(Math.abs((curve?.[beat * BEAT] ?? 0) * 100 - cents) < 0.001, `beat ${beat}: ${curve?.[beat * BEAT] * 100}, not ${cents}`);
    });
  }
}

test('a joined bend has no jump at the bar line', () => {
  const curve = bendCurve({ notes: cases[0].notes }, 48000, 4 * BEAT, 1, 6 * BEAT);
  for (let i = 2 * BEAT + 1; i < 6 * BEAT; i++) assert.ok(Math.abs(curve[i] - curve[i - 1]) < 0.001, `sample ${i}`);
});

test('a song of ample 3 keeps the jump, also when it says nothing; its other clips get no line', () => {
  const tied = { notes: cases[0].notes };
  assert.equal(stepParams('midi-clip', tied, { version: 3 }).bends, BENDS_LEGACY);
  assert.equal(joinsBends(stepParams('midi-clip', tied, { version: 3 })), false);
  assert.equal(joinsBends(stepParams('midi-clip', tied, { version: 4 })), true);
  assert.equal(stepParams('midi-clip', { ...tied, bends: 'joined' }, { version: 3 }).bends, 'joined');
  assert.equal(stepParams('midi-clip', { notes: '1:0:1:60:96;bend=200' }, { version: 3 }).bends, undefined);
  assert.equal(stepParams('midi-clip', { notes: '1:0:4:60:96:0:0:33:7;bend=200 2:0:1:60:96:0:0:33:7;bend=200' }, { version: 3 }).bends, BENDS_LEGACY);   // the tie as ninth field
  assert.equal(stepParams('sequencer', { sequence: 'pattern p\n  lead = notes("60") |> set(bend=200)' }, { version: 3 }).bends, BENDS_LEGACY);   // a formula may make one
  assert.equal(stepParams('sequencer', { sequence: 'pattern p\n  lead = 1:3:2:60:100;bend=300' }, { version: 3 }).bends, BENDS_LEGACY);   // also without a step
  assert.equal(stepParams('sequencer', { sequence: 'pattern a 1' }, { version: 3 }).bends, undefined);
});

test('the curve from the notes after the MIDI effects is that of the clip text, note for note', () => {
  const text = '1:0:1.5:60:100;bend=300 1:3:0.333333:64:90;bend=-200 2:2:1:67:110', clip = { bend: 'auto(1:0, 2:100)', bend_range: '3' };
  const notes = [{ bar: 1, beat: 0, beats: 1.5, pitch: 60, bend: 300 }, { bar: 1, beat: 3, beats: 0.333333, pitch: 64, bend: -200 }, { bar: 2, beat: 2, beats: 1, pitch: 67 }];
  const want = bendCurve({ ...clip, notes: text }, 48000, 4 * BEAT, 1, 8 * BEAT);
  assert.deepEqual(bendCurveOfNotes(notes, clip, 48000, 4 * BEAT, 1, 8 * BEAT), want);
  assert.equal(bendCurveOfNotes([{ bar: 1, beat: 0, beats: 1, pitch: 60 }], null, 48000, 4 * BEAT, 1, 8 * BEAT), null);
});

test('outside 4/4 the notes after the MIDI effects bend where the clip text says, in both readings, and a clip with any bend keeps the old one in an older song', () => inBars(3, () => {
  const text = '1:2:1:60:100;bend=300 2:0.5:1.5:64:90;bend=-200', notes = [{ bar: 1, beat: 2, beats: 1, pitch: 60, bend: 300 }, { bar: 2, beat: 0.5, beats: 1.5, pitch: 64, bend: -200 }];
  for (const bends of ['joined', BENDS_LEGACY]) {
    assert.deepEqual(bendCurveOfNotes(notes, { bends }, 48000, 3 * BEAT, 1, 6 * BEAT), bendCurve({ notes: text, bends }, 48000, 3 * BEAT, 1, 6 * BEAT), bends);
  }
  assert.equal(stepParams('midi-clip', { notes: text }, { version: 3 }).bends, BENDS_LEGACY);
  assert.equal(stepParams('midi-clip', { notes: text }, { version: 4 }).bends, undefined);
  assert.equal(stepParams('midi-clip', { notes: '1:0:1:60:96' }, { version: 3 }).bends, undefined);
}));

test('a gm that counts the bars of ample 2 has the bend on its note too', () => inBars(3, () => {
  const project = { ample: 4 }, gm = (params) => ({ tpl: 'gm', params });
  assert.equal(playsNotesIn(gm({ meter: 'song' }), project), 3);
  assert.equal(playsNotesIn(gm({ meter: 'ample-legacy-v0.2.2' }), project), 4);
  assert.equal(playsNotesIn({ tpl: 'synth', params: {} }, project), 3);
  const clip = { notes: '1:2:1:60:96;bend=200' };
  assert.equal(bendCurve(clip, 48000, 3 * BEAT, 1, 6 * BEAT, 4)[1875] * 100, 100);   // its note stands at 1.5 beats and lasts 0.75
}));
