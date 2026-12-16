import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { renderLlama } from '../clientside-delay-llama.mjs';

// The shared corpus written by the engine (tests/Ample.Engine.Tests/DelayLlamaTwinTests.cs): the level in windows of 0.1 s.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/curves/delay-llama-twin.json', import.meta.url), 'utf8'));
const { rate, length, window } = corpus;
const ramp = (from, to) => Float64Array.from({ length }, (_, i) => from + ((to - from) * i / (length - 1)));
const cases = {
  plain: [{ gainDb: -6 }, null],
  'gain-curve': [{ gainDb: -6 }, { gainDb: ramp(-40, -6) }],
  'breath-curve': [{ gainDb: -6, breath: 0 }, { breath: ramp(0, 1) }],
  'loud-clean': [{ gainDb: 6, mouth: 1, leveler: 0, knee: false }, null],
  'loud-knee': [{ gainDb: 6, mouth: 1, leveler: 0, knee: true }, null],
};
const levels = (x) => Array.from({ length: Math.floor(length / window) }, (_, w) => {
  let s = 0;
  for (let i = w * window; i < (w + 1) * window; i++) s += x[i] * x[i];
  return 10 * Math.log10((s / window) + 1e-12);
});

for (const [name, [settings, curves]] of Object.entries(cases)) {
  test(`the delay-llama case ${name} gives the levels of the engine within 0.5 dB`, () => {
    const notes = [{ start: 0, length, pitch: 57, velocity: 100 }];
    const got = levels(curves ? renderLlama(notes, settings, rate, length, 1, curves).left : renderLlama(notes, settings, rate, length, 1).left);
    got.forEach((db, w) => assert.ok(Math.abs(db - corpus.levels[name][w]) < 0.5, `window ${w}: ${db.toFixed(2)} against ${corpus.levels[name][w]}`));
  });
}
