import test from 'node:test';
import assert from 'node:assert/strict';
import { controlLabel, controlName } from '../control-names.mjs';

test('only a Launchkey has the names that are printed on it', () => {
  assert.equal(controlName('16:21', true), 'Knob 1'); assert.equal(controlName('16:21'), 'CC 21 ch 16');
  assert.equal(controlName('n:10:36', true), 'Pad 1'); assert.equal(controlName('n:10:40', true), 'Pad 9'); assert.equal(controlName('n:10:40'), 'note E2 ch 10');
  assert.equal(controlName('1:21', true), 'CC 21');   // a Custom mode sends what the person gave it
});
test('a label has the address and the device', () => {
  assert.equal(controlLabel('16:21', true, 'Launchkey Mini MK4 37'), 'Knob 1 (CC 21 ch 16), Launchkey Mini MK4 37');
  assert.equal(controlLabel('1:74', false, 'Stage Piano'), 'CC 74, Stage Piano');
});
