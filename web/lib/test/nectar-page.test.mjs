import test from 'node:test';
import assert from 'node:assert/strict';
import { emptyText, findEntries } from '../command-search.mjs';
import { FIRST_PARTS, LEAST_TOP, cleanParts, mixerHeightIn, toggledPart } from '../nectar-parts.mjs';
import { chosenRow, isForeignProject, safeFileName, songNameOf, sortFiles } from '../migrate-files.mjs';
import { cardText, missingLabel, progressText } from '../packs-card.mjs';

const entries = [{ label: 'Export the song as WAV', words: ['render', 'bounce'] }, { label: 'Mixer', hint: 'view' }, { label: 'Show the mixer' }];

test('the palette finds a command by another name and says which', () => {
  const [found, ...others] = findEntries(entries, 'render');
  assert.equal(found.label, 'Export the song as WAV');
  assert.equal(found.found, 'render');
  assert.equal(others.length, 0);
});

test('a label that starts with the word comes first, accents and capitals do not count', () => {
  assert.deepEqual(findEntries(entries, 'MÍXER').map((e) => e.label), ['Mixer', 'Show the mixer']);
  assert.deepEqual(findEntries(entries, '').map((e) => e.label), entries.map((e) => e.label));
  assert.equal(findEntries(entries, 'mixer wav').length, 0);
  assert.match(emptyText('zz'), /zz/);
});

test('the key of a part hides it at once and brings it back with the keys', () => {
  const start = cleanParts(null);
  assert.deepEqual(start, { ...FIRST_PARTS });
  const gone = toggledPart(start, 'mixer');   // the rack has the keys: the mixer still goes at the first press, and nothing else changes
  assert.deepEqual(gone, { ...start, mixer: false });
  const back = toggledPart(gone, 'mixer');
  assert.equal(back.mixer, true);
  assert.equal(back.active, 'mixer');
  assert.notEqual(toggledPart(back, 'mixer').active, 'mixer');
  const last = { ...start, rack: false, playlist: false };
  assert.equal(toggledPart(last, 'mixer').mixer, true);   // the last one stays
});

test('what was kept is held to what can be drawn', () => {
  const clean = cleanParts({ rack: 'yes', rackShare: 9, mixerHeight: NaN, browserWidth: -4, active: 'roof', one: 'mixer' });
  assert.equal(clean.rack, true);
  assert.equal(clean.rackShare, 0.8);
  assert.equal(clean.mixerHeight, FIRST_PARTS.mixerHeight);
  assert.equal(clean.browserWidth, 160);
  assert.equal(clean.active, FIRST_PARTS.active);
  assert.equal(clean.one, 'mixer');
  assert.equal(mixerHeightIn({ mixerHeight: 900 }, 700), 700 - LEAST_TOP);
});

test('the assistant takes one MIDI file and WAV files and says why the others are left', () => {
  const files = ['notes.mid', 'Bass.WAV', 'other.midi', 'old.flp', 'read.txt'].map((name) => ({ name }));
  const sorted = sortFiles(files);
  assert.equal(sorted.midi.name, 'notes.mid');
  assert.deepEqual(sorted.audio.map((f) => f.name), ['Bass.WAV']);
  assert.deepEqual(sorted.refused.map((r) => r.file.name), ['other.midi', 'old.flp', 'read.txt']);
  assert.match(sorted.refused[1].why, /export MIDI/);
  assert.equal(isForeignProject('Song.ALS'), true);
  assert.equal(isForeignProject('song.amplet'), false);
});

test('a row of the assistant is the guess until the person sets it, and each thing apart', () => {
  const chosen = new Map([['track:1', { becomes: 'piano' }], ['track:2', { bring: false }]]);
  assert.deepEqual(chosenRow(chosen, 'track:0', 'bass'), { bring: true, becomes: 'bass' });
  assert.deepEqual(chosenRow(chosen, 'track:1', 'synth'), { bring: true, becomes: 'piano' });
  assert.deepEqual(chosenRow(chosen, 'track:2', 'drums'), { bring: false, becomes: 'drums' });
});

test('names from another program become names the project takes', () => {
  assert.equal(songNameOf('C:\\music\\Été in Gent (2).mid'), 'Ete-in-Gent-2');
  assert.equal(songNameOf('???.mid'), 'imported-song');
  const taken = new Set(['bass.wav']);
  assert.equal(safeFileName('Bass.wav', taken), 'Bass-2.wav');
  assert.equal(safeFileName('Bass.wav', taken), 'Bass-3.wav');
});

test('the card of a missing pack names the blocks, the pack and its size', () => {
  const one = cardText([{ id: 'x', title: 'X kit', blocks: ['piano'], known: true, bytes: 52428800 }]);
  assert.match(one.title, /one sound pack$/);
  assert.match(one.body, /The block piano plays X kit \(50 MB\)/);
  const two = cardText([{ id: 'x', title: 'X', blocks: ['a'], known: true, bytes: 1 }, { id: 'mine', title: 'mine', blocks: ['b'], known: false, bytes: 0 }]);
  assert.match(two.title, /two sound packs$/);
  assert.match(two.body, /mine is not on AMPLE/);
  assert.doesNotMatch(one.body, /Licence/);
  assert.match(cardText([{ id: 'x', title: 'X', blocks: ['a'], known: true, bytes: 1, license: 'Credit needed' }]).body, / Licence: Credit needed\.$/);
  assert.equal(missingLabel([1]), '1 pack missing');
  assert.equal(progressText({ percent: 40, step: 'Downloading' }), 'Downloading (40 %)');
});
