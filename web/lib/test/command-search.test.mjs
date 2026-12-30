import test from 'node:test';
import assert from 'node:assert/strict';
import { findEntries } from '../command-search.mjs';

const entries = [
  { label: 'Tracker of the selected block', words: ['module'], hint: 'Shift+F9' },
  { label: 'Playlist (the arrangement)', words: ['timeline', 'tracks'], hint: 'F5' },
  { label: 'Steps of the selected block', words: ['channel rack', 'step sequencer'], hint: 'F6' },
  { label: 'Show the kick', words: [], hint: 'block' },
];
const found = (query) => findEntries(entries, query).map((e) => e.label.split(' ')[0]);

test('a word that begins with the search goes before one that only has it inside', () => {
  assert.deepEqual(found('rack'), ['Steps', 'Tracker', 'Playlist']);
  assert.deepEqual(found('track'), ['Tracker', 'Playlist']);
  assert.deepEqual(found('kick'), ['Show']);
});

test('a found other name is told, a found label is not', () => {
  assert.equal(findEntries(entries, 'rack')[0].found, 'channel rack');
  assert.equal(findEntries(entries, 'tracker')[0].found, null);
});
