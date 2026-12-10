// A helper of the song wins over a built-in note step with its name (twin of tests/Ample.Language.Tests/HelperShadowsStepTests.cs):
// watch-it-think calls its own voicing(0), and the step voicing (#2085) must not take it over
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { evaluate, helperTableFrom } from '../note-pipeline.mjs';
import { NOTE_SIGNATURES } from '../note-catalog.mjs';

const THEME = '1:0:1:60:100 1:1:1:62:100';
const STEPS = [...new Set(['bars', 'beats', 'time', 'mask', 'remove', 'cut', 'replace', 'transpose', 'shift', 'concat', 'merge', 'reverse', 'stretch',
  'legato', 'quantize', 'humanize', 'repeat', 'arp', 'ratchet', 'echo', 'strum', 'unique', 'swing', 'where', 'euclid', 'randomize', 'thin', 'chance',
  'scramble', 'clamp', 'fold', 'snap', 'keep', 'avoid', 'walk', 'chords', 'scale', 'set', 'inversion', 'drop', 'voicing',
  'random', 'choose', 'stable', 'random-seed', ...Object.keys(NOTE_SIGNATURES)])].filter((n) => n !== 'bake').sort();

const run = (expr, name) => {
  const table = helperTableFrom([{ text: `helper ${name}(Int n) -> Notes {\n  return theme.notes\n}`, line: 0 }]);
  return evaluate(expr, { sources: { theme: { events: evaluate(THEME).value.events, span: 2 * 1_000_000 } }, tempo: '120', helpers: table });
};

test('a helper with the name of a built-in step is the one that runs, alone and as an argument', () => {
  const theme = evaluate(THEME).value.events.length;
  for (const name of STEPS) {
    const alone = run(`${name}(2)`, name);
    assert.deepEqual(alone.errors, [], name);
    assert.equal(alone.value.events.length, theme, name);
    const outer = name === 'concat' ? 'merge' : 'concat';
    const inside = run(`theme.notes |> ${outer}(${name}(2))`, name);
    assert.deepEqual(inside.errors, [], name);
    assert.equal(inside.value.events.length, 2 * theme, name);
  }
});
