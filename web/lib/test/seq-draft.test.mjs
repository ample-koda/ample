import test from 'node:test';
import assert from 'node:assert/strict';
import { draftKey, draftPlan, draftPrefix, outsideChange, packDraft, readDraft, savedWords } from '../seq-draft.mjs';

const step = [{ type: 'seq.step', pattern: 'a', channel: 'kick', bar: 0, step: 1 }];

test('a draft is only kept while something is not in the song or on its way', () => {
  assert.equal(packDraft({ base: 'sequencer 1\n', text: 'sequencer 1' }), null);
  assert.notEqual(packDraft({ base: 'a', text: 'a', pending: [step] }), null);
  const kept = readDraft(packDraft({ base: 'a', text: 'b', pending: [step], pattern: 'verse', at: 5 }));
  assert.deepEqual(kept, { base: 'a', text: 'b', pending: [step], pattern: 'verse', at: 5 });
});

test('what is stored and is no draft is not read as one', () => {
  for (const raw of [null, '', '{', '[]', '{"v":2,"base":"a","text":"b","pending":[]}', '{"v":1,"base":"a","text":"b","pending":[[{}]]}',
    '{"v":1,"text":"b","pending":[]}']) assert.equal(readDraft(raw), null, String(raw));
});

test('a draft comes back by itself only in its own window and only over the text it was made of', () => {
  const draft = { base: 'one', text: 'two', pending: [] };
  assert.equal(draftPlan(draft, 'one\n', true), 'restore');
  assert.equal(draftPlan(draft, 'one', false), 'ask');
  assert.equal(draftPlan(draft, 'three', true), 'ask');
  assert.equal(draftPlan(draft, 'two', true), 'drop');
  assert.equal(draftPlan({ base: 'one', text: 'one', pending: [step] }, 'one', true), 'restore');
  assert.equal(draftPlan({ base: 'one', text: 'two', pending: [step] }, 'two', true), 'restore');   // the page wrote what it had on its way out; the last clicks are left
  assert.equal(draftPlan({ base: 'one', text: 'two', pending: [step] }, 'two', false), 'ask');
  assert.equal(draftPlan(null, 'one', true), 'drop');
});

test('a change of another window is taken over when there is nothing to lose, and is a conflict when there is', () => {
  assert.equal(outsideChange({ now: 'one', snapshot: 'one\n', text: 'two', busy: false }), 'none');
  assert.equal(outsideChange({ now: null, snapshot: 'one', text: 'two', busy: false }), 'none');
  assert.equal(outsideChange({ now: 'two', snapshot: 'one', text: 'two', busy: false }), 'seen');
  assert.equal(outsideChange({ now: 'three', snapshot: 'one', text: 'one', busy: false }), 'adopt');
  assert.equal(outsideChange({ now: 'three', snapshot: 'one', text: 'one', busy: true }), 'conflict');
  assert.equal(outsideChange({ now: 'three', snapshot: 'one', text: 'two', busy: false }), 'conflict');
});

test('the bar says where the work is, and the worst news first', () => {
  const calm = { embedded: true, dirty: false, keeping: false, error: '', proposal: false, conflict: false, songDirty: false, staged: false, locked: false };
  assert.equal(savedWords(calm).id, 'saved');
  assert.equal(savedWords({ ...calm, dirty: true }).id, 'writing');
  assert.equal(savedWords({ ...calm, songDirty: true }).text, '✓ In the song, not saved yet');
  assert.equal(savedWords({ ...calm, dirty: true, error: 'no room' }).text, 'Not written: no room');
  assert.equal(savedWords({ ...calm, dirty: true, proposal: true }).id, 'proposal');
  assert.equal(savedWords({ ...calm, dirty: true, conflict: true, error: 'x', proposal: true }).id, 'conflict');
  assert.equal(savedWords({ ...calm, embedded: false, dirty: true }).id, 'draft');
  assert.match(savedWords({ ...calm, embedded: false, dirty: true }).text, /^Not in the file yet: Save writes it\./);   // a file that waits says so first
});

test('every window has a key of its own under one prefix', () => {
  const where = { project: 'p', song: 'song.amplet', block: 'sq' };
  assert.ok(draftKey(where, 't1').startsWith(draftPrefix(where)));
  assert.notEqual(draftKey(where, 't1'), draftKey(where, 't2'));
});
