// A length in bars inside a helper is a bar of the song's meter from ample 4 (twin of tests/Ample.Language.Tests/HelperBarsMeterTests.cs, issue 3360)
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { evaluate, helperTableFrom } from '../note-pipeline.mjs';
import { HELPER_BARS_LEGACY, helperBarsInMeter } from '../helper-bars.mjs';
import { playedParams } from '../ample-steps.mjs';

const BEAT = 1_000_000;
const SRC = '1:0:1:60:100';
const table = helperTableFrom([{ text: 'helper place(Notes part, Duration at) -> Notes {\n  part |> shift(at)\n}', line: 0 }]);
const sources = () => ({ src: { events: evaluate(SRC).value.events, span: 4 * BEAT } });
const first = (expr, beatsPerBar, version) => evaluate(expr, { sources: sources(), tempo: '120', helpers: table, beatsPerBar, version }).value.events[0].at / BEAT;

for (const [name, beats] of [['6/8', 3], ['3/4', 3], ['7/8', 3.5]]) {
  test(`${name}: shift(4bars) in a helper lands where the direct form does`, () => {
    const direct = first('src.notes |> shift(4bars)', beats, 4);
    assert.equal(direct, 4 * beats);
    assert.equal(first('place(src.notes, 4bars)', beats, 4), direct);
  });
}

test('ample 3 keeps the old count: a bar in a helper is 4 beats', () => {
  assert.equal(first('place(src.notes, 4bars)', 3, 3), 16);
  assert.equal(first('src.notes |> shift(4bars)', 3, 3), 12);
});

test('4/4 is unchanged', () => {
  assert.equal(first('place(src.notes, 4bars)', 4, 4), 16);
});

test('the word of a clip decides, else its version', () => {
  assert.equal(helperBarsInMeter({}, 4), true);
  assert.equal(helperBarsInMeter({}, 3), false);
  assert.equal(helperBarsInMeter({ 'helper-bars': HELPER_BARS_LEGACY }, 4), false);
  assert.equal(helperBarsInMeter({ 'helper-bars': 'meter' }, 3), true);
});

test('an ample 4 clip that keeps its word plays the notes of ample 3, also in a sum and in a clip that another reads', () => {
  for (const expr of ['place(src.notes, 4bars)', 'src.notes |> shift(2 * 2bars)']) {
    const at = (options) => evaluate(expr, { sources: sources(), tempo: '120', helpers: table, beatsPerBar: 3, ...options }).value.events[0].at / BEAT;
    assert.equal(at({ version: 3 }), 16);
    assert.equal(at({ version: 4 }), 12);
    assert.equal(at({ version: 4, helperBars: false }), 16);
    const read = { ...sources(), inner: { notes: expr, helperBars: false } };
    assert.equal(evaluate('inner.notes |> transpose(1)', { sources: read, tempo: '120', helpers: table, beatsPerBar: 3, version: 4 }).value.events[0].at / BEAT, 16);
  }
});

test('the steps write the word into an older clip with a pipeline that says nothing', () => {
  const word = (params, version = 3) => playedParams({ tpl: 'midi-clip', params }, {}, version)['helper-bars'];
  assert.equal(word({ notes: 'place(src.notes, 4bars)' }), HELPER_BARS_LEGACY);
  assert.equal(word({ notes: '1:0:1:60:100' }), undefined);
  assert.equal(word({ notes: 'place(src.notes, 4bars)', 'helper-bars': 'meter' }), 'meter');
  assert.equal(word({ notes: 'place(src.notes, 4bars)' }, 4), undefined);
});

for (const [name, beats] of [['4/4', 4], ['3/4', 3], ['7/8', 3.5]]) {
  // tests/Ample.Language.Tests/HelperBarsMeterTests.cs has the same songs through the parser
  test(`${name}: a clip that reads another pipeline clip has the meter of the song too`, () => {
    const three = '1:0:1:60:100 2:0:1:62:100 3:0:1:64:100';
    const chain = { src: three, text: 'src.notes |> transpose(0)', clip: { notes: 'src.notes |> transpose(0)' } };
    for (const from of ['src', 'text', 'clip']) {
      const read = (step) => evaluate(`${from}.notes |> ${step}`, { sources: chain, tempo: '120', beatsPerBar: beats, helpers: table }).notes;
      assert.equal(read('bars(2..=2)'), '1:0:1:62:100', from);
      assert.equal(read('transpose(0)'), three, from);
      assert.equal(read('place(0beats)'), three, `${from}, read by a helper`);
    }
  });
}

test('a step in a helper and the span of Note() have the bars of the song in ample 4, 4 beats in ample 3 and with the word', () => {
  const helpers = helperTableFrom([{ text: 'helper second(Notes n) -> Notes {\n  n |> bars(2..=2)\n}', line: 0 }]);
  const read = (expr, options) => evaluate(expr, { sources: { src: '1:0:1:60:100 2:0:1:62:100 3:0:1:64:100' }, tempo: '120', helpers, beatsPerBar: 3, ...options });
  assert.equal(read('second(src.notes)', { version: 4 }).notes, '1:0:1:62:100');
  assert.equal(read('Note() |> repeat(2)', { version: 4 }).notes, '1:0:1:60:100 2:0:1:60:100');
  for (const old of [{ version: 3 }, { version: 4, helperBars: false }]) {
    assert.equal(read('second(src.notes)', old).notes, '1:2:1:64:100');
    assert.equal(read('Note() |> repeat(2)', old).notes, '1:0:1:60:100 2:1:1:60:100');
  }
});
