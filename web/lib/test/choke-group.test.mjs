import test from 'node:test';
import assert from 'node:assert/strict';
import { readChokeGroup, chokeGroupNumbers, chokeGroupPeers, chokeSectionGroups, cutsItself, voiceChokes, voiceGroupsCut } from '../voice-sampler-patch.mjs';
import { chokeFadeFrames } from '../drum-kit-play.mjs';

// the twin of ChokeGroup.TryRead (tests/Ample.Engine.Tests/ChokeGroupTests.cs has the same rows)
test('a choke group is a number or a name, read alike for zones and the choke section', () => {
  const rows = [['0', ''], ['', ''], ['7', '7'], ['128', '128'], ['hats', 'hats'], ['Open-Hats', 'open-hats'], ['"hats"', 'hats'],
    ['129', null], ['-1', null], ['1.5', null], ['two words', null], ['9hats', null]];
  for (const [written, key] of rows) {
    const read = readChokeGroup(written);
    if (key === null) assert.ok(read.error, written);
    else assert.equal(read.key, key, written);
  }
  assert.deepEqual([...chokeGroupNumbers(['ride', '3', '', 'hats', 'ride'])], [['', 0], ['hats', 129], ['ride', 130], ['3', 3]]);
});

test('the samplers whose cuts names a group cut that group, and a group that cuts itself is self on', () => {
  const section = (group, cuts) => [{ kind: 'choke', params: [{ name: 'group', value: group }, { name: 'cuts', value: cuts }] }];
  const blocks = [
    { name: 'open', ...chokeSectionGroups(section('Hats', 'hats')) },
    { name: 'closed', ...chokeSectionGroups(section('hats', 'hats')) },
    { name: 'pedal', ...chokeSectionGroups(section('', 'hats')) },
    { name: 'ride', ...chokeSectionGroups(section('ride', 'bells')) },
  ];
  assert.deepEqual(chokeGroupPeers('open', blocks), ['closed', 'pedal']);
  assert.deepEqual(chokeGroupPeers('pedal', blocks), []);
  assert.deepEqual(chokeGroupPeers('ride', blocks), []);
  assert.equal(cutsItself({ chokeGroup: 'hats', chokeCuts: 'hats' }), true);
  assert.equal(cutsItself({ chokeGroup: 'hats', chokeCuts: 'ride' }), false);
  assert.equal(cutsItself({ chokeSelf: true, chokeGroup: '', chokeCuts: '' }), true);
});

test('choke-fade of a drum kit: written wins, rounded half to even; empty is the kit off_time or 7 ms', () => {
  assert.equal(chokeFadeFrames('', null, 44100), 308);
  assert.equal(chokeFadeFrames('', 20, 44100), 882);
  assert.equal(chokeFadeFrames('12.5 ms', 20, 44100), 551);
  assert.equal(chokeFadeFrames('0', null, 44100), 0);
  assert.equal(chokeFadeFrames('"5 ms"', null, 8000), 40);
  assert.equal(chokeFadeFrames('0.0625', null, 8000), 0);   // half a frame rounds to even
  assert.equal(chokeFadeFrames('0.1875', null, 8000), 2);
  for (const bad of ['-1', '1001 ms', 'soft']) assert.throws(() => chokeFadeFrames(bad, null, 44100), /choke-fade/);
});

// the twin of ChokeGroup.Voices and GroupsCut (tests/Ample.Engine.Tests/DrumChokeGroupTests.cs): the same reader as the sampler
test('the choke sections of drum voices are read with the group reader of the sampler', () => {
  const voice = (label, params) => ({ kind: 'voice', label, params: [], sections: [{ kind: 'choke', params: params.map(([name, value]) => ({ name, value })) }] });
  const chokes = voiceChokes([
    voice('Open', [['group', 'Hats'], ['self', 'on']]),
    voice('pedal', [['cuts', 'hats']]),
    voice('ride', [['group', '129'], ['cuts', '"7"']]),
    { kind: 'voice', label: 'kick', params: [], sections: [] },
    { kind: 'choke', label: null, params: [{ name: 'group', value: 'x' }], sections: [] },
  ]);
  assert.deepEqual([...chokes], [
    ['open', { group: 'hats', cuts: '', self: true }],
    ['pedal', { group: '', cuts: 'hats', self: false }],
    ['ride', { group: '', cuts: '7', self: false }],
  ]);
  assert.deepEqual(voiceGroupsCut(chokes), ['7', 'hats']);
});

test('choke notes that the browser cannot read throw instead of becoming an empty list', async () => {
  const { chokeNotesOrThrow } = await import('../voice-sampler-patch.mjs');
  assert.throws(() => chokeNotesOrThrow(null, 'the choke input'), /choke input.*cannot be read/);
  assert.throws(() => chokeNotesOrThrow(undefined, 'a peer'), /cannot be read/);
  assert.deepEqual(chokeNotesOrThrow([], 'x'), []);
  const notes = [{ pitch: 36 }];
  assert.equal(chokeNotesOrThrow(notes, 'x'), notes);
});

test('the preview reads the choke input and the group peers through chokeNotesOrThrow (a null never becomes [])', async () => {
  const { readFileSync } = await import('node:fs');
  const text = readFileSync(new URL('../../app/clientside-preview.js', import.meta.url), 'utf8');
  // the notes of a peer go through playedBy first, which leaves out those of a gap (86d6d6412); a null has to come through it as a null, or the throw never comes
  assert.equal((text.match(/chokeNotesOrThrow\(await resolveMidiNotes/g) || []).length, 1, 'the choke input');
  assert.equal((text.match(/chokeNotesOrThrow\(\s*playedBy\(nodes\.get\(peerId\), await resolveMidiNotes/g) || []).length, 1, 'the group peers');
  const { playedNotes } = await import('../played-notes.mjs'), gap = { tpl: 'sampler', parts: [{ at: 1, length: 1 }, { at: 3, length: 1 }], params: {} };
  assert.equal(playedNotes(gap, null, 4), null);
  assert.deepEqual(playedNotes(gap, [{ bar: 1 }, { bar: 2 }], 4), [{ bar: 1 }], 'the gap is one');
  assert.ok(!/resolveMidiNotes\([^)]*ties: true \}\)\)\s*\?\?\s*\[\]/.test(text), 'no null-to-[] on a tied read');
});
