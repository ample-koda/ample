import test from 'node:test';
import assert from 'node:assert/strict';
import { stepParams, LEGACY_030 } from '../ample-steps.mjs';
import { needsFloatInput, floatRuleVersion } from '../take-precision.mjs';
import { CURRENT_AMPLE } from '../drum-kit-names.mjs';

test('the current version is ample 4 (AmpleVersions.Current)', () => assert.equal(CURRENT_AMPLE, 4));

test('an ample 3 block gets the words of v0.3.0, as AmpleVersions.ForBuild carries it', () => {
  assert.equal(stepParams('eq', { low_gain: '3' }, { version: 3 }).takes, LEGACY_030);
  assert.equal(stepParams('eq', { low_gain: '3' }, { version: 3, sections: true }).takes, undefined);
  assert.equal(stepParams('eq', { takes: '16' }, { version: 3 }).takes, '16');
  assert.equal(stepParams('bass', { set: 'pack:free/vsco-2-ce/violin-pizzicato' }, { version: 3 }).tuning, LEGACY_030);
  assert.equal(stepParams('bass', { set: 'pack:free/growlybass/sustain' }, { version: 3 }).tuning, undefined);
  assert.equal(stepParams('synth', { wave: 'saw' }, { version: 3 }).takes, undefined);
});

test('an ample 3 block gets none of the steps of ample 2', () => {
  assert.equal(stepParams('delay-llama', {}, { version: 3 }).limit, undefined);
  assert.equal(stepParams('delay-llama', {}, { version: 2 }).limit, 'ample-legacy-v0.2.2');
});

test('an ample 4 block is played as written', () => {
  const params = { low_gain: '3' };
  assert.equal(stepParams('eq', params, { version: 4 }), params);
});

test('takes ample-legacy-v0.3.0 keeps the input guard of ample 3 in an ample 4 song', () => {
  assert.equal(floatRuleVersion('ample-legacy-v0.3.0', 4), 3);
  assert.equal(floatRuleVersion(' "ample-legacy-v0.3.0" # old', 4), 3);
  assert.equal(floatRuleVersion('float', 4), 4);
  assert.equal(needsFloatInput('eq', 4, {}), false);
  assert.equal(needsFloatInput('eq', 4, { takes: 'ample-legacy-v0.3.0' }), true);
  assert.equal(needsFloatInput('eq', 3, {}), true);
});
