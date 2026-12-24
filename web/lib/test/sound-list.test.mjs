import test from 'node:test';
import assert from 'node:assert/strict';
import { MOST, neighbour, packTree, soundRows } from '../sound-list.mjs';

const file = (path) => ({ path, name: path.split('/').pop(), isDir: false });
const roots = [{ path: '', name: 'Project', isDir: true, children: [
  file('b.wav'), { path: 'samples', name: 'samples', isDir: true, children: [file('samples/kick 10.wav'), file('samples/kick 2.wav'), file('samples/read.txt')] }, file('a.mp3'),
] }, { path: 'x', name: 'Closed', isDir: true }];
const names = (rows) => rows.map((r) => (r.item ? r.item.path : `+${r.more}`));

test('folders come first, sounds in the order people count, and files that are no sound stay out', () => {
  assert.deepEqual(names(soundRows(roots, new Set(['', 'samples']))), ['', 'samples', 'samples/kick 2.wav', 'samples/kick 10.wav', 'a.mp3', 'b.wav', 'x']);
  assert.deepEqual(names(soundRows(roots, new Set())), ['', 'x']);
});

test('a search looks through every folder that was read, open or not, and needs every word', () => {
  assert.deepEqual(names(soundRows(roots, new Set(), 'KICK 2')), ['samples/kick 2.wav']);
  assert.deepEqual(names(soundRows(roots, new Set(), 'nothing')), []);
});

test('a very big folder draws a part and says how many more there are', () => {
  const big = [{ path: '', name: 'Project', isDir: true, children: Array.from({ length: MOST + 7 }, (_, i) => file(`s${i}.wav`)) }];
  const rows = soundRows(big, new Set(['']));
  assert.equal(rows.length, 1 + MOST + 1);
  assert.equal(rows.at(-1).more, 7);
});

test('the arrow keys go to the next row and stop at the ends', () => {
  const rows = soundRows(roots, new Set(['']));
  assert.equal(neighbour(rows, 'a.mp3', 1).path, 'b.wav');
  assert.equal(neighbour(rows, 'x', 1).path, 'x');
  assert.equal(neighbour(rows, 'gone', 1).path, '');
  assert.equal(neighbour([], 'a', 1), null);
});

test('the sounds of the packs are a tree, and their paths name the file', () => {
  const tree = packTree(['pack:kit/kick', 'pack:kit/soft/kick', 'pack:other/hat']);
  assert.deepEqual(tree.children.map((x) => x.name), ['kit', 'other']);
  assert.deepEqual(tree.children[0].children.map((x) => x.path), ['pack:kit/kick.wav', 'pack:kit/soft']);
});
