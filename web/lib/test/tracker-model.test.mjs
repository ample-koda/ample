// The model of a tracker module in JavaScript: profiles, fingerprint, limits and comparison (ModelTests.cs asks the same of C#).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { moduleFactsContentHash, moduleFactsSummary, ModuleFacts, trackerModule } from '../tracker/model/module.mjs';
import { profilesFromBits, profilesNames, profilesOf, profilesStoredBits } from '../tracker/model/profiles.mjs';
import { moduleDifferenceFind } from '../tracker/model/difference.mjs';
import { trackerCell, TrackerEffect, VolumeCommand } from '../tracker/model/cell.mjs';
import { trackerChannel, trackerPattern, trackerSequence } from '../tracker/model/pattern.mjs';
import { trackerSample } from '../tracker/model/sample.mjs';
import { hashingOfSamples } from '../tracker/model/hashing.mjs';
import { modelLimitsOver, TrackerLimitsK } from '../tracker/model/limits.mjs';

const none = () => trackerCell(0, 0, VolumeCommand.None, 0, TrackerEffect.None, 0);
const small = () => trackerModule({
  title: 'Small',
  channels: [trackerChannel('one'), trackerChannel('two')],
  patterns: [trackerPattern(2, 2, [trackerCell(61, 1, VolumeCommand.None, 0, TrackerEffect.None, 0), none(), none(), none()])],
  sequences: [trackerSequence('', [0], 0, 1250000, 6)],
  samples: [trackerSample({ name: 'tone', frames: 2, data: Int16Array.of(1, -1), sha256: hashingOfSamples(Int16Array.of(1, -1)) })],
});

test('every profile has the behaviours of its program', () => {
  const data = JSON.parse(readFileSync(new URL('../../../spec-tests/tracker/profiles.json', import.meta.url), 'utf8'));
  for (const p of data.profiles) {
    const bits = profilesStoredBits(profilesOf(p.name).quirks);
    assert.equal(Buffer.from(bits).toString('hex'), p.bits, p.name);
    assert.equal(profilesFromBits(bits).bits.filter((b) => b).length, p.count, p.name);
  }
  assert.equal(profilesOf('protraker'), null);
  for (const n of profilesNames()) assert.equal(profilesOf(n).name, n);
});

test('KM-01 the fingerprint does not follow the file name', () => {
  const a = small();
  assert.equal(moduleFactsContentHash(a), moduleFactsContentHash({ ...a, original: Uint8Array.of(1, 2) }));
  assert.notEqual(moduleFactsContentHash(a), moduleFactsContentHash({ ...a, title: 'small' }));
});

test('a comparison names the place of what differs', () => {
  const a = small(), b = small();
  assert.deepEqual(moduleDifferenceFind(a, b), []);
  b.patterns[0].cells[3] = trackerCell(0, 0, VolumeCommand.Volume, 9, TrackerEffect.None, 0);
  const found = moduleDifferenceFind(a, b);
  assert.equal(found.length, 1);
  assert.deepEqual([found[0].place.pattern, found[0].place.row, found[0].place.channel, found[0].what], [0, 1, 2, 'cell']);
});

test('counts, limits and macros', () => {
  const s = moduleFactsSummary(small());
  assert.deepEqual([s.channels, s.patterns, s.orders, s.samples, s.cells, s.sampleBytes], [2, 1, 1, 1, 4, 2]);
  assert.equal(modelLimitsOver(4000, 100, 128, 3999, 255, 1000, 1000, TrackerLimitsK.Default), null);
  assert.match(modelLimitsOver(4001, 0, 0, 0, 0, 0, 0, TrackerLimitsK.Default), /4001 patterns/);
  assert.deepEqual([ModuleFacts.Macros.parametered[0], ModuleFacts.Macros.fixed[15], ModuleFacts.Macros.fixed.length], ['F0F000z', 'F0F00178', 128]);
});
