import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { capOf, octaveKeysText, octaveStep, typingCaps, typingNote } from '../typing-layout.mjs';

const { cases } = JSON.parse(readFileSync(new URL('../../../spec-tests/nectar/typing-layout.json', import.meta.url), 'utf8'));
for (const c of cases) {
  test(`${c.layout}: ${c.code} from ${c.first} plays ${c.pitch}`, () => assert.equal(typingNote(c.code, c.layout, c.first), c.pitch));
}

test('the two keys right of P move an octave, the others do not', () => {
  assert.deepEqual(['BracketLeft', 'BracketRight', 'KeyP'].map(octaveStep), [-1, 1, 0]);
});

test('the letters on the keys are those of the own keyboard', () => {
  const azerty = new Map([['KeyZ', 'w'], ['Digit2', 'é']]);
  assert.equal(capOf('KeyZ', azerty), 'W');
  assert.equal(capOf('Digit2', azerty), 'É');
  assert.equal(capOf('KeyX', azerty), 'X');   // a place the map does not have
  assert.equal(capOf('Digit2'), '2');
});

test('the keys of the octave are named as they stand on the own keyboard', () => {
  assert.equal(octaveKeysText(), '[ or ]');
  assert.equal(octaveKeysText(new Map([['BracketLeft', '^'], ['BracketRight', '$']])), '^ or $');
});

test('only keys that are on the screen get a letter', () => {
  const caps = typingCaps('two-rows', 48, 64);
  assert.equal(Math.max(...caps.map((cap) => cap.pitch)), 64);
  assert.deepEqual(caps.find((cap) => cap.pitch === 60), { pitch: 60, code: 'KeyQ', row: 'high' });
});
