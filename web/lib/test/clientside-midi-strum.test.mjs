import assert from 'node:assert/strict';
import test from 'node:test';
import { strumMidiEvents } from '../clientside-midi-strum.mjs';
import { GIVING_TYPES } from '../played-notes.mjs';

// the same notes and expectations as tests/Ample.Engine.Tests/MidiEffectsTests.cs (Strum_spreads_...): the engine and the preview must agree
const note = (bar, beat, beats, pitch) => ({ bar, beat, beats, pitch, velocity: 96 });
const input = () => ({ notes: [note(1, 0, 2, 64), note(1, 0, 2, 48), note(1, 0, 2, 55), note(1, 0, 2, 60), note(1, 2, 1, 52), note(1, 2, 1, 57), note(2, 1, 1, 60)] });
const expected = [[64, 0.09, 1.91], [48, 0, 2], [55, 0.03, 1.97], [60, 0.06, 1.94], [52, 2.09, 0.91], [57, 2, 1], [60, 1, 1]];

test('strum spreads the notes of a chord and alternate swaps at the next chord', () => {
  const out = strumMidiEvents(input(), { spread: '90', direction: 'alternate' }, '1').notes;
  assert.deepEqual(out.map((n) => [n.pitch, n.beat, n.beats]), expected);
});

test('strum is loose only when asked, repeatable for a seed, and bypass passes through', () => {
  const exact = { spread: '90' }, loose = { spread: '90', loose: 'on' };
  assert.deepEqual(strumMidiEvents(input(), exact, '1'), strumMidiEvents(input(), exact, '2'));
  assert.deepEqual(strumMidiEvents(input(), loose, '1'), strumMidiEvents(input(), loose, '1'));
  assert.notDeepEqual(strumMidiEvents(input(), loose, '1'), strumMidiEvents(input(), loose, '2'));
  assert.deepEqual(strumMidiEvents(input(), { enabled: 'off' }, '1'), input());
});

test('the strum template and the engine know the same parameters', async () => {
  // gap-notes is not read by strumMidiEvents: what gives the notes leaves those of a gap out for every note block (playedNotes, GIVING_TYPES; held in played-notes.test.mjs)
  const fs = await import('node:fs');
  const t = JSON.parse(fs.readFileSync(new URL('../../../spec/templates/strum.json', import.meta.url), 'utf8'));
  assert.deepEqual(t.parameters.map((p) => p.name), ['enabled', 'spread', 'direction', 'loose', 'ties', 'gap-notes']);
  assert.ok(GIVING_TYPES.has('strum'));
});

test('a strummed note keeps to the meter and moves into the next bar past the bar line', async () => {
  const fs = await import('node:fs');
  const table = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/strum/meters.json', import.meta.url), 'utf8'));
  for (const c of table.cases) {
    const notes = c.notes.map(([pitch, bar, beat, beats]) => note(bar, beat, beats, pitch));
    const out = strumMidiEvents({ notes }, { spread: '120', direction: 'down' }, '1', c.beatsPerBar).notes;
    assert.deepEqual(out.map((n) => [n.pitch, n.bar, n.beat, n.beats]), c.expected, c.meter);
  }
});

test('a strum leaves the pieces of a tied chord with their notes unless ties restrike (twin of TieSourceTests)', () => {
  const pieces = [60, 64, 67].flatMap((pitch) => [{ bar: 1, beat: 2, beats: 2, pitch, velocity: 100 }, { bar: 2, beat: 0, beats: 2, pitch, velocity: 100, tie: true }]);
  const held = strumMidiEvents({ notes: pieces }, { spread: '120' }, '0').notes;
  assert.ok(held.filter((n) => n.bar === 2).every((n) => n.beat === 0 && n.tie === true));
  assert.ok(held.filter((n) => n.bar === 1).every((n) => Math.abs(n.beat + n.beats - 4) < 1e-9));
  const struck = strumMidiEvents({ notes: pieces }, { spread: '120', ties: 'restrike' }, '0').notes;
  assert.ok(struck.some((n) => n.bar === 2 && n.beat > 0));
});

test('with ties join a tied chain is one note for the strum: the attack moves into the piece the delay lands in; restrike stays as it was', async () => {
  const fs = await import('node:fs');
  const corpus = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/strum/ties.json', import.meta.url), 'utf8'));
  const toNote = ([pitch, bar, beat, beats, tie]) => ({ bar, beat, beats, pitch, velocity: 100, ...(tie ? { tie: true } : {}) });
  const fromNote = (n) => [n.pitch, n.bar, n.beat, n.beats, ...(n.tie ? [1] : [])];
  for (const c of corpus.block) {
    for (const ties of ['join', 'restrike']) {
      const out = strumMidiEvents({ notes: c.notes.map(toNote) }, { spread: c.spread, direction: 'down', ties }, '1', c.beatsPerBar).notes;
      assert.deepEqual(out.map(fromNote), c[ties], `${c.id}, ties ${ties}`);
    }
  }
});
