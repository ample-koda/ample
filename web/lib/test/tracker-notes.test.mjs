// What a module gives to the rest of AMPLE: notes with exact frames, clip texts, the tempo and movements. The numbers are those of
// tools/tracker-oracle/notes.py (NoteTests.cs does the same in C#).
import test from 'node:test';
import assert from 'node:assert/strict';
import { trackerEffects, trackerNotes } from '../tracker/index.mjs';
import { TrackerFormat } from '../tracker/model/enums.mjs';
import { TrackerControlKind } from '../tracker/model/notes.mjs';
import { corpusJson } from './tracker-fixtures.mjs';
import { isStopped, songNames, songPlan, textPlan } from './tracker-play.mjs';

const steps = (list) => list.map(({ frame, value }) => [frame, value]);

for (const one of corpusJson('notes.json').songs) {
  test(`KN-01 ${one.name}: ${one.says}`, () => {
    const plan = textPlan(`${one.text.join('\n')}\n`), projection = trackerNotes.project(plan, one.options ?? {});
    if (one.events) {
      const found = trackerNotes.events(plan).map((e) => [e.frame, e.frames, e.channel, e.instrument, e.pitch, e.cents, e.velocity, e.pan, e.tied]);
      assert.equal(JSON.stringify(found), JSON.stringify(one.events));
    }
    if (one.tracks) {
      assert.deepEqual(projection.tracks.map((t) => ({ channel: t.channel, instrument: t.instrument, name: t.name, text: t.clipText })),
        one.tracks.map(({ channel, instrument, name, text }) => ({ channel, instrument, name, text })));
      assert.ok(projection.tracks.every((t) => t.ppq === (one.options?.ppq ?? 96)));
    }
    if (one.tempo) assert.deepEqual(projection.tempo.map((t) => [t.frame, t.tempoTenThousandths, t.rowsPerBeat]), one.tempo);
    if (one.losses) {
      assert.deepEqual(projection.losses.map((l) => [l.what, l.count, l.first.channel]), one.losses);
      assert.ok(projection.losses.every((l) => l.code === 'AMP7072'));
    }
    if (!one.control) return;
    const { kind, a = 0, b = 0 } = one.control;
    assert.ok(kind in TrackerControlKind, kind);
    assert.deepEqual(steps(trackerNotes.controls(plan, { kind: TrackerControlKind[kind], a, b })), one.control.steps);
  });
}

for (const name of songNames) {
  test(`KN-02 ${name}: the notes of a full song are in order and inside it`, () => {
    const plan = songPlan(name), events = trackerNotes.events(plan);
    assert.ok(events.length > 0);
    let before = 0;
    for (const e of events) {
      const good = e.frame >= before && e.frames > 0 && e.frame + e.frames <= plan.songFrames && e.pitch >= 0 && e.pitch <= 127 && Math.abs(e.cents) <= 50
        && e.velocity >= 1 && e.velocity <= 127 && Math.abs(e.pan) <= 100;
      assert.ok(good, JSON.stringify(e));
      before = e.frame;
    }
    const { tracks } = trackerNotes.project(plan);
    assert.ok(tracks.length > 0 && tracks.every((t) => t.clipText.length > 0));
    for (const kind of Object.values(TrackerControlKind)) {
      const all = trackerNotes.controls(plan, { kind, a: 1 });
      assert.equal(all[0].frame, 0);
      assert.ok(all.every((s) => s.value >= 0 && s.value <= 1000));
    }
    assert.throws(() => trackerNotes.project(plan, { ppq: 0 }), RangeError);
    isStopped(() => trackerNotes.events(plan, AbortSignal.abort()));
  });
}

test('KN-03 every effect of a format has a help text', () => {
  for (const format of Object.values(TrackerFormat)) {
    const all = trackerEffects.for(format);
    assert.ok(all.length > 0 && all.every((e) => e.letter && e.name && e.help));
    assert.equal(new Set(all.map((e) => `${e.letter} ${e.name} ${e.subCommand}`)).size, all.length);
  }
});
