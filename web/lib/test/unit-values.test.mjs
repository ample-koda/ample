import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { normalizeUnit, unitNumber } from '../unit-values.mjs';
import { cutoffHz } from '../live-filter-law.mjs';

// The shared corpus of prefixed units; tests/Ample.Language.Tests/UnitCorpusTests.cs reads the same file.
const corpus = JSON.parse(readFileSync(new URL('../../../spec-tests/units/cases.json', import.meta.url), 'utf8'));

test('every case of the corpus gives the same text as the server', () => {
  for (const c of corpus.cases) assert.equal(normalizeUnit(c.value, c.unit), c.expected, `${c.kind}: ${c.value} (${c.unit})`);
});

test('a number in the declared unit', () => {
  assert.equal(unitNumber('1 kHz', 'Hz', 0), 1000);
  assert.equal(unitNumber('0.5 s', 'ms', 0), 500);
  assert.equal(unitNumber('300 ms', 's', 0), 0.3);
  assert.equal(unitNumber('loud', 'Hz', 7), 7);
});

test('the filter cutoff of the live preview reads kHz like the server', () => {
  assert.equal(cutoffHz('1 kHz'), 1000);
  assert.equal(cutoffHz('1.2 kHz'), 1200);
  assert.equal(cutoffHz('800 Hz'), 800);
  assert.equal(cutoffHz('800'), 800);
});

test('every browser twin that reads a parameter with a unit reads it through the shared reader', () => {
  const blocks = { duck: 'clientside-duck', tremolo: 'clientside-tremolo', scratch: 'clientside-scratch', chop: 'clientside-chop',
    convolution: 'clientside-convolution', granular: 'clientside-granular', 'delay-llama': 'clientside-delay-llama' };
  for (const [block, file] of Object.entries(blocks)) {
    const source = readFileSync(new URL('../' + file + '.mjs', import.meta.url), 'utf8');
    assert.match(source, /unitNumber/, block + ' reads its parameters with units through unitNumber');
    for (const c of corpus.cases.filter((x) => x.block === block)) assert.ok(c.unit && c.expected, block + ' ' + c.param + ' has a case');
  }
});
