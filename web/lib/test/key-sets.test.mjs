import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { COMMAND_KEYS, KEY_SETS, clashes, commandId, keyText, scopeOf, scopesMeet, setKeysOf } from '../key-sets.mjs';

const { commands } = JSON.parse(fs.readFileSync(new URL('../../../spec-tests/workflow/commands.json', import.meta.url), 'utf8'));
const ids = Object.keys(COMMAND_KEYS);

test('the AMPLE set is what the page has always done', () => {
  const before = {
    palette: ['Ctrl+Shift+P'], 'help.keys': ['?', 'F1'], 'view.playlist': ['F5'], 'view.sequencer': ['F6'], 'view.tracker': ['Shift+F9'], 'view.jam': ['F7'],
    'view.browser': ['F8', '/'], 'view.mixer': ['F9'], 'play-pause': ['Space'], build: ['Ctrl+B'],
  };
  for (const [id, keys] of Object.entries(before)) assert.deepEqual(setKeysOf('ample', id), keys, id);
});

test('a set has no key for two commands that get in each other\'s way', () => {
  for (const set of KEY_SETS) assert.deepEqual(clashes(ids, (id) => setKeysOf(set, id)), [], set);
});

test('no set uses a key that a browser keeps, or Ctrl with Alt (AltGr)', () => {
  for (const set of KEY_SETS) {
    for (const key of ids.flatMap((id) => setKeysOf(set, id))) {
      assert.ok(!['Ctrl+T', 'Ctrl+N', 'Ctrl+W', 'Ctrl+Shift+T', 'Ctrl+Shift+N'].includes(key), key);
      assert.ok(!/^Ctrl\+Alt/.test(key), key);
      assert.ok(!/Alt\+F\d/.test(key), `${key} is too close to Alt+F4`);
    }
  }
});

test('the Nectar keys are those of the shared table, and a new command has no key in AMPLE', () => {
  for (const command of commands) {
    assert.deepEqual(setKeysOf('nectar', command.id), command.web, command.id);
    if (command.newInAmple) assert.deepEqual(setKeysOf('ample', command.id), [], `${command.id} in the AMPLE set`);
  }
});

test('the names of both Studios lead to one command', () => {
  assert.equal(commandId('view-mixer'), 'view.mixer');
  assert.deepEqual(setKeysOf('nectar', 'view-mixer'), setKeysOf('nectar', 'view.mixer'));
  assert.equal(setKeysOf('ample', 'no-such-command'), null);
});

test('scopes meet when they are the same or one is everywhere', () => {
  assert.equal(scopesMeet('board', 'roll'), false);
  assert.equal(scopesMeet('everywhere', 'roll'), true);
  assert.equal(scopeOf('board-fit'), 'board');
  assert.deepEqual(clashes(['a', 'b'], () => ['X'], () => 'board'), [{ key: 'X', ids: ['a', 'b'] }]);
  assert.deepEqual(clashes(['a', 'b'], () => ['X'], (id) => (id === 'a' ? 'board' : 'roll')), []);
});

test('a key press is written the way the sets write it', () => {
  const press = (key, more = {}) => keyText({ key, ctrlKey: false, altKey: false, shiftKey: false, metaKey: false, ...more });
  assert.equal(press(' '), 'Space');
  assert.equal(press('r', { ctrlKey: true }), 'Ctrl+R');
  assert.equal(press('R', { ctrlKey: true, shiftKey: true }), 'Ctrl+Shift+R');
  assert.equal(press('?', { shiftKey: true }), '?');   // Shift made the sign: it is no part of the key
  assert.equal(press('L', { shiftKey: true }), 'Shift+L');
  assert.equal(press('T', { altKey: true, shiftKey: true }), 'Alt+Shift+T');
  assert.equal(press('s', { metaKey: true }), 'Ctrl+S');
});
