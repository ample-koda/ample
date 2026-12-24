// A Scala file as the pitch of the keys (FN-08); the C# side with the same numbers is tests/Ample.Audio.Tests/VoiceTuningTests.cs. @ample:voice-tuning
import test from 'node:test';
import assert from 'node:assert/strict';
import { MAX_TUNING_BYTES, readTuning, tuningCents, tuningOfBytes } from '../voice-tuning.mjs';

const equal = (steps) => `! equal.scl\n!\n${steps} equal steps\n ${steps}\n!\n${Array.from({ length: steps }, (_, i) => ` ${(1200 * (i + 1) / steps).toFixed(5)}\n`).join('')}`;
const near = (got, want, within, words) => assert.ok(Math.abs(got - want) <= within, `${words}: ${got}, expected ${want}`);

test('FN-08 nineteen steps give every key its place, and the root keeps its own', () => {
  const cents = readTuning('b', '19.scl', equal(19), 60);
  assert.equal(tuningCents(cents, 60), 0);
  for (const key of [0, 41, 59, 61, 72, 79, 127]) near(tuningCents(cents, key), (key - 60) * 1200 / 19 - 100 * (key - 60), 0.01, `key ${key}`);
  assert.equal(tuningCents(cents, 140), tuningCents(cents, 127));
  assert.equal(tuningCents(cents, -3), tuningCents(cents, 0));
  assert.equal(tuningCents(null, 61), 0);
  assert.equal(tuningCents(readTuning('b', '19.scl', equal(19), 69), 69), 0);
});

test('FN-08 twelve equal steps change nothing', () => {
  const cents = readTuning('b', '12.scl', equal(12), 60);
  for (let key = 0; key < 128; key++) near(tuningCents(cents, key), 0, 1e-6, `key ${key}`);
});

test('FN-08 a bad line is refused with its number, and so are a missing file and a file that is too large', () => {
  const text = equal(12).replace(' 300.00000\n', ' three hundred\n');
  assert.throws(() => readTuning('lead', '12.scl', text, 60), (e) => e.message.includes('lead: the tuning 12.scl, line 8:'));
  assert.equal(tuningOfBytes('b', '', null, 60), null);
  near(tuningCents(tuningOfBytes('b', '19.scl', new TextEncoder().encode(equal(19)), 60), 61), 1200 / 19 - 100, 0.01, 'from bytes');
  assert.throws(() => tuningOfBytes('b', 'none.scl', undefined, 60), /was not found/);
  assert.throws(() => tuningOfBytes('b', 'big.scl', new Uint8Array(MAX_TUNING_BYTES + 1), 60), /larger than 1 MiB/);
});
