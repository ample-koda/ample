import test from 'node:test';
import assert from 'node:assert/strict';
import { getRecoveryDraft, isOvertaken, listRecoveryDrafts, removeRecoveryDraft, saveRecoveryDraft } from '../recovery-drafts.mjs';

class MemoryStorage {
  values = new Map();
  get length() { return this.values.size; }
  key(index) { return [...this.values.keys()][index] ?? null; }
  getItem(key) { return this.values.get(key) ?? null; }
  setItem(key, value) { this.values.set(key, value); }
  removeItem(key) { this.values.delete(key); }
}

test('recovery drafts remain independent per project and file and can be removed', () => {
  const storage = new MemoryStorage();
  saveRecoveryDraft(storage, 'project-a', 'song.amplet', 'unsaved song', 'saved song', 10);
  saveRecoveryDraft(storage, 'project-a', 'lyrics.lrc', 'unsaved words', 'saved words', 20);
  saveRecoveryDraft(storage, 'project-b', 'song.amplet', 'other project', 'other saved project', 30);

  assert.deepEqual(listRecoveryDrafts(storage, 'project-a').map((draft) => draft.path), ['lyrics.lrc', 'song.amplet']);
  assert.equal(getRecoveryDraft(storage, 'project-a', 'song.amplet').text, 'unsaved song');
  assert.equal(getRecoveryDraft(storage, 'project-a', 'song.amplet').baseText, 'saved song');
  assert.equal(getRecoveryDraft(storage, 'project-a', 'missing.amplet'), null);
  removeRecoveryDraft(storage, 'project-a', 'lyrics.lrc');
  assert.deepEqual(listRecoveryDrafts(storage, 'project-a').map((draft) => draft.path), ['song.amplet']);
});

test('a draft that the server has had is old when the server has another text in the same opening', () => {
  const storage = new MemoryStorage();
  saveRecoveryDraft(storage, 'p', 'song.amplet', 'typed', 'saved', 10);
  assert.equal(isOvertaken(getRecoveryDraft(storage, 'p', 'song.amplet'), 'one', 'saved'), false);   // the server never had it: unsaved work
  saveRecoveryDraft(storage, 'p', 'song.amplet', 'typed', 'saved', 11, 'one');
  const draft = getRecoveryDraft(storage, 'p', 'song.amplet');
  assert.equal(isOvertaken(draft, 'one', 'saved'), true);   // undone or reverted there
  assert.equal(isOvertaken(draft, 'one', 'typed'), false);
  assert.equal(isOvertaken(draft, 'two', 'saved'), false);   // the server was started again: it can have lost the text
  assert.equal(isOvertaken(null, 'one', 'saved'), false);
  saveRecoveryDraft(storage, 'p', 'song.amplet', 'typed more', 'saved', 12);
  assert.equal(isOvertaken(getRecoveryDraft(storage, 'p', 'song.amplet'), 'one', 'typed'), false);   // typed on
});

test('recovery reader rejects malformed or mismatched drafts', () => {
  const storage = new MemoryStorage();
  storage.setItem('ample.source-draft:p:file.txt', '{broken');
  assert.equal(getRecoveryDraft(storage, 'p', 'file.txt'), null);
  storage.setItem('ample.source-draft:p:file.txt', JSON.stringify({ path: 'other.txt', text: 'no', updated: 1 }));
  assert.equal(getRecoveryDraft(storage, 'p', 'file.txt'), null);
});
