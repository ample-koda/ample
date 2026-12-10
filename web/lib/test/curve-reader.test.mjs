import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { curvePerSample, curveValueAt } from '../curve-reader.mjs';

// The shared corpus; tests/Ample.Engine.Tests/CurveReaderTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/curves/reader.json', import.meta.url), 'utf8'));

test('every case of the corpus gives its values', () => {
  for (const c of corpus.cases) {
    const got = curvePerSample(c.text, c.samplesPerBar, c.rate, c.firstBar, c.length, c.min, c.max);
    assert.equal(got !== null, c.isCurve, c.id);
    if (!got) continue;
    c.at.forEach((i, k) => assert.ok(Math.abs(got[i] - c.values[k]) < 1e-9, `${c.id} at ${i}`));
  }
});

test('the value of a curve is continuous: no step larger than the slope of its segment', () => {
  const c = curvePerSample('auto(1:0, 2:100)', 4000, 1000, 1, 8000, 0, 100);
  let jump = 0;
  for (let i = 1; i < 4000; i++) jump = Math.max(jump, Math.abs(c[i] - c[i - 1]));
  assert.ok(jump <= 0.04, `largest step ${jump}`);   // 100 over 4000 samples is 0.025 a sample, in steps of hundredths
});

test('a value without a curve gives the fixed value', () => {
  assert.equal(curveValueAt(null, 10, 7.5), 7.5);
  assert.equal(curveValueAt(new Float64Array([1, 2, 3]), 99, 9), 3);
});
