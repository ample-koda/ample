// The lists of a tracker block, against the corpus the C# reader has too (tests/Ample.Language.Tests/TrackerRoutingTests.cs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { parseRouting } from '../tracker-host/routing.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/tracker-block/routing.json', import.meta.url), 'utf8'));

for (const c of cases) {
  test(`L-10 ${c.name}`, () => {
    const channels = c.names?.channels.length ?? 8, instruments = c.names?.instruments.length ?? 6, problems = [];
    const r = parseRouting((p) => c.values[p] ?? null, c.names ?? null, problems);
    assert.deepEqual(problems.map((p) => [p.code, p.parameter, p.text]), c.expect.problems);
    const checks = {
      laneOfChannel: (v) => assert.deepEqual(r.laneOfChannel(channels), v),
      laneOfInstrument: (v) => assert.deepEqual(r.laneOfInstrument(instruments), v),
      whole: (v) => assert.deepEqual([1, 2, 3, 4, 5, 6, 7, 8].filter((l) => r.isWhole(l)), v),
      mute: (v) => assert.deepEqual(r.channelNumbers(r.mute, channels), v),
      muteInstruments: (v) => assert.deepEqual(r.instrumentNumbers(r.mute, instruments), v),
      solo: (v) => assert.deepEqual(r.channelNumbers(r.solo, channels), v),
      outside: (v) => assert.deepEqual(r.instrumentNumbers(r.outside, instruments), v),
      controls: (v) => assert.deepEqual([...r.controls].sort((a, b) => a[0] - b[0]).map(([n, l]) => [n, l.kind, l.a, l.b]), v),
      notes: (v) => v.forEach(([ch, ins, to]) => assert.deepEqual([1, 2, 3, 4].filter((o) => r.takesNote(o, ch, ins)), to)),
      midi: (v) => v.forEach(([ins, ch]) => assert.equal(r.midiChannelOf(ins), ch)),
      instrumentOf: (v) => v.forEach(([ch, ins]) => assert.equal(r.instrumentOf(ch, 9), ins)),
      problems: () => {},
    };
    for (const [key, value] of Object.entries(c.expect)) {
      assert.ok(checks[key], `the corpus has a check this test does not know: ${key}`);
      checks[key](value);
    }
  });
}
