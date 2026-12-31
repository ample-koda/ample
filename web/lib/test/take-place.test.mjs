// The clip a kept take goes into (take-place.mjs), the rule of the Studio.
import test from 'node:test';
import assert from 'node:assert/strict';
import { setBarBeats } from '../meter.mjs';
import { clipFor, followsAll, keepText, offsetOf } from '../take-place.mjs';

const clip = (id, more = {}) => ({ id, tpl: 'midi-clip', flags: [], parts: [], params: { notes: '"1:0:1:60:100"' }, ...more });
const link = (from, to) => ({ from, to, inName: 'notes', disabled: false });
const keys = { drums: false, inSong: false, at: 0, lanes: [] }, bar = { beatsPerBar: 4 };

test('the chosen clip takes the notes when it plays the same kind of sound', () => {
  const graph = { nodes: [clip('tune'), clip('beat'), { id: 'kit', tpl: 'drum-voice' }], links: [link('beat', 'kit')] };
  assert.equal(clipFor(graph, keys, { chosen: 'tune', ...bar })?.id, 'tune');
  assert.equal(clipFor(graph, { ...keys, drums: true }, { chosen: 'tune', ...bar }), null);
  assert.equal(clipFor(graph, { ...keys, drums: true }, { chosen: 'beat', ...bar })?.id, 'beat');
  assert.equal(clipFor(graph, keys, { chosen: 'tune', taken: ['tune'], ...bar }), null);
});

test('a clip that hides bars is left alone in a song that changes its meter', (t) => {
  t.after(() => setBarBeats(4));
  const graph = { nodes: [clip('tune', { params: { notes: '"3:0:1:60:100"', offset: '-2bars' } })], links: [] };
  assert.equal(clipFor(graph, keys, { chosen: 'tune', ...bar })?.id, 'tune');
  setBarBeats(4, false);
  assert.equal(clipFor(graph, keys, { chosen: 'tune', ...bar }), null);
});

test('a clip that is locked, in ticks, a formula or a melody is left alone', () => {
  for (const other of [{ flags: ['lock'] }, { params: { ppq: '480' } }, { params: { notes: '"lead |> swing(50%, 1/8)"' } }, { params: { melody: 'c4 d4' } }]) {
    assert.equal(clipFor({ nodes: [clip('tune', other)], links: [] }, keys, { chosen: 'tune', ...bar }), null, JSON.stringify(other));
  }
});

test('in the song a clip takes the notes only where it plays, counted from its first part', () => {
  const placed = clip('tune', { parts: [{ at: 3, length: 2 }, { at: 9, length: 2 }] }), at = (beat) => ({ ...keys, inSong: true, at: beat });
  assert.equal(offsetOf(placed, at(8), 4), 8);
  assert.equal(offsetOf(placed, at(36), 4), 8);
  assert.equal(offsetOf(placed, at(20), 4), null);
  assert.equal(offsetOf(placed, keys, 4), 0);
});

test('a take with its sound goes into the clip under the block that sounded, when nothing else plays that clip', () => {
  const nodes = [clip('tune'), { id: 'lead', tpl: 'synth', parts: [] }, { id: 'other', tpl: 'synth', parts: [] }], sound = { chosen: 'lead', sounded: 'lead', withSound: true, ...bar };
  assert.equal(clipFor({ nodes, links: [link('tune', 'lead')] }, keys, sound)?.id, 'tune');
  assert.equal(clipFor({ nodes, links: [link('tune', 'lead')] }, keys, { ...sound, withSound: false }), null);
  assert.equal(clipFor({ nodes, links: [link('tune', 'lead'), link('tune', 'other')] }, keys, sound), null);
  assert.equal(clipFor({ nodes, links: [link('tune', 'lead')] }, { ...keys, lanes: [{}] }, sound), null);
  assert.equal(clipFor({ nodes: [clip('tune', { params: { loop: '4' } }), nodes[1]], links: [link('tune', 'lead')] }, keys, sound), null);
});

test('the words of Keep, and what plays every controller', () => {
  assert.equal(keepText([null]), 'Keep as new clip');
  assert.equal(keepText([null, null]), 'Keep as new clips');
  assert.equal(keepText(['tune']), 'Keep in tune');
  assert.equal(keepText(['tune', null]), 'Keep in tune and a new clip');
  assert.deepEqual([followsAll([]), followsAll([{ tpl: 'synth' }]), followsAll([{ tpl: 'synth' }, { tpl: 'gm' }])], [true, false, true]);
});
