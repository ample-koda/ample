// The pads of a keyboard as drums (live-drums-model.mjs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { cutsOf, drumsTarget, hitGain, laneOfNote } from '../live-drums-model.mjs';
import { classify } from '../drum-kit-play.mjs';

test('the pads play the chosen drums block, else the first of the song, else the General MIDI kit', () => {
  const nodes = [{ id: 'bass', tpl: 'bass' }, { id: 'off', tpl: 'drums', params: { enabled: 'off' } }, { id: 'd1', tpl: 'drums' }, { id: 'd2', tpl: 'drums', params: {} }];
  assert.equal(drumsTarget(nodes, 'bass').id, 'd1');
  assert.equal(drumsTarget(nodes, 'd2').id, 'd2');
  assert.equal(drumsTarget(nodes, null).id, 'd1');
  assert.equal(drumsTarget(nodes.slice(0, 2), 'bass'), null);
});

test('every pad (36 to 51) is a voice that the kits know', () => {
  const want = { 36: 'kick', 38: 'snare', 39: 'clap', 37: 'rim', 42: 'hat', 46: 'open', 49: 'crash', 51: 'ride', 41: 'lowtom', 45: 'tom', 50: 'hightom' };   // General MIDI
  for (const [note, voice] of Object.entries(want)) assert.equal(classify(laneOfNote(Number(note))), voice, note);
  for (let note = 36; note <= 51; note++) assert.ok(laneOfNote(note), String(note));
  assert.equal(laneOfNote(60), null);
});

test('the hats cut each other, any other voice only itself', () => {
  assert.ok(cutsOf(42).includes(46)); assert.ok(cutsOf(44).includes(46));
  assert.deepEqual(cutsOf(36), [36]);
});

test('a soft hit is softer and still heard', () => {
  assert.equal(hitGain(127), 1); assert.ok(hitGain(1) > 0.25 && hitGain(1) < hitGain(64));
});
