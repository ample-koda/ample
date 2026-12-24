import test from 'node:test';
import assert from 'node:assert/strict';
import { createLearnState, ccToNorm, ccLabel } from '../midi-learn-model.mjs';

test('a waiting target takes the next controller, which then finds it again', () => {
  const state = createLearnState();
  assert.equal(state.hear(1, 21), null);   // nothing waits: a loose controller learns nothing
  state.listen({ block: 'tone', name: 'high' });
  assert.deepEqual(state.hear(1, 21), { block: 'tone', name: 'high' });
  assert.equal(state.waiting, null);
  assert.deepEqual(state.lookup(1, 21), { block: 'tone', name: 'high' });
  assert.equal(state.lookup(1, 22), null);
});

test('one controller per target and one target per controller', () => {
  const state = createLearnState();
  state.listen({ block: 'a', name: 'x' }); state.hear(1, 1);
  state.listen({ block: 'a', name: 'x' }); state.hear(1, 2);   // the knob moves to another controller
  assert.equal(state.lookup(1, 1), null);
  assert.equal(state.controllerOf({ block: 'a', name: 'x' }), '1:2');
  state.listen({ block: 'b', name: 'y' }); state.hear(1, 2);   // another knob takes the controller
  assert.equal(state.controllerOf({ block: 'a', name: 'x' }), null);
});

test('clear forgets, and the state survives a save and a load', () => {
  const state = createLearnState();
  state.listen({ block: 'a', name: 'x' }); state.hear(2, 7);
  const copy = createLearnState(state.serialize());
  assert.deepEqual(copy.lookup(2, 7), { block: 'a', name: 'x' });
  copy.clear({ block: 'a', name: 'x' });
  assert.equal(copy.lookup(2, 7), null);
  assert.equal(createLearnState('not json').bindings.size, 0);
});

test('values and labels', () => {
  assert.equal(ccToNorm(0), 0); assert.equal(ccToNorm(127), 1); assert.ok(Math.abs(ccToNorm(64) - 64 / 127) < 1e-12);
  assert.equal(ccLabel('1:21'), 'CC 21'); assert.equal(ccLabel('3:21'), 'CC 21 ch 3');
});

test('saved bindings are bounded: 512 of them, names of 200 characters, channel 1 to 16 and controller 0 to 127', () => {
  const target = { block: 'a', name: 'x' }, many = {};
  for (let channel = 1; channel <= 16; channel++) for (let cc = 0; cc < 128; cc++) many[`${channel}:${cc}`] = { block: 'a', name: `x${channel}-${cc}` };
  assert.equal(createLearnState(JSON.stringify(many)).bindings.size, 512);
  assert.equal(createLearnState(JSON.stringify({ '1:1': { block: 'b'.repeat(201), name: 'x' } })).bindings.size, 0);
  assert.equal(createLearnState(JSON.stringify({ '17:1': target, '1:128': target, '01:5': target })).bindings.size, 0);
});

test('a full state learns nothing new, but a controller that is bound can be bound again', () => {
  const many = {};
  for (let i = 0; i < 512; i++) many[`${1 + Math.floor(i / 128)}:${i % 128}`] = { block: 'a', name: `x${i}` };
  const state = createLearnState(JSON.stringify(many));
  state.listen({ block: 'new', name: 'y' });
  assert.equal(state.hear(9, 1), null);
  state.listen({ block: 'new', name: 'y' });
  assert.deepEqual(state.hear(1, 1), { block: 'new', name: 'y' });
});

test('a choice by hand is kept, and a controller that is not bound has none', () => {
  const state = createLearnState();
  assert.equal(state.change('1:21', { encoding: 'twos' }), false);
  state.listen({ block: 'a', name: 'x' }); state.hear(1, 21);
  assert.equal(state.change('1:21', { takeover: 'scale' }), true);
  assert.deepEqual(state.lookup(1, 21), { block: 'a', name: 'x', takeover: 'scale' });
  assert.equal(state.change('1:21', { takeover: 'pickup' }), true);
  assert.deepEqual(state.lookup(1, 21), { block: 'a', name: 'x' });   // the default is not written
});
