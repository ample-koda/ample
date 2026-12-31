import test from 'node:test';
import assert from 'node:assert/strict';
import { keptWhy, resetChoice } from '../kept-values.mjs';

test('a reset of a block leaves out what automation or a control moves', () => {
  const node = { id: 'f', params: { cutoff: 'auto(1:200, 2:800)', drive: '"lfo(1,0,1)"', mix: '40 %', gains: '"auto(1:-6, 2:0) -6"', gain2: '-3', pan: 'c c' } };
  const links = [{ from: 'c', to: 'f', type: 'control', inName: 'resonance' }, { from: 'c', to: 'f', type: 'control', inName: 'width', disabled: true },
    { from: 'c', to: 'other', type: 'control', inName: 'mix' }];
  const defaults = ['cutoff', 'drive', 'resonance', 'mix', 'width', 'gains', 'gain1', 'gain2', 'pan'].map((name) => ({ name, value: '0' }));
  const { reset, kept } = resetChoice(defaults, (name) => keptWhy(node, links, name));
  assert.deepEqual(reset.map((d) => d.name), ['mix', 'width', 'gain2', 'pan']);
  assert.deepEqual(kept.map((d) => `${d.name}: ${d.why}`), ['cutoff: automation', 'drive: automation', 'resonance: a control', 'gains: automation', 'gain1: automation']);
});

test('a curve written with a space before its bracket is one too', () => {
  const node = { id: 'f', params: { cutoff: 'auto (1:200, 2:800)', drive: '"lfo\t(1,0,1)"', gains: '"-6 auto (1:-6, 2:0)"', mix: 'automatic (x)' } };
  assert.deepEqual(['cutoff', 'drive', 'gains', 'mix'].map((name) => keptWhy(node, [], name)).slice(0, 3), ['automation', 'automation', 'automation']);
  assert.notEqual(keptWhy(node, [], 'mix'), 'automation');
});

test('with everything moved there is nothing to write', () => {
  const node = { id: 'f', params: { cutoff: 'env(0,0,1,0,100)' } };
  assert.deepEqual(resetChoice([{ name: 'cutoff', value: '1' }], (name) => keptWhy(node, [], name)).reset, []);
});
