import test from 'node:test';
import assert from 'node:assert/strict';
import { valueOf } from '../workflow.mjs';
import { ROLL_COMMANDS, ROLL_KEY_SETS, wantsSelection, rollCommand, nothingSelected, notesChanged, rollCommandFor, rollKeyText, rollKeysOf } from '../roll-commands.mjs';

test('a key starts one command in a set', () => {
  for (const set of ROLL_KEY_SETS) {
    const keys = ROLL_COMMANDS.flatMap((command) => command.keys[set]);
    assert.equal(new Set(keys).size, keys.length, set);
  }
});

test('a person who never chose keeps every key there was', () => {
  const now = { 'Ctrl+Q': 'quantize', J: 'glue', S: 'split', K: 'drum-kit', 'Alt+A': 'chord-select', 'Ctrl+B': 'duplicate', 'Ctrl+D': 'deselect' };
  for (const [key, id] of Object.entries(now)) assert.equal(rollCommandFor(key, 'ample')?.id, id, key);
  for (const key of ['Alt+S', 'Alt+U', 'Alt+R', 'Alt+E', 'Alt+Q', 'Ctrl+L', 'Ctrl+G', 'Ctrl+U']) assert.equal(rollCommandFor(key, 'ample'), null, key);
  assert.equal(rollCommandFor('S', 'something else')?.id, 'split');
});

test('S and K without a selection: all notes for a person who never chose, nothing in Nectar', () => {
  const never = valueOf('roll.letters', undefined, {}), nectar = valueOf('roll.letters', 'nectar', {});
  for (const [key, id] of [['S', 'split'], ['K', 'drum-kit']]) {
    assert.equal(wantsSelection(rollCommand(id), key, never), false, key);
    assert.equal(wantsSelection(rollCommand(id), key, nectar), true, key);
  }
  assert.equal(wantsSelection(rollCommand('split'), 'Ctrl+U', nectar), false);   // a key with Ctrl says that it is meant
  assert.equal(wantsSelection(rollCommand('strum'), 'Alt+S', nectar), true);
});

test('the keys of Nectar, where S and K do nothing', () => {
  const nectar = {
    'Alt+Q': 'quantize-form', 'Ctrl+L': 'legato', 'Ctrl+G': 'glue', 'Ctrl+U': 'split', 'Alt+U': 'chop', 'Alt+S': 'strum',
    'Alt+A': 'arpeggio', 'Alt+R': 'humanize', 'Alt+E': 'riff', 'Alt+Shift+A': 'chord-select',
  };
  for (const [key, id] of Object.entries(nectar)) assert.equal(rollCommandFor(key, 'nectar')?.id, id, key);
  assert.equal(rollCommandFor('S', 'nectar'), null);
  assert.equal(rollCommandFor('K', 'nectar'), null);
  assert.deepEqual(rollKeysOf('strum', 'nectar'), ['Alt+S']);
});

test('the text of a key press', () => {
  assert.equal(rollKeyText({ key: 's', altKey: true, code: 'KeyS' }), 'Alt+S');
  assert.equal(rollKeyText({ key: 'ß', altKey: true, code: 'KeyS' }), 'Alt+S');   // a Mac
  assert.equal(rollKeyText({ key: 'A', altKey: true, shiftKey: true, code: 'KeyQ' }), 'Alt+Shift+A');   // azerty: the letter counts
  assert.equal(rollKeyText({ key: 'l', metaKey: true, code: 'KeyL' }), 'Ctrl+L');
  assert.equal(rollKeyText({ key: 'S', shiftKey: true, code: 'KeyS' }), 'Shift+S');
  assert.equal(rollKeyText({ key: '@', altKey: true, ctrlKey: true, code: 'KeyQ', getModifierState: (name) => name === 'AltGraph' }), '');
});

test('the sentences of the status line', () => {
  assert.equal(nothingSelected('split', 'S'), 'S splits the selected notes. Nothing is selected: Ctrl+A selects all.');
  assert.equal(nothingSelected('drum-kit', 'K'), 'K turns the selected notes into drum notes. Nothing is selected: Ctrl+A selects all.');
  assert.equal(notesChanged(1, 'split into steps'), '1 note split into steps.');
  assert.equal(notesChanged(0), 'No notes changed.');
});
