// The way of a live sound through the effects behind its block (live-path.mjs).
import test from 'node:test';
import assert from 'node:assert/strict';
import { PLAYED, livePath } from '../live-path.mjs';

const node = (id, tpl, params = {}, more = {}) => ({ id, tpl, params, ...more });
const link = (from, to, inName = 'in', outName = 'audio') => ({ from, to, inName, outName, type: 'audio' });

test('the effects and the mixer behind a block, in the order the sound passes them', () => {
  const nodes = [node('lead', 'synth'), node('bass', 'synth'), node('cut', 'filter'), node('mix', 'mixer'), node('end', 'master')];
  const links = [link('lead', 'cut'), link('cut', 'mix', 'in2'), link('bass', 'mix', 'in1'), link('mix', 'end', 'mix')];
  assert.deepEqual(livePath({ nodes, links, block: 'lead' }), {
    items: [
      { id: 'cut', tpl: 'filter', kind: 'effect', inputs: [{ from: PLAYED, lane: 0 }] },
      { id: 'mix', tpl: 'mixer', kind: 'sum', inputs: [{ from: 'cut', lane: 1 }] },
      { id: 'end', tpl: 'master', kind: 'effect', inputs: [{ from: 'mix', lane: 0 }] },
    ],
    outputs: ['end'],
    skipped: [],
  });
});

test('a block with nothing behind it goes straight out', () => {
  assert.deepEqual(livePath({ nodes: [node('a', 'synth')], links: [], block: 'a' }), { items: [], outputs: [PLAYED], skipped: [] });
});

test('an effect without a live form lets the sound through and is named', () => {
  const nodes = [node('a', 'synth'), node('room', 'reverb', {}, { hasSections: true }), node('vol', 'volume')];
  const path = livePath({ nodes, links: [link('a', 'room'), link('room', 'vol')], block: 'a' });
  assert.deepEqual(path.skipped, ['room']);
  assert.deepEqual(path.items.map((i) => [i.id, i.inputs]), [['vol', [{ from: PLAYED, lane: 0 }]]]);
});

test('a send gives two sounds; a sidechain takes none', () => {
  const nodes = [node('a', 'synth'), node('b', 'synth'), node('s', 'send'), node('hall', 'delay'), node('mix', 'mixer'), node('duck', 'compressor')];
  const links = [link('a', 's', 'in1'), link('s', 'hall', 'in', 'send'), link('hall', 'mix', 'in2'), link('s', 'mix', 'in1', 'through'), link('b', 'duck'), link('a', 'duck', 'key')];
  const path = livePath({ nodes, links, block: 'a' });
  assert.deepEqual(path.items.find((i) => i.id === 'hall').inputs, [{ from: 's:send', lane: 0 }]);
  assert.deepEqual(path.items.find((i) => i.id === 'mix').inputs.sort((x, y) => x.lane - y.lane), [{ from: 's', lane: 0 }, { from: 'hall', lane: 1 }]);
  assert.ok(!path.items.some((i) => i.id === 'duck'));
  assert.deepEqual(path.outputs, ['mix']);
});

test('blocks in a loop end the search', () => {
  const nodes = [node('a', 'synth'), node('x', 'volume'), node('y', 'volume')];
  const path = livePath({ nodes, links: [link('a', 'x'), link('x', 'y'), link('y', 'x')], block: 'a' });
  assert.deepEqual(path.items, []);
  assert.deepEqual(path.outputs, [PLAYED]);   // the sound is heard as it is
});
