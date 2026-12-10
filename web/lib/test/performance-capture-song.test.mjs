import test from 'node:test';
import assert from 'node:assert/strict';
import { captureSongOps, connectedBlocks, freeSongName } from '../performance-capture-song.mjs';

// kick -> drums_fx -> mix -> master; pad -> mix; lead -> mix (lead was not played)
const links = [
  { from: 'kick', to: 'drums_fx' }, { from: 'drums_fx', to: 'mix' }, { from: 'pad', to: 'mix' },
  { from: 'lead', to: 'mix' }, { from: 'mix', to: 'master' }, { from: 'old', to: 'mix', disabled: true },
];
const placed = (id, extra = {}) => ({ id, parts: [{ at: 1, length: 8 }], flags: [], ...extra });

test('the played block and what it feeds keep their parts; an unplayed placed source is disabled', () => {
  const nodes = [placed('kick'), placed('drums_fx'), placed('pad'), placed('lead'), { id: 'mix', parts: [] }, { id: 'master', parts: [] }];
  const { ops, emptied } = captureSongOps({ kick: [{ at: 3, length: 2, name: '' }] }, nodes, links);
  assert.deepEqual(ops[0], { type: 'setParts', block: 'kick', parts: [{ at: 3, length: 2, name: '' }] });
  assert.deepEqual(emptied.sort(), ['lead', 'pad']);
  assert.ok(ops.some((o) => o.type === 'addFlag' && o.block === 'lead' && o.flag === 'disabled'));
  assert.ok(!emptied.includes('drums_fx'), 'a block the played one feeds keeps its parts');
});

test('a block that feeds a played block keeps its parts, a disabled link connects nothing', () => {
  const keep = connectedBlocks(links, ['drums_fx']);
  assert.ok(keep.has('kick') && keep.has('mix') && keep.has('master'));
  assert.ok(!keep.has('old'));
});

test('an unplaced, an already disabled block and a module are left alone', () => {
  const nodes = [placed('kick'), { id: 'lead', parts: [] }, placed('pad', { flags: ['disabled'] }), placed('mod', { isModule: true })];
  assert.deepEqual(captureSongOps({ kick: [] }, nodes, links).emptied, []);
});

test('the new song takes the first free name made of safe characters', () => {
  const taken = new Set(['my song-performance-1']);
  assert.equal(freeSongName('songs/my song.amplet', (n) => n === 'my-song-performance-1'), 'my-song-performance-2');
  assert.equal(freeSongName('x.amplet', (n) => taken.has(n)), 'x-performance-1');
  assert.match(freeSongName('../../evil name!.amplet', () => false), /^[A-Za-z0-9_-]+$/);
});

test('a chain clip places its block, and the parts of one block played twice are merged', () => {
  const nodes = [placed('kick'), placed('pad')];
  const { ops } = captureSongOps({ kick: [{ at: 1, length: 4, name: '' }], 'chain:kick': [{ at: 3, length: 4, name: '' }] }, nodes, links);
  assert.deepEqual(ops[0], { type: 'setParts', block: 'kick', parts: [{ at: 1, length: 6, name: '' }] });
});
